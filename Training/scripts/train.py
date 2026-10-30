"""Train one run with mlagents-learn and record what produced it.

    python Training/scripts/train.py Training/config/player_ppo.yaml --run-id player_mlp_s1 --seed 1
    python Training/scripts/train.py ... --session Training/sessions/train_level00_shaped.json   # swap the env session (rewards, level, players)
    python Training/scripts/train.py ... --resume      # continue a stopped run
    python Training/scripts/train.py ... --force       # delete the old run with this id first
    python Training/scripts/train.py --self-check      # no Unity, no mlagents trainer: resume config, log rotation, stop file, git record

Everything lands in Training/results/<run-id>/: checkpoints + .onnx (mlagents), run_logs/ (one Unity log per env,
with [session]/[episode] lines), train.log (trainer console) and manifest.json (config, sessions, seed, git record, library versions,
build mtimes, and when the run ended). A tree with uncommitted changes under Assets/Packages/ProjectSettings/Training also leaves
dirty.patch (`git diff HEAD` over those paths); untracked files there are listed with their hashes in the manifest.
Run ids: <behavior>_<network>[_<variant>]_s<seed>.

Stopping: press Ctrl+C in this terminal once, or run `python Training/scripts/stop.py <run-id>` from anywhere. Either way the trainer
saves the current checkpoint, exports <behavior>.onnx into the run folder and exits; this script then reports "stopped on request" and
exits 0 (a stop is not a failure). A second Ctrl+C kills the trainer. Killing the process by other means loses everything since the last
checkpoint_interval. A stop before the first training step has nothing to save.

--resume: mlagents loads `init_path` in preference to the run's own checkpoint (torch_model_saver.py: `if self.initialize_path is not None`
comes before `elif self.load`) and then starts counting from the step stored in that file, so a naive resume of a run continued from another
run silently goes back to the starting weights. Resume therefore trains from results/<run>/resume_config_<n>.yaml, the config without the
`init_path` of every behavior that already has a <behavior>/checkpoint.pt. The Unity logs of the earlier part (Player-N.log, overwritten by
every start) move to run_logs/before_resume_<n>/ together with timers.json, training_status.json and configuration.yaml.
"""
import argparse
import copy
import datetime
import hashlib
import json
import os
import pathlib
import re
import shutil
import subprocess
import sys
import tempfile
import threading
import time

import yaml

from _common import GOOD_ENDS, RESULTS, ROOT, STOP_FILE, env_provenance, git_provenance, kill_tree, md5, new_process_group, tool_versions
from runlog import latest_steps

HERE = pathlib.Path(__file__).resolve().parent
POLICIES = ROOT / "Assets" / "_Project" / "Data" / "Resources" / "Policies"


def policy_hashes(sessions):
    """md5 of every shipped <id>.onnx the sessions name (Policy, AntagonistPolicy): proves which weights the frozen players ran (audit G3).
    None = no such file (the game then falls back, see PolicyFallback), so a missing policy is visible in the record instead of silent."""
    ids = sorted({s[k] for s in sessions.values() for k in ("Policy", "AntagonistPolicy") if s.get(k)})
    return {i: md5(POLICIES / f"{i}.onnx") if (POLICIES / f"{i}.onnx").exists() else None for i in ids}
ROTATED = ("timers.json",)  # moved out of run_logs on resume; training_status.json is read by the resume itself, so it is copied


# ---- resume ----------------------------------------------------------------------------------------------------------

def rel(path):
    """Path relative to the repo when it is inside it (always, except in the self-check's temp folder)."""
    try:
        return str(path.relative_to(ROOT))
    except ValueError:
        return str(path)


def resume_config(config, out):
    """Copy of the config for --resume. Returns (copy, dropped init_paths, kept init_paths).

    A behavior that already has <out>/<behavior>/checkpoint.pt loses its init_path (it resumes from its own weights); one that has none
    keeps it (it never saved, so starting from init_path is what a fresh start did too, and a resume without a checkpoint would crash).
    """
    cfg = copy.deepcopy(config)
    dropped, kept = {}, {}
    for name, settings in (cfg.get("behaviors") or {}).items():
        if settings.get("init_path") is None:
            continue
        if (out / name / "checkpoint.pt").exists():
            dropped[name] = settings.pop("init_path")
        else:
            kept[name] = settings["init_path"]
    return cfg, dropped, kept


def prepare_resume(out, config):
    """Rotate the earlier part's logs and write resume_config_<n>.yaml. Returns the manifest fields for this resume."""
    logs = out / "run_logs"
    n = 1 + len(list(logs.glob("before_resume_*")))
    segment = logs / f"before_resume_{n}"
    segment.mkdir(parents=True)
    moved = []
    try:
        for f in [*sorted(logs.glob("Player-*.log")), *(logs / name for name in ROTATED)]:
            if f.exists():
                shutil.move(str(f), segment / f.name)
                moved.append(f.name)
    except OSError as e:  # Windows: a log that a running env still holds cannot be moved
        sys.exit(f"cannot rotate {e.filename}: is {out.name} still training? ({e})")
    for f in (logs / "training_status.json", out / "configuration.yaml"):
        if f.exists():
            shutil.copy2(f, segment / f.name)
    cfg, dropped, kept = resume_config(config, out)
    path = out / f"resume_config_{n}.yaml"
    path.write_text("# Written by train.py --resume: the run's config without the init_path of behaviors that already have their own checkpoint.pt.\n"
                    + yaml.safe_dump(cfg, sort_keys=False))
    if kept:
        print(f"[train] WARNING: no checkpoint.pt yet for {sorted(kept)}: they restart from their init_path ({kept}) with that file's step counter", flush=True)
    print(f"[train] resume {n}: init_path dropped for {sorted(dropped) or 'nobody'}; logs of the earlier part -> {rel(segment)} ({moved})", flush=True)
    return {"resume": n, "resume_config": rel(path), "dropped_init_path": dropped, "kept_init_path": kept,
            "rotated_logs": rel(segment), "rotated_files": moved}


# ---- running ---------------------------------------------------------------------------------------------------------

def fresh_exports(out, since):
    """<behavior>.onnx files in the run folder written at or after `since` (epoch seconds): mlagents writes them when a run ends or stops."""
    return sorted(p.name for p in out.glob("*.onnx") if p.stat().st_mtime >= since)


def env_seeds(out):
    """The seed each env logged in its [session] line (audit S1: envs with one seed play one level stream)."""
    seeds = {}
    for f in sorted((out / "run_logs").glob("Player-*.log")):
        with open(f, errors="replace") as fh:
            m = re.search(r"\[session\] seed=(-?\d+)", fh.read(65536))
        seeds[f.stem] = int(m.group(1)) if m else None
    return seeds


def wait_for(proc):
    while proc.poll() is None:  # sleep, not Popen.wait: it is interrupted by Ctrl+C at once on Windows
        time.sleep(0.5)


def now():
    return datetime.datetime.now().isoformat(timespec="seconds")


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("config", nargs="?")
    ap.add_argument("--run-id")
    ap.add_argument("--seed", type=int, help="trainer seed; envs get their session's Seed (0 = random, logged)")
    ap.add_argument("--session", help="session JSON for the envs, replacing the config's env_args")
    ap.add_argument("--self-check", action="store_true", help="check resume config, log rotation, the stop file and the git record; runs nothing")
    group = ap.add_mutually_exclusive_group()
    group.add_argument("--resume", action="store_true")
    group.add_argument("--force", action="store_true")
    args = ap.parse_args()
    if args.self_check:
        return self_check()
    if not (args.config and args.run_id and args.seed is not None):
        ap.error("config, --run-id and --seed are required")

    out = RESULTS / args.run_id
    if args.force and out.exists():
        shutil.rmtree(out)
    if args.resume and not out.exists():
        sys.exit(f"No run at {out} to resume")
    stop_file = out / STOP_FILE
    stop_file.unlink(missing_ok=True)  # a request nobody consumed must not stop this start
    config_path = (ROOT / args.config).resolve()
    config = yaml.safe_load(config_path.read_text())
    env_args = ["-session", args.session] if args.session else config.get("env_settings", {}).get("env_args") or []
    sessions = {a: json.loads((ROOT / a).read_text()) for a in env_args if a.endswith(".json")}
    git, patch = git_provenance()
    info = {"started": now(), "seed": args.seed, "sessions": sessions, "policy_onnx_md5": policy_hashes(sessions), **git, "patch": None,
            "versions": tool_versions(), **env_provenance(config)}
    run_config = config_path
    patch_name = "dirty.patch"
    if args.resume:
        info.update(prepare_resume(out, config))
        run_config = out / f"resume_config_{info['resume']}.yaml"
        patch_name = f"dirty_resume_{info['resume']}.patch"
    if patch:
        info["patch"] = patch_name
    state = {"manifest": None, "info": info, "log": None}
    if git["dirty_code"]:
        print(f"[train] uncommitted changes under the code paths ({git['diffstat'] or 'untracked files only'}); "
              + (f"the diff is saved as {patch_name} in the run folder" if patch else "no tracked diff: the untracked files are listed in the manifest"), flush=True)

    cmd = [sys.executable, str(HERE / "_learn.py"), str(run_config), "--run-id", args.run_id,
           "--seed", str(args.seed), "--results-dir", str(RESULTS)]
    if args.resume:
        cmd.append("--resume")
    if args.session:
        cmd += ["--env-args", *env_args]  # mlagents requires this flag last
    print(">", " ".join(cmd), flush=True)

    def begin():
        """mlagents refuses an existing run dir (unless resuming), so the manifest and log are written once it has made it."""
        path = out / "manifest.json"
        if args.resume and path.exists():  # keep the original record; each resume appends its own
            manifest = json.loads(path.read_text())
            manifest.setdefault("resumes", []).append(info)
        else:
            manifest = {"run_id": args.run_id, "config_file": str(config_path.relative_to(ROOT)), "config": config, **info}
        state["manifest"] = manifest
        path.write_text(json.dumps(manifest, indent=2))
        if info["patch"]:
            (out / info["patch"]).write_bytes(patch)  # bytes: write_text would turn every \n into \r\n and git apply would reject it
        state["log"] = open(out / "train.log", "a", encoding="utf-8")
        if args.resume:
            state["log"].write(f"\n===== resume {info['resume']} at {info['started']}, seed {args.seed}, commit {git['commit'][:7]} =====\n")

    started = time.time()
    proc = subprocess.Popen(cmd, cwd=ROOT, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, bufsize=1,
                            encoding="utf-8", errors="replace", env={**os.environ, "RL_STOP_FILE": str(stop_file)}, **new_process_group())

    def pump():
        for line in proc.stdout:
            # The console copy is best effort: a detached or hidden console (after.py, Start-Process) must never kill the run
            # (mastermind_paired_s1 lost its train.log this way while mlagents kept training).
            try:
                sys.stdout.write(line)
                sys.stdout.flush()  # live progress even when redirected to a file
            except (OSError, UnicodeError):
                pass
            if state["log"] is None and out.exists():
                begin()
            if state["log"]:
                state["log"].write(line)
                state["log"].flush()

    reader = threading.Thread(target=pump, daemon=True)  # a thread: a blocking pipe read is not interrupted by Ctrl+C on Windows
    reader.start()
    stop_requested = False
    try:
        wait_for(proc)
    except KeyboardInterrupt:
        stop_requested = True
        if out.exists():
            stop_file.write_text("Ctrl+C")
            print("\n[train] Ctrl+C: asking the trainer to save and exit (Ctrl+C again kills it)", flush=True)
        else:
            print("\n[train] Ctrl+C before the run folder existed: nothing to save, killing the trainer", flush=True)
            kill_tree(proc)
        try:
            wait_for(proc)
        except KeyboardInterrupt:
            print("\n[train] second Ctrl+C: killing the trainer, no final export", flush=True)
            kill_tree(proc)
    reader.join(timeout=30)
    stop_requested = stop_requested or stop_file.exists()

    code = proc.returncode
    exports = fresh_exports(out, started) if out.exists() else []
    outcome = "stopped on request" if stop_requested and exports else "finished" if code == 0 else "failed"
    ended = {"ended": now(), "outcome": outcome, "exit_code": code, "stop_requested": stop_requested,
             "exports": exports, "latest_checkpoints": latest_steps(out) if out.exists() else {}, "env_seeds": env_seeds(out) if out.exists() else {}}
    if state["log"]:
        state["log"].write(f"[train] {json.dumps(ended)}\n")
        state["log"].close()
    if state["manifest"] is not None:
        target = state["manifest"]["resumes"][-1] if args.resume and "resumes" in state["manifest"] else state["manifest"]
        target["ended"] = ended
        (out / "manifest.json").write_text(json.dumps(state["manifest"], indent=2))
    stop_file.unlink(missing_ok=True)  # last: stop.py --wait returns when the file is gone, and the manifest is final by now
    print(f"[train] {outcome}: exit code {code}, exports {exports or 'none'}, latest checkpoints {ended['latest_checkpoints']}", flush=True)
    if outcome == "stopped on request":
        print(f"[train] continue with: python Training/scripts/train.py {args.config} --run-id {args.run_id} --seed {args.seed} --resume"
              + (f" --session {args.session}" if args.session else ""), flush=True)
        code = 0
    sys.exit(code)


# ---- self check ------------------------------------------------------------------------------------------------------

CHILD = """
import os, pathlib, sys, time
sys.path.insert(0, sys.argv[1])
import _learn
_learn.start_watcher(pathlib.Path(os.environ["RL_STOP_FILE"]), poll=0.05)
print("training", flush=True)
try:
    while True:
        time.sleep(0.05)
except KeyboardInterrupt:
    print("interrupted", flush=True)
finally:
    print("saved", flush=True)
"""


# A stand-in for _learn.py: creates the run folder like mlagents does, prints progress, reacts to the stop file with a "save" in a finally block.
FAKE_LEARN = """
import os, pathlib, sys, threading, time, _thread
a = sys.argv[1:]
out = pathlib.Path(a[a.index("--results-dir") + 1]) / a[a.index("--run-id") + 1]
(out / "run_logs").mkdir(parents=True, exist_ok=True)
(out / "run_logs" / "Player-0.log").write_text("[session] seed=123 x")
print("fake trainer; config", pathlib.Path(a[0]).name, "resume" if "--resume" in a else "fresh", flush=True)
stop = pathlib.Path(os.environ["RL_STOP_FILE"])
def watch():
    while not stop.exists():
        time.sleep(0.05)
    _thread.interrupt_main()
threading.Thread(target=watch, daemon=True).start()
try:
    for i in range(int(os.environ.get("FAKE_STEPS", "100000"))):
        print("step", i, flush=True)
        time.sleep(0.1)
except KeyboardInterrupt:
    print("interrupted", flush=True)
finally:
    (out / "Player.onnx").write_bytes(b"x")
"""


def fake_run(tmp, extra, how, steps="100000"):
    """Run main() against the stand-in trainer. how: None (let it finish), "file" (write the STOP file) or "ctrlc" (KeyboardInterrupt in this process)."""
    import _thread
    global RESULTS
    real_results, real_argv, real_steps = RESULTS, sys.argv, os.environ.get("FAKE_STEPS")
    RESULTS, os.environ["FAKE_STEPS"] = tmp, steps
    sys.argv = ["train.py", "Training/config/player_ppo.yaml", "--run-id", "fake_s1", "--seed", "1", *extra]
    if how:
        threading.Timer(2.0, (lambda: (tmp / "fake_s1" / STOP_FILE).write_text("x")) if how == "file" else _thread.interrupt_main).start()
    try:
        main()
    except SystemExit as e:
        return e.code
    finally:
        RESULTS, sys.argv = real_results, real_argv
        os.environ.pop("FAKE_STEPS") if real_steps is None else os.environ.__setitem__("FAKE_STEPS", real_steps)


def check_main_flow():
    """main() end to end against FAKE_LEARN: a normal end, a stop by file, a stop by Ctrl+C, and a resume, as they appear in manifest.json."""
    global HERE
    real_here = HERE
    with tempfile.TemporaryDirectory() as tmp:
        tmp = pathlib.Path(tmp)
        (tmp / "_learn.py").write_text(FAKE_LEARN)
        HERE = tmp
        try:
            run = tmp / "fake_s1"
            assert fake_run(tmp, [], None, steps="3") == 0
            m = json.loads((run / "manifest.json").read_text())
            assert m["ended"]["outcome"] == "finished" and m["ended"]["exports"] == ["Player.onnx"] and m["ended"]["env_seeds"] == {"Player-0": 123}
            assert m["versions"]["mlagents"] and "commit" in m and "dirty_code" in m and m["policy_onnx_md5"] == {}
            for how in ("file", "ctrlc"):
                assert fake_run(tmp, ["--resume"], how) == 0, how  # a stop is not a failure
                m = json.loads((run / "manifest.json").read_text())
                last = m["resumes"][-1]
                assert last["ended"]["outcome"] == "stopped on request" and last["ended"]["stop_requested"], (how, last["ended"])
                assert not (run / STOP_FILE).exists(), "STOP file left behind"
            assert m["ended"]["outcome"] == "finished" and len(m["resumes"]) == 2, "the first run's record was overwritten"
            assert (run / "run_logs" / "before_resume_2" / "Player-0.log").exists() and (run / "resume_config_2.yaml").exists()
            log = (run / "train.log").read_text()
            assert "===== resume 2" in log
            # the fake trainer prints the config file name it was started with: a resume must run the config without init_path, never the original
            assert "config player_ppo.yaml fresh" in log and "config resume_config_1.yaml resume" in log and "config resume_config_2.yaml resume" in log, log[:600]
            import after, stop  # the chain and the stop wait judge the same records (S2, S3)
            last = stop.last_segment(run)["ended"]
            assert after.ended(run) == last and last["outcome"] == "stopped on request" and last["outcome"] in GOOD_ENDS
            assert not after.start_next(last), "after.py must not start the next run after a stop"
            assert after.start_next(m["ended"]) and after.start_next({}) and not after.start_next({"outcome": "failed"})
            patches = sorted(run.glob("*.patch"))
            for patch_file in patches:  # the patch main() wrote must apply: reverse-apply it to this (unchanged) tree
                applies = subprocess.run(["git", "apply", "--check", "-R", str(patch_file)], cwd=ROOT, capture_output=True, text=True)
                assert applies.returncode == 0, (patch_file.name, applies.stderr[:300])
            print(f"patch files written by main(): {[p.name for p in patches] or 'none (clean tree or untracked files only)'}; each passes git apply --check -R")
        finally:
            HERE = real_here
    print("main flow with a stand-in trainer: finish, resume stopped by file, resume stopped by Ctrl+C: exit 0, manifest ended records, STOP removed, first record kept")


def self_check():
    """Everything that does not need Unity or the trainer. The stop test runs _learn.py's watcher in a child process, as train.py starts it."""
    cfg = {"behaviors": {"Protagonist": {"init_path": "a/Player/checkpoint.pt", "max_steps": 1},
                         "Antagonist": {"init_path": "b/Player/checkpoint.pt"}, "Mastermind": {"max_steps": 2}}}
    with tempfile.TemporaryDirectory() as tmp:
        out = pathlib.Path(tmp) / "run"
        (out / "run_logs").mkdir(parents=True)
        (out / "Protagonist").mkdir()
        (out / "Protagonist" / "checkpoint.pt").write_bytes(b"x")  # Antagonist has none yet
        for n in range(2):  # two resumes in a row: nothing may be overwritten
            (out / "run_logs" / "Player-0.log").write_text(f"part {n}")
            (out / "run_logs" / "timers.json").write_text("{}")
            (out / "run_logs" / "training_status.json").write_text("{}")
            before = copy.deepcopy(cfg)
            info = prepare_resume(out, cfg)
            assert cfg == before, "config mutated"
            assert info["resume"] == n + 1 and info["dropped_init_path"] == {"Protagonist": "a/Player/checkpoint.pt"}
            assert info["kept_init_path"] == {"Antagonist": "b/Player/checkpoint.pt"}
            assert (out / "run_logs" / f"before_resume_{n + 1}" / "Player-0.log").read_text() == f"part {n}"
            assert not (out / "run_logs" / "Player-0.log").exists() and (out / "run_logs" / "training_status.json").exists()
            written = yaml.safe_load((out / f"resume_config_{n + 1}.yaml").read_text())
            assert "init_path" not in written["behaviors"]["Protagonist"] and written["behaviors"]["Antagonist"]["init_path"]
        old = out / "x.onnx"
        old.write_bytes(b"x")
        os.utime(old, (time.time() - 100, time.time() - 100))
        assert fresh_exports(out, time.time() - 10) == [] and fresh_exports(out, time.time() - 1000) == ["x.onnx"]
    with tempfile.TemporaryDirectory() as tmp:
        global POLICIES
        real_policies, POLICIES = POLICIES, pathlib.Path(tmp)
        try:
            (POLICIES / "A.onnx").write_bytes(b"abc")
            got = policy_hashes({"s.json": {"Policy": "A", "AntagonistPolicy": "B"}, "t.json": {"Policy": "A", "AntagonistPolicy": ""}})
            assert got == {"A": hashlib.md5(b"abc").hexdigest(), "B": None}, got
            assert policy_hashes({"s.json": {}}) == {}
        finally:
            POLICIES = real_policies
    print("policy_onnx_md5: hashes of the ONNX files a session names, None for a missing one, nothing for a session without policies")
    print("resume: init_path dropped only where a checkpoint exists, logs of earlier parts rotated twice without loss, config untouched")

    real = RESULTS / "mastermind_asym_s1" / "manifest.json"
    if real.exists():
        _, dropped, kept = resume_config(json.loads(real.read_text())["config"], real.parent)
        print(f"mastermind_asym_s1 (the run whose resume went back to its start): a resume now drops init_path for {sorted(dropped)}, keeps {sorted(kept)}")

    with tempfile.TemporaryDirectory() as tmp:
        stop = pathlib.Path(tmp) / STOP_FILE
        child = subprocess.Popen([sys.executable, "-c", CHILD, str(HERE)], stdout=subprocess.PIPE, text=True,
                                 env={**os.environ, "RL_STOP_FILE": str(stop)}, **new_process_group())
        assert child.stdout.readline().strip() == "training"
        time.sleep(0.3)
        assert child.poll() is None, "child ended before the stop file existed"
        stop.write_text("x")
        try:
            text, _ = child.communicate(timeout=20)
        except subprocess.TimeoutExpired:
            kill_tree(child)
            raise AssertionError("child did not react to the stop file within 20 s")
        assert "interrupted" in text and "saved" in text and child.returncode == 0, (text, child.returncode)
    print("stop file: a child process in its own process group was interrupted by the file, ran its finally block and exited 0")

    record, patch = git_provenance()
    assert len(record["commit"]) == 40 and isinstance(record["dirty_code"], bool) and isinstance(patch, bytes)
    assert bool(patch) <= record["dirty_code"]
    assert not patch or (patch.endswith(b"\n") and b"\r\r\n" not in patch), "patch lost its final newline or got a doubled CR"
    json.dumps({**record, "versions": tool_versions(), **env_provenance({})})
    print(f"git record: commit {record['commit'][:7]}, branch {record['branch']}, dirty {record['dirty']}, dirty_code {record['dirty_code']} "
          f"({record['diffstat'] or 'no tracked change'}; {record['untracked_code_total']} untracked file(s) under the code paths), patch {len(patch):,} chars")
    check_main_flow()
    print("self-check ok")


if __name__ == "__main__":
    main()
