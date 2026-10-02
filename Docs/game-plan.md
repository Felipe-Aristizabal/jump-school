# Game Plan (2026-10-02)

**Direction (decided 2026-10-02): game first.** Polish a playable web game, then resume the paper track (`paper-plan.md`), which reuses everything built here.

## Decisions
| Topic | Decision |
|---|---|
| Core experience | Three modes: **Versus** (you play while the AI Mastermind edits the level against you), **Race** (you vs. trained agents to the exit, ghost-style), **Watch** (spectate agents learning or playing, with live stats) |
| Platform | **Web on itch.io** first (keyboard + gamepad) |
| Polish areas | Game feel, HUD + menus, levels + content, camera + presentation |
| Assets | Kenney CC0 packs (audio, UI) as needed, credited in `THIRD_PARTY_NOTICES.md`; ask before each download |
| Mastermind reward | **Regret (PAIRED-style):** Mastermind reward = antagonist players' return − protagonist players' return. Our episodes already hold many players, so half run the protagonist policy and half the antagonist, on the same level, at the same time. The checker keeps every edit solvable. |
| Compute | This PC, overnight batches |
| License / public repo | Decide later (repo stays private) |

## Milestones
Each one ends with something playable. Sizes: S = a session, M = a few sessions, L = a week or more of sessions plus overnight training.

| # | Milestone | Size | Needs |
|---|---|---|---|
| M0 | **Housekeeping:** merge phase 5 into `main`; trained policies stored with the project (Git LFS) | S | — |
| M1 | **Agents in the game + web spike:** trained `Player.onnx` plays in-game; a human and N agents in one level; first Web build running an agent in the browser (**go/no-go**) | M | You install *Web Build Support* |
| M2 | **Game feel:** run/jump/fall animation, dust, death and respawn effects, screen shake, sound and music, agents drawn as translucent ghosts | M | Kenney audio pack |
| M3 | **Game structure:** title, mode select (Race / Watch / Versus / Lab), HUD (time, deaths, level, agents home), pause, results screen, level select. Today's Play Setup becomes **Lab** (the research settings). Camera follows the human. | M | Maybe Cinemachine |
| — | **First itch.io release (v0.1, restricted page): Race + Watch** | S | itch.io account |
| M4 | **Content:** vertical generator (towers, stacked platforms, ceilings, overhangs), 5–10 hand-made levels, retrain players on the new distribution (overnight) | L | — |
| M5 | **Mastermind (regret):** edit actions on a grid (place/remove spikes and blocks), protagonist + antagonist player policies, solvability-checked edits, **telegraphed edits** (a warning before a tile changes, so it's fair to humans), overnight training. Then Versus mode: the human is the protagonist. | L | — |
| M6 | **Public web release (v1.0):** all three modes, build size and load-time optimization, itch page (screenshots, controls, credits) | M | License decision |
| M7 | **Paper track resumes:** baselines (random edits, scripted director, PLR), batch script for overnight seed grids, analysis (IQM, CIs, curves), workshop paper | L | Venue research |

**Order:** M0 → M1 → (M2 ∥ M3) → v0.1 → M4 → M5 → M6 → M7. Race and Watch ship before the Mastermind exists. Versus waits for M5.

## Risks (checked early)
- **ML-Agents inference in a browser.** ML-Agents has no web-specific code. The ONNX runs on Unity's Inference Engine, which supports web, but the Academy and sensors in a browser are unverified. M1's spike answers this first. Fallback: run the exported policy directly through Inference Engine without the Agent component.
- **PAIRED online is new ground.** PAIRED designs a level *before* an episode; here the Mastermind edits *during* it. The regret signal is noisier, so start with a coarse edit cadence (every few seconds) and a small edit budget.
- **Fairness for humans in Versus.** An edit under the player's feet is cheap. Rules to design in M5: telegraph delay, no edits within N tiles of a player, the edit budget per level.
- **Web build size and performance** with many agents. Inference cost scales with the agent count, so Watch mode may need fewer agents on the web than on desktop.

## Open questions for later (not blocking)
- Add Cinemachine for the camera, or a small custom follow script? (M3)
- Moving platforms and other dynamic obstacles: worth it? The checker would have to model them. (M4)
- Should Versus have difficulty settings (Mastermind edit budget, telegraph time)? (M5)
