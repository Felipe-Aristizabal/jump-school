"""Start a training run once another one has finished (overnight chains: players first, then the Mastermind on top of them).

    python Training/scripts/after.py player_mlp256_mirror_s1 -- Training/config/mastermind_paired.yaml --run-id mastermind_paired_s1 --seed 1

Waits until the run's last train.py segment has written its `ended` record to manifest.json (finished, stopped on request or failed;
older manifests have none: then the final <behavior>.onnx next to manifest.json is the signal), then runs train.py with everything
after "--", but only when that segment "finished". A stop (stop.py, Ctrl+C) is the operator saying "end the chain", so nothing starts after it. Polls once a minute; logs to Training/results/<run>/after.log.
A train.py that was killed writes no record, so after.py still waits for it forever (stop runs with stop.py or Ctrl+C instead).
"""
import argparse
import json
import subprocess
import sys
import time

from _common import GOOD_ENDS, RESULTS, ROOT


def ended(run):
    """The `ended` record of the run's latest train.py segment, {} for a manifest from before 2026-10-15 that has a final export, else None."""
    path = run / "manifest.json"
    if not path.exists():
        return None
    manifest = json.loads(path.read_text())
    last = (manifest.get("resumes") or [manifest])[-1]
    if "ended" in last:
        return last["ended"]
    return {} if "versions" not in last and any(run.glob("*.onnx")) else None  # old manifest: mlagents exports <behavior>.onnx only at the end


def start_next(record):
    """Only a run that finished chains. A manifest from before 2026-10-15 has no outcome: its final export means it finished."""
    return record.get("outcome", "finished") == "finished"


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("wait_for")
    ap.add_argument("train_args", nargs=argparse.REMAINDER, help="-- then train.py's arguments")
    args = ap.parse_args()
    train_args = args.train_args[1:] if args.train_args[:1] == ["--"] else args.train_args
    run = RESULTS / args.wait_for
    log = run / "after.log"
    if not run.exists():
        sys.exit(f"No run at {run}")

    def note(msg):
        line = f"{time.strftime('%Y-%m-%d %H:%M:%S')} {msg}"
        print(line, flush=True)
        with log.open("a") as f:
            f.write(line + "\n")

    note(f"waiting for {args.wait_for} to finish, then: train.py {' '.join(train_args)}")
    while (record := ended(run)) is None:
        time.sleep(60)
    time.sleep(30)  # let the trainer close its Unity envs and free port 5005
    outcome = record.get("outcome", "finished")
    if not start_next(record):
        note(f"{args.wait_for} ended with outcome '{outcome}' (exit code {record.get('exit_code')}); not starting the next run")
        sys.exit(0 if outcome in GOOD_ENDS else 1)
    note("finished; starting the next run")
    code = subprocess.run([sys.executable, str(ROOT / "Training" / "scripts" / "train.py"), *train_args], cwd=ROOT).returncode
    note(f"next run exited with code {code}")


if __name__ == "__main__":
    main()
