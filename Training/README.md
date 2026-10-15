# Training (not shipped)

ML-Agents 4.1.0 (Unity) + `mlagents` 1.1.0 (Python, pinned in `requirements.txt`). The trainer needs **Python 3.10.1–3.10.12**, so it lives in its own venv at `Training/.venv`.
Every step is a script in `scripts/`. Run them from the repo root with the venv's Python (`Training/.venv/Scripts/python` on Windows, `Training/.venv/bin/python` on Linux). In Windows `cmd`, write the program path with backslashes: `Training\.venv\Scripts\python Training\scripts	rain.py ...` (forward slashes work in PowerShell and Git Bash).

## Layout
```
Training/
  README.md            this file + the run log below
  requirements.txt     pinned trainer stack
  scripts/
    setup.ps1          one-time: uv + Python 3.10.12 + venv + requirements (Windows)
    build.py           headless Unity build of the training player (--tests runs PlayMode tests first; --web builds the web player)
    serve_web.py       serves the web build on http://localhost:8000 to play it in a browser
    train.py           one training run + manifest.json (config, session, seed, git commit) + train.log
    eval.py            evaluate a run on fixed sets (sessions/eval_*.json): no learning, writes results/<run>/eval_<set>[suffix].json (--suffix keeps older results) with `complete`, `weights_verified` and provenance; `--self-check` tests it without Unity
    bench.py           headless throughput from the build's [perf] line
    bench_web.py       web performance gate: serves Builds/Web + POST /perf, runs each sessions/webperf_*.json in Edge (fresh profile, anti-throttle flags), collects the PerfProbe's `[webperf]` JSON, writes results/webperf-<UTC>/<session>.json + summary.md with PASS/WARN/FAIL/INVALID per mode (judged on full-load frames). `--sweep 0,4,8,12,16` (per-agent cost, RL vs ScriptedFSM), `--desktop` / `--both` (windowed desktop player baseline), `--selftest` (no browser/Unity)
    progress.py        a running (or finished) run at a glance: latest checkpoint, recent success / death / timeout, mean reward
    install_policy.py  copy a run's final <behavior>.onnx (or, --checkpoint, its newest checkpoint) into the game (Data/Resources/Policies/<id>.onnx)
    after.py           start a train.py run when another run has finished (overnight chains)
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
Training/.venv/Scripts/python Training/scripts/eval.py player_mlp_gen_s1                                 # held-out generated levels + Level_00
Training/.venv/Scripts/tensorboard --logdir Training/results
Training/.venv/Scripts/python Training/scripts/bench.py
```
- **Run ids:** `<behavior>_<network>[_<variant>]_s<seed>`. Paper runs need 5–10 seeds per condition and a **clean git tree**, since `manifest.json` records `dirty`.
- **Each run folder** holds checkpoints, `Player.onnx` (the exported policy), `run_logs/Player-N.log` (Unity log per env, with `[session]` and `[episode]` lines), `train.log` and `manifest.json`.
- **Sessions:** missing fields keep `SessionSettings` defaults. Enums are ints: `PlayerBrain` 0 Human, 1 ScriptedFSM, 2 RL; `Levels` 0 Scene, 1 Generated. The trainer config's `engine_settings.time_scale` overrides the session's `TimeScale`.
- **Train/test split:** training draws generated level seeds from [0, 1,000,000); `eval_heldout.json` uses the fixed seeds 1,000,000–1,000,099, which training never sees. `eval_level00.json` … `eval_level06.json` are the hand-made levels, never trained on.
- **Generator v2 (M4, 2026-10-02):** towers, stairs to plateaus, overhangs, ceiling/wall/platform spikes, spike pits. The held-out seeds now produce different levels than before M4, so pre-M4 eval numbers are not comparable with post-M4 ones; re-evaluate old policies on the new sets for a baseline.
- **Progress shaping:** `SessionSettings.Progress` = `Path` (default from M4: distance along the checker's moves) or `Straight` (line to the exit, every run before M4).
- **Eval runs** are their own mlagents runs, `results/<run>__<set>/` (deleted and recreated on each run; mlagents output in its `eval.log`), initialized from the run's `<Behavior>/checkpoint.pt` (the newest checkpoint for a stopped run). They use port 5105, so you can evaluate while a training run (port 5005) is going.
  `eval.py` evaluates the run's *own* weights: mlagents ignores `--initialize-from` for a behavior whose config has `init_path` (every run continued from another run), so it writes the config without any `init_path` to `results/<run>/eval_config.yaml` and, after each set, checks that the eval run's checkpoint equals the run's (max abs diff 0; otherwise the result goes to `eval_<set>.invalid.json` and the exit code is 1).
  The JSON has `complete` (episodes == the session's `MaxEpisodes`; a killed or crashed env gives `false`), `weights_verified` and `provenance` (checkpoint path and md5, step, git commit and dirty flag, build exe and game-dll mtimes, session md5). A set is killed after `--timeout-min` (default 120; the slowest measured set took 33 min). Eval files written before 2026-10-14 had no such checks; those of a run with `init_path` (`player_mlp256_mirror_s1`) are from the `init_path` run's weights, not its own.

## Mastermind (M5): regret training
Three behaviors share the same episodes: `Protagonist` and `Antagonist` (8 players each, the usual player network) and `Mastermind`
(one level editor per env). Every `MastermindInterval` s the Mastermind picks a 2×2 cell and an edit (place/remove ground or spikes).
`LevelEditor` accepts it only if the budget allows, it's not near the spawn, exit or a player, and the level stays `Solvable`; it is
shown for `MastermindTelegraph` s, re-checked, then painted. Mastermind reward per episode = mean antagonist return − mean protagonist
return (`Regret.Of`). The same rules run in Versus, so the trained Mastermind behaves there as it trained.

```bash
# 0. Players that go both ways first (the Mastermind starts from them): player_mlp256_mirror_s1, see config/player_ppo_mirror.yaml.
#    To chain it overnight: after.py player_mlp256_mirror_s1 -- Training/config/mastermind_paired.yaml --run-id mastermind_paired_s1 --seed 1
Training/.venv/Scripts/python Training/scripts/build.py --tests                                   # Editor closed
Training/.venv/Scripts/python Training/scripts/train.py Training/config/mastermind_paired.yaml --run-id mastermind_paired_s1 --seed 1
Training/.venv/Scripts/python Training/scripts/progress.py mastermind_paired_s1                   # any time
Training/.venv/Scripts/tensorboard --logdir Training/results                                     # Mastermind/Environment/Cumulative Reward = regret
Training/.venv/Scripts/python Training/scripts/install_policy.py mastermind_paired_s1 Mastermind MastermindPolicy_v1
Training/.venv/Scripts/python Training/scripts/install_policy.py mastermind_paired_s1 Antagonist AntagonistPolicy_v1
```
Installing `MastermindPolicy_v1` unlocks **Versus** in the menu. Does the regret signal learn? Watch the Mastermind's cumulative reward:
it should rise above 0 and stay there while both player teams keep high success (a Mastermind that just wrecks levels can't, since every
edit keeps the level solvable for the antagonists too).

Rule change (2026-10-15): Mastermind edits are now also validated from every live player's landing cell (an edit that leaves the spawn solvable but walls a player in is `Unsolvable`), and Versus runs at the trained 1.0 s decision interval and 20 s rounds (it was 2.0 s / 90 s). The next Mastermind run is not comparable to `mastermind_asym_s1`; its run-log row must say so. The Mastermind agent gets its rejected-edit penalty for every non-`Scheduled` result, so more `Unsolvable` results also reshape its reward; the extra searches (one per distinct player cell, up to 16 in a training session) also change steps/s. **Before the next Mastermind run: time `LevelEditor.Validate` with 3 and 16 players.** No run was done for this change.

Rule change (2026-10-14): a cancelled Mastermind edit (invalid again when its warning runs out) now refunds its budget; the shipped `MastermindPolicy_v1` was trained under the old rule, where it was spent. A windowed run with a malformed `-session` file now warns and falls back to defaults; batch mode (all training and benchmarks) still fails loudly.

`-session` exit code (2026-10-15): in batch mode a missing or malformed `-session` file now logs one `[session] could not read -session: ...` error and the player exits with code 1 within seconds (before, it threw and hung until killed). A `-session` or `?session=` run never saves over the menu's PlayerPrefs settings.

## Web performance (bench_web.py)
```bash
Training/.venv/Scripts/python Training/scripts/build.py --web                 # Editor closed
Training/.venv/Scripts/python Training/scripts/bench_web.py --selftest        # no browser needed
Training/.venv/Scripts/python Training/scripts/bench_web.py                   # watch, watch_gen, race, versus in Edge (~9 min), keep the window visible
Training/.venv/Scripts/python Training/scripts/bench_web.py --sweep 0,4,8,12,16 --no-default-sessions
Training/.venv/Scripts/python Training/scripts/bench_web.py --desktop         # same sessions, windowed desktop player (needs build.py first)
```
`sessions/webperf_*.json` carry only `Mode`, `Level`, `Seed`, `ProbeSeconds` (+ `VersusDifficulty`; Race also `EpisodeTimeLimit` 15 and 45 s probes for Race/Versus, because its idle human keeps a 90 s episode open and the agents that finished are no longer full load). The `?session=` link applies the mode preset, so the counts are the shipped ones. Pass bar (full-load frames, from the architecture doc): p95 <= 1.25 x refresh interval (refresh capped at 60 Hz), <= 1% of frames over 33.3 ms, sim/real >= 0.98, CPU p50 <= 8 ms (WARN to 16 ms). INVALID when focus < 0.99, median interval > 100 ms, fewer than 200 full-load frames (about 3.3 s: in Race/Versus the agents finish within ~5 s), or no CPU time. First measurement: see the 2026-10-15 row of the run log. Known limit of the probe: it keeps the first frame after its 5 s warm-up, so a start-up stall (2-23 s while the level and the policy load) can land in it and shows as a sim/real < 0.98 FAIL or a huge `max`. Read p50/p95/CPU and `over33Share`, and rerun before trusting a lone FAIL. 90-120 s probes got no POST in Edge (50 s ones did), so keep probes at 45-60 s.

## Throughput (2026-09-30)
One headless instance with 16 players at `timeScale` 100: **~79k agent-steps/s** scripted, ~78k for RL agents without a trainer or model. **2026-10-02:** RL agents now run the stored policy (`PlayerPolicy_Gen_v1`) in-process, so `bench_rl` measures inference too: ~49k agent-steps/s. That's the `timeScale` cap (16 × 50 Hz × 100), not the CPU's, so more players per env raises it. Under PPO training (4 envs × 16 agents, time scale 20) it runs about 2.8k decisions/s (one decision = 5 physics steps), so the Python side sets the pace.

## Run log
Newest first. Results come from `run_logs` `[episode]` lines, `eval.py` and TensorBoard.
**Physics change (2026-10-01):** the player became frictionless (contact friction made it stick to walls and slowed starts). Runs from `player_mlp_gen_s1` on use the new physics; older runs are marked.

| Run id | Change | Result |
|---|---|---|
| `mastermind_paired_s1` | M5, first regret run: Protagonist + Antagonist (8 each, both from `player_mlp256_mirror_s1`) + Mastermind (5 edits, every 2 s, 1 s warning), regret = mean antagonist − mean protagonist, generated levels d0.3. Stopped at 226k Mastermind steps (players ≈40M) | Players fine (96% training success, return ≈3.0). **Regret did not learn: flat at ≈0** (−0.024 at 2k → −0.002 at 226k); the early negatives were rejected edits, which it learned to stop. Diagnosis: twin teams from one checkpoint give equal returns on any level, so regret ≈ 0 whatever it edits; and 5 telegraphed edits far from players barely move outcomes. Next: `mastermind_asym_s1` (best-antagonist regret as in PAIRED, asymmetric teams, 10 edits every 1 s). Also: `train.py` died when launched by `after.py` (console write), mlagents kept training, so `train.log` stops at 01:49; fixed. |
| `player_mlp256_mirror_s1` | Players stuck going right (every level had its exit on the right): continues `player_mlp256_vert_s1` for 10M steps with half the levels mirrored (`MirrorChance` 0.5, exit on the left) and switchbacks (backtracking climbs) | At the start, mirrored levels: 0/16 finished (all timed out pushing right); normal levels 16/16 (the init worked). Final training (last 200 episodes/env): 48.0% success, 27.3% deaths, 24.7% timeouts: harder than right-only (84%), still learning the left. Final (last 1000 episodes/env): normal levels 91.0%, **mirrored 0.7%**: it never learned the left. **Eval at HEAD (2026-10-14, fixed eval.py, weights verified):** hand-made Level_00–06 72 / 62 / 56 / 100 / 0 / 2 / 49% (mean 48.6%, best of the four policies), so it stays the default (`PlayerPolicy_Mirror_v1`). Earlier eval files in this folder were `vert_s1` weights (renamed `*.WRONG_WEIGHTS_vert_s1.json`). |
| `player_mlp256_vert_s1` | M4: 256×2 MLP, 20M steps on generator v2 (towers, stairs, overhangs, ceiling/wall/platform spikes, spike pits), path-distance progress shaping | Training success 64% at 1M → 84% at 5.6M → 83.9% at 20M (plateau). Eval at HEAD (2026-10-14): hand-made Level_00–06 57 / 98 / 65 / 99 / 1 / 0 / 4% (mean 46.2%); held-out d0.5 86.5% (measured before the switchback generator change). **Baseline on the new sets**, the old `player_mlp_gen_s1` (`eval_*_gen2.json`): held-out d0.5 56.9%, d1.0 48.4%, Level_00 59.1% (unchanged, reproducible), Level_01 76.2%, 02 3.4%, 03 10.6%, 04 0%, 05 0%, 06 11.6%. |
| `webperf-gate2` (web, Edge 155, 16 GB Ryzen PC, 60 Hz) | First web performance measurement (`bench_web.py`, build of 2026-10-15), Level_01 | Steady state is fine in every mode: p50 13 ms, p95 14 ms, p99 30 ms, main-thread CPU p50 3.4-3.8 ms (p95 6.3-7.4 ms) with 8 agents (Watch, also generated levels), 6 (Race), 3 + Mastermind (Versus). 0% of full-load frames over 33 ms in Race and Versus (Watch 0.15-0.21%). **The automated bar did not give a clean PASS**: Watch/Watch_gen FAIL on sim/real (0.89 / 0.65) because one 2-14 s stall at start-up lands in the first sample; Race INVALID (focus 0.82 on that run; an earlier run with focus 1.0 had 274 full frames, p95 14 ms, CPU p50 3.9 ms, 0 over 33 ms); Versus INVALID (no POST in that run; an earlier 50 s run had p95 14 ms, CPU 3.5 ms, but focus 0.98). No lever from the architecture doc phase 2 was applied or needed for steady state. **Real finding: the web player freezes for about 2-4 s (up to 23 s on a loaded PC) when a level first starts**, probably the policy and shaders loading; not fixed. Not measured: weaker laptop, Firefox, `--desktop` baseline, `--sweep`. |
| `player_mlp_gen_s1` | Trained on endless generated levels (difficulty 0.5), shaped rewards, 6M steps (interrupted at 3.42M, resumed from the 3.4M checkpoint) | Final mean training reward ≈2.5–2.6. **Eval: held-out d0.5 94.5%** (5.5% deaths; 94 of 100 levels solved by a majority), **held-out d1.0 83.4%** (16.6% deaths), **Level_00 59.1%** (40.9% deaths). Mid-run (≈2.2M) held-out d0.5 was 90.4%. Generalizes within the generator's distribution; the hand-made level's overhang above a pit landing is out of distribution. Baseline `player_mlp_shaped_s1` on held-out d1.0: 7.3%. |
| `player_mlp_shaped_s1` | Death -0.25 (was -1), progress 0.05/unit (was 0.01), 20 s limit. *Old physics (friction 0.4).* | **Solves Level_00.** Mean reward rose from 0.33 to 2.66 by ~660k steps (max ≈ 2.75). At ~700k steps: 98.6% reached the exit, ~4.26 s per episode (scripted bot: 4.12 s). **Final (2M steps): 100% of the last 1,280 agent-episodes**, mean reward 2.698. Policy: `Player.onnx`. **Eval (new physics, 2026-10-01):** Level_00 99.7%, **held-out generated levels 4.0%** (86% deaths; only 4 of 100 levels are solved by a majority of agents). It memorized one level: the overfitting baseline for the paper. |
| `player_mlp_s1` | Baseline: default rewards (exit +1, death -1, progress 0.01/unit, -0.001/s), 30 s limit, 128×2 MLP | Stopped at 680k steps. Mean reward plateaued at about +0.05. **0 of 2,208 agent-episodes reached the exit** (152 died, 2,056 timed out). Reward ≈ 0.01 × progress − 0.03 puts the agents about 8–10 units toward the exit, around the first pit, then idling (inferred from the reward, not watched yet): dying costs more than progress pays. Local optimum. |
