"""mlagents-learn with a stop file. Started by train.py, not by hand. Not a script you run.

When the file named by $RL_STOP_FILE appears, the trainer gets a KeyboardInterrupt, the same as Ctrl+C. mlagents handles that
in TrainerController.start_learning (mlagents/trainers/trainer_controller.py): it joins the trainer threads and, in its
`finally`, saves every behavior's checkpoint and exports <behavior>.onnx into the run folder, then run_training closes the envs and
writes configuration.yaml, timers and training_status.json, and the process exits with code 0.
Why a file and not a signal: on Windows a console Ctrl+C reaches every process on the console (the Unity players and the env
workers too, which then report an exception and make mlagents exit with code 1), and a hard kill from a tool reaches nothing.
The file reaches only this process, from a terminal, a tool or stop.py alike.
"""
import _thread
import os
import pathlib
import threading
import time


def start_watcher(stop_file, poll=1.0):
    """Interrupt the main thread once stop_file exists."""
    def watch():
        while not stop_file.exists():
            time.sleep(poll)
        print(f"[stop] {stop_file} found: interrupting the trainer so that it saves the checkpoints and exports the models", flush=True)
        _thread.interrupt_main()
    threading.Thread(target=watch, daemon=True, name="stop-file-watcher").start()


if __name__ == "__main__":  # the guard matters: the env worker processes (multiprocessing spawn) re-import this module
    if os.environ.get("RL_STOP_FILE"):
        start_watcher(pathlib.Path(os.environ["RL_STOP_FILE"]))
    from mlagents.trainers.learn import main
    main()
