"""Reads configs/study.yaml and turns it into runs, game sessions and trainer settings."""

from dataclasses import dataclass, field
from pathlib import Path

import yaml

from practice_study.places import CONFIGS

SEEDS_PER_RUN = 10_000  # the fixed level sets of two runs never share a level


@dataclass(frozen=True)
class Method:
    key: str
    title: str
    idea: str
    practice: dict = field(default_factory=dict)
    own_levels: int = 0
    difficulty_steps: tuple = ()
    tested_behavior: str = "Player"


@dataclass(frozen=True)
class Test:
    key: str
    title: str
    session: dict
    scenes: tuple = ("Level_00",)
    main: bool = False


@dataclass(frozen=True)
class Run:
    method: Method
    seed: int

    @property
    def name(self) -> str:
        return f"{self.method.key}-{self.seed:02d}"


@dataclass(frozen=True)
class Plan:
    question: str
    steps: int
    seeds: tuple
    environments: int
    practice: dict
    methods: dict
    tests: dict
    baseline: str
    hardest_share: float
    curve_steps: tuple
    curve_session: dict

    def runs(self, methods=None, seeds=None) -> list[Run]:
        """All runs, seed by seed, so that a study that is stopped early still has every method equally often."""
        return [
            Run(method, seed)
            for seed in seeds or self.seeds
            for method in self.methods.values()
            if not methods or method.key in methods
        ]

    def practice_session(self, run: Run) -> dict:
        """The session file for the training of one run."""
        session = {**self.practice, **run.method.practice}
        if run.method.own_levels:
            session["LevelSeedBase"] = run.seed * SEEDS_PER_RUN
            session["LevelCount"] = run.method.own_levels
            session["ShuffleLevels"] = True
        return session

    def test_sessions(self) -> dict[str, dict]:
        """One session file per test scene. The rules of the game are the same as in practice."""
        sessions = {"curve": self._test_session(self.curve_session)}
        for test in self.tests.values():
            for scene in test.scenes:
                name = test.key if len(test.scenes) == 1 else f"{test.key}-{scene}"
                sessions[name] = self._test_session({**test.session, "Level": scene})
        return sessions

    def _test_session(self, changes: dict) -> dict:
        return {**self.practice, **changes, "Seed": 1}

    def trainer_config(self, run: Run, session_file: Path, player: Path) -> dict:
        """The configuration file for ML-Agents."""
        shared = load(CONFIGS / "trainer.yaml")
        learner = {**shared["player"], "max_steps": self.steps}
        behaviors = {run.method.tested_behavior: learner}
        if run.method.practice.get("Mastermind"):
            behaviors["Antagonist"] = learner
            behaviors["Mastermind"] = shared["opponent"]
        config = {
            "behaviors": behaviors,
            "env_settings": {
                "env_path": str(player),
                "env_args": ["-session", str(session_file)],
                "num_envs": self.environments,
            },
            "engine_settings": shared["engine"],
        }
        if run.method.difficulty_steps:
            config["environment_parameters"] = {"difficulty": {"curriculum": self._lessons(run.method)}}
        return config

    def _lessons(self, method: Method) -> list[dict]:
        lessons = [
            {
                "name": f"difficulty_{value}",
                "value": value,
                "completion_criteria": {
                    "measure": "progress",
                    "behavior": method.tested_behavior,
                    "threshold": round(0.1 * (index + 1), 2),
                },
            }
            for index, value in enumerate(method.difficulty_steps)
        ]
        return [*lessons, {"name": "normal", "value": self.practice["Difficulty"]}]


def load(path: Path) -> dict:
    return yaml.safe_load(path.read_text(encoding="utf-8"))


def read_plan(path: Path = CONFIGS / "study.yaml") -> Plan:
    raw = load(path)
    methods = {
        key: Method(key=key, **{**values, "difficulty_steps": tuple(values.get("difficulty_steps", ()))})
        for key, values in raw["methods"].items()
    }
    tests = {
        key: Test(key=key, **{**values, "scenes": tuple(values.get("scenes", ("Level_00",)))})
        for key, values in raw["tests"].items()
    }
    return Plan(
        question=raw["question"],
        steps=int(raw["steps"]),
        seeds=tuple(raw["seeds"]),
        environments=raw["environments"],
        practice=raw["practice"],
        methods=methods,
        tests=tests,
        baseline=raw["baseline"],
        hardest_share=raw["hardest_share"],
        curve_steps=tuple(raw["curve"]["at"]),
        curve_session=raw["curve"]["session"],
    )
