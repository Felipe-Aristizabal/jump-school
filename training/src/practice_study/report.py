"""Writes the results of the study: number files, figures, and the tables between the markers of the README."""

import csv
import json
import re

from practice_study import figures
from practice_study.places import FIGURES, METRICS, REPOSITORY, RUNS
from practice_study.plan import Plan, read_plan
from practice_study.statistics import summarise

README = REPOSITORY / "README.md"
HARDEST = "Hardest tenth"


def write() -> int:
    plan = read_plan()
    summary = complete(plan, summarise(plan))
    if not summary["methods"]:
        print("There is no method with two finished runs yet.")
        return 1
    METRICS.mkdir(parents=True, exist_ok=True)
    (METRICS / "summary.json").write_text(json.dumps(summary, indent=1) + "\n", encoding="utf-8")
    with open(METRICS / "runs.csv", "w", newline="", encoding="utf-8") as file:
        table = csv.DictWriter(file, fieldnames=list(summary["runs"][0]), lineterminator="\n")
        table.writeheader()
        table.writerows(summary["runs"])
    figures.draw_tests(summary, FIGURES / "tests.png")
    figures.draw_curves(summary, FIGURES / "curves.png")
    README.write_text(fill(README.read_text(encoding="utf-8"), blocks(summary)), encoding="utf-8")
    print(blocks(summary)["results"])
    return 0


def complete(plan: Plan, summary: dict) -> dict:
    """Adds the names that the figures and tables show, and the result of the bot that does not learn."""
    summary["tests"] = {**{test.key: test.title for test in plan.tests.values()}, "hardest": HARDEST}
    reference = RUNS / "reference.json"
    summary["reference"] = json.loads(reference.read_text(encoding="utf-8")) if reference.exists() else {}
    return summary


def blocks(summary: dict) -> dict[str, str]:
    """The text for every marker of the README."""
    return {"results": results_table(summary), "comparison": comparison_table(summary)}


def results_table(summary: dict) -> str:
    tests = summary["tests"]
    lines = ["| Practice | " + " | ".join(tests.values()) + " |", "| --- |" + " ---: |" * len(tests)]
    for method in summary["methods"].values():
        cells = [with_interval(method["tests"][test]) for test in tests]
        lines.append(f"| {method['title']} | " + " | ".join(cells) + " |")
    if summary["reference"]:
        cells = [percent(summary["reference"][test]) if test in summary["reference"] else "" for test in tests]
        lines.append("| *Hand-written bot, no learning* | " + " | ".join(cells) + " |")
    return "\n".join(lines)


def comparison_table(summary: dict) -> str:
    base = summary["methods"].get(summary["baseline"])
    if not base:
        return ""
    lines = [
        f"| Compared with {base['title'].lower()} | " + " | ".join(summary["tests"].values()) + " |",
        "| --- |" + " --- |" * len(summary["tests"]),
    ]
    for key, method in summary["methods"].items():
        if key != summary["baseline"]:
            found = [method["tests"][test]["better_than_baseline"] for test in summary["tests"]]
            cells = [f"{chance['verdict']} ({percent(chance['value'])})" for chance in found]
            lines.append(f"| {method['title']} | " + " | ".join(cells) + " |")
    return "\n".join(lines)


def percent(value: float) -> str:
    return f"{100 * value:.0f} %"


def with_interval(result: dict) -> str:
    return f"{percent(result['value'])} ({100 * result['low']:.0f} to {100 * result['high']:.0f})"


def fill(text: str, parts: dict[str, str]) -> str:
    """Replaces what stands between `<!-- name -->` and `<!-- /name -->`."""
    for name, part in parts.items():
        start, end = f"<!-- {name} -->", f"<!-- /{name} -->"
        text = re.sub(f"{start}.*?{end}", lambda _, new=f"{start}\n{part}\n{end}": new, text, flags=re.DOTALL)
    return text


def known_percentages(summary: dict) -> set[str]:
    """Every percentage that the results allow. A test looks up each number of the README in here."""
    found = set()

    def collect(value) -> None:
        if isinstance(value, dict):
            for part in value.values():
                collect(part)
        elif isinstance(value, float):
            found.add(percent(value))

    collect({"methods": summary["methods"], "reference": summary["reference"]})
    return found
