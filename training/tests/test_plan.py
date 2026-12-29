import re
from itertools import combinations

from practice_study.places import GAME
from practice_study.plan import read_plan

PLAN = read_plan()
TEST_LEVELS_START = 1_000_000


def test_every_method_gets_the_same_steps_and_network():
    configs = [PLAN.trainer_config(run, "session.json", "game.exe") for run in PLAN.runs(seeds=[1])]
    learners = [
        c["behaviors"][run.method.tested_behavior] for c, run in zip(configs, PLAN.runs(seeds=[1]), strict=True)
    ]
    assert all(learner == learners[0] for learner in learners)
    assert learners[0]["max_steps"] == PLAN.steps


def test_a_study_that_stops_early_has_every_method_equally_often():
    first = PLAN.runs()[: 3 * len(PLAN.methods)]
    counts = {key: sum(run.method.key == key for run in first) for key in PLAN.methods}
    assert set(counts.values()) == {3}


def test_no_practice_level_is_a_test_level():
    for run in PLAN.runs():
        session = PLAN.practice_session(run)
        last = session["LevelSeedBase"] + (session["LevelCount"] or TEST_LEVELS_START) - 1
        assert last < TEST_LEVELS_START, run.name
    for name, session in PLAN.test_sessions().items():
        if session["Levels"] == 1:
            assert session["LevelSeedBase"] >= TEST_LEVELS_START, name


def test_fixed_sets_of_two_runs_share_no_level():
    for method in ("one_level", "few_levels"):
        sets = []
        for run in PLAN.runs(methods=[method]):
            session = PLAN.practice_session(run)
            sets.append(set(range(session["LevelSeedBase"], session["LevelSeedBase"] + session["LevelCount"])))
        assert all(not a & b for a, b in combinations(sets, 2))


def test_every_test_level_is_played_equally_often():
    for name, session in PLAN.test_sessions().items():
        if session["Levels"] == 1:
            assert session["MaxEpisodes"] % session["LevelCount"] == 0, name


def test_there_is_exactly_one_main_measure():
    assert sum(test.main for test in PLAN.tests.values()) == 1
    assert PLAN.baseline in PLAN.methods


def test_the_game_knows_every_setting():
    source = (GAME / "Assets/_JumpSchool/Scripts/Model/Sessions/SessionSettings.cs").read_text(encoding="utf-8")
    fields = set(re.findall(r"^\s+public (?!static|const)\S+ (\w+)(?: = [^;]+)?;", source, re.MULTILINE))
    for run in PLAN.runs(seeds=[1]):
        assert set(PLAN.practice_session(run)) <= fields, run.name
    for name, session in PLAN.test_sessions().items():
        assert set(session) <= fields, name


def test_rising_difficulty_ends_at_the_normal_difficulty_after_half_of_the_training():
    run = next(run for run in PLAN.runs() if run.method.difficulty_steps)
    lessons = PLAN.trainer_config(run, "s", "g")["environment_parameters"]["difficulty"]["curriculum"]
    values = [lesson["value"] for lesson in lessons]
    assert values == sorted(values) and values[-1] == PLAN.practice["Difficulty"]
    assert lessons[-2]["completion_criteria"]["threshold"] == 0.5
