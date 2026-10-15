"""Numbers for a run-log row, parsed from a run's run_logs (read-only, no Unity, no trainer).

    python Training/scripts/runlog.py mastermind_asym_s1                 # first and last 200 episodes per env
    python Training/scripts/runlog.py player_mlp256_twoway_s1 --window 138
    python Training/scripts/runlog.py --self-check                       # synthetic logs, no results needed

Per run: the latest checkpoint of every behavior, the segments of run_logs (a --resume rotates the earlier ones into
run_logs/before_resume_<n>/), per env the `[session]` seed, and the share of distinct levels over all envs (envs with the
same seed play the same level stream: audit S1). Then success / death / timeout, split by direction (generated level names
ending in "m" are mirrored), over the first and the last --window episodes of each env, and over all of them.
"""
import argparse
import json
import re
import sys
import tempfile
from pathlib import Path

from _common import RESULTS


def read_log(path):
    text = path.read_text(errors="replace")
    seed = re.search(r"\[session\] seed=(-?\d+)", text)
    return {"seed": int(seed.group(1)) if seed else None,
            "episodes": [json.loads(m) for m in re.findall(r"\[episode\] (\{.*\})", text)]}


def rates(episodes):
    n = sum(e["Finished"] + e["Dead"] + e["TimedOut"] for e in episodes)
    if not n:
        return None
    return {"agent_episodes": n, "success": sum(e["Finished"] for e in episodes) / n,
            "death": sum(e["Dead"] for e in episodes) / n, "timeout": sum(e["TimedOut"] for e in episodes) / n,
            "mean_duration_s": sum(e["Duration"] for e in episodes) / len(episodes)}


def by_direction(episodes):
    mirrored = [e for e in episodes if e["Level"].endswith("m")]
    normal = [e for e in episodes if not e["Level"].endswith("m")]
    return {"normal": rates(normal), "mirrored": rates(mirrored)}


def fmt(r):
    return "n/a" if r is None else (f"success {r['success']:.1%}, death {r['death']:.1%}, timeout {r['timeout']:.1%} "
                                    f"({r['agent_episodes']:,} agent-episodes, mean episode {r['mean_duration_s']:.1f} s)")


def analyze(logs_dir, window):
    logs = {p.name: read_log(p) for p in sorted(logs_dir.glob("Player-*.log"))}
    out = {"envs": {}, "windows": {}}
    all_eps = [e for l in logs.values() for e in l["episodes"]]
    for name, l in logs.items():
        out["envs"][name] = {"seed": l["seed"], "episodes": len(l["episodes"])}
    levels = [e["Level"] for e in all_eps]
    out["distinct_level_share"] = len(set(levels)) / len(levels) if levels else None
    out["distinct_seeds"] = len({l["seed"] for l in logs.values()})
    for label, pick in (("first", lambda eps: eps[:window]), ("last", lambda eps: eps[-window:]), ("all", lambda eps: eps)):
        eps = [e for l in logs.values() for e in pick(l["episodes"])]
        out["windows"][label] = {"overall": rates(eps), **by_direction(eps)}
    return out


def print_analysis(label, a):
    seeds = ", ".join(f"{n.split('.')[0]} seed {v['seed']} ({v['episodes']} ep)" for n, v in a["envs"].items())
    print(f"{label}: {seeds}")
    if a["distinct_level_share"] is not None:
        print(f"  distinct seeds {a['distinct_seeds']}/{len(a['envs'])}; distinct levels {a['distinct_level_share']:.0%} of all episodes")
    for w, d in a["windows"].items():
        print(f"  [{w}] overall: {fmt(d['overall'])}")
        for k in ("normal", "mirrored"):
            if d[k]:
                print(f"  [{w}] {k}: {fmt(d[k])}")


def latest_steps(run):
    steps = {}
    for f in run.glob("*/*.onnx"):
        m = re.match(r"(.+)-(\d+)\.onnx$", f.name)
        if m:
            steps[m.group(1)] = max(steps.get(m.group(1), 0), int(m.group(2)))
    return steps


def self_check():
    with tempfile.TemporaryDirectory() as d:
        d = Path(d)
        for i, seed in enumerate((7, 7)):  # two envs with one seed: identical level streams
            lines = [f"[session] seed={seed} scene=x {{}}"]
            for k in range(6):
                lines.append("[episode] " + json.dumps({"Episode": k, "Finished": 16 if k % 2 else 0, "Dead": 0 if k % 2 else 16,
                                                         "TimedOut": 0, "Duration": 5.0, "Level": f"gen:{k}{'m' if k >= 4 else ''}"}))
            (d / f"Player-{i}.log").write_text("\n".join(lines))
        a = analyze(d, 2)
        assert a["distinct_seeds"] == 1 and abs(a["distinct_level_share"] - 0.5) < 1e-9, a
        assert a["windows"]["all"]["overall"]["success"] == 0.5
        assert a["windows"]["last"]["mirrored"]["success"] == 0.5 and a["windows"]["first"]["mirrored"] is None
        assert a["windows"]["all"]["normal"]["agent_episodes"] == 16 * 4 * 2
    print("self-check ok (synthetic logs: seed collision, direction split, windows)")


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("run_id", nargs="?")
    ap.add_argument("--window", type=int, default=200, help="episodes per env in the first / last window")
    ap.add_argument("--self-check", action="store_true")
    args = ap.parse_args()
    if args.self_check:
        return self_check()
    if not args.run_id:
        ap.error("run_id is required")
    run = RESULTS / args.run_id
    if not (run / "run_logs").exists():
        sys.exit(f"No run_logs at {run}")
    print(f"{args.run_id}: latest checkpoints {json.dumps(latest_steps(run))}")
    print_analysis("current segment", analyze(run / "run_logs", args.window))
    for seg in sorted((run / "run_logs").glob("before_resume_*")):
        print_analysis(seg.name, analyze(seg, args.window))


if __name__ == "__main__":
    main()
