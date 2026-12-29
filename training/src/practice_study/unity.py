"""Tests and builds the game with a Unity editor that has no window. No other editor may have the project open."""

import os
import re
import subprocess
import xml.etree.ElementTree as ElementTree
from pathlib import Path

from practice_study.places import BUILDS, GAME, LOGS, PLAYER

WEB = BUILDS / "web"
WINDOWS = BUILDS / "windows" / "JumpSchool.exe"


def editor() -> Path:
    """The editor in UNITY_EDITOR, or the one that Unity Hub installed for the version of the project."""
    if os.environ.get("UNITY_EDITOR"):
        return Path(os.environ["UNITY_EDITOR"])
    text = (GAME / "ProjectSettings" / "ProjectVersion.txt").read_text(encoding="utf-8")
    version = re.search(r"m_EditorVersion: (\S+)", text).group(1)
    path = Path("C:/Program Files/Unity/Hub/Editor") / version / "Editor" / "Unity.exe"
    if not path.exists():
        raise SystemExit(f"Unity {version} is not installed. Set UNITY_EDITOR to the editor you want to use.")
    return path


def run(log_name: str, *arguments) -> int:
    LOGS.mkdir(parents=True, exist_ok=True)
    log = LOGS / f"{log_name}.log"
    command = [editor(), "-batchmode", "-projectPath", GAME, "-logFile", log, *arguments]
    code = subprocess.run([str(part) for part in command]).returncode
    warnings = compiler_messages(log)
    print("\n".join(warnings) or "no compiler warnings")
    return code or bool(warnings)


def compiler_messages(log: Path) -> list[str]:
    text = log.read_text(encoding="utf-8", errors="replace")
    return sorted(set(re.findall(r"^.*(?:warning|error) CS\d+.*$", text, re.MULTILINE)))


def test(platform: str, only: str = "") -> int:
    """platform is EditMode or PlayMode."""
    result = LOGS / f"tests_{platform}.xml"
    result.unlink(missing_ok=True)
    code = run(
        f"tests_{platform}",
        "-runTests",
        "-testPlatform",
        platform,
        "-testResults",
        result,
        *(["-testFilter", only] if only else []),
    )
    if not result.exists():
        print(f"{platform}: no result, see {LOGS / f'tests_{platform}.log'}")
        return 1
    tree = ElementTree.parse(result).getroot()
    print(f"{platform}: {tree.get('passed')} passed, {tree.get('failed')} failed, {tree.get('skipped')} skipped")
    for case in tree.iter("test-case"):
        if case.get("result") == "Failed":
            print(f"  {case.get('fullname')}: {(case.findtext('.//message') or '').strip()[:400]}")
    return code


def build(target: str) -> int:
    """target is training, windows or web. The first two are the same game in different folders."""
    if target == "web":
        code = run(
            "build_web",
            "-quit",
            "-buildTarget",
            "WebGL",
            "-executeMethod",
            "JumpSchool.Editor.BuildPlayer.Web",
            "-buildPath",
            WEB,
        )
        place = WEB
    else:
        place = PLAYER if target == "training" else WINDOWS
        code = run(f"build_{target}", "-quit", "-buildTarget", "Win64", "-buildWindows64Player", place)
        place = place.parent
    size = sum(f.stat().st_size for f in place.rglob("*") if f.is_file()) / 1e6 if place.exists() else 0
    print(f"{target}: {'failed' if code else 'ready'} in {place} ({size:.0f} MB)")
    return code
