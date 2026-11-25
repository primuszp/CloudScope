"""Compare external replays with VehicleTurn on exactly the same pose epochs."""

import argparse
import csv
from pathlib import Path
import sys

import numpy as np
from scipy.spatial.transform import Rotation, Slerp

from check_stonex_trajectory import read_estimate, read_trajectories, segment_errors


def interpolate(times, xyz, quaternions, epochs):
    points = np.column_stack([np.interp(epochs, times, axis) for axis in xyz.T])
    return points, Slerp(times, Rotation.from_quat(quaternions))(epochs)


def metrics(epochs, xyz, rotation, expected, expected_rotation):
    expected_local = expected_rotation[0].inv().apply(expected - expected[0])
    local = rotation[0].inv().apply(xyz - xyz[0])
    distance = np.linalg.norm(local - expected_local, axis=1)
    result = [np.sqrt(np.mean(distance**2)), distance.max(), distance[-1]]
    for length in (100, 500):
        errors = segment_errors(epochs, expected, expected_rotation, xyz, rotation, length)
        result.append(errors.max() if errors.size else np.nan)
    return result


def compare(reference, baseline, trajectory, offset):
    vendor, time, estimate = read_trajectories(reference, trajectory, offset)
    valid = (estimate[:, 0] >= max(time[0], baseline[0, 0])) & (estimate[:, 0] <= min(time[-1], baseline[-1, 0]))
    run = estimate[valid]
    if len(run) < 2:
        raise ValueError(f"Insufficient common pose epochs for {trajectory}")
    epochs = run[:, 0]
    expected, expected_rotation = interpolate(time, vendor["xyz"], vendor["xyzw"], epochs)
    base_xyz, base_rotation = interpolate(baseline[:, 0], baseline[:, 1:4], baseline[:, 4:], epochs)
    published = [len(estimate), len(run), epochs[-1] - epochs[0], epochs[0] - baseline[0, 0], epochs[-1] - baseline[0, 0]]
    observed = metrics(epochs, run[:, 1:4], Rotation.from_quat(run[:, 4:]), expected, expected_rotation)
    control = metrics(epochs, base_xyz, base_rotation, expected, expected_rotation)
    return [str(trajectory), *published, *observed, *control]


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("reference", type=Path)
    parser.add_argument("baseline", type=Path)
    parser.add_argument("replays", type=Path, nargs="+")
    parser.add_argument("--reference-minus-utc", type=float, required=True)
    args = parser.parse_args()
    try:
        baseline = read_estimate(args.baseline)
        rows = [compare(args.reference, baseline, path, args.reference_minus_utc) for path in args.replays]
    except (ValueError, OSError) as error:
        parser.exit(1, f"{error}\n")
    writer = csv.writer(sys.stdout, lineterminator="\n")
    names = ["rms_m", "peak_m", "endpoint_m", "worst_100m_m", "worst_500m_m"]
    writer.writerow(["replay", "poses", "common_poses", "duration_s", "start_s", "end_s",
                     *names, *(f"vehicle_turn_{name}" for name in names)])
    for row in rows:
        writer.writerow([f"{value:.6f}" if isinstance(value, (float, np.floating)) else value for value in row])
