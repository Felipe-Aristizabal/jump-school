from practice_study.logbook import NO_EXPLANATION, error, practice_entries

STEP = "[INFO] {0}. Step: {1}. Time Elapsed: {2} s. Mean Reward: {3}. Std of Reward: 0.3. Training."
CRASH = "Traceback (most recent call last):\n  File\n{0}\n"


def test_the_log_is_told_in_plain_words_and_repeated_lines_only_once():
    log = "\n".join(
        [
            "[study] started 2026-12-29T13:32:00",
            "[INFO] Connected to Unity environment with package version 4.1.0",
            "[INFO] Connected to Unity environment with package version 4.1.0",
            STEP.format("Player", 450000, 240.0, 1.0),
            STEP.format("Player", 500000, 300.0, 2.6),
            r"[INFO] Exported C:\runs\one\Player\Player-499998.onnx",
            STEP.format("Player", 550000, 360.0, 0.2),
        ]
    )
    entries = practice_entries(log, "Player")
    assert [entry["time"] for entry in entries] == ["13:32", "13:32", "13:37", "13:38"]
    assert (
        entries[2]["text"] == "0.5 million steps, mean reward 2.60. Most pupils reach the exit. This network is saved."
    )
    assert entries[3]["text"] == "0.55 million steps, mean reward 0.20. Few pupils reach the exit."


def test_the_teams_of_the_opponent_are_told_apart():
    log = "\n".join([STEP.format("Antagonist", 50000, 9, 0.2), STEP.format("Mastermind", 2000, 9, 0.5)])
    texts = [entry["text"] for entry in practice_entries(log, "Protagonist")]
    assert texts[0].startswith("The rival team: 0.05 million steps")
    assert texts[1].startswith("The network that changes the levels: mean reward 0.50")


def test_an_error_is_explained_until_the_practice_goes_on():
    log = "[study] started 2026-12-29T13:32:00\n" + CRASH.format("MemoryError: Unable to allocate 2 GiB")
    assert error(log)["text"] == "The computer had no free memory left."
    assert error(CRASH.format("ValueError: something new"))["text"] == NO_EXPLANATION
    assert error(log + "[study] continued 2026-12-29T15:00:00\n") is None
