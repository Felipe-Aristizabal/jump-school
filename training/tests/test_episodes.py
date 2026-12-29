import pytest

from practice_study.episodes import asked_for, read_episodes, success

LINE = '[episode] {{"Episode":{0},"Level":"Level_05","Finished":0,"Dead":{1},"TimedOut":0,"Duration":0.8}}'


def test_an_episode_that_ends_while_the_game_closes_does_not_count(tmp_path):
    log = tmp_path / "Player-0.log"
    log.write_text("\n".join(["Loading", *(LINE.format(n, n + 1) for n in range(6)), "[perf] done"]), encoding="utf-8")
    played = read_episodes(log)
    assert len(played) == 6
    assert [episode[2] for episode in asked_for(played, 5)] == [1, 2, 3, 4, 5]
    assert success(asked_for(played, 5)) == 0


def test_a_test_with_missing_episodes_is_no_result():
    with pytest.raises(RuntimeError, match="only 4 of 5"):
        asked_for([["Level_05", 1, 0, 0, 1.0]] * 4, 5)
