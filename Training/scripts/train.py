"""Train one run with mlagents-learn and record what produced it.

    python Training/scripts/train.py Training/config/player_ppo.yaml --run-id player_mlp_s1 --seed 1
    python Training/scripts/train.py ... --session Training/sessions/train_level00_shaped.json   # swap the env session (rewards, level, players)
    python Training/scripts/train.py ... --resume      # continue a stopped run
    python Training/scripts/train.py ... --force       # delete the old run with this id first

Everything lands in Training/results/<run-id>/: checkpoints + .onnx (mlagents), run_logs/ (one Unity log per env,
with [session]/[episode] lines), train.log (trainer console) and manifest.json (config, sessions, seed, git commit).
Run ids: <behavior>_<network>[_<variant>]_s<seed>.
"""
import argparse
import datetime
import json
import shutil
import subprocess
import sys

import yaml

from _common import RESULTS, ROOT, git_state


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("config")
    ap.add_argument("--run-id", required=True)
    ap.add_argument("--seed", type=int, required=True, help="trainer seed; envs get their session's Seed (0 = random, logged)")
    ap.add_argument("--session", help="session JSON for the envs, replacing the config's env_args")
    group = ap.add_mutually_exclusive_group()
    group.add_argument("--resume", action="store_true")
    group.add_argument("--force", action="store_true")
    args = ap.parse_args()

    out = RESULTS / args.run_id
    if args.force and out.exists():
        shutil.rmtree(out)
    config_path = (ROOT / args.config).resolve()
    config = yaml.safe_load(config_path.read_text())
    env_args = ["-session", args.session] if args.session else config.get("env_settings", {}).get("env_args") or []
    sessions = {a: json.loads((ROOT / a).read_text()) for a in env_args if a.endswith(".json")}
    manifest = {
        "run_id": args.run_id,
        "seed": args.seed,
        "started": datetime.datetime.now().isoformat(timespec="seconds"),
        "config_file": str(config_path.relative_to(ROOT)),
        "config": config,
        "sessions": sessions,
        **git_state(),
    }

    cmd = [sys.executable, "-m", "mlagents.trainers.learn", str(config_path), "--run-id", args.run_id,
           "--seed", str(args.seed), "--results-dir", str(RESULTS)]
    if args.resume:
        cmd.append("--resume")
    if args.session:
        cmd += ["--env-args", *env_args]  # mlagents requires this flag last
    print(">", " ".join(cmd), flush=True)

    # mlagents refuses an existing run dir (unless resuming), so the manifest and log are written once it has made it.
    proc = subprocess.Popen(cmd, cwd=ROOT, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, bufsize=1,
                            encoding="utf-8", errors="replace")
    log = None
    for line in proc.stdout:
        # The console copy is best effort: a detached or hidden console (after.py, Start-Process) must never kill the run
        # (mastermind_paired_s1 lost its train.log this way while mlagents kept training).
        try:
            sys.stdout.write(line)
            sys.stdout.flush()  # live progress even when redirected to a file
        except (OSError, UnicodeError):
            pass
        if log is None and out.exists():
            path = out / "manifest.json"
            if args.resume and path.exists():  # keep the original record; note when and from which code it resumed
                original = json.loads(path.read_text())
                original.setdefault("resumes", []).append({k: manifest[k] for k in ("started", "commit", "dirty", "sessions")})
                manifest = original
            path.write_text(json.dumps(manifest, indent=2))
            log = open(out / "train.log", "a", encoding="utf-8")
        if log:
            log.write(line)
            log.flush()
    sys.exit(proc.wait())


if __name__ == "__main__":
    main()
