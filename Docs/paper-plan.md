# Paper Plan (2026-09-30)

Companion to `ai-platformer-master-plan.md`. This file tracks the research track: what we claim, what we must measure, and the order we build it in.

## Research question (paper #1)
**Can an RL "AI Director" that edits the level *during* an episode keep a population of RL players at a target success rate, and do players trained against it generalize better to held-out levels than players trained without it?**

- Gap: UED methods (PAIRED, PLR, ACCEL) design levels *before* an episode. RARL's adversary perturbs forces, not level structure. Online, structural, learned level editing against a population is less explored.
- Venues: IEEE CoG, AIIDE, FDG/PCG workshop, ALOE workshop, IEEE ToG. Venue/visa research is a separate task.
- **Paper #2 (later, reuses the pipeline):** FlyBrain Path A, a connectome-topology policy vs. a degree-matched random graph vs. a parameter-matched MLP. Brain and training regime are never varied together.

## Decisions
- **Mastermind reward (decided 2026-10-02): regret, PAIRED-style.** Reward = antagonist players' return − protagonist players' return on the same level, with half of each episode's players running each policy; every edit must keep the level solvable. Target-success-rate and pure adversarial/cooperative rewards become ablations. Build order: `game-plan.md` M5 (game first, decided the same day).
- **Solvability is enforced, not learned:** an edit that makes the exit unreachable from the spawn is rejected (reachability search over tiles + jump arcs).
- Players share one policy and don't interact, so "multi-agent" means Mastermind vs. a population.
- Euclidean progress shaping for now. Swap to path distance (the same reachability search) when levels need detours.

## Phases (each ends with something runnable)
| # | Deliverable | Status |
|---|---|---|
| 1 | `EpisodeManager`: exit/death/timeout, per-player rewards, waits for all players, in-place reset, `[episode]` JSON log, `[session]` run manifest with the real seed | done |
| 2 | `ScriptedBrain` baseline + PlayMode smoke test (episode ends and resets) | done |
| 3 | Training entry point: `-session file.json` skips the menu (not PlayerPrefs), batch-mode guard, the trainer owns `Time.timeScale` while training | done |
| 4 | ML-Agents + plain MLP player on fixed levels. ~79k agent-steps/s per headless instance, so Unity is not the bottleneck. Default rewards → stand-still local optimum (death -1 dominates); shaped (death -0.25, progress 0.05) → 98.6% success on Level_00 in ~700k steps. Run log: Training/README.md | done |
| 5 | Procedural level generator + reachability checker; train/test split. **Done:** `LevelGenerator` (seeded heightmap of pits, steps, spikes and platforms; only checker-approved levels; difficulty 0–1), runtime painting (`GeneratedLevels`), checker-vs-physics fidelity test (94.4% agreement, **0 optimistic errors** in 2,226 replays; fixed player friction along the way), split = train seeds [0, 1e6) vs held-out 1,000,000–1,000,099 + Level_00, `eval.py`. Results (1 seed): Level_00-only policy 99.7% Level_00 / 4.0% held-out d0.5 / 7.3% held-out d1.0; generated-levels policy 59.1% / **94.5%** / **83.4%**. Known limit: the generator makes flat levels, so the hand-made overhang is out of distribution | done |
| 6 | Mastermind: small action space (place/remove a hazard or block on a coarse grid, every `MastermindInterval` s, budget `MaxGadgets`), target-rate reward | todo |
| 7 | Experiments (below), figures, write-up, release env + configs | todo |

## Experiments
- **Conditions:** no Mastermind (fixed levels) · domain randomization (random edits) · scripted director (rule-based DDA) · PLR over generated levels · learned director (ours) · ablations: adversarial / cooperative reward, no solvability check.
- **Metrics:** held-out level success rate (main) · |achieved - target| success rate (director quality) · fraction of solvable edits · level diversity (edit-distance between episodes) · sample efficiency.
- **Statistics:** 5–10 seeds per condition, IQM with stratified bootstrap 95% CIs (`rliable`). Every run logs config, seed, commit hash and checkpoint pair.
- **Threats to note:** a single game is a weak generality claim (mitigate with several level families) · Unity throughput caps the step budget · no human study, so make no "fun" claims.
