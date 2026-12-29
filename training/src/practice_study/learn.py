"""mlagents-learn that can be asked to stop. The runner starts it, it is not started by hand.

When the file in STUDY_STOP_FILE appears, the trainer is interrupted like with Ctrl+C: it saves its networks and ends.
On Windows a real Ctrl+C would also reach the game windows of the run, and then the trainer reports an error instead.
"""

import _thread
import os
import threading
import time
from pathlib import Path


def watch(stop_file: Path, every: float = 1.0) -> None:
    def wait():
        while not stop_file.exists():
            time.sleep(every)
        print("[study] stop file found, saving", flush=True)
        _thread.interrupt_main()

    threading.Thread(target=wait, daemon=True).start()


if __name__ == "__main__":  # the processes of the game windows import this file again and must not start a trainer
    if os.environ.get("STUDY_STOP_FILE"):
        watch(Path(os.environ["STUDY_STOP_FILE"]))
    from mlagents.trainers.learn import main

    main()
