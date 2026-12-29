import json
from dataclasses import replace

import pytest

from practice_study import progress
from practice_study.plan import read_plan

LOG = """[study] started 2026-12-29T13:17:44
[INFO] {name}. Step: 1000000. Time Elapsed: 100.0 s. Mean Reward: -0.022. Std of Reward: 0.344. Training.
[INFO] {name}. Step: 1500000. Time Elapsed: 150.5 s. No episode was completed since last summary. Training.
[INFO] {name}. Step: 2000000. Time Elapsed: 200.0 s. Mean Reward: 1.500. Std of Reward: 0.344. Training.
"""


@pytest.fixture
def study(tmp_path, monkeypatch):
    monkeypatch.setattr(progress, "RUNS", tmp_path)
    monkeypatch.setattr(progress, "_alive", lambda process: process == 1)

    def write(run, file, text):
        (tmp_path / run).mkdir(exist_ok=True)
        (tmp_path / run / file).write_text(text, encoding="utf-8")

    write("opponent-01", "train.log", LOG.format(name="Protagonist") + LOG.format(name="Mastermind"))
    write("random_levels-01", "train.log", LOG.format(name="Player"))
    write("random_levels-01", "result.json", json.dumps({"episodes": {"unseen": [["gen:1", 8, 8, 0, 5.0]]}}))
    now = {"opponent-01": {"stage": "practice", "since": 0}}
    write("", "status.json", json.dumps({"state": "running", "process": 1, "now": now, "failed": []}))
    return replace(read_plan(), seeds=(1,))


def test_the_curve_shows_only_the_tested_network(study):
    running = progress.state(study)["runs"]["opponent-01"]
    assert running == {"state": "practice", "part": 0.4, "curve": [[1e6, 100.0, -0.022], [2e6, 200.0, 1.5]]}


def test_a_finished_run_shows_its_success(study):
    assert progress.state(study)["runs"]["random_levels-01"] == {"state": "done", "part": 1.0, "success": 0.5}
    assert progress.state(study)["runs"]["one_level-01"]["state"] == "waiting"


def test_a_study_whose_program_is_gone_has_stopped(study, monkeypatch):
    assert progress.state(study)["end"] > 0
    monkeypatch.setattr(progress, "_alive", lambda _: False)
    state = progress.state(study)
    assert (state["state"], state["end"], state["runs"]["opponent-01"]["state"]) == ("stopped", None, "paused")


@pytest.fixture
def failed(study):
    folder = progress.RUNS / "one_level-01"
    folder.mkdir()
    (folder / "train.log").write_text(LOG.format(name="Player"), encoding="utf-8")
    (folder / "trained.json").write_text('{"finished": "2026-12-29T14:12:00"}', encoding="utf-8")
    error = "Traceback (most recent call last):\n  File\nRuntimeError: only 4 of 5 episodes were played"
    (folder / "test.log").write_text(error, encoding="utf-8")
    failed = {"state": "running", "process": 1, "now": {}, "failed": ["one_level-01: the tests ended with code 1"]}
    (progress.RUNS / "status.json").write_text(json.dumps(failed), encoding="utf-8")
    return folder


def test_a_problem_is_explained_until_the_run_has_a_result(study, failed):
    (problem,) = progress.state(study)["problems"]
    assert problem["runs"] == ["one_level-01"]
    assert "did not play the number of levels" in problem["why"]
    assert "only the tests" in problem["next"]
    newest = progress.explained_log(study, "one_level-01")["entries"][0]
    assert newest["line"] == "RuntimeError: only 4 of 5 episodes were played"
    result = {"finished": "2026-12-29T14:30:00", "episodes": {"unseen": [["gen:1", 4, 12, 0, 5.0]]}}
    (failed / "result.json").write_text(json.dumps(result), encoding="utf-8")
    assert progress.state(study)["problems"] == []
    newest = progress.explained_log(study, "one_level-01")["entries"][0]
    assert (newest["time"], "25 of 100 tries" in newest["text"]) == ("14:30", True)


def test_a_run_without_a_log_has_nothing_to_explain(study):
    assert progress.explained_log(study, "one_level-01") == {"entries": [], "files": []}
    assert progress.explained_log(study, "../secret")["files"] == []
