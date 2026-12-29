"""Plays the tests with the hand-written bot. It does not learn, so its result shows how hard the tests are."""

import json
import subprocess
import tempfile
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

import numpy as np

from practice_study.episodes import read_episodes, success
from practice_study.places import PLAYER, RUNS
from practice_study.plan import read_plan
from practice_study.runner import quiet

SCRIPTED_BOT = 1  # BrainType.ScriptedFSM in the game


def write() -> int:
    plan = read_plan()
    sessions = {name: session for name, session in plan.test_sessions().items() if name != "curve"}
    with ThreadPoolExecutor(3) as pool:
        episodes = dict(zip(sessions, pool.map(play, sessions.values()), strict=True))
    result = {}
    for test in plan.tests.values():
        names = [test.key] if len(test.scenes) == 1 else [f"{test.key}-{scene}" for scene in test.scenes]
        result[test.key] = float(np.mean([success(episodes[name]) for name in names]))
    RUNS.mkdir(parents=True, exist_ok=True)
    (RUNS / "reference.json").write_text(json.dumps(result, indent=1), encoding="utf-8")
    print(result)
    return 0


def play(session: dict) -> list[list]:
    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as folder:
        file, log = Path(folder) / "session.json", Path(folder) / "game.log"
        file.write_text(json.dumps({**session, "PlayerBrain": SCRIPTED_BOT, "TimeScale": 20}), encoding="utf-8")
        command = [str(PLAYER), "-batchmode", "-nographics", "-logFile", str(log), "-session", str(file)]
        subprocess.run(command, check=True, creationflags=quiet(), timeout=1800)
        episodes = read_episodes(log)
    if len(episodes) != session["MaxEpisodes"]:
        raise RuntimeError(f"{len(episodes)} of {session['MaxEpisodes']} episodes")
    return episodes
