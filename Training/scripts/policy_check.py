"""ONNX-equals-checkpoint test: does a shipped policy ONNX compute what the trainer's checkpoint.pt computes? No Unity, no trainer, read-only on results.

    python Training/scripts/policy_check.py --checkpoint Training/results/player_mlp256_mirror_s1/Player/checkpoint.pt \\
        --onnx Assets/_Project/Data/Resources/Policies/PlayerPolicy_Mirror_v1.onnx [--config <yaml>] [--samples 4096] [--golden <json>]
    python Training/scripts/policy_check.py --self-check        # random-init actor exported with mlagents' own serializer

Why: under B1b the frozen teams run the catalog ONNX inside Unity instead of the trainer's copy of the checkpoint. This shows the two are the same network.
Steps:
  1. Provenance: checkpoint.pt's global_step, and (when Player-<step>.pt sits next to it) max abs weight difference to it (must be 0, as eval.py checks).
  2. Rebuild the actor (mlagents SimpleActor, network_settings from the run's configuration.yaml, obs/action specs read from the ONNX inputs and the
     discrete_action_output_shape constant) and load checkpoint["Policy"] with strict=True.
  3. SAMPLES observations (seed 0): vector obs U[-1,1]; the ray obs follow ML-Agents' per-ray layout [one-hot detectable tag x numTags, miss flag,
     fraction] (realistic hit / undetected-hit / miss rays, 10% of the samples fully random). Action masks all ones.
  4. ONNX side: onnx.utils.Extractor cuts the subgraph inputs -> the per-branch Softmax outputs + deterministic_discrete_actions (drops the Multinomial
     node, so sampling never matters), run with onnx.reference.ReferenceEvaluator (no onnxruntime in the venv).
  Pass: per-branch probabilities within PROB_TOL; the ONNX deterministic action equals the checkpoint's argmax on every sample whose top-2 margin is
  > MARGIN (near ties are counted and reported); metadata: version_number, memory_size 0, branch sizes, obs widths (EXPECTED_* = PolicyContractTests'
  contract for a Player policy: ray obs 17 rays x (2 tags + 2) = 68, then the 5-wide vector obs; branches [3, 2]).
Result JSON: Training/results/<run>/policy_check_<onnx stem>.json (run = the checkpoint's run folder). Exit 0 pass, 1 fail.

--golden <json> writes the GOLDEN_COUNT observations (sample 0 is GOLDEN_FIXED, documented below) with the checkpoint's and the ONNX's softmax and
deterministic actions, for a Unity EditMode test that runs the same ONNX through the Inference Engine.
GOLDEN_FIXED (fixed, documented): obs_0[k] = 0.2 * ((k * 37) % 100) / 100 + (0.5 if k % 4 == 3 else 0) for k in 0..67 (double, then cast to float32); obs_1 = [0.1, -0.2, 0.3, -0.4, 0.5]; action_masks = [1, 1, 1, 1, 1].
(not a realistic ray reading, only a fixed input chosen so that both branches are far from saturated.)
"""
import argparse
import json
import sys
import tempfile
from pathlib import Path

import numpy as np
import yaml

from _common import RESULTS, ROOT, md5
from eval import load_checkpoint, max_abs_diff

PROB_TOL = 1e-5
MARGIN = 1e-4
EXPECTED_OBS = [68, 5]
EXPECTED_BRANCHES = [3, 2]
TAGS = 2                    # DetectableTags (Hazard, Finish): ray stride = TAGS + 2
GOLDEN_COUNT = 64


def golden_fixed():
    obs0 = np.array([0.2 * ((k * 37) % 100) / 100 + (0.5 if k % 4 == 3 else 0.0) for k in range(EXPECTED_OBS[0])], dtype=np.float32)
    obs1 = np.array([0.1, -0.2, 0.3, -0.4, 0.5], dtype=np.float32)
    return [obs0[None], obs1[None]]


# ---- observations -----------------------------------------------------------------------------------------------------

def sample_obs(widths, n, seed=0):
    """n observations per input. A width divisible by the ray stride is taken as rays when it is the first input of a (rays, vector) pair."""
    rng = np.random.default_rng(seed)
    obs = [rng.uniform(-1, 1, (n, w)).astype(np.float32) for w in widths]
    stride = TAGS + 2
    if len(widths) == 2 and widths[0] % stride == 0:
        rays = widths[0] // stride
        kind = rng.integers(0, 3, (n, rays))          # 0: hit a detectable tag, 1: hit something else, 2: miss
        tag = rng.integers(0, TAGS, (n, rays))
        frac = rng.uniform(0, 1, (n, rays))
        r = np.zeros((n, rays, stride), dtype=np.float32)
        for t in range(TAGS):
            r[:, :, t] = (kind == 0) & (tag == t)
        r[:, :, TAGS] = kind == 2
        r[:, :, TAGS + 1] = np.where(kind == 2, 1.0, frac)
        r = r.reshape(n, -1)
        free = rng.uniform(size=n) < 0.10              # 10% fully random, whatever the layout
        r[free] = rng.uniform(0, 1, (int(free.sum()), r.shape[1]))
        obs[0] = r
    return obs


# ---- the two networks ------------------------------------------------------------------------------------------------

def softmax_np(x):
    e = np.exp(x - x.max(axis=-1, keepdims=True))
    return e / e.sum(axis=-1, keepdims=True)


def onnx_io(path):
    """(obs widths, branch sizes, metadata) from the ONNX inputs and its constants, read without running a trainer."""
    import onnx
    from onnx import numpy_helper
    m = onnx.load(str(path))
    consts = {i.name: numpy_helper.to_array(i) for i in m.graph.initializer}
    ident = {n.output[0]: n.input[0] for n in m.graph.node if n.op_type == "Identity"}
    def const(out):
        return consts.get(ident.get(out, out))
    widths = [i.type.tensor_type.shape.dim[1].dim_value for i in m.graph.input if i.name.startswith("obs_")]
    return widths, [int(b) for b in const("discrete_action_output_shape").ravel()], {
        "version_number": float(const("version_number").ravel()[0]), "memory_size": float(const("memory_size").ravel()[0]),
        "inputs": [i.name for i in m.graph.input], "outputs": [o.name for o in m.graph.output]}


def build_actor(widths, branches, network):
    from mlagents.trainers.settings import NetworkSettings
    from mlagents_envs.base_env import ActionSpec, DimensionProperty, ObservationSpec, ObservationType
    specs = [ObservationSpec((w,), (DimensionProperty.NONE,), ObservationType.DEFAULT, f"obs_{i}") for i, w in enumerate(widths)]
    from mlagents.trainers.torch_entities.networks import SimpleActor
    ns = NetworkSettings(normalize=bool(network.get("normalize", False)), hidden_units=int(network.get("hidden_units", 128)),
                         num_layers=int(network.get("num_layers", 2)))
    return SimpleActor(specs, ns, ActionSpec.create_discrete(tuple(branches))), specs


def torch_probs(actor, obs):
    """Per-branch softmax of the checkpoint's actor (float32 numpy, one array per branch)."""
    import torch
    with torch.no_grad():
        inputs = [torch.as_tensor(o) for o in obs]
        masks = torch.ones(len(obs[0]), sum(actor.action_model.action_spec.discrete_branches))
        enc, _ = actor.network_body(inputs, memories=None, sequence_length=1)
        dists = actor.action_model._get_dists(enc, masks).discrete
        return [d.probs.numpy() for d in dists]


def onnx_probs(path, obs):
    """(per-branch softmax, deterministic actions) from the ONNX, sampling cut away."""
    import onnx
    from onnx.reference import ReferenceEvaluator
    from onnx.utils import Extractor
    m = onnx.load(str(path))
    softmaxes = softmax_outputs(m)
    branches = onnx_io(path)[1]
    if len(softmaxes) != len(branches):
        raise ValueError(f"{len(softmaxes)} Softmax nodes but {len(branches)} action branches {branches}")
    names = [i.name for i in m.graph.input]
    out_names = softmaxes + ["deterministic_discrete_actions"]
    sub = Extractor(m).extract_model(names, out_names)
    feeds = {f"obs_{i}": o for i, o in enumerate(obs)}
    n = len(obs[0])
    feeds["action_masks"] = np.ones((n, mask_width(m)), dtype=np.float32)
    res = ReferenceEvaluator(sub).run(out_names, feeds)
    widths = [int(r.shape[-1]) for r in res[:-1]]
    if widths != branches:
        raise ValueError(f"Softmax output widths {widths} (graph order) do not match branch sizes {branches}")
    return list(res[:-1]), res[-1]


def softmax_outputs(m):
    """Softmax output names in graph order (one per discrete branch in an ML-Agents export)."""
    return [n.output[0] for n in m.graph.node if n.op_type == "Softmax"]


def mask_width(m):
    return [i for i in m.graph.input if i.name == "action_masks"][0].type.tensor_type.shape.dim[1].dim_value


# ---- the check -------------------------------------------------------------------------------------------------------

def check(checkpoint, onnx_path, config=None, samples=4096, golden=None, write_to=None, expect_obs=EXPECTED_OBS, expect_branches=EXPECTED_BRANCHES, quiet=False):
    """Run the test. Returns (ok, result dict); raises nothing for a failing comparison (a strict-load mismatch is a failure with a message)."""
    log = (lambda *a: None) if quiet else print
    checkpoint, onnx_path = Path(checkpoint), Path(onnx_path)
    res = {"checkpoint": str(checkpoint), "checkpoint_md5": md5(checkpoint), "onnx": str(onnx_path), "onnx_md5": md5(onnx_path), "samples": samples,
           "prob_tol": PROB_TOL, "margin": MARGIN, "failures": []}
    fail = res["failures"].append

    state, step = load_checkpoint(checkpoint)
    res["global_step"] = step
    sibling = checkpoint.parent / f"{checkpoint.parent.name}-{step}.pt"
    if sibling.exists():
        res["step_file_weight_diff"] = max_abs_diff(state, load_checkpoint(sibling)[0])
        if res["step_file_weight_diff"] != 0:
            fail(f"{checkpoint.name} differs from {sibling.name} by {res['step_file_weight_diff']}")
    else:
        res["step_file_weight_diff"] = None
    log(f"checkpoint {checkpoint.name}: global_step {step}, md5 {res['checkpoint_md5']}; weights vs {sibling.name}: {res['step_file_weight_diff']}")

    widths, branches, meta = onnx_io(onnx_path)
    res.update(obs_widths=widths, branches=branches, metadata=meta)
    if widths != list(expect_obs):
        fail(f"obs widths {widths} != contract {list(expect_obs)}")
    if branches != list(expect_branches):
        fail(f"branches {branches} != contract {list(expect_branches)}")
    if meta["version_number"] != 3 or meta["memory_size"] != 0:
        fail(f"metadata version_number {meta['version_number']} (want 3), memory_size {meta['memory_size']} (want 0)")
    log(f"onnx {onnx_path.name}: md5 {res['onnx_md5']}, obs {widths}, branches {branches}, version {meta['version_number']:g}, memory {meta['memory_size']:g}")

    if config is None:
        config = checkpoint.parent.parent / "configuration.yaml"
    cfg = yaml.safe_load(Path(config).read_text())
    behavior = checkpoint.parent.name
    network = ((cfg.get("behaviors") or {}).get(behavior) or next(iter(cfg["behaviors"].values()))).get("network_settings", {})
    res["network_settings"] = {k: network.get(k) for k in ("normalize", "hidden_units", "num_layers")}
    actor, _ = build_actor(widths, branches, network)
    try:
        import torch
        full = torch.load(checkpoint, map_location="cpu", weights_only=False)["Policy"]
        actor.load_state_dict(full, strict=True)
    except RuntimeError as e:
        fail(f"strict load of the checkpoint into a {res['network_settings']} actor failed: {str(e).splitlines()[0]}")
        return finish(res, write_to, log)
    actor.eval()

    obs = sample_obs(widths, samples)
    tp = torch_probs(actor, obs)
    try:
        op, det = onnx_probs(onnx_path, obs)
    except ValueError as e:
        fail(f"softmax/branch mismatch: {e}")
        return finish(res, write_to, log)
    diffs = [float(np.abs(a - b).max()) for a, b in zip(tp, op)]
    res["max_prob_diff_per_branch"] = diffs
    if max(diffs) > PROB_TOL:
        fail(f"per-branch probability diff {diffs} > {PROB_TOL}")
    mismatch = near = 0
    for b, p in enumerate(tp):
        top2 = np.sort(p, axis=1)[:, -2:]
        tie = (top2[:, 1] - top2[:, 0]) <= MARGIN
        near += int(tie.sum())
        mismatch += int(((p.argmax(axis=1) != det[:, b]) & ~tie).sum())
    res.update(near_ties=near, argmax_mismatches=mismatch)
    if mismatch:
        fail(f"{mismatch} deterministic actions differ from the checkpoint's argmax outside near ties")
    log(f"{samples} samples: max prob diff per branch {diffs}; argmax mismatches outside near ties {mismatch}; near ties (margin <= {MARGIN}) {near}")

    fixed = golden_fixed()
    fp_t, (fp_o, fdet) = torch_probs(actor, fixed), onnx_probs(onnx_path, fixed)
    res["golden_fixed"] = {"obs_0": fixed[0][0].tolist(), "obs_1": fixed[1][0].tolist(), "softmax_checkpoint": [p[0].tolist() for p in fp_t],
                           "softmax_onnx": [p[0].tolist() for p in fp_o], "deterministic": fdet[0].tolist()}
    log("golden fixed observation (obs_0[k] = 0.2*((k*37)%100)/100 + (0.5 if k%4==3), obs_1 = [0.1,-0.2,0.3,-0.4,0.5], masks all 1):")
    for b in range(len(fp_t)):
        log(f"  branch {b}: softmax checkpoint {np.round(fp_t[b][0], 7).tolist()} onnx {np.round(fp_o[b][0], 7).tolist()}")
    log(f"  deterministic action {fdet[0].tolist()}")

    if golden:
        g = sample_obs(widths, GOLDEN_COUNT - 1, seed=1)
        g = [np.concatenate([f, x]) for f, x in zip(fixed, g)]
        gt, (go, gdet) = torch_probs(actor, g), onnx_probs(onnx_path, g)
        Path(golden).parent.mkdir(parents=True, exist_ok=True)
        Path(golden).write_text(json.dumps({
            "onnx": onnx_path.name, "onnx_md5": res["onnx_md5"], "global_step": step, "obs_widths": widths, "branches": branches,
            "note": "sample 0 is GOLDEN_FIXED; action_masks are all ones; softmax = checkpoint (torch float32); softmax_onnx = onnx.reference",
            "samples": [{"obs_0": g[0][i].tolist(), "obs_1": g[1][i].tolist(), "softmax": [t[i].tolist() for t in gt],
                         "softmax_onnx": [t[i].tolist() for t in go], "deterministic": gdet[i].tolist(),
                         "margin": [float(np.sort(t[i])[-1] - np.sort(t[i])[-2]) for t in gt]} for i in range(GOLDEN_COUNT)]}, indent=1))
        log(f"golden fixture: {golden} ({GOLDEN_COUNT} samples)")
    return finish(res, write_to, log)


def finish(res, write_to, log):
    ok = not res["failures"]
    res["pass"] = ok
    if write_to:
        Path(write_to).parent.mkdir(parents=True, exist_ok=True)
        Path(write_to).write_text(json.dumps(res, indent=1))
        log(f"result: {write_to}")
    log("PASS" if ok else "FAIL: " + "; ".join(res["failures"]))
    return ok, res


# ---- self check ------------------------------------------------------------------------------------------------------

def self_check():
    import torch
    from mlagents.trainers.torch_entities.model_serialization import ModelSerializer, exporting_to_onnx
    from mlagents_envs.base_env import ActionSpec, BehaviorSpec
    torch.manual_seed(0)
    network = {"normalize": False, "hidden_units": 32, "num_layers": 2}
    with tempfile.TemporaryDirectory() as tmp:
        tmp = Path(tmp)
        (tmp / "Player").mkdir()
        (tmp / "configuration.yaml").write_text(yaml.safe_dump({"behaviors": {"Player": {"network_settings": network}}}))
        actor, specs = build_actor(EXPECTED_OBS, EXPECTED_BRANCHES, network)
        with torch.no_grad():      # random init has a near-zero output head: scale it so the branches are not all ~uniform
            for p in actor.action_model._discrete_distribution.parameters():
                p.mul_(20.0) if p.dim() > 1 else p.add_(torch.randn_like(p))
        class Shim:                # what ModelSerializer reads from a TorchPolicy
            behavior_spec = BehaviorSpec(specs, ActionSpec.create_discrete(tuple(EXPECTED_BRANCHES)))
            export_memory_size = 0
        Shim.actor = actor
        onnx_path = tmp / "Player" / "Shim.onnx"
        ser = ModelSerializer(Shim)
        with exporting_to_onnx():
            torch.onnx.export(actor, ser.dummy_input, str(onnx_path), opset_version=9, input_names=ser.input_names, output_names=ser.output_names, dynamic_axes=ser.dynamic_axes)
        ckpt = tmp / "Player" / "checkpoint.pt"
        torch.save({"Policy": actor.state_dict(), "global_step": {"_GlobalSteps__global_step": torch.tensor([1234])}}, ckpt)

        ok, r = check(ckpt, onnx_path, samples=512, golden=tmp / "golden.json", quiet=True)
        assert ok, r["failures"]
        assert r["global_step"] == 1234 and r["max_prob_diff_per_branch"] and max(r["max_prob_diff_per_branch"]) <= PROB_TOL
        assert len(json.loads((tmp / "golden.json").read_text())["samples"]) == GOLDEN_COUNT

        state = {k: v.clone() for k, v in actor.state_dict().items()}   # one weight +1e-3 must be caught (final-layer bias: the probabilities move ~2e-4)
        state["action_model._discrete_distribution.branches.0.bias"][0] += 1e-3
        bad = tmp / "Player" / "bad.pt"
        torch.save({"Policy": state, "global_step": {"_GlobalSteps__global_step": torch.tensor([1])}}, bad)
        ok, r = check(bad, onnx_path, config=tmp / "configuration.yaml", samples=512, quiet=True)
        assert not ok and any("probability" in f for f in r["failures"]), r["failures"]

        (tmp / "other.yaml").write_text(yaml.safe_dump({"behaviors": {"Player": {"network_settings": {**network, "hidden_units": 64}}}}))
        ok, r = check(ckpt, onnx_path, config=tmp / "other.yaml", samples=64, quiet=True)
        assert not ok and any("strict load" in f for f in r["failures"]), r["failures"]

        ok, r = check(ckpt, onnx_path, samples=64, expect_obs=[68, 6], quiet=True)
        assert not ok and any("obs widths" in f for f in r["failures"]), r["failures"]
        import onnx                # a graph missing one branch's Softmax must fail, not pass on fewer branches
        mm = onnx.load(str(onnx_path))
        sm = [n for n in mm.graph.node if n.op_type == "Softmax"]
        assert len(sm) == len(EXPECTED_BRANCHES), len(sm)
        mm.graph.node.remove(sm[-1])
        cut = tmp / "Player" / "missing_softmax.onnx"
        onnx.save(mm, str(cut))
        ok, r = check(ckpt, cut, samples=64, quiet=True)
        assert not ok and any("Softmax" in f for f in r["failures"]), r["failures"]
    print("self-check ok (random-init actor exported with mlagents' ModelSerializer passes; +1e-3 on one bias, a wrong hidden size, a wrong obs contract and a missing branch Softmax fail)")


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--checkpoint")
    ap.add_argument("--onnx")
    ap.add_argument("--config", help="trainer configuration.yaml (default: <run>/configuration.yaml)")
    ap.add_argument("--samples", type=int, default=4096)
    ap.add_argument("--golden", help="write the Unity golden fixture here")
    ap.add_argument("--self-check", action="store_true")
    args = ap.parse_args()
    if args.self_check:
        return self_check()
    if not (args.checkpoint and args.onnx):
        ap.error("--checkpoint and --onnx are required")
    ck = Path(args.checkpoint)
    out = ck.parent.parent / f"policy_check_{Path(args.onnx).stem}.json"
    ok, _ = check(ck, args.onnx, args.config, args.samples, args.golden, write_to=out)
    sys.exit(0 if ok else 1)


if __name__ == "__main__":
    main()
