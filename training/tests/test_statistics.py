import numpy as np
import pytest

from practice_study.statistics import chance_to_be_better, hardest_levels, interval, verdict


def episode(level, finished):
    return [level, finished, 16 - finished, 0, 10.0]


def test_the_interval_holds_the_value():
    result = interval([0.2, 0.4, 0.5, 0.6, 0.8])
    assert result["low"] < result["value"] < result["high"]
    assert result["value"] == pytest.approx(0.5, abs=0.02)


def test_one_extreme_run_does_not_move_the_interquartile_mean():
    normal = [0.50, 0.51, 0.52, 0.53, 0.54, 0.55, 0.56, 0.57]
    assert interval([*normal[:-1], 0.0])["value"] == pytest.approx(interval(normal)["value"], abs=0.02)


def test_a_clear_difference_is_found():
    rng = np.random.default_rng(1)
    low, high = rng.normal(0.4, 0.03, 10), rng.normal(0.7, 0.03, 10)
    assert verdict(chance_to_be_better(high, low)) == "better"
    assert verdict(chance_to_be_better(low, high)) == "worse"


def test_the_same_numbers_are_no_difference():
    values = np.random.default_rng(1).normal(0.5, 0.05, 10)
    chance = chance_to_be_better(values, values)
    assert chance["value"] == pytest.approx(0.5)
    assert verdict(chance) == "no clear difference"


def test_the_hardest_levels_are_chosen_and_measured_with_different_attempts():
    first = [episode(f"gen:{n}", n) for n in range(10)]
    second = [episode(f"gen:{n}", 16) for n in range(10)]
    assert hardest_levels(first + second, 0.1) == 1.0


def test_luck_alone_gives_no_hard_levels():
    rng = np.random.default_rng(1)
    episodes = [episode(f"gen:{n}", int(rng.binomial(16, 0.5))) for _ in range(2) for n in range(2000)]
    assert hardest_levels(episodes, 0.1) == pytest.approx(0.5, abs=0.03)
