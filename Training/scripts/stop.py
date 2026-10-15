"""Ask a running train.py to stop gracefully: the trainer saves a checkpoint, exports <behavior>.onnx and exits.

    python Training/scripts/stop.py mastermind_frozen_s1            # returns at once
    python Training/scripts/stop.py mastermind_frozen_s1 --wait     # waits until train.py has finished (default 10 min)

Writes Training/results/<run>/STOP, which the trainer polls once a second (see _learn.py). train.py deletes it when the run has
ended, so with --wait "STOP gone" means "train.py is done"; the exit code is 0 when train.py judged the end good (outcome "stopped on request" or "finished", the same test as train.py and after.py).
Ctrl+C in the terminal that runs train.py does the same. Do not kill the process instead: that loses everything since the last
checkpoint_interval and leaves no final export (every stop up to 2026-10-14 was a kill).
A STOP file nobody consumed is removed by the next train.py start for that run.
"""
import argparse
import json
import sys
import time

from _common import GOOD_ENDS, RESULTS, STOP_FILE


def last_segment(run):
    """The manifest record of the latest train.py start of the run ({} while train.py has not written one yet)."""
    path = run / "manifest.json"
    manifest = json.loads(path.read_text()) if path.exists() else {}
    return (manifest.get("resumes") or [manifest])[-1]


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("run_id")
    ap.add_argument("--wait", action="store_true", help="wait until train.py has consumed the file and exited")
    ap.add_argument("--timeout-min", type=float, default=10)
    args = ap.parse_args()
    run = RESULTS / args.run_id
    if not run.exists():
        sys.exit(f"No run at {run}")
    stop = run / STOP_FILE
    stop.write_text(time.strftime("%Y-%m-%d %H:%M:%S"))
    print(f"stop requested: {stop}")
    if not args.wait:
        return
    last = last_segment(run)
    if "ended" in last:  # nothing is running: the last train.py segment is over already, so nobody will consume the file
        stop.unlink()
        sys.exit(f"{args.run_id} is not running: its last train.py segment ended ({last['ended']['outcome']}); STOP file removed")
    deadline = time.time() + args.timeout_min * 60
    while stop.exists() and time.time() < deadline:
        time.sleep(2)
    if stop.exists():
        sys.exit(f"train.py did not finish within {args.timeout_min:g} min (is it running?); the STOP file is still there")
    ended = last_segment(run).get("ended", {})  # train.py has rewritten the manifest with the ended record
    print(f"train.py ended: {ended or 'no record in the manifest'}")
    sys.exit(0 if ended.get("outcome") in GOOD_ENDS else 1)


if __name__ == "__main__":
    main()
