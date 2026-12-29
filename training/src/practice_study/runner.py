"""Works through the runs of the study: practice first, then the tests. It can be stopped and continued at any time."""

import json
import os
import subprocess
import sys
import threading
import time
from concurrent.futures import ThreadPoolExecutor
from datetime import datetime
from pathlib import Path

import yaml

from practice_study.places import PLAYER, RUNS, STOP_FILE
from practice_study.plan import Plan, Run

PARALLEL_RUNS = 8  # on a laptop with 16 cores they learn half as much again per hour as 4, and it stays usable
FIRST_PORT = 6005
STATUS = RUNS / "status.json"


class Study:
    def __init__(self, plan: Plan, parallel: int = PARALLEL_RUNS):
        self.plan = plan
        self.parallel = parallel
        self.now: dict[str, dict] = {}
        self.failed: list[str] = []
        self.lock = threading.Lock()

    def work(self, runs: list[Run]) -> int:
        RUNS.mkdir(parents=True, exist_ok=True)
        STOP_FILE.unlink(missing_ok=True)
        keep_awake_and_leave_no_orphans()
        waiting = [run for run in runs if not is_finished(run)]
        self._write_status("running")
        with ThreadPoolExecutor(self.parallel) as slots:
            for slot, group in enumerate(self._start_order(waiting)):
                slots.submit(self._slot, slot, group)
        stopped = STOP_FILE.exists()
        self._write_status("stopped" if stopped else "failed" if self.failed else "finished")
        return 1 if self.failed else 0

    def _start_order(self, waiting):
        """Runs with an opponent take twice as long. They start two rounds earlier, so that none is alone at the end."""
        queue = iter(sorted(waiting, key=lambda run: run.seed - 2 * (run.method.tested_behavior != "Player")))
        return [queue] * self.parallel  # every slot takes the next run from the same queue

    def _slot(self, slot: int, queue):
        while not STOP_FILE.exists():
            with self.lock:
                run = next(queue, None)
            if run is None:
                return
            try:
                self._one(slot, run)
            except Exception as error:  # one broken run must not end the others
                with self.lock:
                    self.failed.append(f"{run.name}: {error}")
            finally:
                with self.lock:
                    self.now.pop(run.name, None)
                self._write_status("running")

    def _one(self, slot: int, run: Run) -> None:
        folder = RUNS / run.name
        if not is_trained(run):
            self._announce(run, "practice")
            code = train(self.plan, run, port=FIRST_PORT + 20 * slot)
            if STOP_FILE.exists() and not reached_the_end(self.plan, run):
                return
            if code or not reached_the_end(self.plan, run):
                raise RuntimeError(f"the trainer ended with code {code}, see {folder / 'train.log'}")
            (folder / "trained.json").write_text(json.dumps({"finished": stamp()}), encoding="utf-8")
        if STOP_FILE.exists():
            return
        self._announce(run, "test")
        with open(folder / "test.log", "w", encoding="utf-8") as log:
            command = [sys.executable, "-m", "practice_study", "evaluate", run.name, "--slot", str(slot)]
            tests = subprocess.Popen(command, stdout=log, stderr=subprocess.STDOUT, creationflags=quiet())
            while (code := tests.poll()) is None:
                if STOP_FILE.exists():  # they are short and start again from the beginning
                    tests.kill()
                    return
                time.sleep(1)
        if code:
            raise RuntimeError(f"the tests ended with code {code}, see {folder / 'test.log'}")

    def _announce(self, run: Run, stage: str) -> None:
        with self.lock:
            self.now[run.name] = {"stage": stage, "since": time.time()}
        self._write_status("running")

    def _write_status(self, state: str) -> None:
        with self.lock:
            text = json.dumps(
                {"state": state, "process": os.getpid(), "now": self.now, "failed": self.failed}, indent=1
            )
            fresh = STATUS.with_suffix(".new")
            fresh.write_text(text, encoding="utf-8")
            fresh.replace(STATUS)


def train(plan: Plan, run: Run, port: int, player: Path = PLAYER) -> int:
    """One training from its last saved network, or from the start."""
    folder = RUNS / run.name
    inputs = RUNS / "inputs"
    inputs.mkdir(exist_ok=True)
    session = inputs / f"{run.name}.json"
    session.write_text(json.dumps(plan.practice_session(run), indent=1), encoding="utf-8")
    config = inputs / f"{run.name}.yaml"
    config.write_text(yaml.safe_dump(plan.trainer_config(run, session, player), sort_keys=False), encoding="utf-8")
    resume = (folder / run.method.tested_behavior / "checkpoint.pt").exists()
    command = [
        sys.executable, "-m", "practice_study.learn", str(config), "--run-id", run.name, "--seed", str(run.seed),
        "--results-dir", str(RUNS), "--base-port", str(port), "--resume" if resume else "--force",
    ]  # fmt: skip
    folder.mkdir(exist_ok=True)
    environment = {
        **os.environ,
        "STUDY_STOP_FILE": str(STOP_FILE),
        "STUDY_TESTED_NETWORK": run.method.tested_behavior,
        "PYTHONUNBUFFERED": "1",
        "OMP_NUM_THREADS": "2",
    }
    with open(folder / "train.log", "a", encoding="utf-8") as log:
        log.write(f"[study] {'continued' if resume else 'started'} {stamp()}\n")
        log.flush()
        return subprocess.run(
            command, stdout=log, stderr=subprocess.STDOUT, env=environment, creationflags=quiet()
        ).returncode


def checkpoints(run: Run, behavior: str = "") -> dict[int, Path]:
    """The saved networks of a run by the number of steps: of the agents that are tested, or of another behavior."""
    name = behavior or run.method.tested_behavior
    return {int(f.stem.rsplit("-", 1)[1]): f for f in (RUNS / run.name / name).glob(f"{name}-*.pt")}


def reached_the_end(plan: Plan, run: Run) -> bool:
    return max(checkpoints(run), default=0) >= plan.steps


def is_trained(run: Run) -> bool:
    return (RUNS / run.name / "trained.json").exists()


def is_finished(run: Run) -> bool:
    return (RUNS / run.name / "result.json").exists()


def stamp() -> str:
    return datetime.now().isoformat(timespec="seconds")


def quiet() -> int:
    """Lower priority than the programs of the person at the computer, and no window."""
    return subprocess.BELOW_NORMAL_PRIORITY_CLASS | subprocess.CREATE_NO_WINDOW if os.name == "nt" else 0


def keep_awake_and_leave_no_orphans() -> None:
    """The computer does not fall asleep while the study runs, and all game windows end together with this process."""
    if os.name != "nt":
        return
    import ctypes

    import win32api
    import win32job

    continuous, system_required = 0x80000000, 0x00000001
    ctypes.windll.kernel32.SetThreadExecutionState(continuous | system_required)
    job = win32job.CreateJobObject(None, "")
    limits = win32job.QueryInformationJobObject(job, win32job.JobObjectExtendedLimitInformation)
    limits["BasicLimitInformation"]["LimitFlags"] = win32job.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
    win32job.SetInformationJobObject(job, win32job.JobObjectExtendedLimitInformation, limits)
    win32job.AssignProcessToJobObject(job, win32api.GetCurrentProcess())
    keep_awake_and_leave_no_orphans.job = job  # the job ends when nothing refers to it any more
