"""Paths and helpers shared by the Training scripts. Not a script itself."""
import os
import pathlib
import platform
import re
import subprocess

ROOT = pathlib.Path(__file__).resolve().parents[2]
RESULTS = ROOT / "Training" / "results"
BUILDS = ROOT / "Builds"

WEB = BUILDS / "Web"  # web player (the game; not trainable: no gRPC in a browser)

# Training/bench builds per OS.
PLAYER = {
    "Windows": BUILDS / "Train" / "RL-2DPlatform.exe",
    "Linux": BUILDS / "Linux" / "RL-2DPlatform.x86_64",
}[platform.system()]


def unity_editor() -> pathlib.Path:
    """$UNITY_EDITOR, else the Hub install matching ProjectSettings/ProjectVersion.txt."""
    if os.environ.get("UNITY_EDITOR"):
        return pathlib.Path(os.environ["UNITY_EDITOR"])
    version = re.search(r"m_EditorVersion: (\S+)", (ROOT / "ProjectSettings" / "ProjectVersion.txt").read_text()).group(1)
    hub = {
        "Windows": pathlib.Path(r"C:\Program Files\Unity\Hub\Editor") / version / "Editor" / "Unity.exe",
        "Linux": pathlib.Path.home() / "Unity" / "Hub" / "Editor" / version / "Editor" / "Unity",
    }[platform.system()]
    if not hub.exists():
        raise SystemExit(f"Unity {version} not found at {hub}; set UNITY_EDITOR")
    return hub


def git_state() -> dict:
    """Commit and dirty flag, so every result names the exact code that produced it."""
    def git(*args):
        return subprocess.run(["git", *args], cwd=ROOT, capture_output=True, text=True).stdout.strip()
    return {"commit": git("rev-parse", "HEAD"), "dirty": bool(git("status", "--porcelain"))}
