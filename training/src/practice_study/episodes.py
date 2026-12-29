"""One episode is one level, played by a group of agents until each has reached the exit, died or run out of time."""

import json
import re
from pathlib import Path


def read_episodes(log: Path) -> list[list]:
    """The episodes in a log: level, agents at the exit, agents that died, agents without time left, seconds."""
    text = log.read_text(encoding="utf-8", errors="replace")
    lines = [json.loads(line) for line in re.findall(r"^\[episode\] (\{.*\})$", text, re.MULTILINE)]
    return [[e["Level"], e["Finished"], e["Dead"], e["TimedOut"], round(e["Duration"], 2)] for e in lines]


def asked_for(episodes: list[list], number: int) -> list[list]:
    """The episodes of a test. The game needs a moment to close, and a pupil that dies at once plays on in that time."""
    if len(episodes) < number:
        raise RuntimeError(f"only {len(episodes)} of {number} episodes were played")
    return episodes[:number]


def success(episodes: list[list]) -> float:
    """The share of all attempts that reached the exit."""
    return sum(e[1] for e in episodes) / sum(e[1] + e[2] + e[3] for e in episodes)
