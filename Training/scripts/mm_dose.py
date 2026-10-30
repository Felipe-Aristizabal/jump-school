"""B4 dose-response probe: does ANY edit dose, placed by the scripted director under the real edit rules, raise PAIRED regret
on the frozen Mirror_v1 twin teams? Trainer-less: launches the Train build once per env with a derived session, parses the
build's `[mastermind] {json}` lines, pairs every cell with the k=0 cell on the same levels and judges the curve.

    python Training/scripts/mm_dose.py --smoke                  # k0 + one k>0 cell, 200 episodes/env, prints episodes/s
    python Training/scripts/mm_dose.py --stage 0                # harness gate: k0 and k0 again (A/A)
    python Training/scripts/mm_dose.py --stage 1,2,3            # the curve (stage 4 needs MastermindCoarseCell in the build)
    python Training/scripts/mm_dose.py --run-id dose-x --report # re-analyse an existing run, no Unity
    python Training/scripts/mm_dose.py --self-check             # synthetic logs, no Unity

Stages (spikes, CoarseCell 2, Mirror_v1 twins, 16 players, 20 s; rules = interval / telegraph / min distance):
  0 harness       trained 1.0/1.0/3: k0, k0b (A/A)
  1 trained rules trained: Random and AheadOfLeader x k{1,2,3,5}
  2 probe rules   probe 0.25/0.25/1: Random and AheadOfLeader x k{2,4,8,16} (k0 is shared with stage 0: no edits = identical)
  3 exploit check AheadOfProtagonist (diagnostic only): trained k{2,5}, probe k{4,16}
  4 bigger edits  probe, AheadOfLeader k{4,16} with "MastermindCoarseCell": 4 (gated by the owner; the C# field is not built yet)
A cell = `--envs` (4) build processes in parallel; env e plays level seeds 500*e .. 500*e+499 (LevelCount 500, MaxEpisodes 500), so
episode i of env e is the same level in every cell and d = metric_k - metric_0 is paired per (env, episode). Replicates are
disjoint level blocks, not `Seed`. Output: results/<run-id>/{manifest.json, dose.json, summary.md, cells/<cell>/env<e>.log + session.json}.
Resumable: a cell whose env logs already hold every episode (N or N-1 lines, the MaxEpisodes quit can skip the last; more than N is
rejected) and whose stored session equals the derived one is not rerun. The manifest stores the build / session identity (Train exe
size+mtime, game dll md5, base session md5, Mirror_v1 md5, envs, episodes); resuming a run id against another identity is refused.
Gate tolerance: max(0.01, 3 x the standard error of the k0 mean); `--smoke` only reports the gate (informational), A/A still counts.
Ctrl+C or results/<run-id>/STOP ends the run cleanly between processes (the manifest says how it ended).
"""
import argparse
import datetime
import hashlib
import json
import math
import os
import re
import subprocess
import sys
import time

import numpy as np

from _common import (GOOD_ENDS, PLAYER, RESULTS, ROOT, STOP_FILE, env_provenance, generator_digest, git_provenance, kill_tree,
                     md5, new_process_group, tool_versions)
from mm_readout import FAIR_SHARE

BASE_SESSION = ROOT / "Training" / "sessions" / "probe_director.json"
MIRROR_ONNX = ROOT / "Assets" / "_Project" / "Data" / "Resources" / "Policies" / "PlayerPolicy_Mirror_v1.onnx"
LEVELS_PER_ENV = 500
PLACEMENTS = {"Random": 0, "AheadOfLeader": 1, "AheadOfProtagonist": 2}
SHORT = {"Random": "rand", "AheadOfLeader": "lead", "AheadOfProtagonist": "prot"}
RULES = {  # interval, telegraph, min distance
    "trained": {"MastermindInterval": 1.0, "MastermindTelegraph": 1.0, "MastermindMinDistance": 3},
    "probe": {"MastermindInterval": 0.25, "MastermindTelegraph": 0.25, "MastermindMinDistance": 1},
}
BOOT = 10_000
CI_LEVEL = 0.95
MOVES_MEAN = 0.10   # "moves": CI lower bound > 0 and mean >= this (thresholds accepted by the owner, Q5)
FLAT_BAND = 0.05    # "flat": CI inside +-this
HURT_PTS = 0.05     # "edits hurt": mean team success drops by this much
SUCCESS_FLAT = 0.02
GATE_REGRET, GATE_REGRET_TOL = 0.174, 0.01      # vs noedit_s2; tolerance = max(this floor, GATE_SE x measured SE of the k0 mean)
GATE_SUCCESS, GATE_SUCCESS_TOL = 0.90, 0.01
GATE_SE = 3.0
MIN_APPLIED = 1.5
METRICS = ("Regret", "ProSuccess", "AntaSuccess", "Deaths")
LINE = re.compile(r"\[mastermind\]\s*(\{.*\})")


# ---------------------------------------------------------------- cells

def cell(name, stage, placement, rules, k, coarse=None):
    return {"name": name, "stage": stage, "placement": placement, "rules": rules, "k": k, "coarse": coarse}


def cells_for(stage):
    out = []
    if stage == 0:
        out = [cell("k0", 0, "Random", "trained", 0), cell("k0b", 0, "Random", "trained", 0)]
    elif stage == 1:
        out = [cell(f"{SHORT[p]}_trained_k{k}", 1, p, "trained", k) for p in ("Random", "AheadOfLeader") for k in (1, 2, 3, 5)]
    elif stage == 2:
        out = [cell(f"{SHORT[p]}_probe_k{k}", 2, p, "probe", k) for p in ("Random", "AheadOfLeader") for k in (2, 4, 8, 16)]
    elif stage == 3:
        out = [cell(f"prot_{r}_k{k}", 3, "AheadOfProtagonist", r, k) for r, ks in (("trained", (2, 5)), ("probe", (4, 16))) for k in ks]
    elif stage == 4:
        out = [cell(f"lead_probe_k{k}_c4", 4, "AheadOfLeader", "probe", k, coarse=4) for k in (4, 16)]
    else:
        raise SystemExit(f"unknown stage {stage} (0-4)")
    return out


def plan(stages):
    """Cells to run, k0 first (every stage is paired against it; stage 2 shares it)."""
    out = {}
    for c in cells_for(0)[:1]:
        out[c["name"]] = c
    for s in stages:
        for c in cells_for(s):
            out.setdefault(c["name"], c)
    return list(out.values())


def derive_session(base, c, env, episodes, envs):
    s = dict(base)
    s.update(RULES[c["rules"]])
    s.update({"Mastermind": 1, "DirectorPlacement": PLACEMENTS[c["placement"]], "MaxGadgets": c["k"],
              "LevelSeedBase": LEVELS_PER_ENV * env, "LevelCount": LEVELS_PER_ENV, "MaxEpisodes": episodes,
              "Seed": 1000 + env})
    if c["coarse"]:
        s["MastermindCoarseCell"] = c["coarse"]
    return s


# ---------------------------------------------------------------- log parsing

def parse_log(text):
    """{episode: record} from `[mastermind] {json}` lines. Malformed lines are skipped, a repeated episode keeps the first."""
    out = {}
    for m in LINE.finditer(text):
        try:
            r = json.loads(m.group(1))
            out.setdefault(int(r["Episode"]), r)
        except (ValueError, KeyError, TypeError):
            continue
    return out


def trim(records, episodes):
    """(kept, dropped count): records with an episode index outside 0..episodes-1 are ignored. The MaxEpisodes quit can let one extra
    episode through (index == episodes); it is never analysed, only counted."""
    kept = {i: r for i, r in records.items() if 0 <= i < episodes}
    return kept, len(records) - len(kept)


def complete(records, episodes):
    """Every episode 0..N-1 present, or 0..N-2 (the MaxEpisodes quit may skip the last line). Extra records (>= N) are ignored."""
    kept, _ = trim(records, episodes)
    return all(i in kept for i in range(episodes - 1))


def deaths(r):
    return r.get("ProDead", 0) + r.get("AntaDead", 0)


def load_cell(cell_dir, envs, episodes=None):
    """({(env, episode): record}, extra records dropped) over every env log present; records >= episodes are trimmed."""
    out = {}
    dropped = 0
    for e in range(envs):
        p = cell_dir / f"env{e}.log"
        if p.exists():
            recs = parse_log(p.read_text(errors="replace"))
            if episodes is not None:
                recs, n = trim(recs, episodes)
                dropped += n
            for ep, r in recs.items():
                out[(e, ep)] = r
    return out, dropped


# ---------------------------------------------------------------- statistics

def bootstrap_ci(d, boot=BOOT, seed=12345, level=CI_LEVEL):
    """Mean and percentile CI of a paired difference vector, resampling levels (one pair = one level = one cluster)."""
    d = np.asarray(d, dtype=float)
    n = len(d)
    if n == 0:
        return {"mean": None, "lo": None, "hi": None, "n": 0}
    rng = np.random.default_rng(seed)
    means = np.empty(boot)
    chunk = max(1, min(boot, 2_000_000 // n))
    for i in range(0, boot, chunk):
        m = min(chunk, boot - i)
        means[i:i + m] = d[rng.integers(0, n, (m, n))].mean(axis=1)
    a = (1 - level) / 2
    return {"mean": float(d.mean()), "lo": float(np.quantile(means, a)), "hi": float(np.quantile(means, 1 - a)), "n": n}


def metrics(r):
    return {"Regret": r["Regret"], "ProSuccess": r["ProSuccess"], "AntaSuccess": r["AntaSuccess"], "Deaths": deaths(r)}


def summarize(recs0, recs):
    """Per-cell numbers vs the k=0 records, paired on the keys both have."""
    keys = sorted(set(recs0) & set(recs))
    level_mismatch = sum(1 for k in keys if recs0[k].get("Level") != recs[k].get("Level"))
    out = {"n": len(recs), "paired": len(keys), "level_mismatch": level_mismatch}
    if keys:  # every mean below is over the paired keys: the same record set as the deltas
        pr = [recs[k] for k in keys]
        out["applied_per_episode"] = float(np.mean([r["Applied"] for r in pr]))
        out["scheduled_per_episode"] = float(np.mean([r["Scheduled"] for r in pr]))
        out["cancelled_per_episode"] = float(np.mean([r["Cancelled"] for r in pr]))
        out["anta_reward"] = float(np.mean([r["AntaReward"] for r in pr]))
        out["base_anta_reward"] = float(np.mean([recs0[k]["AntaReward"] for k in keys]))
        for m in ("Regret", "ProSuccess", "AntaSuccess"):
            out["mean_" + m] = float(np.mean([r[m] for r in pr]))
        if len(pr) > 1:
            out["se_Regret"] = float(np.std([r["Regret"] for r in pr], ddof=1) / math.sqrt(len(pr)))
            out["se_Success"] = float(np.std([(r["ProSuccess"] + r["AntaSuccess"]) / 2 for r in pr], ddof=1) / math.sqrt(len(pr)))
    for m in METRICS:
        d = [metrics(recs[k])[m] - metrics(recs0[k])[m] for k in keys]
        out["d_" + m] = bootstrap_ci(d)
    d_succ = [(recs[k]["ProSuccess"] + recs[k]["AntaSuccess"]) / 2 - (recs0[k]["ProSuccess"] + recs0[k]["AntaSuccess"]) / 2 for k in keys]
    out["d_Success"] = bootstrap_ci(d_succ)
    return out


def ols_slope(points):
    """Slope of d_regret on applied/episode over (applied, d_regret) points (the k=0 point (0, 0) included by the caller)."""
    if len(points) < 2:
        return None
    x = np.array([p[0] for p in points])
    y = np.array([p[1] for p in points])
    vx = ((x - x.mean()) ** 2).sum()
    return None if vx == 0 else float(((x - x.mean()) * (y - y.mean())).sum() / vx)


def moves(ci):
    return ci["lo"] is not None and ci["lo"] > 0 and ci["mean"] >= MOVES_MEAN


def flat(ci):
    return ci["lo"] is not None and ci["lo"] >= -FLAT_BAND and ci["hi"] <= FLAT_BAND


def fair(s, base):
    """AntaReward vs k0 over the same paired keys (`base_anta_reward`); falls back to the k0 cell's own mean."""
    ref = s.get("base_anta_reward")
    if ref is None and base is not None:
        ref = base.get("anta_reward")
    return ref is not None and s.get("anta_reward") is not None and s["anta_reward"] >= FAIR_SHARE * ref


def gate(base, aa, strict=True):
    """Stage 0: k0 regret vs noedit_s2 0.174 and success vs 0.90, each within max(floor, 3 SE of the k0 mean) (a fixed +-0.01 is about
    1 SE of a 2,000-episode mean and failed a correct harness ~30%), and the A/A delta CI contains 0. strict=False (--smoke, 800
    episodes): the level checks are informational (None), only A/A can fail."""
    if base is None:
        return None
    checks = []
    r, s = base["mean_Regret"], (base["mean_ProSuccess"] + base["mean_AntaSuccess"]) / 2
    se_r, se_s = base.get("se_Regret", 0.0), base.get("se_Success", 0.0)
    tr, ts = max(GATE_REGRET_TOL, GATE_SE * se_r), max(GATE_SUCCESS_TOL, GATE_SE * se_s)
    note = "" if strict else " (informational)"
    checks.append(("k0 regret", (abs(r - GATE_REGRET) <= tr) if strict else None, f"{r:.3f} vs {GATE_REGRET} +- {tr:.3f} (3 SE, SE {se_r:.4f}){note}"))
    checks.append(("k0 success", (abs(s - GATE_SUCCESS) <= ts) if strict else None, f"{s:.3f} vs {GATE_SUCCESS} +- {ts:.3f} (3 SE, SE {se_s:.4f}){note}"))
    if aa is not None:
        ci = aa["d_Regret"]
        if ci["n"] == 0:
            checks.append(("A/A regret delta contains 0", False, "no paired episodes"))
        else:
            vac = ci["lo"] == 0 == ci["hi"]
            checks.append(("A/A regret delta contains 0", ci["lo"] <= 0 <= ci["hi"], f"{ci['mean']:+.4f} [{ci['lo']:+.4f}, {ci['hi']:+.4f}]" +
                           ("; identical logs: the build is deterministic, so this only shows reruns reproduce and cannot detect noise" if vac else "")))
    else:
        checks.append(("A/A regret delta contains 0", None, "k0b not run"))
    return checks


def verdict(res, strict=True):
    """Decision criteria 1-6 of the architecture doc. res = {cell name: {**cell def, **summary}}. Returns (lines, harness_ok)."""
    base = res.get("k0")
    lines = []
    g = gate(base, res.get("k0b"), strict)
    harness_ok = None if g is None else all(c[1] for c in g if c[1] is not None)
    if harness_ok is False:
        return ["1. HARNESS GATE FAILED: stop, the harness is wrong, not the director (" +
                "; ".join(f"{n}: {d}" for n, ok, d in g if ok is False) + ")."], False
    scored = {n: c for n, c in res.items() if n not in ("k0", "k0b") and c.get("d_Regret") and c["d_Regret"]["n"]}
    blind = {n: c for n, c in scored.items() if c["placement"] != "AheadOfProtagonist"}
    lead = {n: c for n, c in blind.items() if c["placement"] == "AheadOfLeader"}
    prot = {n: c for n, c in scored.items() if c["placement"] == "AheadOfProtagonist"}
    if not scored:
        return ["No dose cells with data yet."], harness_ok

    def hit(group, rules):
        return [n for n, c in group.items() if c["rules"] == rules and moves(c["d_Regret"])]

    lead_trained = [n for n in hit(lead, "trained") if fair(res[n], base) and res[n]["applied_per_episode"] >= MIN_APPLIED]
    lead_probe = hit(lead, "probe")
    blind_trained = [c for c in blind.values() if c["rules"] == "trained"]
    blind_probe = [c for c in blind.values() if c["rules"] == "probe"]
    top = lambda cs: max(cs, key=lambda c: c["k"]) if cs else None
    lines.append("1. harness gate: " + ("passed" if harness_ok else "not fully checked (stage 0 incomplete)") + ".")
    if lead_trained:
        lines.append(f"2. MASTERMIND LEARNING IS THE PROBLEM: AheadOfLeader moves regret at the trained rules with FAIR and >= {MIN_APPLIED} "
                     f"applied/episode ({', '.join(lead_trained)}). Next: pack-relative action space and/or behaviour cloning from the director.")
    elif lead_probe and lead_trained == [] and any(c["rules"] == "trained" for c in lead.values()) and \
            all(flat(c["d_Regret"]) for c in lead.values() if c["rules"] == "trained"):
        lines.append(f"3. THE FAIRNESS TIMING IS THE LIMIT: flat at the trained rules, moves at the probe rules ({', '.join(lead_probe)}). "
                     "Owner trades telegraph/min distance vs adversary strength.")
    elif blind and all(flat(c["d_Regret"]) for c in blind.values()) and \
            any(c["d_Success"]["mean"] is not None and c["d_Success"]["mean"] <= -HURT_PTS for c in blind.values()):
        lines.append("4. EDITS CAN'T HELP ON TWIN TEAMS: every team-blind cell is flat but success drops >= 5 pts. "
                     "Next: asymmetric teams (07 experiment C) or another regret estimate, not a learner change.")
    elif blind_probe and all(flat(c["d_Regret"]) for c in blind.values()) and \
            abs(top(blind_probe)["d_Success"]["mean"]) < SUCCESS_FLAT:
        lines.append("5. EDITS TOO WEAK: regret and success both flat at the highest probe dose. Next: stage 4 (bigger cells) or other edit kinds; "
                     "if stage 4 is flat too, record 'these edits cannot help'.")
    elif prot and any(moves(c["d_Regret"]) for c in prot.values()) and not any(moves(c["d_Regret"]) for c in blind.values()):
        lines.append("6. ONLY THE EXPLOIT MOVES: AheadOfProtagonist moves, the team-blind cells do not. Regret is gamed by timing, not difficulty: "
                     "a product question for the owner.")
    else:
        lines.append("No criterion 2-6 matched cleanly with the stages run so far; read the table (mixed or partial result).")
    if not prot:
        lines.append("(stage 3 not run: criterion 6 cannot be judged)")
    return lines, harness_ok


def analyse(run_dir, envs, strict=True, episodes=None):
    """Read every cell dir of a run and build dose.json's content."""
    cells_dir = run_dir / "cells"
    defs = {}
    for s in range(5):
        for c in cells_for(s):
            defs[c["name"]] = c
    recs = {}
    extra = {}
    for d in sorted(p for p in cells_dir.glob("*") if p.is_dir()) if cells_dir.exists() else []:
        if d.name in defs:
            r, n = load_cell(d, envs, episodes)
            extra[d.name] = n
            if r:
                recs[d.name] = r
    res = {}
    r0 = recs.get("k0")
    if r0:
        for n, r in recs.items():
            res[n] = {**defs[n], **summarize(r0, r)}
    slopes = {}
    groups = {}
    for n, c in res.items():
        if n == "k0b":
            continue
        groups.setdefault((c["placement"], c["rules"]), []).append(c)
    for (p, rules), cs in groups.items():
        pts = [(0.0, 0.0)] + [(c["applied_per_episode"], c["d_Regret"]["mean"]) for c in cs if c["k"] > 0]
        slopes[f"{SHORT[p]}_{rules}"] = ols_slope(pts) if len(pts) > 2 else None
    lines, harness_ok = verdict(res, strict) if res else (["No data."], None)
    base = res.get("k0")
    for n, c in res.items():
        c["fair"] = fair(c, base) if n not in ("k0", "k0b") else None
        c["moves"] = moves(c["d_Regret"]) if n != "k0" else None
        c["flat"] = flat(c["d_Regret"]) if n != "k0" else None
    return {"cells": res, "extra_records_dropped": extra, "slopes_regret_per_applied_edit": slopes, "verdict": lines, "harness_ok": harness_ok,
            "gate": gate(base, res.get("k0b"), strict) if base else None, "strict_gate": strict,
            "thresholds": {"moves": f"CI lo > 0 and mean >= {MOVES_MEAN}", "flat": f"CI inside +-{FLAT_BAND}", "fair": f"AntaReward >= {FAIR_SHARE} x k0 (paired episodes)",
                           "bootstrap": f"{BOOT} resamples over levels, {CI_LEVEL:.0%}"}}


def ci_txt(ci, digits=3):
    if ci["mean"] is None:
        return "-"
    return f"{ci['mean']:+.{digits}f} [{ci['lo']:+.{digits}f}, {ci['hi']:+.{digits}f}]"


def summary_md(run_id, out):
    rows = ["| cell | placement | rules | k | n | applied/ep | regret | d_regret [95% CI] | d_ProSucc | d_AntaSucc | d_deaths | FAIR | verdict |",
            "|---|---|---|---|---|---|---|---|---|---|---|---|---|"]
    for n, c in out["cells"].items():
        tag = "base" if n == "k0" else ("moves" if c["moves"] else "flat" if c["flat"] else "mixed")
        rows.append(f"| {n} | {c['placement']} | {c['rules']} | {c['k']} | {c['paired']} | {c.get('applied_per_episode', 0):.2f} | "
                    f"{c.get('mean_Regret', float('nan')):.3f} | {ci_txt(c['d_Regret'])} | {ci_txt(c['d_ProSuccess'], 3)} | {ci_txt(c['d_AntaSuccess'], 3)} | "
                    f"{ci_txt(c['d_Deaths'], 2)} | {'-' if c['fair'] is None else ('yes' if c['fair'] else 'NO')} | {tag} |")
    md = [f"# {run_id}", "", "Every per-cell mean (regret, applied/ep, AntaReward for FAIR) is over the episodes paired with k0, the same set as the deltas; n = paired episodes.", "", *rows, "", "OLS slope of d_regret per applied edit (k=0 point included): " +
          (", ".join(f"{k} {v:+.4f}" if v is not None else f"{k} n/a" for k, v in out["slopes_regret_per_applied_edit"].items()) or "n/a"), ""]
    if out["gate"]:
        md += ["Harness gate" + ("" if out.get("strict_gate", True) else " (smoke: level checks informational, only A/A can fail)") + ":", *[f"- {n}: {'PASS' if ok else 'FAIL' if ok is False else 'n/a'} ({d})" for n, ok, d in out["gate"]], ""]
    dropped = out.get("extra_records_dropped", {})
    md += [f"extra records dropped: {sum(dropped.values())}" + "".join(f" ({n}: {v})" for n, v in dropped.items() if v) +
           " (episode index >= --episodes, trimmed from the analysis)", ""]
    bad = [n for n, c in out["cells"].items() if c["level_mismatch"]]
    if bad:
        md += [f"WARNING: Level differs between the cell and k0 for paired episodes in {', '.join(bad)}: the pairing is not valid there.", ""]
    md += ["Verdict:", *[f"- {v}" for v in out["verdict"]], "", "Thresholds: " + "; ".join(f"{k}: {v}" for k, v in out["thresholds"].items())]
    return "\n".join(md) + "\n"


# ---------------------------------------------------------------- running

def stop_requested(run_dir):
    return (run_dir / STOP_FILE).exists()


def run_cell(c, base, run_dir, envs, episodes, timeout):
    """Run the cell's env processes in parallel. Returns (wall seconds or None if skipped, outcome)."""
    cdir = run_dir / "cells" / c["name"]
    cdir.mkdir(parents=True, exist_ok=True)
    todo = []
    for e in range(envs):
        log = cdir / f"env{e}.log"
        sess = derive_session(base, c, e, episodes, envs)
        sp = cdir / f"env{e}.session.json"
        text = json.dumps(sess, indent=1)
        if log.exists() and sp.exists() and sp.read_text() == text and complete(parse_log(log.read_text(errors="replace")), episodes):
            continue  # same session and a full log; a different stored session means the log is stale and is rerun
        sp.write_text(text)
        todo.append((e, sp, log))
    if not todo:
        return None, "skipped (complete)"
    t0 = time.time()
    procs = []
    try:
        for e, sp, log in todo:
            procs.append((e, log, subprocess.Popen([str(PLAYER), "-batchmode", "-nographics", "-session", str(sp), "-logFile", str(log)],
                                                   cwd=ROOT, **new_process_group())))
        deadline = t0 + timeout
        while any(p.poll() is None for _, _, p in procs):
            if stop_requested(run_dir):
                raise KeyboardInterrupt
            if time.time() > deadline:
                for _, _, p in procs:
                    if p.poll() is None:
                        kill_tree(p)
                return time.time() - t0, f"timeout after {timeout}s"
            time.sleep(1)
    except KeyboardInterrupt:
        for _, _, p in procs:
            if p.poll() is None:
                kill_tree(p)
        raise
    wall = time.time() - t0
    bad = [e for e, log, p in procs if p.returncode != 0 or not complete(parse_log(log.read_text(errors="replace")), episodes)]
    return wall, ("ok" if not bad else f"env(s) {bad} failed or incomplete (see env<e>.log)")


def identity(envs, episodes):
    """What a resumed run must share with the run that wrote its logs: build, base session, policy, shape."""
    exe = PLAYER
    dlls = sorted((exe.parent / f"{exe.stem}_Data" / "Managed").glob("RLPlatform.*.dll"))
    return {"exe_size": exe.stat().st_size if exe.exists() else None, "exe_mtime": int(exe.stat().st_mtime) if exe.exists() else None,
            "game_dlls_md5": hashlib.md5("".join(md5(d) for d in dlls).encode()).hexdigest() if dlls else None,
            "base_session_md5": md5(BASE_SESSION), "mirror_v1_onnx_md5": md5(MIRROR_ONNX) if MIRROR_ONNX.exists() else None,
            "envs": envs, "episodes_per_env": episodes, "levels_per_env": LEVELS_PER_ENV}


def read_manifest(run_dir):
    p = run_dir / "manifest.json"
    try:
        return json.loads(p.read_text()) if p.exists() else None
    except ValueError:
        return None


def identity_mismatch(old, new):
    """Keys that differ between the stored identity and this one. A manifest from before identities existed (None) is accepted."""
    if not old:
        return []
    return [k for k in new if k in old and old[k] != new[k]]


def write_manifest(run_dir, args, cells, ended, extra=None, smoke=False):
    """Never blindly overwrites: keeps created_utc, the argv history and earlier rates of the run it resumes."""
    prov, patch = git_provenance()
    if patch:
        (run_dir / "code.patch").write_bytes(patch)
    old = read_manifest(run_dir) or {}
    rates = {**old.get("rates", {}), **(extra or {}).get("rates", {})}
    m = {"script": "mm_dose.py", "argv": sys.argv[1:], "argv_history": old.get("argv_history", []) + [sys.argv[1:]],
         "created_utc": old.get("created_utc") or datetime.datetime.now(datetime.timezone.utc).isoformat(timespec="seconds"),
         "updated_utc": datetime.datetime.now(datetime.timezone.utc).isoformat(timespec="seconds"),
         "git": prov, "build": env_provenance({}), "identity": identity(args.envs, args.episodes), "tools": tool_versions(),
         "generator": generator_digest(), "mirror_v1_onnx_md5": md5(MIRROR_ONNX) if MIRROR_ONNX.exists() else None,
         "base_session": json.loads(BASE_SESSION.read_text()), "envs": args.envs, "episodes_per_env": args.episodes,
         "levels_per_env": LEVELS_PER_ENV, "cells": sorted(set(old.get("cells", [])) | {c["name"] for c in cells}), "smoke": smoke or old.get("smoke", False),
         "ended": ended, **{k: v for k, v in (extra or {}).items() if k != "rates"}, "rates": rates}
    (run_dir / "manifest.json").write_text(json.dumps(m, indent=1))


def report(run_dir, run_id, envs, episodes=None):
    man = read_manifest(run_dir) or {}
    out = analyse(run_dir, envs, strict=not man.get("smoke", False), episodes=episodes or man.get("episodes_per_env"))
    (run_dir / "dose.json").write_text(json.dumps(out, indent=1))
    md = summary_md(run_id, out)
    (run_dir / "summary.md").write_text(md)
    print(md)
    return out


def smoke(run_id):
    run_id = run_id or "dose-smoke-" + datetime.datetime.now(datetime.timezone.utc).strftime("%Y%m%d-%H%M%S")
    run_dir = RESULTS / run_id
    cs = [cell("k0", 0, "Random", "trained", 0), cell("lead_trained_k3", 1, "AheadOfLeader", "trained", 3)]
    return run_dir, run_id, cs, 200


# ---------------------------------------------------------------- self-check

def synth_lines(n, rng, regret_shift=0.0, applied=0.0, start=0):
    lines = ["noise line", "[mastermind] {not json"]
    for i in range(start, start + n):
        base = float(rng.normal(0.17, 0.4))
        r = {"Episode": i, "Level": f"gen#{i}", "Kind": "Scripted", "Scheduled": 3, "Applied": int(applied), "Cancelled": 0,
             "Regret": base + regret_shift, "BestAntagonist": 1.0, "MeanProtagonist": 0.8, "ProReward": 0.8, "AntaReward": 0.8,
             "ProSuccess": 0.9, "AntaSuccess": 0.9, "ProDead": 1, "AntaDead": 1}
        lines.append(f"[mastermind] {json.dumps(r)}")
        if i % 7 == 0:
            lines.append(f"[mastermind] {json.dumps(r)}")  # duplicate
    return lines


def self_check():
    fails = []

    def check(name, ok):
        print(("ok   " if ok else "FAIL ") + name)
        if not ok:
            fails.append(name)

    rng = np.random.default_rng(1)
    # parser: junk skipped, duplicates dropped, N and N-1 complete, N-2 not
    recs = parse_log("\n".join(synth_lines(100, rng)))
    check("parser keeps 100 unique episodes, skips junk", len(recs) == 100 and sorted(recs) == list(range(100)))
    check("complete accepts N", complete(recs, 100))
    check("complete accepts N-1", complete({k: v for k, v in recs.items() if k != 99}, 100))
    check("complete rejects N-2", not complete({k: v for k, v in recs.items() if k < 98}, 100))
    check("trim drops and counts an extra record", trim({**recs, 100: recs[0]}, 100) == (recs, 1))
    check("complete ignores an extra record", complete({**recs, 100: recs[0]}, 100))
    check("complete accepts N-1 plus an extra record", complete({**{k: v for k, v in recs.items() if k != 99}, 100: recs[0]}, 100))
    check("complete rejects a missing middle episode even with an extra", not complete({**{k: v for k, v in recs.items() if k != 50}, 100: recs[0]}, 100))
    check("complete rejects a gap", not complete({k: v for k, v in recs.items() if k != 50}, 100))
    # bootstrap
    d0 = np.zeros(500)
    check("bootstrap of zeros is [0, 0]", bootstrap_ci(d0, boot=500) == {"mean": 0.0, "lo": 0.0, "hi": 0.0, "n": 500})
    noise = rng.normal(0, 0.3, 2000)
    ci = bootstrap_ci(noise, boot=2000)
    se = 0.3 / math.sqrt(2000)
    check("null CI contains 0 and is about +-1.96 SE wide", ci["lo"] <= 0 <= ci["hi"] and 0.8 * 2 * 1.96 * se < ci["hi"] - ci["lo"] < 1.2 * 2 * 1.96 * se)
    ci = bootstrap_ci(noise + 0.12, boot=2000)
    check("shifted CI excludes 0 and holds the shift", ci["lo"] > 0 and ci["lo"] < 0.12 < ci["hi"])
    check("empty vector gives n=0", bootstrap_ci([])["n"] == 0)
    # paired summary on synthetic cells
    base_recs = {(0, i): r for i, r in parse_log("\n".join(synth_lines(300, rng))).items()}
    shifted = {k: {**r, "Regret": r["Regret"] + 0.15, "Applied": 2} for k, r in base_recs.items()}
    s = summarize(base_recs, shifted)
    check("paired delta recovers +0.15 exactly (pairing cancels the noise)", abs(s["d_Regret"]["mean"] - 0.15) < 1e-9 and s["d_Regret"]["lo"] > 0.14)
    check("applied per episode read", abs(s["applied_per_episode"] - 2) < 1e-9)
    check("moves() true for +0.15 and false for +0.05", moves(s["d_Regret"]) and not moves(bootstrap_ci(np.full(50, 0.05), boot=200)))
    check("flat() true for a +-0.01 spread", flat(bootstrap_ci(rng.normal(0, 0.01, 300), boot=500)))
    mism = {k: {**r, "Level": "other"} for k, r in base_recs.items()}
    check("level mismatch counted", summarize(base_recs, mism)["level_mismatch"] == len(base_recs))
    check("OLS slope of y=0.1x", abs(ols_slope([(0, 0), (1, 0.1), (2, 0.2), (4, 0.4)]) - 0.1) < 1e-12)
    check("OLS needs 2 points", ols_slope([(0, 0)]) is None)
    # verdicts
    res = {"k0": {**cells_for(0)[0], **summarize(base_recs, base_recs), "mean_Regret": 0.174, "mean_ProSuccess": 0.9, "mean_AntaSuccess": 0.9},
           "k0b": {**cells_for(0)[1], **summarize(base_recs, base_recs)}}
    res["k0"]["mean_Regret"] = 0.174
    check("gate passes on the baseline numbers", all(c[1] for c in gate(res["k0"], res["k0b"])))
    bad = dict(res["k0"], mean_Regret=0.30)
    check("gate fails on a drifted k0", not all(c[1] for c in gate(bad, res["k0b"])))
    # gate tolerance from the measured SE
    check("a log longer than --episodes is trimmed, not rejected, if 0..N-2 are there", complete(recs, 90) and trim(recs, 90)[1] == 10)
    b2 = dict(res["k0"], mean_Regret=0.174 + 2.5 * res["k0"]["se_Regret"])
    check("gate tolerance is 3 SE (2.5 SE off passes)", all(c[1] for c in gate(b2, res["k0b"])))
    b3 = dict(res["k0"], mean_Regret=0.174 + 3.5 * res["k0"]["se_Regret"])
    check("gate tolerance is 3 SE (3.5 SE off fails)", not gate(b3, res["k0b"])[0][1])
    tight = dict(res["k0"], se_Regret=0.001, mean_Regret=0.174 + 0.02)
    check("gate keeps the 0.01 floor when SE is tiny", gate(tight, res["k0b"])[0][1] is False)
    sm = gate(b3, res["k0b"], strict=False)
    check("smoke gate: level checks informational, A/A still counts", sm[0][1] is None and sm[1][1] is None and sm[2][1] is True)
    aa_bad = dict(res["k0b"], d_Regret=bootstrap_ci(np.full(300, 0.2), boot=200))
    check("smoke gate still fails a bad A/A", gate(res["k0"], aa_bad, strict=False)[2][1] is False)
    check("identical A/A is labelled vacuous", "deterministic" in gate(res["k0"], res["k0b"])[2][2])
    check("harness verdict does not stop a smoke run on level checks", verdict({"k0": b3, "k0b": res["k0b"]}, strict=False)[1] is True)
    # paired means: an extra unpaired record in the cell must not move the means or FAIR
    extra = dict(shifted)
    extra[(9, 9)] = {**next(iter(shifted.values())), "Regret": 99.0, "AntaReward": -50.0, "Applied": 40}
    s_extra = summarize(base_recs, extra)
    check("means, applied and FAIR use the paired keys only",
          abs(s_extra["mean_Regret"] - s["mean_Regret"]) < 1e-12 and s_extra["applied_per_episode"] == s["applied_per_episode"]
          and s_extra["anta_reward"] == s["anta_reward"] and s_extra["n"] == len(shifted) + 1 and s_extra["paired"] == len(shifted))
    check("FAIR compares against k0 on the same keys", fair({"anta_reward": 0.5, "base_anta_reward": 0.8}, {"anta_reward": 0.1}) is False
          and fair({"anta_reward": 0.7, "base_anta_reward": 0.8}, {"anta_reward": 9.0}) is True)
    # identity
    ident = {"exe_size": 10, "exe_mtime": 5, "game_dlls_md5": "a", "base_session_md5": "b", "envs": 4, "episodes_per_env": 500}
    check("identity: same passes, none (old manifest) passes", identity_mismatch(ident, dict(ident)) == [] and identity_mismatch(None, ident) == [])
    check("identity: new exe size / session / episodes refused",
          identity_mismatch(ident, dict(ident, exe_size=11)) == ["exe_size"] and identity_mismatch(ident, dict(ident, base_session_md5="c")) == ["base_session_md5"]
          and identity_mismatch(ident, dict(ident, episodes_per_env=200)) == ["episodes_per_env"])
    check("identity() reads the real build and base session", identity(4, 500)["base_session_md5"] == md5(BASE_SESSION))
    res2 = dict(res)
    res2["lead_trained_k3"] = {**cells_for(1)[6], **summarize(base_recs, shifted), "applied_per_episode": 2.0}
    res2["lead_trained_k3"]["d_Regret"] = bootstrap_ci(np.full(300, 0.2), boot=200)
    res2["lead_trained_k3"]["anta_reward"] = 0.8
    res2["k0"]["anta_reward"] = 0.8
    check("verdict 2 when the leader moves regret fairly", any(v.startswith("2.") for v in verdict(res2)[0]))
    res3 = dict(res)
    res3["lead_trained_k3"] = {**res2["lead_trained_k3"], "d_Regret": bootstrap_ci(rng.normal(0, 0.005, 300), boot=200)}
    res3["lead_probe_k16"] = {**cells_for(2)[7], **summarize(base_recs, base_recs), "applied_per_episode": 8.0, "anta_reward": 0.8,
                              "d_Regret": bootstrap_ci(np.full(300, 0.2), boot=200)}
    check("verdict 3 when only the probe rules move", any(v.startswith("3.") for v in verdict(res3)[0]))
    # sessions and matrix
    base = json.loads(BASE_SESSION.read_text())
    sess = derive_session(base, cells_for(2)[4], 2, 500, 4)
    check("session derivation (probe rules, env block, placement, dose)",
          sess["LevelSeedBase"] == 1000 and sess["MastermindTelegraph"] == 0.25 and sess["MastermindMinDistance"] == 1 and
          sess["DirectorPlacement"] == 1 and sess["MaxGadgets"] == 2 and sess["Mastermind"] == 1 and "MastermindCoarseCell" not in sess)
    check("stage 4 session carries MastermindCoarseCell 4", derive_session(base, cells_for(4)[0], 0, 500, 4)["MastermindCoarseCell"] == 4)
    check("matrix sizes 2/8/8/4/2", [len(cells_for(s)) for s in range(5)] == [2, 8, 8, 4, 2])
    check("plan(2) puts the shared k0 first and adds no k0b", [c["name"] for c in plan([2])][:2] == ["k0", "rand_probe_k2"] and "k0b" not in [c["name"] for c in plan([2])])
    check("base session is a valid director session", base["Mastermind"] == 1 and base["MaxEpisodes"] == 500 and base["LevelCount"] == 500 and base["TimeScale"] == 20)
    print("self-check: " + ("FAILED " + ", ".join(fails) if fails else "all ok"))
    return 1 if fails else 0


# ---------------------------------------------------------------- main

def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--stage", "--stages", dest="stage", default=None, help="stage(s) 0-4, e.g. 0 or 1,2,3")
    ap.add_argument("--smoke", action="store_true", help="k0 + AheadOfLeader k3 (trained rules), 200 episodes/env, prints episodes/s")
    ap.add_argument("--report", action="store_true", help="only re-analyse --run-id (no Unity)")
    ap.add_argument("--envs", type=int, default=4)
    ap.add_argument("--episodes", type=int, default=LEVELS_PER_ENV, help="episodes per env (MaxEpisodes)")
    ap.add_argument("--run-id", default=None)
    ap.add_argument("--cell-timeout", type=int, default=1800, help="seconds before a cell's processes are killed")
    ap.add_argument("--self-check", action="store_true", help="test the parser, bootstrap and verdicts on synthetic data (no Unity)")
    args = ap.parse_args()
    if args.self_check:
        sys.exit(self_check())
    if args.report:
        if not args.run_id:
            sys.exit("--report needs --run-id")
        report(RESULTS / args.run_id, args.run_id, args.envs, None)
        return
    base = json.loads(BASE_SESSION.read_text())
    if not PLAYER.exists():
        sys.exit(f"No build at {PLAYER}; run Training/scripts/build.py first")
    if args.smoke:
        run_dir, run_id, cs, args.episodes = smoke(args.run_id)
    else:
        if args.stage is None:
            sys.exit("give --stage N (or 1,2,3), --smoke, --report or --self-check")
        stages = sorted({int(s) for s in args.stage.split(",")})
        cs = plan(stages)
        run_id = args.run_id or "dose-" + datetime.datetime.now(datetime.timezone.utc).strftime("%Y%m%d-%H%M%S")
        run_dir = RESULTS / run_id
        if 4 in stages:
            print("note: stage 4 needs `MastermindCoarseCell` in the build (gated by the owner, Q3); a build without it ignores the field.")
    run_dir.mkdir(parents=True, exist_ok=True)
    old = (read_manifest(run_dir) or {}).get("identity")
    diff = identity_mismatch(old, identity(args.envs, args.episodes))
    if diff:
        sys.exit(f"{run_dir.name} was written by another build/session ({', '.join(diff)} differ from its manifest); "
                 "use a new --run-id (its logs would mix two builds or sessions)")
    ended = {"outcome": "failed"}
    write_manifest(run_dir, args, cs, {"outcome": "running"}, smoke=args.smoke)
    rates = {}
    try:
        for c in cs:
            wall, outcome = run_cell(c, base, run_dir, args.envs, args.episodes, args.cell_timeout)
            if wall:
                eps = args.envs * args.episodes
                rates[c["name"]] = {"wall_s": round(wall, 1), "episodes": eps, "episodes_per_s": round(eps / wall, 2), "outcome": outcome}
                print(f"{c['name']}: {outcome}; {eps} episodes in {wall:.0f} s = {eps / wall:.1f} episodes/s (includes build start-up)")
            else:
                print(f"{c['name']}: {outcome}")
            if outcome not in ("ok",) and not outcome.startswith("skipped"):
                ended = {"outcome": "failed", "detail": f"{c['name']}: {outcome}"}
                break
        else:
            ended = {"outcome": "finished"}
    except KeyboardInterrupt:
        ended = {"outcome": "stopped on request"}
        print("stopped on request; finished cells are kept, rerun the same --run-id to resume")
    write_manifest(run_dir, args, cs, ended, {"rates": rates}, smoke=args.smoke)
    report(run_dir, run_id, args.envs, args.episodes)
    if rates:
        tot = sum(r["episodes"] for r in rates.values())
        t = sum(r["wall_s"] for r in rates.values())
        print(f"measured: {tot / t:.1f} episodes/s overall over {len(rates)} cell(s)")
    sys.exit(0 if ended["outcome"] in GOOD_ENDS else 1)


if __name__ == "__main__":
    main()
