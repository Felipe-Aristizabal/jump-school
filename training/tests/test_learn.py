from types import SimpleNamespace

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
