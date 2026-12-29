"""mlagents-learn with two changes. The runner starts it, it is not started by hand.

It can be asked to stop: when the file in STUDY_STOP_FILE appears, the trainer is interrupted like with Ctrl+C. It saves
its networks and ends. On Windows a real Ctrl+C would also reach the game windows and cause an error.

It ends with the network in STUDY_TESTED_NETWORK. ML-Agents waits until every network has made all its steps, but the
opponent decides so rarely that the run would go on for hours after the players have finished.
"""

import _thread
import os
import threading
import time
from pathlib import Path

learning = threading.Event()  # before that, the trainer still starts its games and would swallow the interruption


def stop_with(stop_file: Path, every: float = 1.0) -> None:
    def wait():
        while not stop_file.exists():
            time.sleep(every)
        learning.wait()
        print("[study] stop file found, saving", flush=True)
        _thread.interrupt_main()

    threading.Thread(target=wait, daemon=True).start()


def end_with(network: str) -> None:
    from mlagents.trainers.trainer_controller import TrainerController

    def not_done(self) -> bool:
        learning.set()
        return network not in self.trainers or self.trainers[network].should_still_train

    TrainerController._not_done_training = not_done


if __name__ == "__main__":  # the processes of the game windows import this file again and must not start a trainer
    from mlagents.trainers.learn import main

    stop_with(Path(os.environ["STUDY_STOP_FILE"]))
    end_with(os.environ["STUDY_TESTED_NETWORK"])
    main()
