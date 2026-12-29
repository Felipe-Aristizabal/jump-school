import csv
import json
import re

import numpy as np
import pytest

from practice_study import figures, publish, report, statistics
from practice_study.places import METRICS
from practice_study.plan import read_plan

MIDDLE = {"one_level": 0.15, "few_levels": 0.5, "random_levels": 0.7, "rising_difficulty": 0.66,
          "learnable_levels": 0.76, "opponent": 0.6}  # fmt: skip


@pytest.fixture(scope="module")
def invented():
    """The summary of a study with invented results, in the form that the real runs have."""
    plan, rng = read_plan(), np.random.default_rng(1)

    def episodes(level_count, count, chance):
        wins = rng.binomial(16, min(max(chance, 0), 1), count)
        return [[f"gen:{n % level_count}", int(w), 16 - int(w), 0, 9.0] for n, w in enumerate(wins)]

    results = []
    for run in plan.runs():
        chance = MIDDLE[run.method.key] + rng.normal(0, 0.03)
        played = {"unseen": episodes(200, 400, chance), "unseen_hard": episodes(100, 100, chance - 0.2)}
        played |= {f"hand_made-{scene}": episodes(1, 5, chance - 0.1) for scene in plan.tests["hand_made"].scenes}
        played |= {f"curve-{s}": episodes(100, 100, chance * (s / plan.steps) ** 0.5) for s in plan.curve_steps}
        results.append({"run": run.name, "method": run.method.key, "seed": run.seed, "game": "x", "episodes": played})
    with pytest.MonkeyPatch.context() as patch:
        patch.setattr(statistics, "read_results", lambda _: results)
        patch.setattr(statistics, "REPETITIONS", 1000)
        return report.complete(plan, statistics.summarise(plan))


def test_the_report_finds_the_differences_that_were_put_in(invented):
    unseen = {key: m["tests"]["unseen"].get("better_than_baseline") for key, m in invented["methods"].items()}
    assert unseen["one_level"]["verdict"] == unseen["few_levels"]["verdict"] == "worse"
    assert unseen["learnable_levels"]["verdict"] == "better"
    assert unseen["random_levels"] is None


def test_the_figures_are_drawn(invented, tmp_path):
    figures.draw_tests(invented, tmp_path / "tests.png")
    figures.draw_curves(invented, tmp_path / "curves.png")
    assert min(file.stat().st_size for file in tmp_path.iterdir()) > 20_000


def test_only_the_text_between_the_markers_changes(invented):
    text = "before\n<!-- results -->\nold\n<!-- /results -->\nafter"
    new = report.fill(text, report.blocks(invented))
    assert new.startswith("before\n<!-- results -->\n| Practice |") and new.endswith("<!-- /results -->\nafter")
    assert "old" not in new
    assert report.fill(new, report.blocks(invented)) == new


def test_the_pupil_in_the_game_is_a_typical_run(invented):
    card = publish.report_card(read_plan(), invented)
    assert (card["levels"], card["runs"], len(card["pupils"])) == (200, 10, 6)
    for pupil in card["pupils"]:
        own = sorted(run["unseen"] for run in invented["runs"] if run["method"] == pupil["id"])
        chosen = next(run["unseen"] for run in invented["runs"] if run["run"] == pupil["run"])
        assert own[2] <= chosen <= own[7], "not one of the best or the worst runs"


@pytest.fixture(scope="module")
def published():
    file = METRICS / "summary.json"
    if not file.exists():
        pytest.skip("the study has no published results yet")
    return json.loads(file.read_text(encoding="utf-8"))


def test_the_tables_of_the_readme_are_the_results(published):
    readme = report.README.read_text(encoding="utf-8")
    for name, part in report.blocks(published).items():
        assert f"<!-- {name} -->\n{part}\n<!-- /{name} -->" in readme


def test_every_percentage_of_the_readme_is_a_result(published):
    readme = report.README.read_text(encoding="utf-8")
    text = re.sub(
        r"<!-- (\w+) -->.*?<!-- /\1 -->", "", readme.split("## Results", 1)[1].split("\n## ", 1)[0], flags=re.S
    )
    assert set(re.findall(r"\d+ %", text)) - {"95 %"} <= report.known_percentages(published)


def test_the_summary_follows_from_the_runs(published):
    with open(METRICS / "runs.csv", encoding="utf-8") as file:
        runs = list(csv.DictReader(file))
    for key, method in published["methods"].items():
        for test, result in method["tests"].items():
            values = [float(run[test]) for run in runs if run["method"] == key]
            assert len(values) == method["runs"]
            assert statistics.interval(values)["value"] == pytest.approx(result["value"])


def test_the_game_shows_the_results_and_has_the_networks_of_the_study(published):
    card = json.loads(publish.REPORT_CARD.read_text(encoding="utf-8"))
    assert [{k: v for k, v in p.items() if k != "network"} for p in card["pupils"]] == publish.report_card(
        read_plan(), published
    )["pupils"]
    for pupil in card["pupils"]:
        assert publish.fingerprint(publish.NETWORKS / f"{pupil['id']}.onnx") == pupil["network"], pupil["id"]
