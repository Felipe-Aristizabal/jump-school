"""Tests one trained run on every test of the plan and writes result.json into its folder."""

import hashlib
import json
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path

from practice_study.places import PLAYER, RUNS
from practice_study.plan import Plan, Run
from practice_study.play import play
from practice_study.runner import checkpoints, stamp

TESTS_AT_ONCE = 3  # as many game windows as the run used for practice


def evaluate(plan: Plan, run: Run, slot: int = 0) -> dict:
    saved = checkpoints(run)
    final = saved[max(saved)]
    sessions = plan.test_sessions()
    curve = sessions.pop("curve")
    jobs = {name: (final, session) for name, session in sessions.items()}
    for step in plan.curve_steps:
        jobs[f"curve-{step}"] = (saved[min(saved, key=lambda s: abs(s - step))], curve)

    first_worker = slot * 20
    with ProcessPoolExecutor(TESTS_AT_ONCE) as pool:
        games = {
            name: pool.submit(play, network, session, first_worker + number)
            for number, (name, (network, session)) in enumerate(jobs.items())
        }
        episodes = {name: game.result() for name, game in games.items()}
    result = {
        "run": run.name,
        "method": run.method.key,
        "seed": run.seed,
        "steps": max(saved),
        "network": hashlib.sha1(final.read_bytes()).hexdigest()[:12],
        "game": game_version(),
        "finished": stamp(),
        "episodes": episodes,
    }
    (RUNS / run.name / "result.json").write_text(json.dumps(result), encoding="utf-8")
    return result


def game_version(player: Path = PLAYER) -> str:
    """Changes whenever the code of the game changes, so that results of different games are never mixed."""
    libraries = sorted((player.parent / f"{player.stem}_Data" / "Managed").glob("JumpSchool.*.dll"))
    return hashlib.sha1(b"".join(f.read_bytes() for f in libraries)).hexdigest()[:12]
