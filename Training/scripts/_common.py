"""Paths and helpers shared by the Training scripts. Not a script itself."""
import datetime
import hashlib
import importlib.metadata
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

GOOD_ENDS = ("finished", "stopped on request")  # train.py's `ended.outcome` values that are not failures (train.py, stop.py, after.py)
STOP_FILE = "STOP"  # results/<run>/STOP asks train.py to end the run gracefully (stop.py writes it, _learn.py reacts)

# What can change a result: the game, its packages, and the training inputs. `dirty_code` looks only here.
CODE_PATHS = ["Assets", "Packages", "ProjectSettings", "Training/config", "Training/sessions", "Training/scripts"]
# The level generator's source; its digest says whether two eval sets are comparable (held-out seeds map to other levels after a change).
GENERATOR_FILES = ["Assets/_Project/Scripts/Model/LevelGenerator.cs", "Assets/_Project/Scripts/Model/LevelGrid.cs",
                   "Assets/_Project/Scripts/Model/PlayerMotorStats.cs", "Assets/_Project/Scripts/Controller/GeneratedLevels.cs"]


def unity_editor() -> pathlib.Path:
    """$UNITY_EDITOR, else the Hub install matching ProjectSettings/ProjectVersion.txt."""
    if os.environ.get("UNITY_EDITOR"):
        return pathlib.Path(os.environ["UNITY_EDITOR"])
    version = unity_version()
    hub = {
        "Windows": pathlib.Path(r"C:\Program Files\Unity\Hub\Editor") / version / "Editor" / "Unity.exe",
        "Linux": pathlib.Path.home() / "Unity" / "Hub" / "Editor" / version / "Editor" / "Unity",
    }[platform.system()]
    if not hub.exists():
        raise SystemExit(f"Unity {version} not found at {hub}; set UNITY_EDITOR")
    return hub


def unity_version() -> str:
    return re.search(r"m_EditorVersion: (\S+)", (ROOT / "ProjectSettings" / "ProjectVersion.txt").read_text()).group(1)


def _git(*args) -> str:
    return subprocess.run(["git", *args], cwd=ROOT, capture_output=True, text=True, encoding="utf-8", errors="replace").stdout.strip()


def _git_bytes(*args) -> bytes:
    """Raw git output: no decoding, no strip. A patch must keep its CRLFs and its final newline or `git apply` rejects it."""
    return subprocess.run(["git", *args], cwd=ROOT, capture_output=True).stdout


def git_state() -> dict:
    """Commit and dirty flag, so every result names the exact code that produced it. `dirty` counts untracked files too."""
    return {"commit": _git("rev-parse", "HEAD"), "dirty": bool(_git("status", "--porcelain"))}


MAX_PATCH_BYTES = 5_000_000
MAX_UNTRACKED_LISTED = 200


def git_provenance() -> tuple[dict, bytes]:
    """git_state() plus what a dirty tree needs to be reproduced. Returns (record, patch bytes: write them with write_bytes).

    `dirty` is any uncommitted or untracked file anywhere (6 of 7 old manifests said true for a stray file); `dirty_code`
    is a change to a tracked file under CODE_PATHS or an untracked file there, the part that can change a result.
    The patch is `git diff HEAD` over CODE_PATHS (tracked files only; binary files show as "differ"). Untracked files under
    CODE_PATHS cannot be in a diff: they are listed with their git blob hashes (`untracked_code`), enough to check a copy, not to recreate one.
    """
    record = {**git_state(), "branch": _git("rev-parse", "--abbrev-ref", "HEAD")}
    patch = _git_bytes("diff", "--no-color", "HEAD", "--", *CODE_PATHS)
    untracked = [p for p in _git("ls-files", "--others", "--exclude-standard", "--", *CODE_PATHS).splitlines() if p]
    hashes = {}
    for p in untracked[:MAX_UNTRACKED_LISTED]:
        hashes[p] = _git("hash-object", "--", p)[:12]
    record.update(
        dirty_code=bool(patch or untracked),
        diffstat=_git("diff", "--stat", "HEAD", "--", *CODE_PATHS).splitlines()[-1].strip() if patch else None,
        untracked_code=hashes, untracked_code_total=len(untracked),
    )
    if len(patch) > MAX_PATCH_BYTES:
        patch = patch[:MAX_PATCH_BYTES] + b"\n# truncated by Training/scripts/_common.py (MAX_PATCH_BYTES): this patch does not apply\n"
        record["patch_truncated"] = True
    return record, patch


def md5(path) -> str:
    h = hashlib.md5()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def utc(mtime) -> str:
    return datetime.datetime.fromtimestamp(mtime, datetime.timezone.utc).isoformat(timespec="seconds")


def env_provenance(cfg) -> dict:
    """Which build a config's env_path points at: the launcher exe rarely changes, the game code is in the Managed dlls."""
    exe = ROOT / (cfg.get("env_settings", {}).get("env_path") or "Builds/Train/RL-2DPlatform.exe")
    out = {"env_exe": str(exe.relative_to(ROOT)), "env_exe_mtime": utc(exe.stat().st_mtime) if exe.exists() else None}
    dlls = list((exe.parent / f"{exe.stem}_Data" / "Managed").glob("RLPlatform.*.dll"))
    out["env_game_dlls_mtime"] = utc(max(d.stat().st_mtime for d in dlls)) if dlls else None
    return out


def tool_versions() -> dict:
    """Python, the trainer stack and the Unity editor version, for the manifest (requirements.txt pins only some of them)."""
    out = {"python": platform.python_version(), "unity": unity_version()}
    for pkg in ("mlagents", "mlagents_envs", "torch", "numpy", "protobuf", "onnx", "grpcio", "tensorboard"):
        try:
            out[pkg] = importlib.metadata.version(pkg)
        except importlib.metadata.PackageNotFoundError:
            out[pkg] = None
    return out


def generator_digest() -> dict:
    """md5 of the level generator's source on disk (line endings normalized) and of each file. Not the build's code: compare with env_game_dlls_mtime."""
    files = {}
    for rel in GENERATOR_FILES:
        path = ROOT / rel
        files[rel] = hashlib.md5(path.read_bytes().replace(b"\r\n", b"\n")).hexdigest()[:12] if path.exists() else None
    return {"digest": hashlib.md5("".join(f"{k}={v};" for k, v in files.items()).encode()).hexdigest()[:12], "files": files}


def new_process_group() -> dict:
    """Popen kwargs that put the child in its own process group: a console Ctrl+C then reaches only this script, which stops the child itself."""
    if os.name == "nt":
        return {"creationflags": subprocess.CREATE_NEW_PROCESS_GROUP}
    return {"start_new_session": True}


def kill_tree(proc) -> None:
    if os.name == "nt":
        subprocess.run(["taskkill", "/F", "/T", "/PID", str(proc.pid)], capture_output=True)
    else:
        os.killpg(proc.pid, 9)
    proc.wait()
