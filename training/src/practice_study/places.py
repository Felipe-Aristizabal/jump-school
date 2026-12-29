"""Where the files are. Runs, builds and logs are large, so they may live outside the repository."""

import os
from pathlib import Path

TRAINING = Path(__file__).resolve().parents[2]
REPOSITORY = TRAINING.parent
GAME = REPOSITORY / "game"
CONFIGS = TRAINING / "configs"
METRICS = TRAINING / "reports" / "metrics"
FIGURES = TRAINING / "reports" / "figures"


def data_folder() -> Path:
    """The folder in RLPLATFORM_DATA, or the one named in training/data_folder.txt, or training/data."""
    if os.environ.get("RLPLATFORM_DATA"):
        return Path(os.environ["RLPLATFORM_DATA"])
    note = TRAINING / "data_folder.txt"
    if note.exists():
        return Path(note.read_text(encoding="utf-8").strip())
    return TRAINING / "data"


DATA = data_folder()
RUNS = DATA / "runs"
BUILDS = DATA / "builds"
LOGS = DATA / "logs"
PLAYER = BUILDS / "training" / "RL-2DPlatform.exe"
STOP_FILE = RUNS / "STOP"
