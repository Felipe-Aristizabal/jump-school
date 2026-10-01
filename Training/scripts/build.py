"""Build the game headless with the Unity Editor (the Editor must be closed: one Unity per project).

    python Training/scripts/build.py              # this OS's training/bench player (Builds/Train or Builds/Linux)
    python Training/scripts/build.py --tests      # also run the PlayMode tests first; abort the build if they fail
"""
import argparse
import platform
import subprocess
import sys

from _common import BUILDS, PLAYER, ROOT, unity_editor

FLAG = {"Windows": "-buildWindows64Player", "Linux": "-buildLinux64Player"}[platform.system()]


def unity(*args, log):
    log.parent.mkdir(parents=True, exist_ok=True)
    cmd = [str(unity_editor()), "-batchmode", "-projectPath", str(ROOT), "-logFile", str(log), *args]
    print(">", " ".join(cmd), flush=True)
    return subprocess.run(cmd).returncode


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--tests", action="store_true", help="run PlayMode tests before building")
    args = ap.parse_args()
    logs = BUILDS / "logs"

    if args.tests:
        results = logs / "playmode.xml"
        code = unity("-runTests", "-testPlatform", "PlayMode", "-testResults", str(results), log=logs / "tests.log")
        print(f"tests: {'passed' if code == 0 else 'FAILED'} (see {results})")
        if code != 0:
            sys.exit(code)

    code = unity("-quit", FLAG, str(PLAYER), log=logs / "build.log")
    print(f"build: {'ok -> ' + str(PLAYER) if code == 0 else 'FAILED (see Builds/logs/build.log)'}")
    sys.exit(code)


if __name__ == "__main__":
    main()
