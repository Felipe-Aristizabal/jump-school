# Training (not shipped)

ML-Agents 4.1.0 (Unity) + `mlagents` 1.1.0 (Python, pinned in `requirements.txt`). The trainer needs **Python 3.10.1–3.10.12**, so it lives in its own venv at `Training/.venv`.
Every step is a script in `scripts/`. Run them from the repo root with the venv's Python (`Training/.venv/Scripts/python` on Windows, `Training/.venv/bin/python` on Linux).

## Layout
```
Training/
  README.md            this file + the run log below
  requirements.txt     pinned trainer stack
  scripts/
    setup.ps1          one-time: uv + Python 3.10.12 + venv + requirements (Windows)
    build.py           headless Unity build of the training player (--tests runs PlayMode tests first)
    train.py           one training run + manifest.json (config, session, seed, git commit) + train.log
    bench.py           headless throughput from the build's [perf] line
    _common.py         shared paths (repo root, Unity editor, build path)
  config/              trainer YAMLs (network, PPO hyperparameters, env count, time scale)
  sessions/            -session JSONs for the build: level, players, brain, rewards, episode limits
  flybrain_policy/     paper #2: connectome-constrained policy network (not started)
  export/              ONNX export and versioning (phase 7, not started)
  results/             gitignored: one folder per run id
```

## Workflow
```bash
powershell -ExecutionPolicy Bypass -File Training/scripts/setup.ps1          # once
Training/.venv/Scripts/python Training/scripts/build.py                       # after any Unity change (Editor closed)
Training/.venv/Scripts/python Training/scripts/train.py Training/config/player_ppo.yaml --run-id player_mlp_shaped_s1 --seed 1 --session Training/sessions/train_level00_shaped.json
Training/.venv/Scripts/tensorboard --logdir Training/results
Training/.venv/Scripts/python Training/scripts/bench.py
```
- **Run ids:** `<behavior>_<network>[_<variant>]_s<seed>`. Paper runs need 5–10 seeds per condition and a **clean git tree**, since `manifest.json` records `dirty`.
- **Each run folder** holds checkpoints, `Player.onnx` (the exported policy), `run_logs/Player-N.log` (Unity log per env, with `[session]` and `[episode]` lines), `train.log` and `manifest.json`.
- **Sessions:** missing fields keep `SessionSettings` defaults. Enums are ints: `PlayerBrain` 0 Human, 1 ScriptedFSM, 2 RL. The trainer config's `engine_settings.time_scale` overrides the session's `TimeScale`.

## Throughput (2026-09-30)
One headless instance with 16 players at `timeScale` 100: **~79k agent-steps/s** scripted, ~78k for RL agents without a trainer. That's the `timeScale` cap (16 × 50 Hz × 100), not the CPU's, so more players per env raises it. Under PPO training (4 envs × 16 agents, time scale 20) it runs about 2.8k decisions/s (one decision = 5 physics steps), so the Python side sets the pace.

## Run log
Newest first. Results come from `run_logs` `[episode]` lines and TensorBoard.

| Run id | Change | Result |
|---|---|---|
| `player_mlp_shaped_s1` | Death -0.25 (was -1), progress 0.05/unit (was 0.01), 20 s limit | **Solves Level_00.** Mean reward rose from 0.33 to 2.66 by ~660k steps (max ≈ 2.75). At ~700k steps: 98.6% reached the exit, ~4.26 s per episode (scripted bot: 4.12 s). **Final (2M steps): 100% of the last 1,280 agent-episodes**, mean reward 2.698. Policy: `Player.onnx`. Caveat: trained and evaluated on the same single level, so this shows the pipeline learns, not that it generalizes (phase 5). |
| `player_mlp_s1` | Baseline: default rewards (exit +1, death -1, progress 0.01/unit, -0.001/s), 30 s limit, 128×2 MLP | Stopped at 680k steps. Mean reward plateaued at about +0.05. **0 of 2,208 agent-episodes reached the exit** (152 died, 2,056 timed out). Reward ≈ 0.01 × progress − 0.03 puts the agents about 8–10 units toward the exit, around the first pit, then idling (inferred from the reward, not watched yet): dying costs more than progress pays. Local optimum. |
