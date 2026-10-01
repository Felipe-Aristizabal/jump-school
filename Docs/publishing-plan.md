# Publishing Plan (2026-10-01)

Three things get published, in this order. Each one needs the one before it.

1. **The code and environment**: a public, citable repository.
2. **The paper**: workshop first, then a full paper.
3. **The web demo**: people play and watch trained agents in the browser.

## Where we stand
- Done: environment, procedural levels with a physics-validated solvability checker, training/eval pipeline, one generalization result (single-level policy fails on held-out levels, generated-level policy succeeds).
- **Not novel yet.** "Training on procedurally generated levels generalizes better than training on one level" is a known result (Cobbe et al. 2019, *Procgen*). It belongs in the paper as a sanity check, not as the contribution.
- **The contribution is phase 6:** the learned Mastermind that edits the level *during* the episode toward a target success rate, compared against PLR, domain randomization and a scripted director. Nothing is publishable as a research paper until that has results with several seeds.

## 1. Code and environment release
Decisions needed from the author:
- [ ] **License.** Recommended: **MIT**. It matches Tarodev's controller (MIT), Kenney's art is CC0, and ML-Agents (Apache-2.0) is only a package dependency, not copied in. Apache-2.0 also works if you want an explicit patent grant.
- [ ] **Make the GitHub repo public.** It is private today, and reviewers and readers need to reach it. Do it when the paper goes to arXiv, or earlier if you want the community to see it.

Then (cheap, one afternoon):
- `LICENSE` and `CITATION.cff` (GitHub shows a "Cite this repository" button).
- **Zenodo DOI:** connect the repo to Zenodo; every GitHub release gets a permanent DOI to cite in the paper.
- **Trained policies + eval JSONs:** attach to GitHub releases, or publish on the Hugging Face Hub (`mlagents-push-to-hf` exists for ML-Agents models). Git LFS in the repo is the alternative if they must live next to the code.
- **Reproducibility:** each result in the paper names its run id; `manifest.json` already records config, session, seed and commit. Paper runs must start from a clean tree (`dirty: false`).

## 2. The paper
**Path:** workshop paper as soon as phase 6 has first results, then a full paper with the complete experiment grid.

| Step | What | When |
|---|---|---|
| Workshop | 4 pages: environment + checker + first Mastermind result. Candidates: NeurIPS/ICLR workshops on open-endedness (ALOE), IEEE CoG short paper or demo track, the FDG PCG workshop. Workshops are often non-archival, so the full paper can follow. | After phase 6 works on ~3 seeds |
| arXiv | Preprint of the full paper (needs an arXiv cs.LG/cs.AI endorsement if you have no academic email) | At submission time |
| Full paper | 8 pages: all conditions, 5–10 seeds, IQM + bootstrap CIs (`rliable`), ablations. IEEE CoG, AIIDE, or IEEE Transactions on Games (journal, no deadline) | Phases 6–7 |

The **venue-research prompt** (from earlier in this project) covers deadlines, visas for a Colombian author, fees and travel grants. Run it and fold its table in here.

**What the paper needs that doesn't exist yet**, beyond phase 6 itself:
- Baselines: PLR (prioritized level replay) over the generator, domain randomization (random Mastermind), a scripted director.
- Several seeds per condition, and held-out evaluation at several difficulties (`eval_heldout.json`, `eval_heldout_hard.json`).
- A **richer generator**. Current levels are flat (all action is in the bottom third of the frame), so reviewers will call them easy. Add vertical structure: towers, multi-level platforms, ceilings.
- Figures: learning curves (TensorBoard → plots), example levels (`Docs/images`), Mastermind edit timelines.
- A related-work section: UED (PAIRED, PLR, ACCEL), PCG via RL (PCGRL, ARLPCG), RARL, dynamic difficulty adjustment.

## 3. Web demo
**Goal:** a browser page where people play the levels and watch trained agents, linked from the paper and the README.
- **Blocked on:** the Web Build Support module (install it via Unity Hub ▸ Installs ▸ 6000.6.3f1 ▸ Add modules).
- **Missing feature:** loading a trained policy in-game. Today `PlayerAgent` has no model, so the `RL` brain falls back to the keyboard. Plan: import `Player.onnx` into `Assets/_Project/Data/Policies/`, then `PlayerAgent.AddTo` assigns it to `BehaviorParameters.Model` (inference runs on Unity's Inference Engine, which supports Web).
- **Hosting:** **itch.io** (free, built for Unity Web builds, handles compression) for players; **GitHub Pages** for the paper's project page (serve uncompressed or gzip with Unity's decompression fallback, since Pages can't set Brotli headers).
- Training stays offline: the browser build is inference only (no gRPC).

## Order of work
1. Phase 6 (Mastermind) → first result → workshop paper.
2. In parallel, cheap: license, CITATION.cff, in-game policy loading, web build to itch.io.
3. Full experiment grid → full paper → public repo + Zenodo release + arXiv on the same day.
