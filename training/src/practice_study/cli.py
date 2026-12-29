"""The command `uv run study`."""

import argparse

from practice_study.places import STOP_FILE


def main() -> int:
    parser = argparse.ArgumentParser(prog="study", description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)

    game_tests = commands.add_parser("test-game", help="run the tests of the Unity project")
    game_tests.add_argument("--only", default="", help="a filter for the names of the tests")
    commands.add_parser("build", help="build the game").add_argument("target", choices=["training", "windows", "web"])

    start = commands.add_parser("start", help="start the study, or continue it")
    start.add_argument("--methods", nargs="*", help="only these methods")
    start.add_argument("--seeds", nargs="*", type=int, help="only these seeds")
    start.add_argument("--steps", type=int, help="shorter runs, only to try something out")
    start.add_argument("--parallel", type=int, help="runs at the same time")
    commands.add_parser("stop", help="save everything and stop. `start` continues it")
    commands.add_parser("progress", help="open a page that shows how far the study is")

    evaluate = commands.add_parser("evaluate", help="test one trained run")
    evaluate.add_argument("run")
    evaluate.add_argument("--slot", type=int, default=0)
    commands.add_parser("reference", help="play the tests with the hand-written bot, for comparison")
    commands.add_parser("report", help="calculate the results and update the figures and the README")
    commands.add_parser("publish", help="bring the networks and the report card into the game")
    chosen = parser.parse_args()
    return COMMANDS[chosen.command](chosen)


def _test_game(chosen) -> int:
    from practice_study import unity

    return max(unity.test(platform, chosen.only) for platform in ("EditMode", "PlayMode"))


def _build(chosen) -> int:
    from practice_study import unity

    return unity.build(chosen.target)


def _start(chosen) -> int:
    from dataclasses import replace

    from practice_study.plan import read_plan
    from practice_study.runner import PARALLEL_RUNS, Study

    plan = read_plan()
    if chosen.steps:
        plan = replace(plan, steps=chosen.steps)
    return Study(plan, chosen.parallel or PARALLEL_RUNS).work(plan.runs(chosen.methods, chosen.seeds))


def _stop(_) -> int:
    STOP_FILE.write_text("stop", encoding="utf-8")
    print("The study saves its networks and stops. This takes a few seconds.")
    return 0


def _progress(_) -> int:
    from practice_study.progress import serve

    return serve()


def _evaluate(chosen) -> int:
    from practice_study.evaluate import evaluate
    from practice_study.plan import read_plan

    plan = read_plan()
    run = next(run for run in plan.runs() if run.name == chosen.run)
    evaluate(plan, run, chosen.slot)
    return 0


def _reference(_) -> int:
    from practice_study.reference import write

    return write()


def _report(_) -> int:
    from practice_study.report import write

    return write()


def _publish(_) -> int:
    from practice_study.publish import publish

    return publish()


COMMANDS = {
    "test-game": _test_game,
    "build": _build,
    "start": _start,
    "stop": _stop,
    "progress": _progress,
    "evaluate": _evaluate,
    "reference": _reference,
    "report": _report,
    "publish": _publish,
}
