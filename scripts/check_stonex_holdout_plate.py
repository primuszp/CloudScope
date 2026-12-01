"""Predict one additional plate from already checked controls and independently re-detect its centre."""

import argparse
import csv
from pathlib import Path

import numpy as np
from scipy.spatial.transform import Rotation, Slerp

from check_stonex_surveyed_targets import detect_in_replay, repeated_plate
from check_stonex_trajectory import read_trajectories
from export_stonex_factory import Trajectory, scan_index


def local_to_eov(rows, surveyed):
    local = np.array([[float(r[k+"_m"]) for k in "xyz"] for r in rows])
    eov = np.array([surveyed[r["id"]] for r in rows])
    source, target = local-local.mean(0), eov-eov.mean(0)
    if len(rows) < 3 or min(np.linalg.matrix_rank(source), np.linalg.matrix_rank(target)) < 2:
        raise ValueError("Insufficient control geometry")
    rotation, _ = Rotation.align_vectors(target, source)
    return rotation, eov.mean(0)-rotation.apply(local.mean(0))


def main(args):
    with args.controls.open() as f:
        rows = [r for r in csv.DictReader(f) if np.isfinite(float(r["heldout_e_m"]))]
    if any(r["id"] == args.id for r in rows):
        raise ValueError("Additional plate was used as a control")
    with args.surveyed.open() as f:
        eov = {r["id"]: np.array([float(r[k]) for k in ("eov_y","eov_x","h")]) for r in csv.DictReader(f)}
    goal = eov[args.id]
    transforms = {name: local_to_eov([r for r in rows if r["run"] == name], eov)
                  for name in {r["run"] for r in rows}}
    rot, shift = transforms["factory"]
    seed = rot.inv().apply(goal-shift)
    with np.load(args.crop) as crop:
        xyz, intensity, stamps = crop["xyz"], crop["intensity"], crop["t"]
    delta = xyz-seed
    near = (np.abs(delta) < [.8, .8, 2.]).all(axis=1)
    if not near.any():
        raise ValueError("No road points in the predicted factory window")
    seed[2] += np.median(delta[near, 2])
    delta = xyz-seed
    use = (np.abs(delta) < [.8, .8, .3]).all(axis=1)
    _, group = np.unique(stamps[use], return_inverse=True)
    offset, score, black = repeated_plate(delta[use], intensity[use], group % 2, .02,
                                          force_split=True, min_black=0.)
    if not np.isfinite(offset).all():
        raise ValueError("Factory checker failed the split-keyframe check")
    centre = seed+offset
    hits = stamps[np.linalg.norm(xyz-centre, axis=1) < .12]
    epochs = np.quantile(hits, [.05, .5, .95])
    observations = [("factory", centre, score, black)]
    index = scan_index(args.returns)
    for name, file in args.replay:
        path = Path(file)
        ref, clock, _ = read_trajectories(args.reference, path, args.reference_minus_utc)
        lo, mid, hi = epochs-ref["time"][0]+clock[0]
        track = Trajectory(path)
        if lo < max(clock[0], track.t[0]) or hi > min(clock[-1], track.t[-1]):
            raise ValueError("Holdout outside common coverage")
        factory_q = Slerp(clock, Rotation.from_quat(ref["xyzw"]))(mid)
        factory_xyz = np.array([np.interp(mid, clock, axis) for axis in ref["xyz"].T])
        position, q = track.at(mid)
        axes = q*factory_q.inv()
        found, score, black = detect_in_replay(args.returns, index, track, position+axes.apply(centre-factory_xyz),
                                               axes, lo, hi, .02, contrast_only=True)
        observations.append((name, found, score, black))
    with args.output.open("w", newline="") as f:
        writer = csv.writer(f)
        writer.writerow("run id x_m y_m z_m score black heldout_e_m heldout_n_m heldout_h_m".split())
        for name, pt, score, black in observations:
            rot, shift = transforms[name]
            error = rot.apply(pt)+shift-goal
            writer.writerow([name, args.id, *pt, score, black, *error])
            print(f"{name}: 3D error {np.linalg.norm(error):.3f} m, score {score:.1f}, black {black:.3f}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for key in ("reference", "returns", "surveyed", "controls", "crop", "output"):
        parser.add_argument(key, type=Path)
    parser.add_argument("--id", required=True)
    parser.add_argument("--reference-minus-utc", type=float, required=True)
    parser.add_argument("--replay", nargs=2, action="append", required=True, metavar=("LABEL","TRAJECTORY"))
    main(parser.parse_args())
