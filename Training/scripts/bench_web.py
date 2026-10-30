"""Web performance gate: frame time per game mode in the real web build (or, with --desktop, the Windows player).

    python Training/scripts/bench_web.py                                   # the 4 webperf_* sessions in system Edge
    python Training/scripts/bench_web.py Training/sessions/webperf_race.json
    python Training/scripts/bench_web.py --sweep 0,4,8,12,16               # also: Lab sessions, RL vs ScriptedFSM agents, for the per-agent cost
    python Training/scripts/bench_web.py --sweep 0,4,8,12,16 --no-default-sessions
    python Training/scripts/bench_web.py --desktop                         # same sessions in the windowed desktop player (Builds/Train)
    python Training/scripts/bench_web.py --both                            # web, then desktop, one results folder
    python Training/scripts/bench_web.py --selftest                        # no browser, no Unity: server, verdict and parsers

Needs Builds/Web (build.py --web). Serves it on 127.0.0.1 with POST /perf, opens `index.html?session=<json>` in a browser with a fresh
profile, waits for the PerfProbe's POST (ProbeSeconds + 65 s), kills the browser, and writes Training/results/webperf-<UTC>/:
<session>.json per run (desktop: <session>.desktop.json), summary.md (verdicts), and the generated sweep sessions. The browser window must be
visible and unobstructed (do not minimize it, do not cover it): a throttled run is marked INVALID, not slow.
Pass bar (architecture doc, section 5, judged on full-load frames): see `judge`.
"""
import argparse
import datetime
import functools
import http.server
import json
import pathlib
import platform
import queue
import re
import shutil
import statistics
import subprocess
import sys
import tempfile
import threading
import time
import urllib.error
import urllib.parse
import urllib.request

from _common import PLAYER, RESULTS, ROOT, WEB, git_state
from serve_web import Handler

SESSIONS = ROOT / "Training" / "sessions"
DEFAULT_SESSIONS = ["webperf_watch.json", "webperf_watch_gen.json", "webperf_race.json", "webperf_versus.json"]
EDGE = pathlib.Path(r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe")
BROWSER_FALLBACKS = [
    pathlib.Path(r"C:\Program Files\Microsoft\Edge\Application\msedge.exe"),
    pathlib.Path(r"C:\Program Files\Google\Chrome\Application\chrome.exe"),
    pathlib.Path(r"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe"),
]
BROWSER_FLAGS = [
    "--window-size=1280,720", "--window-position=0,0", "--no-first-run", "--no-default-browser-check",
    "--disable-background-timer-throttling", "--disable-renderer-backgrounding", "--disable-backgrounding-occluded-windows",
    "--disable-features=CalculateNativeWinOcclusion", "--autoplay-policy=no-user-gesture-required",
]
WARMUP_SECONDS = 5          # PerfProbe.WarmupSeconds: not counted in ProbeSeconds, but in the wait
WAIT_MARGIN_SECONDS = 60    # load + compile + slack on top of warm-up + ProbeSeconds
GAME_MODES = {0: "Lab", 1: "Race", 2: "Watch", 3: "Versus"}  # GameMode enum order (GameModes.cs)
DEFAULT_POLICY = "PlayerPolicy_TwoWay_v1"                      # SessionSettings.DefaultPolicy

# The pass bar (architecture doc section 5, decision 2). Judged on full-load frames.
MIN_FULL_FRAMES = 200  # about 3.3 s at 60 fps: in Race/Versus the agents resolve within ~5 s and the idle human keeps the episode open, so 250-270 is all a run can give
P95_FACTOR = 1.25           # p95 interval <= this x the refresh interval
BAR_MAX_HZ = 60.0           # the target is 60 fps: a 144 Hz display must not tighten the bar to 8.7 ms
MAX_OVER33 = 0.01
MIN_SIM_REAL = 0.98
CPU_PASS_MS = 8.0
CPU_WARN_MS = 16.0
MIN_FOCUS = 0.99
MAX_MEDIAN_MS = 100.0


# ---------------------------------------------------------------------------------------------- verdict

def refresh_for_bar(report) -> float:
    hz = float(report.get("refreshHz") or 0)
    return min(hz, BAR_MAX_HZ) if hz > 0 else BAR_MAX_HZ  # Unity on the web may report 0: assume 60


def judge(report, target="web", min_full=MIN_FULL_FRAMES):
    """(verdict, reasons) of one `[webperf]` report: PASS, WARN, FAIL or INVALID. INVALID means the run measured nothing trustworthy."""
    full = report.get("full") or {}
    allf = report.get("all") or {}
    invalid = []
    if target == "web" and float(report.get("focusShare", 0)) < MIN_FOCUS:  # a desktop window runs in the background (runInBackground is forced)
        invalid.append(f"focus {report.get('focusShare', 0):.2f} < {MIN_FOCUS} (window not focused or minimized)")
    median = max(float(allf.get("p50", 0)), float(full.get("p50", 0)))
    if median > MAX_MEDIAN_MS:
        invalid.append(f"median frame interval {median:.0f} ms > {MAX_MEDIAN_MS:.0f} ms (browser throttled)")
    if int(full.get("frames", 0)) < min_full:
        invalid.append(f"only {int(full.get('frames', 0))} full-load frames (< {min_full}); raise ProbeSeconds or shorten the episode")
    elif float(full.get("cpuP50", 0)) <= 0:
        invalid.append("no main-thread CPU time reported (cpuP50 = 0)")
    if invalid:
        return "INVALID", invalid

    limit = P95_FACTOR * 1000.0 / refresh_for_bar(report)
    fails = []
    if float(full["p95"]) > limit:
        fails.append(f"p95 {full['p95']:.1f} ms > {limit:.1f} ms")
    if float(full["over33Share"]) > MAX_OVER33:
        fails.append(f"{100 * full['over33Share']:.2f}% of frames over 33.3 ms (> {100 * MAX_OVER33:.0f}%)")
    sim = float(report.get("simRealFull", 0))
    if sim < MIN_SIM_REAL:
        fails.append(f"sim/real {sim:.3f} < {MIN_SIM_REAL} (slow motion)")
    cpu = float(full["cpuP50"])
    if fails or cpu > CPU_WARN_MS:
        if cpu > CPU_WARN_MS:
            fails.append(f"main-thread CPU p50 {cpu:.1f} ms > {CPU_WARN_MS:.0f} ms")
        return "FAIL", fails
    if cpu > CPU_PASS_MS:
        return "WARN", [f"main-thread CPU p50 {cpu:.1f} ms in {CPU_PASS_MS:.0f}-{CPU_WARN_MS:.0f} ms (no headroom for a slower machine)"]
    return "PASS", []


# ---------------------------------------------------------------------------------------------- sessions

def session_url(session: dict) -> str:
    return "index.html?session=" + urllib.parse.quote(json.dumps(session, separators=(",", ":")), safe="")


# Desktop `-session` files are raw (no presets), so the preset a `?session=` link would apply is written out. Mirrors GameModes.cs;
# --selftest compares the player counts with that file.
def _human_rules(s):
    s.update(HumanPlayer=True, HumanRespawns=True, StartCountdown=3, TimeScale=1)


def _preset_race(s):
    _human_rules(s)
    s.update(PlayerBrain=2, Policy=DEFAULT_POLICY, PlayerCount=5, Mastermind=0, EpisodeTimeLimit=90, MaxEpisodes=0)


def _preset_watch(s):
    s.update(HumanPlayer=False, HumanRespawns=False, StartCountdown=0, PlayerBrain=2, Policy=DEFAULT_POLICY, PlayerCount=8,
             Mastermind=0, EpisodeTimeLimit=20, MaxEpisodes=0, TimeScale=1)


def _preset_versus(s, difficulty):
    _human_rules(s)
    gadgets, telegraph = {0: (3, 1.5), 2: (8, 0.6)}.get(difficulty, (5, 1.0))
    s.update(Mastermind=2, PlayerBrain=2, Policy=DEFAULT_POLICY, AntagonistPolicy="AntagonistPolicy_v1", MastermindPolicy="MastermindPolicy_v1",
             PlayerCount=2, EpisodeTimeLimit=20, MastermindInterval=1.0, MaxEpisodes=0, MaxGadgets=gadgets, MastermindTelegraph=telegraph)


def expand_preset(session: dict) -> dict:
    """The session a `?session=` link means, as a raw `-session` file: the mode's preset, then the session's own fields on top."""
    mode = int(session.get("Mode", 0))
    out = {}
    if mode == 1:
        _preset_race(out)
    elif mode == 2:
        _preset_watch(out)
    elif mode == 3:
        _preset_versus(out, int(session.get("VersusDifficulty", 1)))
    out.update(session)
    return out


def sweep_sessions(counts, probe_seconds=45, limit=8):
    """Lab sessions with N agents on Level_01: RL (stored policy) and ScriptedFSM (no inference), no human, short episodes.
    The difference between the two lines is inference + ray sensors; the slope of the FSM line is physics + View per body."""
    out = []
    for n in counts:
        for kind, brain in (("rl", 2), ("fsm", 1)):
            if n == 0 and kind == "fsm":
                continue  # no agents: identical to the RL run
            name = f"sweep_00" if n == 0 else f"sweep_{kind}_{n:02d}"
            out.append((name, {
                "Mode": 0, "Level": "Level_01", "PlayerCount": n, "PlayerBrain": brain, "Policy": DEFAULT_POLICY,
                "HumanPlayer": False, "HumanRespawns": False, "StartCountdown": 0, "Mastermind": 0, "EpisodeTimeLimit": limit,
                "MaxEpisodes": 0, "TimeScale": 1, "Seed": 1, "ProbeSeconds": probe_seconds,
            }))
    return out


# ---------------------------------------------------------------------------------------------- web server

class PerfServer:
    """Serves WEB with serve_web.Handler plus `POST /perf` (the probe's JSON goes into `inbox`)."""

    def __init__(self, directory, port=0):
        self.inbox = queue.Queue()
        inbox = self.inbox

        class PerfHandler(Handler):
            def do_POST(self):
                if self.path.split("?")[0] != "/perf":
                    self.send_error(404)
                    return
                try:
                    body = self.rfile.read(int(self.headers.get("Content-Length", 0)))
                    data = json.loads(body.decode("utf-8"))
                    if not isinstance(data, dict):
                        raise ValueError("not an object")
                except Exception as e:  # noqa: BLE001: any bad body is a 400
                    self.send_error(400, str(e)[:100])
                    return
                inbox.put(data)
                self.send_response(204)
                self.end_headers()

            def log_message(self, *a):
                pass

        self.httpd = http.server.ThreadingHTTPServer(("127.0.0.1", port), functools.partial(PerfHandler, directory=str(directory)))
        self.port = self.httpd.server_address[1]
        threading.Thread(target=self.httpd.serve_forever, daemon=True).start()

    def drain(self):
        while not self.inbox.empty():
            self.inbox.get_nowait()

    def close(self):
        self.httpd.shutdown()
        self.httpd.server_close()


# ---------------------------------------------------------------------------------------------- processes

def find_browser(override):
    if override:
        return pathlib.Path(override)
    for p in [EDGE, *BROWSER_FALLBACKS]:
        if p.exists():
            return p
    raise SystemExit(f"no Edge/Chrome found (tried {EDGE} and {len(BROWSER_FALLBACKS)} more); pass --browser <path>")


def browser_version(exe: pathlib.Path):
    """The install folder next to msedge.exe/chrome.exe is named after the version (no process to start)."""
    for d in exe.parent.iterdir():
        if d.is_dir() and re.fullmatch(r"\d+\.\d+\.\d+\.\d+", d.name):
            return d.name
    return None


def kill_tree(proc):
    if proc.poll() is not None:
        return
    if platform.system() == "Windows":
        subprocess.run(["taskkill", "/PID", str(proc.pid), "/T", "/F"], capture_output=True)
    else:
        proc.kill()
    try:
        proc.wait(timeout=15)
    except subprocess.TimeoutExpired:
        pass


def kill_profile(profile):
    """Stop every browser process using this temp profile (the launcher may have exited and left them running)."""
    if platform.system() != "Windows":
        return
    ps = (f"Get-CimInstance Win32_Process | Where-Object {{ $_.CommandLine -like '*{profile}*' }} "
          "| ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }")
    subprocess.run(["powershell", "-NoProfile", "-Command", ps], capture_output=True)


def remove_dir(path):
    for _ in range(10):  # Edge may need a moment to release its profile files
        shutil.rmtree(path, ignore_errors=True)
        if not pathlib.Path(path).exists():
            return
        time.sleep(0.5)


def wait_for_report(server, proc, timeout):
    """(report, error): the probe's POST, or why there was none."""
    end = time.time() + timeout
    exited_at = None
    while time.time() < end:
        try:
            return server.inbox.get(timeout=1), None
        except queue.Empty:
            pass
        if proc.poll() is not None and proc.returncode != 0:  # 0: Edge 156+ launcher handed off to the real browser, keep waiting
            exited_at = exited_at or time.time()
            if time.time() - exited_at > 3:  # grace for a POST that was in flight
                return None, f"browser exited with code {proc.returncode} before the probe reported"
    return None, f"no POST /perf within {timeout:.0f} s"


def measure_web(server, browser, name, session):
    probe = int(session.get("ProbeSeconds", 0))
    if probe <= 0:
        return None, "session has no ProbeSeconds", None
    url = f"http://127.0.0.1:{server.port}/" + session_url(session)
    profile = tempfile.mkdtemp(prefix="bench_web_profile_")
    server.drain()
    proc = subprocess.Popen([str(browser), f"--user-data-dir={profile}", *BROWSER_FLAGS, url],
                            stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    try:
        report, err = wait_for_report(server, proc, probe + WARMUP_SECONDS + WAIT_MARGIN_SECONDS)
    finally:
        kill_tree(proc)
        kill_profile(profile)
        remove_dir(profile)
    return report, err, url


def parse_webperf(text):
    """The last `[webperf] {json}` object in a Unity log, or None."""
    found = None
    for m in re.finditer(r"\[webperf\] (\{.*\})", text):
        try:
            found = json.loads(m.group(1))
        except json.JSONDecodeError:
            pass
    return found


def measure_desktop(name, session, outdir):
    probe = int(session.get("ProbeSeconds", 0))
    if probe <= 0:
        return None, "session has no ProbeSeconds", None
    raw = outdir / f"{name}.desktop.session.json"
    raw.write_text(json.dumps(expand_preset(session), indent=1))
    log = outdir / f"{name}.desktop.log"
    log.unlink(missing_ok=True)
    # Windowed on purpose: no -batchmode/-nographics, so rendering, View and the real frame loop are measured.
    cmd = [str(PLAYER), "-session", str(raw), "-logFile", str(log), "-screen-width", "1280", "-screen-height", "720", "-screen-fullscreen", "0"]
    proc = subprocess.Popen(cmd, cwd=ROOT)
    report, err = None, f"no [webperf] line in {log.name} within {probe + WARMUP_SECONDS + WAIT_MARGIN_SECONDS} s"
    end = time.time() + probe + WARMUP_SECONDS + WAIT_MARGIN_SECONDS
    try:
        while time.time() < end:
            time.sleep(1)
            if log.exists():
                report = parse_webperf(log.read_text(errors="replace"))
                if report:
                    err = None
                    break
            if proc.poll() is not None:
                if log.exists():
                    report = parse_webperf(log.read_text(errors="replace"))
                err = None if report else f"player exited with code {proc.returncode} without a [webperf] line (see {log.name})"
                break
    finally:
        kill_tree(proc)
    return report, err, " ".join(cmd)


# ---------------------------------------------------------------------------------------------- summary

def pick_stats(r):
    """Full-load stats when there are enough frames, else all frames (sweep with 0 agents has no full-load frames)."""
    rep = r.get("report") or {}
    if int((rep.get("full") or {}).get("frames", 0)) >= MIN_FULL_FRAMES:
        return rep["full"], "full"
    return rep.get("all") or {}, "all"


def slope(points):
    """Least-squares ms per agent through (n, ms) points, or None."""
    if len(points) < 2:
        return None
    xs, ys = [p[0] for p in points], [p[1] for p in points]
    mx, my = statistics.fmean(xs), statistics.fmean(ys)
    den = sum((x - mx) ** 2 for x in xs)
    return None if den == 0 else sum((x - mx) * (y - my) for x, y in zip(xs, ys)) / den


def render_summary(run_id, runs, meta):
    L = [f"# Web performance: {run_id}", ""]
    L.append(f"- Machine: {meta['machine']}")
    if meta.get("browser"):
        L.append(f"- Browser: {meta['browser']} (flags: {' '.join(BROWSER_FLAGS)})")
    g = meta["git"]
    L.append(f"- Commit: `{g['commit'][:10]}`, dirty: {g['dirty']}")
    L.append(f"- Command: `{meta['command']}`")
    L.append(f"- Bar (full-load frames): p95 <= {P95_FACTOR} x refresh interval (refresh capped at {BAR_MAX_HZ:.0f} Hz, so <= {P95_FACTOR * 1000 / BAR_MAX_HZ:.1f} ms), "
             f"<= {100 * MAX_OVER33:.0f}% over 33.3 ms, sim/real >= {MIN_SIM_REAL}, CPU p50 <= {CPU_PASS_MS:.0f} ms (WARN to {CPU_WARN_MS:.0f} ms). "
             f"INVALID: focus < {MIN_FOCUS} (web), median interval > {MAX_MEDIAN_MS:.0f} ms, < {MIN_FULL_FRAMES} full-load frames, no CPU time.")
    L.append("- refreshHz is what Unity reported; on the web it can be 0 or wrong, so the bar assumes 60 Hz then. A vsync/rAF cap makes p50 equal the refresh interval: read CPU ms for headroom.")
    L.append("")

    verdict_runs = [r for r in runs if not r["name"].startswith("sweep_")]
    sweep_runs = [r for r in runs if r["name"].startswith("sweep_")]

    def cell(v, fmt="{:.1f}"):
        return "-" if v is None else fmt.format(v)

    if verdict_runs:
        L += ["## Verdicts", "",
              "| Session | Target | Mode | Players | Max active | Full frames | Refresh Hz | p50 ms | p95 ms | p99 ms | max ms | >33 ms % | CPU p50 | CPU p95 | CPU src | sim/real | Focus | Verdict | Why |",
              "|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|"]
        for r in verdict_runs:
            rep = r.get("report")
            if not rep:
                L.append(f"| {r['name']} | {r['target']} | - | - | - | - | - | - | - | - | - | - | - | - | - | - | - | **INVALID** | {r['error']} |")
                continue
            f = rep.get("full") or {}
            L.append("| {n} | {t} | {mode} | {pl} | {ma} | {ff} | {hz} | {p50} | {p95} | {p99} | {mx} | {o33} | {c50} | {c95} | {src} | {sim} | {foc} | **{v}** | {why} |".format(
                n=r["name"], t=r["target"], mode=rep.get("mode"), pl=rep.get("players"), ma=rep.get("maxActive"), ff=f.get("frames"),
                hz=cell(rep.get("refreshHz"), "{:.0f}"), p50=cell(f.get("p50")), p95=cell(f.get("p95")), p99=cell(f.get("p99")), mx=cell(f.get("max")),
                o33=cell(100 * f["over33Share"], "{:.2f}") if "over33Share" in f else "-", c50=cell(f.get("cpuP50")), c95=cell(f.get("cpuP95")),
                src=rep.get("cpuSource"), sim=cell(rep.get("simRealFull"), "{:.3f}"), foc=cell(rep.get("focusShare"), "{:.2f}"),
                v=r["verdict"], why="; ".join(r["reasons"]) or "-"))
        L.append("")

    if sweep_runs:
        L += ["## Agent-count sweep (Lab, Level_01, no verdict)", "",
              "| Session | Target | Agents | Brain | Frames used | Frames | p50 ms | p95 ms | CPU p50 | CPU p95 | Note |", "|---|---|---|---|---|---|---|---|---|---|---|"]
        series = {}
        for r in sweep_runs:
            s = r["session"]
            n, brain = int(s["PlayerCount"]), "RL" if s["PlayerBrain"] == 2 else "FSM"
            if not r.get("report"):
                L.append(f"| {r['name']} | {r['target']} | {n} | {brain} | - | - | - | - | - | - | {r['error']} |")
                continue
            st, which = pick_stats(r)
            L.append(f"| {r['name']} | {r['target']} | {n} | {brain} | {which} | {st.get('frames')} | {cell(st.get('p50'))} | {cell(st.get('p95'))} | "
                     f"{cell(st.get('cpuP50'), '{:.2f}')} | {cell(st.get('cpuP95'), '{:.2f}')} | {'' if which == 'full' else 'too few full-load frames: all frames'} |")
            series.setdefault((r["target"], brain), []).append((n, float(st.get("cpuP50", 0))))
            if n == 0:  # the empty scene is the baseline of both lines
                series.setdefault((r["target"], "FSM" if brain == "RL" else "RL"), []).append((0, float(st.get("cpuP50", 0))))
        L += ["", "Main-thread CPU p50 per agent (least-squares slope; RL minus FSM = inference + sensors):", ""]
        for (target, brain), pts in sorted(series.items()):
            sl = slope(sorted(pts))
            L.append(f"- {target} {brain}: {'n/a' if sl is None else f'{sl:.3f} ms per agent'} over {len(pts)} points")
        L.append("")
    return "\n".join(L)


# ---------------------------------------------------------------------------------------------- main

def machine_info():
    return f"{platform.platform()}, {platform.processor() or platform.machine()}, {platform.python_version()} (display refresh: see refreshHz per run)"


def load_session(path):
    try:
        data = json.loads(pathlib.Path(path).read_text())
    except (OSError, json.JSONDecodeError) as e:
        raise SystemExit(f"cannot read session {path}: {e}")
    if not isinstance(data, dict):
        raise SystemExit(f"{path}: not a JSON object")
    return data


def run_one(target, name, session, ctx):
    t0 = time.time()
    started = datetime.datetime.now(datetime.timezone.utc).isoformat(timespec="seconds")
    if target == "web":
        report, error, launched = measure_web(ctx["server"], ctx["browser"], name, session)
    else:
        report, error, launched = measure_desktop(name, session, ctx["outdir"])
    result = {"name": name, "target": target, "started_utc": started, "wall_seconds": round(time.time() - t0, 1), "session": session,
              "launched": launched, "report": report, "error": error}
    if report:
        expected = GAME_MODES.get(int(session.get("Mode", 0)))
        if report.get("mode") != expected:
            result["verdict"], result["reasons"] = "INVALID", [f"probe saw mode {report.get('mode')}, session asked for {expected}"]
        else:
            result["verdict"], result["reasons"] = judge(report, target)
    else:
        result["verdict"], result["reasons"] = "INVALID", [error]
    suffix = ".desktop.json" if target == "desktop" else ".json"
    (ctx["outdir"] / f"{name}{suffix}").write_text(json.dumps(result, indent=1))
    print(f"{name} [{target}]: {result['verdict']} {'; '.join(result['reasons'])}", flush=True)
    return result


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("sessions", nargs="*", help="session JSONs (default: the four Training/sessions/webperf_*.json)")
    ap.add_argument("--sweep", help="comma-separated agent counts, e.g. 0,4,8,12,16: adds Lab sessions with RL and ScriptedFSM agents")
    ap.add_argument("--no-default-sessions", action="store_true", help="with --sweep: run only the sweep")
    ap.add_argument("--desktop", action="store_true", help="run in the windowed desktop player (Builds/Train) instead of the browser")
    ap.add_argument("--both", action="store_true", help="web, then desktop, same sessions")
    ap.add_argument("--browser", help="path to msedge.exe / chrome.exe (default: system Edge)")
    ap.add_argument("--port", type=int, default=0, help="server port (default: any free port)")
    ap.add_argument("--run-id", help="results folder name (default webperf-<UTC stamp>)")
    ap.add_argument("--selftest", action="store_true", help="test the server, verdicts and parsers without a browser or Unity")
    args = ap.parse_args()
    if args.selftest:
        sys.exit(selftest())

    targets = ["web", "desktop"] if args.both else ["desktop"] if args.desktop else ["web"]
    if "web" in targets and not (WEB / "index.html").exists():
        sys.exit(f"no web build in {WEB}; run build.py --web first")
    if "desktop" in targets and not PLAYER.exists():
        sys.exit(f"no desktop build at {PLAYER}; run build.py first")

    runs_in = []  # (name, session)
    if args.sessions:
        runs_in += [(pathlib.Path(s).stem, load_session(ROOT / s if not pathlib.Path(s).is_absolute() else s)) for s in args.sessions]
    elif not (args.sweep and args.no_default_sessions):
        runs_in += [(pathlib.Path(s).stem, load_session(SESSIONS / s)) for s in DEFAULT_SESSIONS]
    if args.sweep:
        try:
            counts = [int(x) for x in args.sweep.split(",")]
        except ValueError:
            sys.exit(f"--sweep expects integers like 0,4,8,12,16, got {args.sweep!r}")
        runs_in += sweep_sessions(counts)
    if not runs_in:
        sys.exit("nothing to run")

    run_id = args.run_id or "webperf-" + datetime.datetime.now(datetime.timezone.utc).strftime("%Y%m%dT%H%M%SZ")
    outdir = RESULTS / run_id
    outdir.mkdir(parents=True, exist_ok=True)
    for name, session in runs_in:
        if name.startswith("sweep_"):
            (outdir / f"{name}.session.json").write_text(json.dumps(session, indent=1))
    est = sum(int(s.get("ProbeSeconds", 0)) + WARMUP_SECONDS + 20 for _, s in runs_in) * len(targets)
    print(f"{len(runs_in)} sessions x {targets}, about {est / 60:.0f} min -> {outdir}", flush=True)

    ctx = {"outdir": outdir}
    meta = {"machine": machine_info(), "git": git_state(), "command": "bench_web.py " + " ".join(sys.argv[1:])}
    runs = []
    server = None
    try:
        if "web" in targets:
            ctx["browser"] = find_browser(args.browser)
            ctx["server"] = server = PerfServer(WEB, args.port)
            ver = browser_version(ctx["browser"])
            meta["browser"] = f"{ctx['browser']}" + (f" {ver}" if ver else "")
            print(f"serving {WEB} on http://127.0.0.1:{server.port}, browser {meta['browser']}. Keep the window visible; do not touch it.", flush=True)
        for target in targets:
            for name, session in runs_in:
                runs.append(run_one(target, name, session, ctx))
    finally:
        if server:
            server.close()
        (outdir / "summary.md").write_text(render_summary(run_id, runs, meta))
        (outdir / "manifest.json").write_text(json.dumps({**meta, "run_id": run_id, "targets": targets,
                                                          "verdicts": {f"{r['target']}:{r['name']}": r["verdict"] for r in runs}}, indent=1))
    print(f"summary: {outdir / 'summary.md'}")
    bad = [r for r in runs if r["verdict"] in ("INVALID",)]
    sys.exit(1 if bad else 0)


# ---------------------------------------------------------------------------------------------- selftest

def _report(**over):
    """A synthetic passing report (60 Hz, 4 ms CPU) with fields replaced by dotted keys, e.g. full_p95=25."""
    full = {"frames": 900, "p50": 16.67, "p95": 17.5, "p99": 18.5, "max": 40.0, "over33Share": 0.001, "cpuP50": 4.0, "cpuP95": 6.0}
    rep = {"mode": "Watch", "players": 8, "maxActive": 8, "refreshHz": 60.0, "focusShare": 1.0, "simReal": 1.0, "simRealFull": 1.0,
           "cpuSource": "FrameTimingManager", "all": dict(full, frames=1200), "full": full}
    for k, v in over.items():
        if k.startswith("full_"):
            rep["full"][k[5:]] = v
        elif k.startswith("all_"):
            rep["all"][k[4:]] = v
        else:
            rep[k] = v
    return rep


def selftest():
    failures = []

    def check(label, ok, detail=""):
        print(f"{'ok  ' if ok else 'FAIL'} {label}{(': ' + str(detail)) if detail and not ok else ''}")
        if not ok:
            failures.append(label)

    # Verdicts
    check("PASS", judge(_report())[0] == "PASS")
    check("WARN: CPU 10 ms, rest fine", judge(_report(full_cpuP50=10.0))[0] == "WARN")
    check("FAIL: CPU 20 ms", judge(_report(full_cpuP50=20.0))[0] == "FAIL")
    check("FAIL: p95 25 ms at 60 Hz", judge(_report(full_p95=25.0))[0] == "FAIL")
    check("PASS: p95 20.8 ms at 60 Hz (boundary)", judge(_report(full_p95=20.8))[0] == "PASS")
    check("FAIL: 2% frames over 33 ms", judge(_report(full_over33Share=0.02))[0] == "FAIL")
    check("FAIL: sim/real 0.9", judge(_report(simRealFull=0.9))[0] == "FAIL")
    check("144 Hz display does not tighten the bar (p95 12 ms passes)", judge(_report(refreshHz=144.0, full_p95=12.0))[0] == "PASS")
    check("refreshHz 0 assumes 60", judge(_report(refreshHz=0.0, full_p95=19.0))[0] == "PASS")
    v, why = judge(_report(focusShare=0.4))
    check("INVALID: browser minimized (focus 0.4)", v == "INVALID" and "focus" in why[0], (v, why))
    check("INVALID: focus is ignored on desktop", judge(_report(focusShare=0.0), target="desktop")[0] == "PASS")
    v, why = judge(_report(all_p50=150.0, full_p50=150.0, full_p95=200.0))
    check("INVALID: throttled (median 150 ms)", v == "INVALID" and "throttled" in why[0], (v, why))
    check("INVALID: below the minimum of full-load frames", judge(_report(full_frames=MIN_FULL_FRAMES - 1))[0] == "INVALID")
    check("valid: minimum full-load frames", judge(_report(full_frames=MIN_FULL_FRAMES))[0] == "PASS")
    check("INVALID: CPU time not reported", judge(_report(full_cpuP50=0.0))[0] == "INVALID")

    # Server: static file, content type, and a faked POST /perf
    tmp = pathlib.Path(tempfile.mkdtemp(prefix="bench_web_selftest_"))
    try:
        (tmp / "index.html").write_text("<html>ok</html>")
        (tmp / "game.wasm").write_bytes(b"\0asm")
        server = PerfServer(tmp, 0)
        base = f"http://127.0.0.1:{server.port}"
        with urllib.request.urlopen(base + "/index.html") as r:
            check("GET index.html", r.status == 200 and b"ok" in r.read())
        with urllib.request.urlopen(base + "/game.wasm") as r:
            check("wasm content type", r.headers.get("Content-Type") == "application/wasm", r.headers.get("Content-Type"))
        payload = _report()
        req = urllib.request.Request(base + "/perf", data=json.dumps(payload).encode(), method="POST", headers={"Content-Type": "application/json"})
        with urllib.request.urlopen(req) as r:
            check("POST /perf answers 204", r.status == 204, r.status)
        got = server.inbox.get(timeout=2)
        check("POST body reaches the inbox", got == payload)
        bad = urllib.request.Request(base + "/perf", data=b"not json", method="POST")
        try:
            urllib.request.urlopen(bad)
            check("malformed POST is rejected", False)
        except urllib.error.HTTPError as e:
            check("malformed POST is rejected (400)", e.code == 400, e.code)
        check("nothing queued by the bad POST", server.inbox.empty())
        server.close()
    finally:
        shutil.rmtree(tmp, ignore_errors=True)

    # Session URL round trip and sweep
    s = {"Mode": 3, "Level": "Level_01", "Seed": 1, "ProbeSeconds": 20}
    q = session_url(s).split("session=", 1)[1]
    check("session URL decodes to the session", json.loads(urllib.parse.unquote(q)) == s)
    check("session URL has no raw & or #", "&" not in q and "#" not in q and "{" not in q)
    sw = sweep_sessions([0, 4, 16])
    check("sweep: 0 once, then RL and FSM per count", [n for n, _ in sw] == ["sweep_00", "sweep_rl_04", "sweep_fsm_04", "sweep_rl_16", "sweep_fsm_16"], [n for n, _ in sw])
    check("sweep: Lab, no human, explicit brain", all(x["Mode"] == 0 and not x["HumanPlayer"] and x["PlayerBrain"] in (1, 2) for _, x in sw))

    # Desktop: log parsing and the preset table against GameModes.cs
    log = 'noise\n[webperf] {"mode":"Watch","full":{"frames":1}}\n[probe] x\n[webperf] {"mode":"Race","full":{"frames":2}}\n'
    check("log parser takes the last [webperf] object", parse_webperf(log) == {"mode": "Race", "full": {"frames": 2}})
    check("log parser: none", parse_webperf("nothing") is None)
    cs = ROOT / "Assets" / "_Project" / "Scripts" / "Model" / "GameModes.cs"
    if cs.exists():
        text = cs.read_text()
        for cls, mode in (("RaceMode", 1), ("WatchMode", 2), ("VersusMode", 3)):
            block = text[text.index(f"class {cls}"):]
            count = int(re.search(r"s\.PlayerCount = (\d+);", block).group(1))
            check(f"preset table {cls}: PlayerCount matches GameModes.cs", expand_preset({"Mode": mode})["PlayerCount"] == count, count)
        check("preset table: explicit session fields win", expand_preset({"Mode": 1, "EpisodeTimeLimit": 15})["EpisodeTimeLimit"] == 15)
        check("preset table: Lab is raw", expand_preset({"Mode": 0, "PlayerCount": 3}) == {"Mode": 0, "PlayerCount": 3})
    else:
        check("GameModes.cs found", False, cs)

    # Summary renders (verdict rows, an error row, a sweep with slopes)
    runs = []
    for name, rep, target in (("webperf_watch", _report(), "web"), ("webperf_race", None, "web")):
        runs.append({"name": name, "target": target, "session": {"Mode": 2}, "report": rep, "error": None if rep else "no POST /perf within 10 s",
                     "verdict": judge(rep, target)[0] if rep else "INVALID", "reasons": judge(rep, target)[1] if rep else ["no POST /perf within 10 s"]})
    for kind, brain, per in (("rl", 2, 0.5), ("fsm", 1, 0.2)):
        for n in (4, 8, 12):
            runs.append({"name": f"sweep_{kind}_{n:02d}", "target": "web", "session": {"PlayerCount": n, "PlayerBrain": brain}, "error": None,
                         "report": _report(full_cpuP50=1 + per * n), "verdict": "PASS", "reasons": []})
    md = render_summary("selftest", runs, {"machine": "m", "git": {"commit": "x" * 40, "dirty": False}, "command": "c", "browser": "b"})
    check("summary has verdict table and INVALID row", "## Verdicts" in md and "**INVALID**" in md)
    check("summary sweep slope RL 0.500", "web RL: 0.500 ms per agent" in md, md[-400:])
    check("summary sweep slope FSM 0.200", "web FSM: 0.200 ms per agent" in md)
    check("summary states refreshHz", "refreshHz is what Unity reported" in md)
    check("slope helper", abs(slope([(0, 1), (10, 6)]) - 0.5) < 1e-9)

    print("selftest: " + ("all passed" if not failures else f"{len(failures)} FAILED: {failures}"))
    return 1 if failures else 0


if __name__ == "__main__":
    main()
