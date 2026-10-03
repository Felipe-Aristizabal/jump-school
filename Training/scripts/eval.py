"""Evaluate a trained run on fixed session sets: no learning, the policy as trained (stochastic), one env.

    python Training/scripts/eval.py player_mlp_gen_s1                                    # every Training/sessions/eval_*.json
    python Training/scripts/eval.py player_mlp_gen_s1 Training/sessions/eval_heldout.json
    python Training/scripts/eval.py player_mlp_gen_s1 --suffix _gen2     # keep earlier results: writes eval_<set>_gen2.json

Each set runs as its own mlagents run, Training/results/<run>__<set>/ (initialized from <run>'s final checkpoint),
until the session's MaxEpisodes ends the env. Its [episode] lines are summarized into Training/results/<run>/eval_<set>.json
and printed. Rerunning overwrites.
"""
import argparse
import json
import re
import subprocess
import sys

from _common import RESULTS, ROOT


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
    }


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("run_id")
    ap.add_argument("sessions", nargs="*")
    ap.add_argument("--suffix", default="", help="appended to the eval run ids and result files, so earlier results stay")
    ap.add_argument("--base-port", type=int, default=5105, help="mlagents port; differs from training's 5005 so eval can run during training")
    args = ap.parse_args()
    run = RESULTS / args.run_id
    if not run.exists():
        sys.exit(f"No run at {run}")
    # mlagents writes its resolved config copy only when a run ends; mid-run, use the config the manifest recorded.
    config = run / "configuration.yaml"
    if not config.exists():
        config = ROOT / json.loads((run / "manifest.json").read_text())["config_file"]
    sessions = [ROOT / s for s in args.sessions] or sorted((ROOT / "Training" / "sessions").glob("eval_*.json"))

    for session in sessions:
        eval_id = f"{args.run_id}__{session.stem}{args.suffix}"
        cmd = [sys.executable, "-m", "mlagents.trainers.learn", str(config), "--run-id", eval_id,
               "--initialize-from", args.run_id, "--results-dir", str(RESULTS), "--inference", "--force",
               "--num-envs", "1", "--base-port", str(args.base_port), "--env-args", "-session", str(session.relative_to(ROOT))]
        print(">", " ".join(cmd), flush=True)
        # The env quits after the session's MaxEpisodes, which mlagents reports as an error: the logs are what count.
        subprocess.run(cmd, cwd=ROOT, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)

        summary = summarize(RESULTS / eval_id / "run_logs")
        if summary is None:
            print(f"{session.stem}: no [episode] lines, see {RESULTS / eval_id / 'run_logs'}")
            continue
        summary.update(run_id=args.run_id, session=str(session.relative_to(ROOT)))
        (run / f"eval_{session.stem}{args.suffix}.json").write_text(json.dumps(summary, indent=2))
        print(f"{session.stem}: success {summary['success']:.1%}, death {summary['death']:.1%}, timeout {summary['timeout']:.1%} "
              f"over {summary['agent_episodes']} agent-episodes on {summary['levels']} level(s); "
              f"levels solved by most agents {summary['levels_solved_by_majority']:.0%}")


if __name__ == "__main__":
    main()
