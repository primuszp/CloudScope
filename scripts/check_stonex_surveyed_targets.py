"""Re-detect surveyed plates in a replay and predict each EOV position from the others."""

import argparse
import csv
from pathlib import Path

import numpy as np
from scipy.spatial.transform import Rotation, Slerp

from check_stonex_trajectory import read_trajectories
from detect_stonex_targets import CELL, detect
from export_stonex_factory import Trajectory, read_scans, scan_index


def held_out_errors(local, surveyed):
    errors = []
    for i, point in enumerate(local):
        use = np.arange(len(local)) != i
        src, dst = local[use], surveyed[use]
        a, b = src.mean(axis=0), dst.mean(axis=0)
        if min(np.linalg.matrix_rank(src-a), np.linalg.matrix_rank(dst-b)) < 2:
            raise ValueError("Held-in targets must span at least a plane")
        rotation, _ = Rotation.align_vectors(dst-b, src-a)
        errors.append(rotation.apply(point-a) + b - surveyed[i])
    return np.array(errors)


def measure_plate(xyz, intensity, cell=CELL, min_score=8., min_black=.15):
    # Model the road locally. An isolated low return can otherwise remove the
    # plate from the minimum-height raster, especially on a sloping street.
    sample = xyz[::max(1, len(xyz)//10000)]
    design = np.column_stack((sample[:, :2], np.ones(len(sample))))
    inliers = np.ones(len(sample), dtype=bool)
    for _ in range(3):
        coeff, _, rank, _ = np.linalg.lstsq(design[inliers], sample[inliers, 2], rcond=None)
        if rank < 3:
            return np.full(3, np.nan), 0., 0.
        residual = sample[:, 2] - design @ coeff
        inliers = np.abs(residual - np.median(residual)) <= .04
    height = xyz[:, 2] - (xyz[:, :2] @ coeff[:2] + coeff[2])
    road = np.abs(height) <= .04
    level = np.column_stack((xyz[road, :2], height[road]))
    xy, z, score, _, _ = detect(level, intensity[road], np.zeros(2), .8, .28, cell)
    centre = np.r_[xy, z + xy @ coeff[:2] + coeff[2]]
    close = road & (np.linalg.norm(xyz-centre, axis=1) < .112)
    black = np.mean(intensity[close] <= 2) if close.any() else 0
    if not np.isfinite(z) or score < min_score or black < min_black:
        centre[:] = np.nan
    return centre, score, black


def repeated_plate(xyz, intensity, groups, cell, force_split=False, min_black=.15):
    point, score, black = measure_plate(xyz, intensity, cell, min_score=5., min_black=min_black)
    if (force_split or score < 8) and np.isfinite(point).all():
        halves = [measure_plate(xyz[groups == g], intensity[groups == g], cell, min_score=5., min_black=min_black)[0]
                  for g in (0, 1)]
        if (not np.isfinite(halves).all() or np.linalg.norm(halves[0]-halves[1]) > .03
                or np.linalg.norm(np.asarray(halves)-point, axis=1).max() > .03):
            point[:] = np.nan
    return point, score, black


def detect_in_replay(stream, index, track, centre, local_axes, start, end, cell=CELL, verify_weak=False,
                     contrast_only=False):
    clouds, intensities, groups = [], [], []
    scans = index[(index[:, 1] >= start) & (index[:, 0] <= end)]
    for scan, (a, b, raw) in enumerate(read_scans(stream, scans)):
        times = a + raw["dt"].astype(float)
        valid = (times >= start) & (times <= end)
        times, raw = times[valid], raw[valid]
        if not len(raw):
            continue
        loc, q = track.at(times)
        xyz = loc + q.apply(raw["xyz"])
        # The replay can start in a tilted body frame. Rasterize the road in
        # the same local axes as the matched vendor crop for every replay.
        close = (np.abs(xyz-centre) < 1.3).all(axis=1)
        patch = local_axes.inv().apply(xyz[close]-centre)
        keep = (np.abs(patch) < [.8, .8, .3]).all(axis=1)
        clouds.append(patch[keep])
        intensities.append(raw["intensity"][close][keep])
        if verify_weak or contrast_only:
            groups.append(np.full(keep.sum(), scan % 2, dtype=np.uint8))
    if not clouds or not any(len(c) for c in clouds):
        return np.full(3, np.nan), 0., 0.
    xyz, intensity = np.concatenate(clouds), np.concatenate(intensities)
    if contrast_only:
        point, score, black = repeated_plate(xyz, intensity, np.concatenate(groups), cell,
                                             force_split=True, min_black=0.)
    elif verify_weak:
        point, score, black = repeated_plate(xyz, intensity, np.concatenate(groups), cell)
    else:
        point, score, black = measure_plate(xyz, intensity, cell)
    return centre + local_axes.apply(point), score, black


def main(args):
    with args.matches.open() as f:
        matches = {}
        for row in csv.DictReader(f):
            tid = row["id"]
            if tid in args.ids and tid in matches:
                raise ValueError(f"Multiple candidates for target {tid}; select the confirmed centre first")
            matches[tid] = row
    with args.surveyed.open() as f:
        survey = {r["id"]: [float(r[k]) for k in ("eov_y", "eov_x", "h")] for r in csv.DictReader(f)}
    if len(set(args.ids)) != len(args.ids) or len(args.ids) < 4:
        raise ValueError("At least four distinct confirmed targets required")
    eov = np.array([survey[i] for i in args.ids])
    factory = np.array([[float(matches[i]["local_"+k]) for k in "xyz"] for i in args.ids])
    index = scan_index(args.returns)
    if args.scan_parity is not None:
        # Split the raw stream before cropping, keeping the same scan numbers for every replay.
        index = index[args.scan_parity::2]
    epochs = []
    factory_verified = factory.copy()
    for k, (i, centre) in enumerate(zip(args.ids, factory)):
        with np.load(args.crops/f"target_{i}.npz") as crop:
            delta, stamps = crop["xyz"]-centre, crop["t"]
            hits = stamps[np.linalg.norm(delta, axis=1) < .12]
            if args.verify_weak and float(matches[i]["score"]) < 8:
                use = (np.abs(delta) < [.8, .8, .3]).all(axis=1)
                _, keys = np.unique(stamps[use], return_inverse=True)
                point, _, _ = repeated_plate(delta[use], crop["intensity"][use], keys % 2, args.cell, force_split=True)
                if not np.isfinite(point).all() or np.linalg.norm(point) > .03:
                    factory_verified[k] = np.nan
                    print(f"factory, target {i}: weak candidate not repeated", flush=True)
        if not len(hits):
            raise ValueError(f"No factory returns around target {i}")
        epochs.append(np.quantile(hits, [.05, .5, .95]))
    results = [("factory", factory_verified, [(matches[i]["score"], matches[i]["black"]) for i in args.ids])]
    for name, path in args.replay:
        ref, clock, _ = read_trajectories(args.reference, Path(path), args.reference_minus_utc)
        track = Trajectory(Path(path))
        attitudes = Slerp(clock, Rotation.from_quat(ref["xyzw"]))
        points, quality = [], []
        for i, centre, stamps in zip(args.ids, factory, epochs):
            # LAS times label vendor keyframes, raw returns carry individual firing times.
            lo, mid, hi = stamps - ref["time"][0] + clock[0]
            if lo < max(clock[0], track.t[0]) or hi > min(clock[-1], track.t[-1]):
                raise ValueError(f"{name}: target {i} outside common coverage")
            ref_xyz = np.array([np.interp(mid, clock, axis) for axis in ref["xyz"].T])
            own_xyz, own_q = track.at(mid)
            local_axes = own_q * attitudes(mid).inv()
            seed = own_xyz + local_axes.apply(centre-ref_xyz)
            xyz, score, black = detect_in_replay(args.returns, index, track, seed, local_axes, lo, hi,
                                                 args.cell, args.verify_weak)
            if not np.isfinite(xyz).all():
                print(f"{name}, target {i}: missing (score {score:.2f}, black {black:.3f})", flush=True)
            points.append(xyz)
            quality.append((score, black))
        results.append((name, np.array(points), quality))
    common = np.logical_and.reduce([np.isfinite(points).all(axis=1) for _, points, _ in results])
    if common.sum() < 4:
        raise ValueError("Fewer than four targets detected in every replay")
    print("Common targets:", ", ".join(np.array(args.ids)[common]))
    with args.output.open("w", newline="") as f:
        writer = csv.writer(f)
        writer.writerow("run id x_m y_m z_m score black heldout_e_m heldout_n_m heldout_h_m".split())
        for name, points, quality in results:
            errors = np.full_like(points, np.nan)
            errors[common] = held_out_errors(points[common], eov[common])
            mse = (errors[common]**2).mean(axis=0)
            print(f"{name}: 3D {np.sqrt(mse.sum()):.3f}, horizontal {np.sqrt(mse[:2].sum()):.3f}, "
                  f"height {np.sqrt(mse[2]):.3f} m RMS")
            for i, xyz, (score, black), error in zip(args.ids, points, quality, errors):
                writer.writerow([name, i, *xyz, score, black, *error])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for key in ("reference", "returns", "surveyed", "matches", "crops", "output"):
        parser.add_argument(key, type=Path)
    parser.add_argument("--ids", nargs="+", required=True, help="Visually confirmed survey IDs")
    parser.add_argument("--replay", nargs=2, action="append", required=True, metavar=("LABEL", "TRAJECTORY"))
    parser.add_argument("--reference-minus-utc", type=float, required=True)
    parser.add_argument("--cell", type=float, choices=(.01, .02), default=CELL, help="intensity raster spacing in metres")
    parser.add_argument("--verify-weak", action="store_true", help="allow contrast 5 to 8 if alternate scan groups agree within 3 cm")
    parser.add_argument("--scan-parity", type=int, choices=(0, 1),
                        help="use only even (0) or odd (1) raw scans, numbered from zero, for replay detection")
    main(parser.parse_args())
