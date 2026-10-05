"""Summarize a training run while it goes: latest checkpoint step and the success rate over recent episodes.

    python Training/scripts/progress.py player_mlp256_vert_s1            # last 200 episodes per env
    python Training/scripts/progress.py player_mlp256_vert_s1 --last 50

Reads run_logs/Player-*.log ([episode] lines) and the checkpoint names in <run>/<behavior>/.
"""
import argparse
import json
import re

from _common import RESULTS


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("run_id")
    ap.add_argument("--last", type=int, default=200, help="episodes per env to average over")
    args = ap.parse_args()
    run = RESULTS / args.run_id

    steps = [int(m.group(1)) for f in run.glob("*/*.onnx") if (m := re.search(r"-(\d+)\.onnx$", f.name))]
    print(f"{args.run_id}: latest checkpoint {max(steps, default=0):,} steps")

    finished = dead = timed_out = 0
    rewards = []
    by_direction = {"normal (exit right)": [0, 0], "mirrored (exit left)": [0, 0]}  # generated level names end in "m" when mirrored
    for log in sorted((run / "run_logs").glob("Player-*.log")):
        episodes = [json.loads(m) for m in re.findall(r"\[episode\] (\{.*\})", log.read_text(errors="replace"))][-args.last:]
        for e in episodes:
            finished += e["Finished"]
            dead += e["Dead"]
            timed_out += e["TimedOut"]
            rewards.append(e["MeanReward"])
            d = by_direction["mirrored (exit left)" if e["Level"].endswith("m") else "normal (exit right)"]
            d[0] += e["Finished"]
            d[1] += e["Finished"] + e["Dead"] + e["TimedOut"]
    total = finished + dead + timed_out
    if not total:
        print("no [episode] lines yet")
        return
    print(f"last {args.last} episodes/env: success {finished / total:.1%}, death {dead / total:.1%}, timeout {timed_out / total:.1%}, "
          f"mean reward {sum(rewards) / len(rewards):.2f} ({total:,} agent-episodes)")
    for name, (f, n) in by_direction.items():
        if n:
            print(f"  {name} levels: success {f / n:.1%} ({n:,} agent-episodes)")


if __name__ == "__main__":
    main()
