"""Copy a trained policy into the game, so it runs without a trainer (menus, web build, Versus).

    python Training/scripts/install_policy.py mastermind_paired_s1 Mastermind MastermindPolicy_v1
    python Training/scripts/install_policy.py mastermind_paired_s1 Antagonist AntagonistPolicy_v1
    python Training/scripts/install_policy.py player_mlp256_mirror_s1 Player PlayerPolicy_Mirror_v1
    python Training/scripts/install_policy.py mastermind_asym_s1 Mastermind MastermindPolicy_v1 --checkpoint   # a stopped run
    python Training/scripts/install_policy.py mastermind_frozen_s1 Mastermind MastermindPolicy_v2 --step 300000   # a chosen checkpoint

Takes Training/results/<run>/<behavior>.onnx (the final export), or with --checkpoint the newest
<run>/<behavior>/<behavior>-<step>.onnx (runs stopped before their end have no final export), and writes Assets/_Project/Data/Resources/Policies/<id>.onnx
(Git LFS). The policy catalog lists every file there by name: Versus unlocks once MastermindPolicy_v1 exists.
Refuses to overwrite an installed id: bump the version instead (v1 -> v2) so old results stay reproducible.
Unity imports the file the next time the Editor opens or a build runs.
"""
import argparse
import shutil
import sys

from _common import RESULTS, ROOT

POLICIES = ROOT / "Assets" / "_Project" / "Data" / "Resources" / "Policies"


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("run_id")
    ap.add_argument("behavior", help="Player, Protagonist, Antagonist or Mastermind")
    ap.add_argument("policy_id", help="catalog id, versioned: <Name>Policy_<Variant>_vN")
    ap.add_argument("--checkpoint", action="store_true", help="take the newest checkpoint instead of the final export")
    ap.add_argument("--step", type=int, help="take the checkpoint closest to this step (mlagents names them after the step it exported at, e.g. 299987 for 300000)")
    args = ap.parse_args()

    run = RESULTS / args.run_id
    src = run / f"{args.behavior}.onnx"
    if args.checkpoint or args.step is not None:
        steps = {int(f.stem.rsplit("-", 1)[1]): f for f in (run / args.behavior).glob(f"{args.behavior}-*.onnx")}
        if not steps:
            sys.exit(f"No checkpoints in {run / args.behavior}")
        src = steps[max(steps) if args.step is None else min(steps, key=lambda k: abs(k - args.step))]
        print(f"checkpoint {src.name} (available: {min(steps)}..{max(steps)}, {len(steps)} files)")
    dst = POLICIES / f"{args.policy_id}.onnx"
    if not src.exists():
        sys.exit(f"No final export at {src} (has the run finished? a stopped run: add --checkpoint)")
    if dst.exists():
        sys.exit(f"{dst.name} is already installed; use a new version number")
    shutil.copyfile(src, dst)
    print(f"installed {src.relative_to(ROOT)} -> {dst.relative_to(ROOT)}")


if __name__ == "__main__":
    main()
