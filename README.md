# RL-2DPlatform

A 2D platformer where reinforcement-learning agents learn to reach the exit while a learned **Mastermind** (an "AI Director") edits the level during the episode to keep them at a target success rate. It is a research testbed for online adversarial environment design, built in Unity 6 with ML-Agents.

- Research plan and phase status: [`Docs/paper-plan.md`](Docs/paper-plan.md)
- Architecture and long-term roadmap: [`Docs/ai-platformer-master-plan.md`](Docs/ai-platformer-master-plan.md)
- Training, benchmarks and the run log: [`Training/README.md`](Training/README.md)

## Status (2026-09-30)
| Phase | What | State |
|---|---|---|
| 1 | Episode rules: exit / hazard / time limit per player, rewards, in-place reset, JSON episode logs | ✅ |
| 2 | Scripted baseline brain + PlayMode smoke tests | ✅ |
| 3 | Headless entry point: `-session file.json` runs a level without the menu | ✅ |
| 4 | ML-Agents player (MLP, PPO): ~79k sim steps/s per instance. With shaped rewards the MLP clears Level_00 (98.6% at ~700k steps, 100% at 2M). Default rewards got stuck standing still (see the run log) | ✅ |
| 5 | Procedural levels + reachability checker, train/test split | 🔄 checker done and tested, generator next |
| 6 | Mastermind (learned level editor, target-success reward) | ⏳ |
| 7 | Experiments, paper, public web build | ⏳ |

## Play
1. Open the project in **Unity 6000.6.3f1** (URP 2D).
2. Open `Assets/_Project/Scenes/MainMenu.unity` and press Play.
3. In **Play Setup**, pick the brain: `Human` (keyboard/gamepad), `ScriptedFSM` (reflex bot) or `RL` (ML-Agents policy; without a model it falls back to your keyboard).

Controls: arrows/WASD to move, Space to jump, Esc for the menu.

## Repository layout
```
Assets/_Project/
  Scripts/Model/        RLPlatform.Model       rules and state: PlayerMotor, EpisodeManager (+Rewards), SessionSettings, LevelGrid (+reachability)
  Scripts/Controller/   RLPlatform.Controller  who acts: PlayerSpawner, SessionBootstrap, PlayerHumanInput, Brains/ScriptedFSM, Brains/RL (PlayerAgent)
  Scripts/View/         RLPlatform.View        rendering + menus (never writes game state)
  Scripts/Tests/        PlayMode smoke tests
  Art/ Data/ Prefabs/ Scenes/ UI/
Training/               Python side, never shipped: scripts/, config/, sessions/, requirements.txt (see Training/README.md)
Docs/                   plans and decisions
Builds/                 local builds (gitignored)
```
Model never depends on View, so training runs headless. The asmdefs enforce this.

## Test
Close the Editor, then:
```bash
Training/.venv/Scripts/python Training/scripts/build.py --tests
```
This runs the PlayMode tests and then builds. With the Editor open, use **Window ▸ General ▸ Test Runner ▸ PlayMode**.

## Web version (planned)
The goal is a browser build (Unity Web, WebGPU/WebGL) where people can play and **watch trained agents**, using the policy's ONNX file run by Unity's Inference Engine. Training itself can't run in a browser, since the ML-Agents trainer link uses gRPC. Steps:
1. Install the **Web Build Support** module for 6000.6.3f1 (Unity Hub ▸ Installs ▸ Add modules).
2. Verify that ML-Agents runs inference in a Web build, and keep training-only code behind `-session` / batch mode.
3. Host on itch.io or GitHub Pages (static files; enable Brotli or gzip compression).

## Credits
Art: Kenney *Pixel Platformer* (CC0). Character controller based on Tarodev's *Ultimate 2D Controller* (MIT). See [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md).
