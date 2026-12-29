"""Lets a trained network play a test session, without any learning, and collects the result of every level."""

import contextlib
import json
import tempfile
from pathlib import Path

import torch
from mlagents.trainers.policy.torch_policy import TorchPolicy
from mlagents.trainers.settings import NetworkSettings
from mlagents.trainers.torch_entities.networks import SimpleActor
from mlagents_envs.environment import UnityEnvironment
from mlagents_envs.exception import UnityCommunicatorStoppedException
from mlagents_envs.side_channel.engine_configuration_channel import EngineConfigurationChannel

from practice_study.episodes import read_episodes
from practice_study.places import CONFIGS, PLAYER
from practice_study.plan import load

FIRST_PORT = 7005


def play(checkpoint: Path, session: dict, worker: int = 0, player: Path = PLAYER) -> list[list]:
    """The episodes of one test session. The network chooses its moves like in practice, with the same chances."""
    torch.set_num_threads(1)  # the network is small, and several games run at the same time
    torch.manual_seed(session["Seed"])
    engine = EngineConfigurationChannel()
    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as folder:
        session_file = Path(folder) / "session.json"
        session_file.write_text(json.dumps(session), encoding="utf-8")
        game = UnityEnvironment(
            str(player),
            worker_id=worker,
            base_port=FIRST_PORT,
            no_graphics=True,
            side_channels=[engine],
            additional_args=["-session", str(session_file)],
            log_folder=folder,
        )
        try:
            engine.set_configuration_parameters(time_scale=20, target_frame_rate=-1)
            game.reset()
            name, spec = next(iter(game.behavior_specs.items()))
            network = load_network(checkpoint, spec)
            while True:
                waiting, _ = game.get_steps(name)
                if len(waiting):
                    game.set_actions(name, network.get_action(waiting, worker).env_action)
                game.step()
        except UnityCommunicatorStoppedException:
            pass  # the game closes itself after the last episode
        finally:
            with contextlib.suppress(UnityCommunicatorStoppedException):
                game.close()
        episodes = read_episodes(next(Path(folder).glob("Player-*.log")))
    if len(episodes) != session["MaxEpisodes"]:
        raise RuntimeError(f"{checkpoint}: {len(episodes)} of {session['MaxEpisodes']} episodes")
    return episodes


def load_network(checkpoint: Path, spec) -> TorchPolicy:
    settings = load(CONFIGS / "trainer.yaml")["player"]["network_settings"]
    network = TorchPolicy(
        0, spec, NetworkSettings(**settings), SimpleActor, {"conditional_sigma": False, "tanh_squash": False}
    )
    network.actor.load_state_dict(torch.load(checkpoint, map_location="cpu", weights_only=True)["Policy"], strict=True)
    return network
