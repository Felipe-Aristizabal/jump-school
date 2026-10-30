"""Read a Mastermind run's TensorBoard events and judge it against two baseline runs. Read-only: no Unity, no trainer.

    python Training/scripts/mm_readout.py mastermind_frozen_s1                                          # numbers only
    python Training/scripts/mm_readout.py mastermind_frozen_s1 --noedit mastermind_noedit_s1 --random mastermind_random_s1   # + verdicts
    python Training/scripts/mm_readout.py --self-check                                                   # synthetic event files

Per behavior (Mastermind and, in runs before B1b, Protagonist and Antagonist) it merges every events file of the run (a resume starts a new one) and prints mean
`Environment/Cumulative Reward` over step windows, the Mastermind's `Environment/Episode Length` (decisions per episode), the steps/s of each
events file (wall time), when each behavior went to "Not Training" (train.log), and any custom Mastermind stats (`Edit`, `Regret` in the tag).
The Mastermind's reward is regret minus 0.01 per rejected request, once per episode; the regret alone is `Mastermind/Regret/Value`
(MastermindAgent, Average), and `Mastermind/Edit/Applied` counts the edits that landed (Sum over each summary window, all envs).

With both baselines it judges the criteria of the retrain plan (the thresholds below are proposals, not measured):
  LEARNED  mean Regret/Value over the last LATE_STEPS >= max(noedit, random baseline) + MARGIN, and >= its own EARLY window + TREND
           (the regret, not the reward: the reward also carries -0.01 per rejected request, which a policy that learns "no edit" gets back for free)
  FAIR     Antagonist team mean reward >= FAIR_SHARE x the no-edit run's. Source, in order: the Mastermind's own `Mastermind/Team/<Team>Reward`
           stats (MastermindAgent, Average per episode; mean over the last LATE_STEPS Mastermind steps; used by B1b runs, whose players run as
           InferenceOnly ONNX in Unity and have no trainer behavior), else the old trainer tag `Environment/Cumulative Reward` of the
           Antagonist/Protagonist behavior (mean of its last 50 summaries). `Mastermind/Team/<Team>Success` (finished share) is shown too.
           Both runs of a comparison should use the same source; a mixed pair is flagged "mixed sources (D1)".
  ACTIVE   edits applied per episode over the last LATE_STEPS >= MIN_APPLIED (episode length is no signal: a decision is requested every
           interval whatever the answer, about 19-20 per episode even with MaxGadgets 0)
The baselines are runs of the same config and players for BASELINE_STEPS Mastermind steps: no edits (MaxGadgets 0) and an untrained,
non-learning Mastermind (random requests under the same legality rules).
"""
import argparse
import glob
import re
import sys
import tempfile
from pathlib import Path

from _common import RESULTS

REWARD, LENGTH = "Environment/Cumulative Reward", "Environment/Episode Length"
START = (0, 20_000)         # steps counted as the Mastermind's untrained start / the baselines' window
EARLY = (20_000, 70_000)
LATE_STEPS = 50_000
MARGIN, TREND = 0.30, 0.20  # LEARNED: reward gain over the baselines, and over its own early window
FAIR_SHARE = 0.70
MIN_APPLIED = 1.0           # ACTIVE: edits applied per episode
REGRET, APPLIED = "Mastermind/Regret/Value", "Mastermind/Edit/Applied"
SUMMARIES = 50              # team means: the last this many summaries
TEAM_REWARD, TEAM_SUCCESS = "Mastermind/Team/{}Reward", "Mastermind/Team/{}Success"   # MastermindAgent.OnEpisodeEnded, one value per episode
TEAMS = ("Protagonist", "Antagonist")


def load(run, behavior):
    """(scalars by tag -> [(step, value, wall_time)] merged over the run's events files, per-file (first, last) wall/step spans)."""
    from tensorboard.backend.event_processing.event_accumulator import EventAccumulator
    tags, spans = {}, []
    for ev in sorted(glob.glob(str(run / behavior / "events*"))):
        acc = EventAccumulator(ev, size_guidance={"scalars": 0})
        acc.Reload()
        for tag in acc.Tags()["scalars"]:
            pts = [(s.step, s.value, s.wall_time) for s in acc.Scalars(tag)]
            tags.setdefault(tag, []).extend(pts)
            if tag == REWARD and len(pts) > 1:
                spans.append((pts[0][0], pts[-1][0], pts[-1][2] - pts[0][2]))
    for pts in tags.values():
        pts.sort()
    return tags, spans


def mean_in(points, lo, hi):
    v = [p[1] for p in points if lo <= p[0] <= hi]
    return sum(v) / len(v) if v else None


def last_mean(points, n=SUMMARIES):
    v = [p[1] for p in points[-n:]]
    return sum(v) / len(v) if v else None


def applied_per_episode(tags, last):
    """Edits applied per episode over the last LATE_STEPS Mastermind steps: the Sum stat per decision, times decisions per episode. None without telemetry."""
    lo = max(0, last - LATE_STEPS)
    applied, length = tags.get(APPLIED), mean_in(tags.get(LENGTH, []), lo, last)
    if applied is None or not length:
        return None
    return sum(p[1] for p in applied if lo < p[0] <= last) / (last - lo) * length


def fmt(x):
    return "n/a" if x is None else f"{x:.3f}"


def team_stat(mm, template, team, last):
    """The Mastermind's per-episode team stat averaged over the last LATE_STEPS Mastermind steps, None when the tag does not exist."""
    pts = mm.get(template.format(team))
    return None if not pts else mean_in(pts, last - LATE_STEPS, last)


def team_reward(run, mm, team, last):
    """(value, source): "unity" = Mastermind/Team/<team>Reward stat (players ran in Unity); "trainer" = the team behavior's own Cumulative Reward
    (runs before B1b); (None, None) with neither."""
    v = team_stat(mm, TEAM_REWARD, team, last)
    if v is not None:
        return v, "unity"
    tags, _ = load(run, team)
    v = last_mean(tags.get(REWARD, []))
    return (v, "trainer") if v is not None else (None, None)


def not_training(run):
    """First step at which each behavior's trainer printed "Not Training" (it reached max_steps), from train.log."""
    log, first = run / "train.log", {}
    if log.exists():
        for m in re.finditer(r"\[INFO\] (\w+)\. Step: (\d+)\..*Not Training\.", log.read_text(errors="replace")):
            first.setdefault(m.group(1), int(m.group(2)))
    return first


def readout(run_id):
    run = RESULTS / run_id
    out = {"run": run_id}
    mm, spans = load(run, "Mastermind")
    if REWARD not in mm:
        sys.exit(f"{run_id}: no Mastermind reward in {run / 'Mastermind'}")
    pts = mm[REWARD]
    last = pts[-1][0]
    out.update(steps=last, summaries=len(pts), start=mean_in(pts, *START), early=mean_in(pts, *EARLY),
               late=mean_in(pts, last - LATE_STEPS, last), overall=sum(p[1] for p in pts) / len(pts),
               regret={k: mean_in(mm.get(REGRET, []), *w) for k, w in (("start", START), ("early", EARLY), ("late", (last - LATE_STEPS, last)), ("overall", (0, last)))},
               applied=applied_per_episode(mm, last),
               decisions=sum(p[1] for p in mm.get(LENGTH, [])) / max(1, len(mm.get(LENGTH, []))),
               steps_per_s=[round((b - a) / w, 1) for a, b, w in spans if w > 0],
               custom={t: last_mean(v, 25) for t, v in mm.items() if re.search("Edit|Regret", t)})
    for team in TEAMS:
        out[team], out[team + "_src"] = team_reward(run, mm, team, last)
        out[team + "_success"] = team_stat(mm, TEAM_SUCCESS, team, last)
    out["trainer_behaviors"] = [t for t in TEAMS if (run / t).is_dir()]
    out["not_training"] = not_training(run)
    return out


def show(r):
    print(f"{r['run']}: Mastermind step {r['steps']:,} ({r['summaries']} summaries), steps/s per events file {r['steps_per_s']}")
    print(f"  Mastermind reward: start (<=20k) {fmt(r['start'])}, early (20k-70k) {fmt(r['early'])}, last {LATE_STEPS // 1000}k {fmt(r['late'])}, all {fmt(r['overall'])}; "
          f"{r['decisions']:.2f} decisions per episode")
    g = r["regret"]
    print(f"  regret (Mastermind/Regret/Value): start {fmt(g['start'])}, early {fmt(g['early'])}, last {LATE_STEPS // 1000}k {fmt(g['late'])}, all {fmt(g['overall'])}; "
          f"edits applied per episode (last {LATE_STEPS // 1000}k) {fmt(r['applied'])}")
    src = lambda t: {"unity": f"Mastermind/Team stat, last {LATE_STEPS // 1000}k steps", "trainer": f"trainer tag, last {SUMMARIES} summaries", None: "no data"}[r[t + "_src"]]
    print(f"  team mean reward: Protagonist {fmt(r['Protagonist'])} ({src('Protagonist')}), Antagonist {fmt(r['Antagonist'])} ({src('Antagonist')}); "
          f"gap {fmt(None if None in (r['Protagonist'], r['Antagonist']) else r['Antagonist'] - r['Protagonist'])}")
    if r["Protagonist_success"] is not None or r["Antagonist_success"] is not None:
        print(f"  team finished share (Mastermind/Team/*Success, last {LATE_STEPS // 1000}k steps): Protagonist {fmt(r['Protagonist_success'])}, Antagonist {fmt(r['Antagonist_success'])}")
    if r["trainer_behaviors"]:
        print(f"  went to 'Not Training' at: {r['not_training'] or 'never (players still learning)'}")
    else:
        print("  players run in Unity (no trainer behaviors)")
    for tag, v in sorted(r["custom"].items()):
        print(f"  {tag}: {fmt(v)} (mean of the last 25 summaries)")


def verdicts(r, noedit, rand):
    checks = []
    g, n, rd = r["regret"], noedit["regret"], rand["regret"]
    have = None not in (g["late"], g["early"], n["overall"], rd["overall"])
    base = max(n["overall"], rd["overall"]) if have else None
    learned = have and g["late"] >= base + MARGIN and g["late"] >= g["early"] + TREND
    checks.append(("LEARNED", learned, f"last {LATE_STEPS // 1000}k regret {fmt(g['late'])} vs baselines max({fmt(n['overall'])} no edit, {fmt(rd['overall'])} random) + {MARGIN} = {fmt(None if base is None else base + MARGIN)}, "
                                      f"and vs own early window {fmt(g['early'])} + {TREND} = {fmt(None if g['early'] is None else g['early'] + TREND)}"
                                      + ("" if have else " (a Mastermind/Regret/Value series is missing: is the telemetry arriving?)")))
    fair = None not in (r["Antagonist"], noedit["Antagonist"]) and r["Antagonist"] >= FAIR_SHARE * noedit["Antagonist"]
    sa, sn = r["Antagonist_src"], noedit["Antagonist_src"]
    checks.append(("FAIR", fair, f"Antagonist team {fmt(r['Antagonist'])} [{sa}] vs {FAIR_SHARE:.0%} of the no-edit run's {fmt(noedit['Antagonist'])} [{sn}]"
                                 + (" (mixed sources (D1): compare with a same-harness no-edit baseline)" if sa != sn else "")))
    active = r["applied"] is not None and r["applied"] >= MIN_APPLIED
    checks.append(("ACTIVE", active, f"{fmt(r['applied'])} edits applied per episode (need {MIN_APPLIED})"
                                     + ("" if r["applied"] is not None else " (no Mastermind/Edit/Applied series: no edit landed, or the telemetry is not arriving)")))
    for name, ok, why in checks:
        print(f"  {name}: {'PASS' if ok else 'FAIL'}: {why}")
    return all(ok for _, ok, _ in checks)


def _fair_line(r, noedit):
    """The FAIR message of verdicts() (printed, so captured here), as a list of lines."""
    import contextlib
    import io
    buf = io.StringIO()
    with contextlib.redirect_stdout(buf):
        verdicts(r, noedit, noedit)
    return [ln for ln in buf.getvalue().splitlines() if "FAIR" in ln]


def self_check():
    from torch.utils.tensorboard import SummaryWriter
    with tempfile.TemporaryDirectory() as tmp:
        tmp = Path(tmp)
        global RESULTS
        real, RESULTS = RESULTS, tmp
        try:
            def make(name, reward_of, anta, regret_of=None, applied=3.0, unity=False):
                """applied = edits landed per episode (0: none, so no series); regret_of defaults to the reward (no rejection penalty).
                unity: a B1b run: only the Mastermind behavior exists, the team means come from its Mastermind/Team/* stats."""
                for beh, fn in (("Mastermind", reward_of),) if unity else (("Mastermind", reward_of), ("Antagonist", lambda s: anta), ("Protagonist", lambda s: 2.0)):
                    w = SummaryWriter(str(tmp / name / beh))
                    for step in range(2000, 100_001, 2000):
                        w.add_scalar(REWARD, fn(step), step)
                        if beh == "Mastermind":
                            w.add_scalar(LENGTH, 20.0, step)  # about what a real run shows, edits or not
                            w.add_scalar(REGRET, (regret_of or reward_of)(step), step)
                            w.add_scalar("Mastermind/Edit/Scheduled", 3.0, step)
                            if unity:
                                w.add_scalar(TEAM_REWARD.format("Antagonist"), anta, step)
                                w.add_scalar(TEAM_REWARD.format("Protagonist"), 2.0, step)
                                w.add_scalar(TEAM_SUCCESS.format("Antagonist"), 0.9, step)
                                w.add_scalar(TEAM_SUCCESS.format("Protagonist"), 0.9, step)
                            if applied:  # a Sum per 2000-step window: applied per episode = sum / 2000 * 20 decisions
                                w.add_scalar(APPLIED, applied * 100, step)
                    w.close()
            make("noedit", lambda s: 0.1, 2.9, applied=0)
            make("random", lambda s: 0.2, 2.8)
            make("good", lambda s: 0.2 + 1.1 * max(0, s - 20_000) / 80_000, 2.7)
            make("flat", lambda s: 0.25, 2.8)
            make("wrecker", lambda s: 1.0 + s / 100_000, 1.0)
            # the reward jumps (as when a policy learns "no edit" and stops paying 0.01 per rejection) while the regret stays at the baseline's
            make("penalty_only", lambda s: 0.2 if s <= 60_000 else 0.8, 2.8, regret_of=lambda s: 0.2)
            make("idle", lambda s: 0.2 + 1.1 * max(0, s - 20_000) / 80_000, 2.7, applied=0)  # regret rises, but no edit ever lands
            (tmp / "good" / "train.log").write_text("[INFO] Protagonist. Step: 20000. Time Elapsed: 5.0 s. Mean Reward: 2.0. Std of Reward: 1.0. Not Training.\n")
            # B1b runs (players in Unity): the legacy trainer tags are absent, FAIR reads the Mastermind/Team stats
            make("u_noedit", lambda s: 0.1, 2.9, applied=0, unity=True)
            make("u_random", lambda s: 0.2, 2.8, unity=True)
            make("u_good", lambda s: 0.2 + 1.1 * max(0, s - 20_000) / 80_000, 2.7, unity=True)
            make("u_wrecker", lambda s: 1.0 + s / 100_000, 1.0, unity=True)
            n, r, g = readout("noedit"), readout("random"), readout("good")
            assert abs(n["overall"] - 0.1) < 1e-6 and g["not_training"] == {"Protagonist": 20000} and "Mastermind/Edit/Scheduled" in g["custom"]
            assert abs(g["applied"] - 3.0) < 1e-6 and n["applied"] is None, (g["applied"], n["applied"])
            assert verdicts(g, n, r) is True
            assert verdicts(readout("flat"), n, r) is False, "a flat curve must not count as learned"
            assert verdicts(readout("wrecker"), n, r) is False, "high regret from wrecked antagonists must not count"
            assert verdicts(readout("penalty_only"), n, r) is False, "a reward gain without a regret gain must not count as learned"
            assert verdicts(readout("idle"), n, r) is False, "a run that applies no edit must fail ACTIVE (its episode length is 20 either way)"
            un, ur, ug = readout("u_noedit"), readout("u_random"), readout("u_good")
            assert ug["Antagonist_src"] == "unity" and abs(ug["Antagonist"] - 2.7) < 1e-6 and abs(ug["Antagonist_success"] - 0.9) < 1e-6, ug
            assert ug["trainer_behaviors"] == [] and g["trainer_behaviors"] == ["Protagonist", "Antagonist"] and g["Antagonist_src"] == "trainer"
            show(ug)
            assert verdicts(ug, un, ur) is True, "a learned B1b run with fair antagonists passes on the stat source"
            assert verdicts(readout("u_wrecker"), un, ur) is False, "wrecked antagonists must fail FAIR from the Mastermind/Team stat alone"
            fair = [x for x in _fair_line(readout("u_wrecker"), un)]
            assert fair and "mixed" not in fair[0] and "[unity]" in fair[0]
            mixed = _fair_line(ug, n)                      # a B1b run against a pre-B1b baseline: still judged, but flagged
            assert "mixed sources (D1)" in mixed[0], mixed
        finally:
            RESULTS = real
    print("self-check ok (synthetic events: learned run passes; flat, wrecker, reward-only gain and never-edits runs fail; Unity-player runs use the Mastermind/Team stats, mixed sources are flagged)")


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("run_id", nargs="?")
    ap.add_argument("--noedit", help="run id of the no-edit baseline")
    ap.add_argument("--random", help="run id of the random-edit baseline")
    ap.add_argument("--self-check", action="store_true")
    args = ap.parse_args()
    if args.self_check:
        return self_check()
    if not args.run_id:
        ap.error("run_id is required")
    r = readout(args.run_id)
    show(r)
    if args.noedit and args.random:
        n, rd = readout(args.noedit), readout(args.random)
        show(n)
        show(rd)
        print(f"verdicts for {args.run_id}:")
        ok = verdicts(r, n, rd)
        print("  ALL PASS" if ok else "  NOT ALL PASS: see the plan's reading of failures")
        sys.exit(0 if ok else 1)
    elif args.noedit or args.random:
        ap.error("give both --noedit and --random")


if __name__ == "__main__":
    main()
