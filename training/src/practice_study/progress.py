"""A small local page that shows how far the study is. It only reads files and never touches the training."""

import json
import re
import statistics
import time
import webbrowser
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

from practice_study import logbook
from practice_study.episodes import success
from practice_study.places import RUNS
from practice_study.plan import Plan, Run, read_plan

ADDRESS = ("127.0.0.1", 8748)
PAGE = Path(__file__).with_name("progress.html")
STEP = re.compile(r"\. Step: (\d+)\. Time Elapsed: ([\d.]+) s\.(?: Mean Reward: (-?\d+\.\d+))?")
STARTED = re.compile(r"^\[study\] (?:started|continued) (\S+)", re.MULTILINE)


def state(plan: Plan) -> dict:
    status = _read(RUNS / "status.json") or {"state": "stopped", "process": 0, "now": {}, "failed": []}
    if status["state"] == "running" and not _alive(status["process"]):
        status["state"] = "stopped"
    main = next(test.key for test in plan.tests.values() if test.main)
    runs, durations = {}, []
    for run in plan.runs():
        result = _read(RUNS / run.name / "result.json")
        entry = {"state": "waiting", "part": 0.0}
        if result:
            entry = {"state": "done", "part": 1.0, "success": success(result["episodes"][main])}
            if minutes := _minutes(run):
                durations.append(minutes)
        elif (RUNS / run.name / "train.log").exists():
            curve = _curve(run)
            entry = {"state": "paused", "part": min(1.0, curve[-1][0] / plan.steps) if curve else 0.0, "curve": curve}
            if run.name in status["now"] and status["state"] == "running":
                entry["state"] = status["now"][run.name]["stage"]
        runs[run.name] = entry
    return {
        "state": status["state"],
        "problems": _problems(plan, status),
        "question": plan.question,
        "steps": plan.steps,
        "seeds": plan.seeds,
        "methods": [{"key": m.key, "title": m.title, "idea": m.idea} for m in plan.methods.values()],
        "runs": runs,
        "end": _expected_end(plan, runs, durations) if status["state"] == "running" else None,
    }


def explained_log(plan: Plan, name: str) -> dict:
    """What happened in a run, the newest first: the time, plain words and the line of the log."""
    run = next((run for run in plan.runs() if run.name == name), None)
    folder = RUNS / name
    if run is None or not (folder / "train.log").exists():
        return {"entries": [], "files": []}
    entries = logbook.practice_entries(_text(folder / "train.log"), run.method.tested_behavior)
    if trained := _read(folder / "trained.json"):
        text = "The practice is finished. The last saved network now has to play the test levels."
        entries.append({"time": trained["finished"][11:16], "text": text, "line": "trained.json"})
    main = next(test for test in plan.tests.values() if test.main)
    if result := _read(folder / "result.json"):
        share = round(100 * success(result["episodes"][main.key]))
        text = f"The tests are finished. {share} of 100 tries reached the exit of a level that was never practised."
        entries.append({"time": result["finished"][11:16], "text": text, "line": "result.json"})
    elif problem := logbook.error(_text(folder / "test.log")):
        text = f"The tests stopped with an error. {problem['text']}"
        entries.append({"time": "", "text": text, "line": problem["line"]})
    files = [str(file) for file in (folder / "train.log", folder / "test.log") if file.exists()]
    return {"entries": entries[::-1], "files": files}


def _failed(status: dict) -> list[str]:
    """The runs that failed and still have no result."""
    names = [message.split(":")[0] for message in status["failed"]]
    return [name for name in names if not (RUNS / name / "result.json").exists() and name not in status["now"]]


def _problems(plan: Plan, status: dict) -> list[dict]:
    """The failed runs in three sentences: what stopped, why, and what happens now. Equal ones are told once."""
    groups: dict[tuple, list[str]] = {}
    for name in _failed(status):
        trained = (RUNS / name / "trained.json").exists()
        found = logbook.error(_text(RUNS / name / ("test.log" if trained else "train.log")))
        stopped = "The practice is finished and saved, but the tests stopped." if trained else "The practice stopped."
        why = found["text"] if found else "The newest log shows no error. The tests may be running again right now."
        repeats = "only the tests, not the practice" if trained else "the practice from the last saved network"
        groups.setdefault((stopped, why, repeats), []).append(name)
    return [
        {"runs": runs, "stopped": stopped, "why": why, "next": f"The next start of the study repeats {repeats}."}
        for (stopped, why, repeats), runs in groups.items()
    ]


def _expected_end(plan: Plan, runs: dict, durations: list[float]) -> float | None:
    """The time in seconds since 1970, or nothing while there is too little to calculate with."""
    speeds = []
    for run in plan.runs():
        entry = runs[run.name]
        if entry["state"] == "practice" and entry["curve"]:
            first, last = entry["curve"][0], entry["curve"][-1]
            if last[1] > first[1]:
                speeds.append((last[0] - first[0]) / (last[1] - first[1]))
    if durations:
        minutes = statistics.mean(durations)
    elif speeds:
        minutes = plan.steps / statistics.mean(speeds) / 60 + 5
    else:
        return None
    busy = max(1, sum(entry["state"] in ("practice", "test") for entry in runs.values()))
    left = sum(1 - entry["part"] for entry in runs.values())
    return time.time() + left * minutes * 60 / busy


def _minutes(run: Run) -> float | None:
    """The minutes of a run that was never interrupted."""
    starts = STARTED.findall(_text(RUNS / run.name / "train.log"))
    if len(starts) != 1:
        return None
    begin = time.mktime(time.strptime(starts[0], "%Y-%m-%dT%H:%M:%S"))
    return ((RUNS / run.name / "result.json").stat().st_mtime - begin) / 60


def _curve(run: Run) -> list[list[float]]:
    """Steps, seconds and mean reward from the log of the trainer."""
    text = _text(RUNS / run.name / "train.log")
    lines = [line for line in text.splitlines() if f" {run.method.tested_behavior}. Step:" in line]
    found = [STEP.search(line) for line in lines]
    return [[int(m[1]), float(m[2]), float(m[3])] for m in found if m and m[3]]


def _text(file: Path) -> str:
    return file.read_text(encoding="utf-8", errors="replace") if file.exists() else ""


def _read(file: Path):
    try:
        return json.loads(file.read_text(encoding="utf-8"))
    except (OSError, ValueError):
        return None


def _alive(process: int) -> bool:
    import win32api
    import win32con
    import win32process

    try:
        handle = win32api.OpenProcess(win32con.PROCESS_QUERY_LIMITED_INFORMATION, False, process)
    except win32api.error:
        return False
    return win32process.GetExitCodeProcess(handle) == win32con.STILL_ACTIVE


class Window(BaseHTTPRequestHandler):
    plan = read_plan()

    def do_GET(self):
        if self.path == "/state":
            kind, body = "application/json", json.dumps(state(self.plan)).encode()
        elif self.path.startswith("/log/"):
            kind, body = "application/json", json.dumps(explained_log(self.plan, self.path[5:])).encode()
        elif self.path == "/":
            kind, body = "text/html; charset=utf-8", PAGE.read_bytes()
        else:
            self.send_error(404)
            return
        self.send_response(200)
        self.send_header("Content-Type", kind)
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def log_message(self, *_):
        pass


def serve(open_browser: bool = True) -> int:
    server = ThreadingHTTPServer(ADDRESS, Window)
    address = f"http://{ADDRESS[0]}:{ADDRESS[1]}"
    print(f"The progress page is at {address}. Close it with Ctrl+C.")
    if open_browser:
        webbrowser.open(address)
    server.serve_forever()
    return 0
