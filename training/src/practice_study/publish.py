"""Brings the result of the study into the game: one network per method, and the numbers of the report card."""

import hashlib
import json
import shutil
from pathlib import Path

from practice_study.places import GAME, METRICS
from practice_study.plan import Plan, Run, read_plan
from practice_study.runner import checkpoints

ASSETS = GAME / "Assets" / "_JumpSchool"
NETWORKS = ASSETS / "NeuralNetworks" / "Resources" / "Networks"
REPORT_CARD = ASSETS / "Data" / "Study" / "report.json"
LEVEL_CHANGER = "Mastermind"


def publish() -> int:
    plan = read_plan()
    summary = json.loads((METRICS / "summary.json").read_text(encoding="utf-8"))
    card = report_card(plan, summary)
    runs = {run.name: run for run in plan.runs()}
    for pupil in card["pupils"]:
        shutil.copyfile(last_network(runs[pupil["run"]]), NETWORKS / f"{pupil['id']}.onnx")
        pupil["network"] = fingerprint(NETWORKS / f"{pupil['id']}.onnx")
        print(f"{pupil['id']}: {pupil['run']}")
        if pupil["id"] == "opponent":
            shutil.copyfile(last_network(runs[pupil["run"]], LEVEL_CHANGER), NETWORKS / "level_changer.onnx")
    REPORT_CARD.write_text(json.dumps(card, indent=1) + "\n", encoding="utf-8")
    return 0


def report_card(plan: Plan, summary: dict) -> dict:
    """The pupil in the game is a typical one: the run whose result is closest to the result of its method."""
    test = next(test for test in plan.tests.values() if test.main)
    pupils = []
    for key, method in summary["methods"].items():
        result = method["tests"][test.key]["value"]
        own = [run for run in summary["runs"] if run["method"] == key]
        typical = min(own, key=lambda run: (abs(run[test.key] - result), run["seed"]))
        pupils.append({"id": key, "wins": round(result, 4), "run": typical["run"]})
    levels = {name: session["LevelCount"] for name, session in plan.test_sessions().items()}[test.key]
    return {"levels": levels, "runs": min(method["runs"] for method in summary["methods"].values()), "pupils": pupils}


def last_network(run: Run, behavior: str = "") -> Path:
    saved = checkpoints(run, behavior)
    return saved[max(saved)].with_suffix(".onnx")


def fingerprint(network: Path) -> str:
    """A short name for exactly this file, so that a test notices when a network was exchanged."""
    return hashlib.sha1(network.read_bytes()).hexdigest()[:12]
