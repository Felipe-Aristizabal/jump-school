"""Says in plain words what the logs of a run mean, for the progress page."""

import re
from dataclasses import asdict, dataclass
from datetime import datetime, timedelta

SHOWN_EVERY = 500_000  # steps; the log has a line for every 50,000

STEP = re.compile(
    r"\] (?P<network>\w+)\. Step: (?P<step>\d+)\. Time Elapsed: (?P<seconds>[\d.]+) s\."
    r"(?: Mean Reward: (?P<reward>-?[\d.]+)\.)?"
)
EXPORTED = re.compile(r"Exported .*-(\d+)\.onnx")
LESSON = re.compile(r"Parameter 'difficulty' is in lesson .*value=([\d.]+)")

# Measured in the practice of four runs: of the episodes with this mean reward, about so many pupils reached the exit.
REWARD_IN_WORDS = [
    (0.75, "Few pupils reach the exit."),
    (1.5, "Some pupils reach the exit."),
    (2.25, "About half of the pupils reach the exit."),
    (2.75, "Most pupils reach the exit."),
    (float("inf"), "Nearly all pupils reach the exit."),
]
TEAMS = {
    "Antagonist": "The rival team",
    "Mastermind": "The network that changes the levels",
}
SIMPLE_LINES = [
    ("Connected to Unity environment", "A game window is open and connected to the trainer."),
    ("Hyperparameters for behavior name", "The trainer lists its settings and begins to teach."),
    (
        "pkg_resources is deprecated",
        "A note for the makers of ML-Agents: one part of Python will be removed later. It changes nothing here.",
    ),
]
ERRORS = [
    (r"(\d+) of (\d+) episodes", "The game did not play the number of levels that the test asks for."),
    ("UnityTimeOutException", "The game did not answer in time. The computer was too busy, or the game was stuck."),
    ("UnityWorkerInUseException|address already in use", "Another program already uses the connection to the game."),
    ("shut down with return code", "The game closed by itself."),
    ("MemoryError|paging file|not enough memory", "The computer had no free memory left."),
    ("No space left|not enough space", "The disk is full."),
    ("PermissionError", "Another program was using a file that the study needs."),
    ("FileNotFoundError|No such file", "A file that the study needs is missing."),
]
NO_EXPLANATION = "This error has no explanation here yet. The original line is the best hint."


@dataclass
class Entry:
    time: str  # hours and minutes, or empty when the log does not say it
    text: str
    line: str  # the words of the log itself


def practice_entries(log: str, tested_network: str) -> list[dict]:
    """The log of the trainer from the first line to the last, with repeated lines told once."""
    entries: list[Entry] = []
    start = now = None
    saved = {int(step) for step in EXPORTED.findall(log)}
    lines = log.splitlines()
    last = {m["network"]: number for number, line in enumerate(lines) if (m := STEP.search(line))}
    for number, line in enumerate(lines):
        if match := re.match(r"\[study\] (started|continued) (\S+)", line):
            start = now = datetime.fromisoformat(match[2])
            text = (
                "The practice starts." if match[1] == "started" else "The practice goes on from the last saved network."
            )
        elif match := STEP.search(line):
            if start:
                now = start + timedelta(seconds=float(match["seconds"]))
            step = int(match["step"])
            if number != last[match["network"]] and (match["network"] != tested_network or step % SHOWN_EVERY):
                continue
            text = _step(match, match["network"] == tested_network, any(abs(step - s) < 5000 for s in saved))
        elif match := LESSON.search(line):
            text = f"The levels now have difficulty {float(match[1]):.1f}. 0 is the easiest and 1 the hardest."
        else:
            text = next((words for sign, words in SIMPLE_LINES if sign in line), None)
        if text:
            entries.append(Entry(f"{now:%H:%M}" if now else "", text, line.strip()))
    if found := error(log):
        entries.append(Entry("", f"The program stopped with an error. {found['text']}", found["line"]))
    return [asdict(entry) for entry in _told_once(entries)]


def _step(match: re.Match, tested: bool, saved: bool) -> str:
    done = f"{int(match['step']) / 1e6:.2f}".rstrip("0").rstrip(".")
    if match["reward"] is None:
        return f"{done} million steps. No level has ended since the last line."
    reward = float(match["reward"])
    if match["network"] == "Mastermind":
        meaning = "More means that the best rival beats the tested team by more."
        return f"{TEAMS['Mastermind']}: mean reward {reward:.2f}. {meaning}"
    words = next(words for limit, words in REWARD_IN_WORDS if reward < limit)
    who = "" if tested else f"{TEAMS.get(match['network'], match['network'])}: "
    return f"{who}{done} million steps, mean reward {reward:.2f}. {words}{' This network is saved.' if saved else ''}"


def _told_once(entries: list[Entry]) -> list[Entry]:
    """Every game window and every helper program writes the same lines."""
    seen, kept = set(), []
    for entry in entries:
        fixed = entry.text in {words for _, words in SIMPLE_LINES}
        if not (fixed and entry.text in seen):
            kept.append(entry)
        seen.add(entry.text)
    return kept


def error(log: str) -> dict | None:
    """What went wrong, from the last line of an error that ended a program. An error before a new start is over."""
    since_start = log.rsplit("[study] ", 1)[-1]
    if "Traceback (most recent call last)" not in since_start:
        return None
    line = since_start.strip().splitlines()[-1].strip()
    return {"line": line, "text": next((words for sign, words in ERRORS if re.search(sign, line)), NO_EXPLANATION)}
