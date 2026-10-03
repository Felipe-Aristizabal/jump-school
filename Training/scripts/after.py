"""Start a training run once another one has finished (overnight chains: players first, then the Mastermind on top of them).

    python Training/scripts/after.py player_mlp256_mirror_s1 -- Training/config/mastermind_paired.yaml --run-id mastermind_paired_s1 --seed 1

Waits until Training/results/<run>/ has its final export (<behavior>.onnx next to manifest.json, written when mlagents ends),
then runs train.py with everything after "--". Polls once a minute; logs to Training/results/<run>/after.log.
"""
import argparse
import subprocess
import sys
import time

from _common import RESULTS, ROOT


def finished(run) -> bool:
    return any(run.glob("*.onnx"))  # mlagents exports <behavior>.onnx into the run folder only at the end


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
    while not finished(run):
        time.sleep(60)
    time.sleep(30)  # let the trainer close its Unity envs and free port 5005
    note("finished; starting the next run")
    code = subprocess.run([sys.executable, str(ROOT / "Training" / "scripts" / "train.py"), *train_args], cwd=ROOT).returncode
    note(f"next run exited with code {code}")


if __name__ == "__main__":
    main()
