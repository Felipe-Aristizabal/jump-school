import threading
from types import SimpleNamespace

from practice_study import learn
from practice_study.learn import end_with


def test_a_run_ends_with_the_tested_network(monkeypatch):
    from mlagents.trainers.trainer_controller import TrainerController

    monkeypatch.setattr(TrainerController, "_not_done_training", TrainerController._not_done_training)
    end_with("Protagonist")

    def goes_on(**training):
        trainers = {name: SimpleNamespace(should_still_train=value) for name, value in training.items()}
        return TrainerController._not_done_training(SimpleNamespace(trainers=trainers))

    assert goes_on()  # the game has not named its networks yet
    assert goes_on(Protagonist=True, Mastermind=True)
    assert not goes_on(Protagonist=False, Mastermind=True)


def test_a_stop_during_the_start_waits_for_the_first_step(tmp_path, monkeypatch):
    interrupted = threading.Event()
    monkeypatch.setattr(learn._thread, "interrupt_main", interrupted.set)
    monkeypatch.setattr(learn, "learning", threading.Event())
    stop_file = tmp_path / "STOP"
    stop_file.write_text("stop", encoding="utf-8")
    learn.stop_with(stop_file, every=0.01)
    assert not interrupted.wait(0.2)  # the trainer still opens its games and would not notice it
    learn.learning.set()
    assert interrupted.wait(2)
