# RL-2DPlatform

A 2D platformer where reinforcement-learning agents learn to reach the exit while a learned **Mastermind** (an "AI Director") edits the level during the episode to maximise regret (the antagonist agents' return minus the protagonists'). It is a research testbed for online adversarial environment design, built in Unity 6 with ML-Agents.

| Hand-made `Level_00` | Generated, difficulty 0.5 | Generated, difficulty 1.0 |
|---|---|---|
| ![Level_00](.github/images/level00.png) | ![Generated level, difficulty 0.5](.github/images/generated_d05.png) | ![Generated level, difficulty 1.0](.github/images/generated_d10.png) |

- **Current focus:** the game. Three modes (Versus the AI Mastermind, Race the agents, Watch), released on the web via itch.io. Planning notes are kept outside this repository.
- Training reference and the full run log: [`Training/README.md`](Training/README.md)

## Status (2026-10-02)
| Phase | What | State |
|---|---|---|
| 1 | Episode rules: exit / hazard / time limit per player, rewards, in-place reset, JSON episode logs | ✅ |
| 2 | Scripted baseline brain + PlayMode tests | ✅ |
| 3 | Headless entry point: `-session file.json` runs a level without the menu | ✅ |
| 4 | ML-Agents player (MLP, PPO), ~79k sim steps/s per instance. Shaped rewards clear Level_00 (100% at 2M steps); default rewards got stuck standing still | ✅ |
| 5 | Procedural levels (seeded, always solvable), reachability checker validated against real physics (94% agreement, 0 unsafe errors), train/test split, evaluation script | ✅ |
| 6 | Mastermind (learned level editor, regret reward), after the game milestones | ⏳ |
| 7 | Experiments, paper, public web build | ⏳ |

| Game milestone | What | State |
|---|---|---|
| M0 | Trained policies stored with the project (`Data/Resources/Policies`, Git LFS) | ✅ |
| M1 | Trained agents play in the game without a trainer (policy picker), a human + N agents in one level, web build | ✅ |
| M2 | Game feel: run/jump/fall animation with squash and stretch, dust, death and respawn bursts, screen shake, sound effects and music; agents racing a human are translucent ghosts | ✅ |
| M3 | Title, mode select (Race / Watch / Versus locked / Lab), level select, HUD per mode, 3-2-1 start countdown with input locked, Race respawns and results, pause, Cinemachine follow camera, gamepad menus | ✅ |
| v0.1 | First itch.io web release: Race, Watch, Lab and **Versus (beta)**; agents run `PlayerPolicy_TwoWay_v1` (both directions: 86.4% held-out, 86.9% held-out mirrored; 44.2% mean on the hand-made levels), except `PlayerPolicy_Mirror_v1` on Level_06 (49% vs 1%, `GameModes.LevelPolicies`); Random levels in Race, Watch and Versus exit on the left half the time (`GameModes.PresetMirrorChance`) and the Versus ghosts run TwoWay too; the Mastermind is the stopped `mastermind_asym_s1` (160k steps), hence beta. `build.py --web --zip` makes the upload | 🔄 |
| M4 | Content: generator with towers, stairs, overhangs and ceiling/wall/platform spikes; 6 new hand-made levels (Level_01–06); path-distance progress shaping; retrain overnight | 🔄 |
| M5 | Mastermind: edits the level mid-episode (telegraphed, never near a player, always solvable), regret reward, protagonist/antagonist teams; mirrored levels + switchbacks to teach players both ways (learned by `player_mlp256_twoway_s1`, shipped as `PlayerPolicy_TwoWay_v1`); Versus mode (unlocks when a Mastermind policy is installed) | 🔄 |

### Results so far
Success rate = share of agent attempts that reach the exit. Held-out levels use seeds training never sees.

| Policy | Level_00 | 100 held-out levels (difficulty 0.5) | 100 held-out levels (difficulty 1.0) |
|---|---|---|---|
| Trained on Level_00 only (`player_mlp_shaped_s1`) | 99.7% | 4.0% | 7.3% |
| Trained on generated levels (`player_mlp_gen_s1`) | 59.1% | **94.5%** | **83.4%** |

Training on generated levels turns 4% held-out success into 94.5%, which is the expected generalization effect (cf. Procgen). But the same policy manages only 59% on the hand-made Level_00: its overhang above a pit landing is a shape the generator rarely makes. Generalization ends where the training distribution ends, which is the gap a level-editing Mastermind (phase 6) and a richer generator should close. One seed each so far; paper results will use 5–10 seeds with confidence intervals.

---

## How to use

### 1. Install
| You want to… | You need |
|---|---|
| Play, edit levels, run tests | **Unity 6000.6.3f1** (Unity Hub ▸ Installs; add *Windows Build Support*, which is the default on Windows) |
| Train and evaluate agents | The above, plus the Python trainer: run `powershell -ExecutionPolicy Bypass -File Training/scripts/setup.ps1` once. It installs `uv` and Python 3.10.12 and creates `Training/.venv` with the pinned trainer (~2–3 GB). |
| Build for the web | *Web Build Support* module (Unity Hub ▸ Installs ▸ Add modules) |

Clone, then open the folder in Unity Hub (**Add ▸ Add project from disk**). The first import takes a few minutes.

### 2. Play
1. Open `Assets/_Project/Scenes/MainMenu.unity` and press **Play**. Press any key on the title screen.
2. **Play** opens the mode select:

| Mode | What happens |
|---|---|
| **Race** | You against 5 trained agents (translucent ghosts) on the level you pick. A 3-2-1-GO countdown locks everyone's input first, so nobody gets a head start. Dying sends you back to the start (deaths count); the results screen shows your time, deaths and place |
| **Watch** | 8 trained agents play episode after episode; the HUD shows the episode, agents home and the running success rate |
| **Versus** | You against the Mastermind, an AI that edits the level while you play: a blinking warning, then the tiles change (never next to you, never making the level impossible for you or walling you in from where you stand). Two antagonist agents race as ghosts. Rounds are 20 s and the Mastermind decides once a second, the conditions it was trained at. Difficulty sets its edit budget and warning time. Unlocks once `MastermindPolicy_v1` and `AntagonistPolicy_v1` are installed, otherwise the card reads "AI NOT INSTALLED" (see `Training/README.md`) |
| **Lab** | Every knob by hand (the research setup, below) |

Race and Watch then ask for a level: any hand-made `Level_*`, or **Random level** (a new generated level, with a difficulty slider). In a level: **Esc** / gamepad **Start** pauses (Resume, Restart, Main menu). Settings has *Show FPS in levels*.

**Lab** options:

| Option | What it does |
|---|---|
| Level | Which scene (any `Level_*` in Build Settings) |
| Players | How many identical players spawn together (they don't collide) |
| Player brain | `Human` (you), `ScriptedFSM` (a reflex bot that heads for the exit and jumps at walls, gaps and hazards), `RL` (a trained ML-Agents policy, picked under *Policy*) |
| Policy (RL) | Which trained policy the `RL` players run: any `.onnx` in `Data/Resources/Policies`. `PlayerPolicy_TwoWay_v1` (default) goes both ways (exit left or right, switchbacks; 44.2% mean over Level_00–06, the only one past 0 on Level_04, nobody solves Level_05); `PlayerPolicy_Mirror_v1` is best on Level_06 (49%) but exits on the right only; `PlayerPolicy_Gen_v1` is the older right-only generalist; `PlayerPolicy_Shaped_v1` masters Level_00 only. *None* makes them follow your keyboard |
| Add a human player | One extra keyboard player joins the others in the same level (race the agents) |
| Human respawns on death, Start countdown | The Race rules: the human goes back to the start instead of dropping out; everyone waits, input locked, for N seconds before each episode |
| Levels | `Scene` plays the level as built. `Generated` paints a new procedural level every episode into the scene's frame |
| Difficulty | Generated levels only: 0 (few, small obstacles) to 1 (many, wide pits and long spike runs) |
| Speed, Seed | Simulation speed and random seed (0 = random each run) |
| Level seed base, Level count | Pick generated levels by seed: count 0 = a fresh random level each episode; count N = cycle through seeds base … base+N−1 |
| Time limit, Episodes | Per-episode limit in seconds; how many episodes before returning to the menu (0 = endless) |
| Rewards | What the RL agents are paid: reaching the exit, dying, progress per unit, time. Progress is measured along the real route to the exit (`Progress: Path`, the checker's moves) or as a straight line (`Straight`, runs before M4) |

3. **Controls:** arrows/WASD or the left stick to move, Space, W, Up or gamepad **A** to jump, Esc / **Start** to pause. Menus work with mouse, keyboard (arrows, Enter, Esc) and gamepad (D-pad, A, B); the focused control has a cream outline. In a level the controls show during the countdown and on the pause card; Esc / B on the pause card resumes, and on the results card goes to the main menu. A Versus warning flashes at 2 Hz: hatched stripes mean spikes or digging, a solid outlined box means new ground. The UI is authored for a 1280x720 reference screen (text never below 16 reference px).

An **episode** ends only when every player has reached the exit, died, or run out of time. Then everyone respawns (on a new level, if generated). Each episode writes an `[episode] {...}` line to the Unity console with its outcome. With a Mastermind playing, it also writes a `[mastermind] {...}` line (edits scheduled/applied/cancelled, regret and per-team results). The Mastermind kinds are `RL` (the trained editor) and `Scripted` (a rule-based spike director with `DirectorPlacement` Random / AheadOfLeader / AheadOfProtagonist); the director is training-only (meant for session files; the Lab Mastermind dropdown still lists `Scripted` because it is bound to the enum, but Lab refuses it and a saved one resets to Off).

**In a browser:** with the Editor closed, `Training/.venv/Scripts/python Training/scripts/build.py --web` (12-40 minutes depending on free RAM, the wasm link needs 8+ GB; output in `Builds/Web`), then `Training/.venv/Scripts/python Training/scripts/serve_web.py` and open http://localhost:8000. A `?session=` link skips the menu with any session fields as URL-encoded JSON, for example 8 trained agents racing you on Level_00:
`http://localhost:8000/?session=%7B%22PlayerBrain%22%3A2%2C%22PlayerCount%22%3A8%2C%22HumanPlayer%22%3Atrue%7D` (`{"PlayerBrain":2,"PlayerCount":8,"HumanPlayer":true}`).

A `?session=` link applies the preset of the mode it names first (`{"Mode":1}` is a full Race, `2` Watch, `3` Versus; Lab or no `Mode` changes nothing), and fields the link names explicitly win over the preset. `-session` files stay raw (training). A malformed `?session=` link is ignored (warning in the log) and the menu opens with default settings. Saved menu settings carry a `SchemaVersion`; after an update that changes it, only the level and Versus difficulty picks are kept. An RL policy id that is not installed falls back to the mode's default policy, then to the scripted brain, never to the keyboard (only Lab's explicit "None (keyboard)" does that).

### 3. Train an agent
Every step is a script in `Training/scripts/`. Run them from the repo root with the venv's Python. **Close the Unity Editor before building.**

```bash
# 1. Build the game the trainer will run (headless). Add --tests to run the test suite first.
Training/.venv/Scripts/python Training/scripts/build.py

# 2. Train: a config (network, PPO settings) + a session (level, rewards, players) + a run id + a seed.
Training/.venv/Scripts/python Training/scripts/train.py Training/config/player_ppo_generated.yaml --run-id player_mlp_gen_s2 --seed 2

# 3. Watch the curves while it runs (open http://localhost:6006)
Training/.venv/Scripts/tensorboard --logdir Training/results
```
- The 6M-step run above takes about 45 minutes on a desktop CPU. Stop it with Ctrl+C and continue later by adding `--resume`.
- Everything lands in `Training/results/<run-id>/`: the trained policy (`Player.onnx`), checkpoints, one Unity log per environment, `train.log`, and `manifest.json` (exact config, session, seed and git commit).
- **Your own experiment:** copy a file in `Training/sessions/` (rewards, difficulty, players, time limit) and pass it with `--session`, or copy a config in `Training/config/` (network size, learning rate, steps). Name runs `<behavior>_<network>[_<variant>]_s<seed>`.

### 4. Evaluate
```bash
Training/.venv/Scripts/python Training/scripts/eval.py player_mlp_gen_s2
```
This runs the policy, without learning, on every `Training/sessions/eval_*.json` set: 100 held-out generated levels at difficulty 0.5, the same at 1.0, and the hand-made Level_00. It prints the success, death and timeout rates, and saves them to `Training/results/<run-id>/eval_<set>.json`. You can evaluate while another run is training.

### 5. Test
With the Editor closed: `Training/.venv/Scripts/python Training/scripts/build.py --tests` (84 tests, 1 skipped, incl. the shipped-policy contract test, PlayMode and EditMode: episodes, brains, stored policies, a human joining agents, the View never changing the simulation, ghosts, URL sessions, the start countdown, Race respawns and placing, mode presets, generator, solvability checker, and a replay of the checker's moves in real physics, and the observation/action contract of every shipped ONNX against PlayerAgent / MastermindAgent). With the Editor open: **Window ▸ General ▸ Test Runner ▸ PlayMode ▸ Run All**.

### 6. Make a level by hand
**File ▸ New Scene ▸ RL Level**, paint with the `Ground` and `Hazard` tiles (the ground picks its own edges; rotate a spike with the brush's rotate keys to hang it from a ceiling or mount it on a wall), move `Spawn` and `Exit`, save as `Scenes/Levels/Level_NN.unity`, and add it to Build Settings. It then shows up in the level select. Keep it inside the template's 40 × 22 frame so the Watch camera frames it.

Hand-made levels so far: Level_00 (overhang over a pit), Level_01 First Steps, Level_02 The Tower, Level_03 Low Ceiling, Level_04 The Climb, Level_05 Teeth, Level_06 Gauntlet.

### Troubleshooting
| Problem | Fix |
|---|---|
| `build.py` fails or hangs | The Unity Editor has this project open; close it (one Unity per project) |
| `worker number 0 is still in use` | Another training run is using port 5005. Wait, or end the stray `RL-2DPlatform.exe` processes |
| `uv` not found after setup | Open a new terminal (winget adds it to PATH for new shells only) |
| Training stuck at a low reward | Check the run's `run_logs/Player-0.log` `[episode]` lines: all timeouts = agents too cautious (lower the death penalty), all deaths = too hard (lower the difficulty) |

### Known gaps
- Generated levels are fairly flat; more vertical structure is planned.
- **Web console: `MethodAccessException ... ITensorData.get_backendType` is harmless.** By a code trace it most likely comes from a finalizer in ML-Agents 4.1.0 (`TensorProxy`) that reads a tensor already disposed; on desktop that would be a swallowed `NullReferenceException`, on WebGL (exception support: explicit throws only) it would show as this message (not yet confirmed with a "Full Without Stacktrace" build). Inference is unaffected (agents move and win in the browser) and the count grows with garbage collection. `Assets/_Project/link.xml` is not the cause (the error persists with it). We do not patch the package.
- The scripted (reflex) runner cannot solve generated levels (0 of 24), so Lab refuses "Scripted + Random levels"; use a scene level or the RL brain.
- **Web performance** (Edge, 60 Hz, one PC): steady state holds 60 fps in Watch (8 agents), Race and Versus (p95 14 ms, main-thread CPU ~3.5 ms). Starting a level from the menu shows no frame over 250 ms (Watch on Level_00, Versus on a mirrored Random level; built-in browser, 2026-10-30): the policies load behind the web loader (`PolicyWarmup`, ~125 ms in total). `bench_web.py` opens `?session=` links, which skip the menu and so skip that warm-up. Measure with `Training/scripts/bench_web.py` (see `Training/README.md`).
- On the web build the Settings screen has no Fullscreen toggle: use the page's own fullscreen button.
- No post-processing: `Renderer2D` has post-processing off and URP's upscaling filter is Bilinear (render scale 1), so the web console no longer shows the Bloom / FSR "shader stripped" warnings. Nothing in the game used post-processing; turn it on again only together with the shaders it needs in the build.

---

## Repository layout
```
Assets/_Project/
  Scripts/Model/        RLPlatform.Model       rules and state: PlayerMotor, EpisodeManager (+Rewards), SessionSettings, GameModes, LevelGrid (+solvability), LevelGenerator, LevelEditing + LevelEditHost (Mastermind edits, regret), IPolicyCatalog
  Scripts/Controller/   RLPlatform.Controller  who acts: PlayerSpawner, SessionBootstrap, GeneratedLevels, PlayerHumanInput, Brains/ (BrainRegistry, ScriptedFSM, RL/PlayerAgent, RL/MastermindAgent), Policies/ (ResourcesPolicyCatalog)
  Scripts/View/         RLPlatform.View        rendering + menus (never writes game state): Players/ (animation, ghosts, feedback), Effects/ (pixel bursts, screen shake), Audio/ (SoundBank, Sfx, MusicPlayer), UI/ (menu, scene flow), Level/ (HUD widgets, countdown, pause, results), Camera/ (Cinemachine follow, clamp); EditWarningView (Mastermind edit warning) is in Level/
  Scripts/Editor/       RLPlatform.Editor      editor-only batch-mode build entry point (`BuildPlayer.Web`, run by `build.py --web`)
  Scripts/Tests/        PlayMode tests (incl. MastermindTests)
  Data/Resources/Policies/  trained policies the game runs (ONNX, Git LFS): PlayerPolicy_TwoWay_v1 = player_mlp256_twoway_s1 (default), PlayerPolicy_Mirror_v1 = player_mlp256_mirror_s1, PlayerPolicy_Gen_v1 = player_mlp_gen_s1, PlayerPolicy_Shaped_v1 = player_mlp_shaped_s1, AntagonistPolicy_v1 / MastermindPolicy_v1 = mastermind_asym_s1 checkpoints (stopped at 160k Mastermind steps)
  Art/ Data/ Prefabs/ Scenes/ UI/
Training/               Python side, never shipped: scripts/, config/, sessions/, requirements.txt
.github/images/         README screenshots
Builds/                 local builds (gitignored)
```
Model never depends on View, so training runs headless. The asmdefs enforce this.

## Credits
Art: Kenney *Pixel Platformer* (CC0). Sound: Kenney *Digital Audio*, *Impact Sounds*, *Interface Sounds*, *Music Jingles* (CC0). Music: *Chiptune Adventures* by Juhani Junkala and *Flowerbed Fields* by Zane Little Music (CC0). Character controller based on Tarodev's *Ultimate 2D Controller* (MIT). See [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md). Training uses Unity ML-Agents (Apache-2.0).

## License
MIT, see [`LICENSE`](LICENSE). Third-party code and assets keep their own licenses (above).
