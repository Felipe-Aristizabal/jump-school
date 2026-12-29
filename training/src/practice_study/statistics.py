"""Turns the results of the runs into numbers with intervals, with the methods of Agarwal et al. 2021 (rliable)."""

import json

import numpy as np
from rliable import library, metrics

from practice_study.episodes import success
from practice_study.places import RUNS
from practice_study.plan import Plan, Test

REPETITIONS = 20_000
CONFIDENCE = 0.95


def read_results(plan: Plan) -> list[dict]:
    files = [RUNS / run.name / "result.json" for run in plan.runs()]
    return [json.loads(f.read_text(encoding="utf-8")) for f in files if f.exists()]


def measures(plan: Plan, result: dict) -> dict[str, float]:
    """The success rate of one run in every test, from 0 to 1."""
    values = {test.key: _test_success(test, result["episodes"]) for test in plan.tests.values()}
    main = next(test.key for test in plan.tests.values() if test.main)
    values["hardest"] = hardest_levels(result["episodes"][main], plan.hardest_share)
    return values


def _test_success(test: Test, episodes: dict) -> float:
    if len(test.scenes) == 1:
        return success(episodes[test.key])
    return float(np.mean([success(episodes[f"{test.key}-{scene}"]) for scene in test.scenes]))


def hardest_levels(episodes: list, share: float) -> float:
    """Success on the hardest levels of this run. The first time that a level is played decides whether it is hard and
    only the second time counts. Otherwise bad luck would choose the levels and the number would be too low."""
    first, second = {}, {}
    for episode in episodes:
        (second if episode[0] in first else first)[episode[0]] = episode
    worst = sorted(first, key=lambda level: success([first[level]]))[: round(share * len(first))]
    return success([second[level] for level in worst])


def interval(values: list[float]) -> dict[str, float]:
    """The interquartile mean (the mean of the middle half) of the runs and its 95 % bootstrap interval."""
    scores = {"runs": np.asarray(values)[:, None]}
    np.random.seed(0)
    points, bounds = library.get_interval_estimates(
        scores, lambda x: np.array([metrics.aggregate_iqm(x)]), reps=REPETITIONS, confidence_interval_size=CONFIDENCE
    )
    return {"value": float(points["runs"][0]), "low": float(bounds["runs"][0, 0]), "high": float(bounds["runs"][1, 0])}


def chance_to_be_better(values: list[float], baseline: list[float]) -> dict[str, float]:
    """How likely one run of a method beats one run of the baseline. 0.5 means no difference."""
    np.random.seed(0)
    pair = {"pair": (np.asarray(values)[:, None], np.asarray(baseline)[:, None])}
    points, bounds = library.get_interval_estimates(
        pair, metrics.probability_of_improvement, reps=REPETITIONS // 10, confidence_interval_size=CONFIDENCE
    )
    low, high = np.asarray(bounds["pair"]).reshape(2, -1)[:, 0]
    return {"value": float(np.asarray(points["pair"]).reshape(-1)[0]), "low": float(low), "high": float(high)}


def verdict(chance: dict[str, float]) -> str:
    if chance["low"] > 0.5:
        return "better"
    return "worse" if chance["high"] < 0.5 else "no clear difference"


def summarise(plan: Plan) -> dict:
    results = read_results(plan)
    runs = [{"run": r["run"], "method": r["method"], "seed": r["seed"], **measures(plan, r)} for r in results]
    keys = [*plan.tests, "hardest"]
    summary = {"question": plan.question, "steps": plan.steps, "games": sorted({r["game"] for r in results}),
               "baseline": plan.baseline, "methods": {}, "runs": runs}  # fmt: skip
    base = {key: [r[key] for r in runs if r["method"] == plan.baseline] for key in keys}
    for method in plan.methods.values():
        own = [r for r in runs if r["method"] == method.key]
        if len(own) < 2:
            continue
        entry = {"title": method.title, "runs": len(own), "tests": {}}
        for key in keys:
            values = [r[key] for r in own]
            entry["tests"][key] = interval(values)
            if method.key != plan.baseline and len(base[key]) >= 2:
                chance = chance_to_be_better(values, base[key])
                entry["tests"][key]["better_than_baseline"] = {**chance, "verdict": verdict(chance)}
        entry["curve"] = {
            str(step): interval([success(r["episodes"][f"curve-{step}"]) for r in results if r["method"] == method.key])
            for step in plan.curve_steps
        }
        summary["methods"][method.key] = entry
    return summary
