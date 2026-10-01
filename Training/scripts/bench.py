"""Measure headless simulation throughput (no trainer attached) from the build's [perf] line.

    python Training/scripts/bench.py                                   # every Training/sessions/bench_*.json
    python Training/scripts/bench.py Training/sessions/bench_rl.json   # just these

Logs go to Training/results/bench/<session>.log.
"""
import argparse
import re
import subprocess
import sys

from _common import PLAYER, RESULTS, ROOT


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("sessions", nargs="*")
    args = ap.parse_args()
    sessions = [ROOT / s for s in args.sessions] or sorted((ROOT / "Training" / "sessions").glob("bench_*.json"))
    if not PLAYER.exists():
        sys.exit(f"No build at {PLAYER}; run Training/scripts/build.py first")

    out = RESULTS / "bench"
    out.mkdir(parents=True, exist_ok=True)
    for session in sessions:
        log = out / (session.stem + ".log")
        subprocess.run([str(PLAYER), "-batchmode", "-nographics", "-session", str(session), "-logFile", str(log)],
                       cwd=ROOT, timeout=600)
        perf = re.search(r"\[perf\].*", log.read_text(errors="replace"))
        print(f"{session.stem}: {perf.group(0) if perf else 'no [perf] line, see ' + str(log)}")


if __name__ == "__main__":
    main()
