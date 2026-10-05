"""Build the game headless with the Unity Editor (the Editor must be closed: one Unity per project).

    python Training/scripts/build.py              # this OS's training/bench player (Builds/Train or Builds/Linux)
    python Training/scripts/build.py --tests      # also run the PlayMode tests first; abort the build if they fail
    python Training/scripts/build.py --web        # the web (WebGL) player in Builds/Web instead; play it with serve_web.py
    python Training/scripts/build.py --web --zip  # also pack it as Builds/RL-2DPlatform-web.zip (index.html at the root: the itch.io upload)
"""
import argparse
import platform
import shutil
import subprocess
import sys

from _common import BUILDS, PLAYER, ROOT, WEB, unity_editor

FLAG = {"Windows": "-buildWindows64Player", "Linux": "-buildLinux64Player"}[platform.system()]


def unity(*args, log):
    log.parent.mkdir(parents=True, exist_ok=True)
    cmd = [str(unity_editor()), "-batchmode", "-projectPath", str(ROOT), "-logFile", str(log), *args]
    print(">", " ".join(cmd), flush=True)
    return subprocess.run(cmd).returncode


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--tests", action="store_true", help="run PlayMode tests before building")
    ap.add_argument("--web", action="store_true", help="build the web player instead of the training player")
    ap.add_argument("--zip", action="store_true", help="with --web: zip the build for itch.io")
    args = ap.parse_args()
    logs = BUILDS / "logs"

    if args.tests:
        results = logs / "playmode.xml"
        code = unity("-runTests", "-testPlatform", "PlayMode", "-testResults", str(results), log=logs / "tests.log")
        print(f"tests: {'passed' if code == 0 else 'FAILED'} (see {results})")
        if code != 0:
            sys.exit(code)

    if args.web:
        # No command-line flag for WebGL: RLPlatform.Editor.BuildPlayer sets the web options and builds.
        out, log = WEB, logs / "build_web.log"
        code = unity("-quit", "-buildTarget", "WebGL", "-executeMethod", "RLPlatform.Editor.BuildPlayer.Web", "-buildPath", str(out), log=log)
    else:
        out, log = PLAYER, logs / "build.log"
        code = unity("-quit", FLAG, str(PLAYER), log=log)
    if code == 0:
        folder = out if args.web else out.parent
        size = sum(f.stat().st_size for f in folder.rglob("*") if f.is_file())
        print(f"build: ok -> {out} ({size / 1e6:.1f} MB)")
        if args.web and args.zip:
            archive = shutil.make_archive(str(BUILDS / "RL-2DPlatform-web"), "zip", root_dir=out)
            print(f"zip: {archive}")
    else:
        print(f"build: FAILED (see {log})")
    sys.exit(code)


if __name__ == "__main__":
    main()
