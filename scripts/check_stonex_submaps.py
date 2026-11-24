"""Summarize paired, frozen-pose ICP probes. All distances are in metres."""

import argparse
from pathlib import Path

import numpy as np
from scipy.spatial.transform import Rotation, Slerp

from check_stonex_trajectory import read_estimate, stationary_stops


def differences(a, b, up):
    def orientation(rows):
        return Rotation.from_quat(np.column_stack([rows[k] for k in ("qx", "qy", "qz", "qw")]))

    other_up = (orientation(b) * orientation(a).inv()).apply(up)
    axes = np.cross(up, other_up)
    sine = np.linalg.norm(axes, axis=1)
    tilt = np.degrees(np.arctan2(sine, other_up @ up))
    # Signed horizontal axes in the same frozen world frame at every epoch.
    signed = axes * np.divide(tilt, sine, out=np.zeros_like(tilt), where=sine > 1e-12)[:, None]
    translation = np.linalg.norm(np.column_stack([b[k] - a[k] for k in ("x_m", "y_m", "z_m")]), axis=1)
    return np.column_stack([tilt, translation, signed])


def summarize(path, replay, distance_replay):
    rows = np.genfromtxt(path, names=True, dtype=None, encoding="utf-8-sig", delimiter=",", ndmin=1)
    epochs = np.unique(rows["unix_time_utc"])
    if not len(epochs) or len(rows) != 8 * len(epochs):
        raise ValueError("Expected eight fits per query epoch")
    pose = read_estimate(replay / "trajectory.csv")
    track = read_estimate(distance_replay / "trajectory.csv")
    if epochs[0] < track[0, 0] or epochs[-1] > track[-1, 0] or not np.isin(epochs, pose[:, 0]).all():
        raise ValueError("The study epochs must be covered by the supplied trajectories")
    world_to_body = Rotation.from_quat(pose[np.searchsorted(pose[:, 0], epochs), 4:]).inv()
    blocks = list(stationary_stops(replay / "stationary_imu.csv", pose[:, 0]))
    if not blocks:
        raise ValueError("No stationary up observation in the frozen trajectory")
    mid, body_up, duration = blocks[0]
    world_up = Slerp(pose[:, 0], Rotation.from_quat(pose[:, 4:]))(mid).apply(body_up)
    up = np.average(world_up, axis=0, weights=duration)
    up /= np.linalg.norm(up)
    stationary = np.zeros(len(epochs), dtype=bool)
    for mid, _, duration in blocks:
        # The target scans extend from t-1.8 through t+1.6 (query at scan end).
        stationary |= (epochs - 1.8 >= mid[0] - duration[0] / 2) & (epochs + 1.6 <= mid[-1] + duration[-1] / 2)
    arc = np.r_[0., np.cumsum(np.linalg.norm(np.diff(track[:, 1:4], axis=0), axis=1))]
    distance = np.interp(epochs, track[:, 0], arc)
    for constraint in ("free", "bounded"):
        fits = {}
        valid = np.ones(len(epochs), dtype=bool)
        for side in ("past", "future"):
            for order in ("near", "far"):
                part = rows[(rows["constraint"] == constraint) & (rows["side"] == side) & (rows["order"] == order)]
                if not np.array_equal(part["unix_time_utc"], epochs):
                    raise ValueError("Incomplete, duplicate or unsorted study epochs")
                fits[side, order] = part
                valid &= (part["overlap"] >= .22) & (part["rms_m"] <= .45)
        for group, mask in (("50-400 m", (distance >= 50) & (distance < 400)), ("stationary", stationary)):
            keep = valid & mask
            print(f"{constraint}, {group}: {sum(keep)}/{sum(mask)} epochs with four usable fits")
            if not keep.any():
                continue
            # Average the two matched contrasts within each epoch before taking quantiles.
            side_gap = np.mean([differences(fits["past", o][keep], fits["future", o][keep], up)
                                for o in ("near", "far")], axis=0)
            order_gap = np.mean([differences(fits[s, "near"][keep], fits[s, "far"][keep], up)
                                 for s in ("past", "future")], axis=0)
            for name, values in (("side", side_gap), ("order", order_gap)):
                med, p90 = np.percentile(values[:, :2], [50, 90], axis=0)
                print(f"  {name} tilt median/P90 {med[0]:.4f}/{p90[0]:.4f} deg, "
                      f"position median/P90 {med[1]:.4f}/{p90[1]:.4f} m")
            print(f"  side tilt exceeds order tilt on {sum(side_gap[:, 0] > order_gap[:, 0])}/{sum(keep)} epochs")
            total_tilt = side_gap[:, 0].sum()
            if total_tilt > 0:
                coherence = np.linalg.norm(side_gap[:, 2:].sum(axis=0)) / total_tilt
                print(f"  directional coherence of past-to-future tilt {coherence:.3f}")
            body_tilt = world_to_body[keep].apply(side_gap[:, 2:]).mean(axis=0)
            print("  mean signed past-to-future tilt about sensor XYZ (deg) "
                  + " ".join(f"{angle:+.4f}" for angle in body_tilt))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("fits", type=Path, help="CSV from --stonex-submap-study")
    parser.add_argument("replay", type=Path, help="replay supplying the frozen poses")
    parser.add_argument("distance_replay", type=Path, help="common forward replay for the 50–400 m selection")
    args = parser.parse_args()
    try:
        summarize(args.fits, args.replay, args.distance_replay)
    except (OSError, ValueError) as exc:
        parser.exit(1, f"{exc}\n")
