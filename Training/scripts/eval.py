"""Evaluate a trained run on fixed session sets: no learning, the policy as trained (stochastic), one env.

    python Training/scripts/eval.py player_mlp_gen_s1                                    # every Training/sessions/eval_*.json
    python Training/scripts/eval.py player_mlp_gen_s1 Training/sessions/eval_heldout.json
    python Training/scripts/eval.py player_mlp_gen_s1 --suffix _gen2     # keep earlier results: writes eval_<set>_gen2.json
    python Training/scripts/eval.py --self-check [run_id]                # no Unity, no mlagents: config sanitizer + weight comparison

Each set runs as its own mlagents run, Training/results/<run>__<set>/, until the session's MaxEpisodes ends the env.
Its [episode] lines are summarized into Training/results/<run>/eval_<set>.json and printed. Rerunning overwrites
(the eval folder is deleted first, so nothing stale can be summarized or mistaken for this run's weights).

The evaluated weights are the run's own <Behavior>/checkpoint.pt. mlagents ignores --initialize-from for any behavior whose
config has an `init_path` (a run continued from another run has one), so the run's config is sanitized first: every init_path is
dropped and the copy is written to Training/results/<run>/eval_config.yaml. After each set the eval run's own checkpoint is
compared with the run's (max abs diff must be 0); a mismatch writes eval_<set>.invalid.json and exits 1.
The JSON records `complete` (episodes == the session's MaxEpisodes), `weights_verified` and a `provenance` block.
Output of mlagents goes to Training/results/<eval_id>/eval.log.
Also in the JSON: `levelset_sha1` (which levels, in order), and in `provenance` the session file's contents, the config md5,
the training manifest's commit / seed / dirty flags (`trained`), a digest of the generator sources on disk, library versions.
Not recorded: the generator version of the *build* (needs a C# log line), see work/audit S5.
"""
import argparse
import copy
import hashlib
import json
import os
import re
import shutil
import subprocess
import sys
import time

import yaml

from _common import RESULTS, ROOT, env_provenance, generator_digest, git_provenance, kill_tree, md5, tool_versions

BEHAVIOR = "Player"  # the behavior name of every eval session's agents (PlayerAgent.AddTo)
SMALL_BUDGET = 1000  # agent-episodes (MaxEpisodes x PlayerCount) at or under which a set is "short"
SHORT_INTERVAL = 5000  # checkpoint_interval for short sets, so that one checkpoint exists to verify (training default: 200000)


def summarize(log_dir):
    episodes = [json.loads(m) for f in sorted(log_dir.glob("Player-*.log"))
                for m in re.findall(r"\[episode\] (\{.*\})", f.read_text(errors="replace"))]
    if not episodes:
        return None
    n = sum(e["Finished"] + e["Dead"] + e["TimedOut"] for e in episodes)
    per_level = {}
    for e in episodes:
        players = e["Finished"] + e["Dead"] + e["TimedOut"]
        per_level.setdefault(e["Level"], []).append(e["Finished"] / players)
    level_rates = sorted(sum(v) / len(v) for v in per_level.values())
    return {
        "episodes": len(episodes),
        "agent_episodes": n,
        "success": sum(e["Finished"] for e in episodes) / n,
        "death": sum(e["Dead"] for e in episodes) / n,
        "timeout": sum(e["TimedOut"] for e in episodes) / n,
        "mean_duration_s": sum(e["Duration"] for e in episodes) / len(episodes),
        "levels": len(per_level),
        "levels_solved_by_majority": sum(r > 0.5 for r in level_rates) / len(level_rates),
        "level_success_quartiles": [level_rates[int(q * (len(level_rates) - 1))] for q in (0, 0.25, 0.5, 0.75, 1)],
        "levelset_sha1": hashlib.sha1(",".join(e["Level"] for e in episodes).encode()).hexdigest()[:12],  # which levels, in order (not which generator)
    }


# ---- config ----------------------------------------------------------------------------------------------------------

def sanitize_config(cfg, checkpoint_interval=None):
    """Copy of a trainer config that cannot load anything but --initialize-from. Returns (copy, dropped init_paths)."""
    cfg = copy.deepcopy(cfg)
    dropped = {}
    for name, settings in (cfg.get("behaviors") or {}).items():
        if settings.get("init_path") is not None:
            dropped[name] = settings["init_path"]
        settings.pop("init_path", None)
        if checkpoint_interval is not None:
            settings["checkpoint_interval"] = checkpoint_interval
    ck = cfg.setdefault("checkpoint_settings", {})
    for key, value in (("initialize_from", None), ("resume", False), ("load_model", False)):
        if ck.get(key) not in (None, False):
            dropped[f"checkpoint_settings.{key}"] = ck[key]
        ck[key] = value
    return cfg, dropped


def trained_provenance(run):
    """What the run's manifest says about the code and seed that trained the weights (None for a run without one)."""
    path = run / "manifest.json"
    if not path.exists():
        return None
    m = json.loads(path.read_text())
    last = (m.get("resumes") or [m])[-1]
    return {"run_started": m.get("started"), "seed": m.get("seed"), "config_file": m.get("config_file"), "commit": m.get("commit"),
            "dirty": m.get("dirty"), "dirty_code": m.get("dirty_code"), "resumes": len(m.get("resumes", [])),
            "last_segment_commit": last.get("commit"), "last_segment_dirty_code": last.get("dirty_code")}


def load_run_config(run):
    # mlagents writes its resolved config copy only when a run ends; mid-run, use the config the manifest recorded.
    path = run / "configuration.yaml"
    if not path.exists():
        path = ROOT / json.loads((run / "manifest.json").read_text())["config_file"]
    return yaml.safe_load(path.read_text())


# ---- weights ---------------------------------------------------------------------------------------------------------

def load_checkpoint(path):
    """(policy tensors, global step) of an mlagents checkpoint.pt."""
    import torch
    d = torch.load(path, map_location="cpu", weights_only=False)
    step = d.get("global_step", {}).get("_GlobalSteps__global_step")
    return {k: v for k, v in d["Policy"].items() if torch.is_tensor(v)}, (int(step) if step is not None else None)


def max_abs_diff(a, b):
    """Largest absolute difference over all policy tensors; raises when the tensor sets or shapes differ."""
    if a.keys() != b.keys():
        raise ValueError(f"different tensors: {sorted(set(a) ^ set(b))}")
    worst = 0.0
    for k in a:
        if a[k].shape != b[k].shape:
            raise ValueError(f"shape of {k}: {tuple(a[k].shape)} vs {tuple(b[k].shape)}")
        if a[k].numel():
            worst = max(worst, float((a[k].double() - b[k].double()).abs().max()))
    return worst


def verify_weights(reference, eval_dir, behaviors):
    """Compare the eval run's checkpoints (one per behavior that wrote one) with the reference snapshots taken before it started."""
    result = {"weights_verified": False, "weights_max_abs_diff": None, "eval_checkpoint": None, "eval_checkpoint_step": None}
    diffs = {}
    for b in behaviors:
        ckpt = eval_dir / b / "checkpoint.pt"
        if not ckpt.exists():
            continue
        ref, _ = load_checkpoint(reference[b])
        got, step = load_checkpoint(ckpt)
        diffs[b] = max_abs_diff(ref, got)
        result.update(eval_checkpoint=str(ckpt.relative_to(ROOT)), eval_checkpoint_step=step)
    if not diffs:
        result["weights_error"] = "the eval run wrote no checkpoint.pt, nothing to compare (eval too short for checkpoint_interval, or it crashed)"
        return result
    result["weights_max_abs_diff"] = max(diffs.values())
    result["weights_verified"] = result["weights_max_abs_diff"] == 0.0
    if not result["weights_verified"]:
        result["weights_error"] = f"eval run weights differ from the run's checkpoint: {diffs}"
    return result


# ---- running mlagents ------------------------------------------------------------------------------------------------

def run_mlagents(cmd, log_path, timeout_s):
    """Run cmd with all output appended to log_path. Returns (exit code or None on timeout, seconds)."""
    start = time.time()
    with open(log_path, "ab") as log:
        proc = subprocess.Popen(cmd, cwd=ROOT, stdout=log, stderr=subprocess.STDOUT, start_new_session=os.name != "nt")
        try:
            return proc.wait(timeout=timeout_s), time.time() - start
        except subprocess.TimeoutExpired:
            kill_tree(proc)
            return None, time.time() - start


# ---- main ------------------------------------------------------------------------------------------------------------

def self_check(run_id):
    """Everything that does not need Unity or mlagents: the sanitizer on a real run config and the weight comparison."""
    run = RESULTS / run_id
    cfg = load_run_config(run)
    clean, dropped = sanitize_config(cfg, SHORT_INTERVAL)
    text = json.dumps(clean)
    assert "init_path" not in text, "init_path survived"
    assert clean["checkpoint_settings"]["initialize_from"] is None
    assert clean["behaviors"][BEHAVIOR]["checkpoint_interval"] == SHORT_INTERVAL
    assert all(cfg["behaviors"][b].get("init_path") == p for b, p in dropped.items() if b in cfg["behaviors"]), "original was mutated"
    print(f"sanitizer on {run_id}: dropped {dropped or 'nothing (no init_path in this config)'}; "
          f"behaviors {list(clean['behaviors'])}; original untouched")
    ckpt = run / BEHAVIOR / "checkpoint.pt"
    tensors, step = load_checkpoint(ckpt)
    print(f"{ckpt.relative_to(ROOT)}: {len(tensors)} policy tensors, step {step}, md5 {md5(ckpt)}")
    assert max_abs_diff(tensors, tensors) == 0.0
    print("same file vs itself: max abs diff 0.0")
    for other in sorted(RESULTS.glob("*/Player/checkpoint.pt")):
        if other != ckpt and not other.parent.parent.name.count("__"):
            try:
                print(f"{other.parent.parent.name}: max abs diff {max_abs_diff(tensors, load_checkpoint(other)[0]):.6f} (must be > 0 for a different run)")
                break
            except ValueError as e:
                print(f"{other.parent.parent.name}: not comparable ({e})")
    print("self-check ok")


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("run_id", nargs="?")
    ap.add_argument("sessions", nargs="*")
    ap.add_argument("--suffix", default="", help="appended to the eval run ids and result files, so earlier results stay")
    ap.add_argument("--base-port", type=int, default=5105, help="mlagents port; differs from training's 5005 so eval can run during training")
    ap.add_argument("--timeout-min", type=float, default=120, help="kill a set after this many minutes (slowest measured: 33)")
    ap.add_argument("--self-check", action="store_true", help="check the config sanitizer and weight comparison on run_id (default player_mlp256_mirror_s1); runs nothing")
    args = ap.parse_args()
    if args.self_check:
        return self_check(args.run_id or "player_mlp256_mirror_s1")
    if not args.run_id:
        ap.error("run_id is required")
    run = RESULTS / args.run_id
    if not run.exists():
        sys.exit(f"No run at {run}")
    cfg = load_run_config(run)
    if BEHAVIOR not in cfg.get("behaviors", {}):
        sys.exit(f"{args.run_id} has no '{BEHAVIOR}' behavior (it has {list(cfg.get('behaviors', {}))}); eval.py evaluates Player runs only")
    behaviors = list(cfg["behaviors"])
    run_ckpts = {b: run / b / "checkpoint.pt" for b in behaviors}
    missing = [str(p) for p in run_ckpts.values() if not p.exists()]
    if missing:
        sys.exit(f"No checkpoint to evaluate: {missing}")
    sessions = [ROOT / s for s in args.sessions] or sorted((ROOT / "Training" / "sessions").glob("eval_*.json"))
    git, _ = git_provenance()
    failed = []

    for session in sessions:
        eval_id = f"{args.run_id}__{session.stem}{args.suffix}"
        eval_dir = RESULTS / eval_id
        spec = json.loads(session.read_text())
        expected = spec.get("MaxEpisodes", 0)
        interval = SHORT_INTERVAL if expected * spec.get("PlayerCount", 1) <= SMALL_BUDGET else None

        clean, dropped = sanitize_config(cfg, interval)
        config = run / "eval_config.yaml"
        config.write_text("# Written by eval.py: the run's config with every init_path dropped, so --initialize-from decides the weights.\n"
                          + yaml.safe_dump(clean, sort_keys=False))
        if dropped:
            print(f"{session.stem}: dropped {dropped} from the config (it would have overridden --initialize-from)")

        # Fresh folder: stale Player-*.log or checkpoint.pt from an earlier eval of the same id must not be summarized or verified.
        if eval_dir.exists():
            shutil.rmtree(eval_dir)
        eval_dir.mkdir(parents=True)
        # Snapshot of what the run's checkpoints are right now (a run that is still training moves them); this is what the eval must load.
        reference = {}
        for b, src in run_ckpts.items():
            reference[b] = eval_dir / f"start_{b}.pt"
            shutil.copy2(src, reference[b])
        start_md5 = {b: md5(p) for b, p in reference.items()}

        cmd = [sys.executable, "-m", "mlagents.trainers.learn", str(config), "--run-id", eval_id,
               "--initialize-from", args.run_id, "--results-dir", str(RESULTS), "--inference", "--force",
               "--num-envs", "1", "--base-port", str(args.base_port), "--env-args", "-session", str(session.relative_to(ROOT))]
        print(">", " ".join(cmd), flush=True)
        log_path = eval_dir / "eval.log"
        log_path.write_bytes(("> " + " ".join(cmd) + "\n").encode())
        # The env quits after the session's MaxEpisodes, which mlagents reports as an error: the logs are what count.
        code, seconds = run_mlagents(cmd, log_path, args.timeout_min * 60)
        timed_out = code is None
        if timed_out:
            print(f"{session.stem}: TIMEOUT after {seconds / 60:.0f} min, killed; see {log_path}")

        summary = summarize(eval_dir / "run_logs")
        if summary is None:
            print(f"{session.stem}: no [episode] lines, see {log_path}")
            failed.append(session.stem)
            continue

        weights = verify_weights(reference, eval_dir, behaviors)
        now_md5 = {b: md5(p) for b, p in run_ckpts.items()}
        summary.update(
            run_id=args.run_id, session=str(session.relative_to(ROOT)),
            expected_episodes=expected, complete=summary["episodes"] == expected and not timed_out,
            timed_out=timed_out, mlagents_exit_code=code, elapsed_s=round(seconds, 1),
            **weights,
            provenance={
                "weights": {b: str(run_ckpts[b].relative_to(ROOT)) for b in behaviors},
                "weights_md5": start_md5,
                "run_checkpoint_changed_during_eval": now_md5 != start_md5,
                "run_checkpoint_step": load_checkpoint(reference[BEHAVIOR])[1],
                "dropped_init_path": dropped,
                "eval_config": str(config.relative_to(ROOT)),
                "checkpoint_interval": clean["behaviors"][BEHAVIOR].get("checkpoint_interval"),
                "git_commit": git["commit"], "git_dirty": git["dirty"], "git_dirty_code": git["dirty_code"],
                "session_md5": md5(session), "session": spec,
                "config_md5": md5(config),
                "trained": trained_provenance(run),
                "generator": generator_digest(),
                "versions": tool_versions(),
                **env_provenance(cfg),
            })
        valid = weights["weights_verified"]
        out = run / f"eval_{session.stem}{args.suffix}{'' if valid else '.invalid'}.json"
        out.write_text(json.dumps(summary, indent=2))
        print(f"{session.stem}: success {summary['success']:.1%}, death {summary['death']:.1%}, timeout {summary['timeout']:.1%} "
              f"over {summary['agent_episodes']} agent-episodes on {summary['levels']} level(s); "
              f"levels solved by most agents {summary['levels_solved_by_majority']:.0%}")
        print(f"{session.stem}: episodes {summary['episodes']}/{expected} -> {'complete' if summary['complete'] else 'INCOMPLETE'}; "
              f"weights {'verified (max abs diff 0.0 vs ' + str(run_ckpts[BEHAVIOR].relative_to(ROOT)) + ', md5 ' + start_md5[BEHAVIOR] + ')' if valid else 'NOT VERIFIED: ' + weights['weights_error']}; "
              f"{seconds / 60:.1f} min -> {out.relative_to(ROOT)}")
        if not summary["complete"]:
            failed.append(f"{session.stem} (incomplete)")
        if not valid:
            failed.append(session.stem)
            print(f"!!! {session.stem}: these numbers are NOT the weights of {args.run_id}; do not use {out.name}", file=sys.stderr)
    if failed:
        sys.exit(f"eval failed for: {failed}")


if __name__ == "__main__":
    main()
