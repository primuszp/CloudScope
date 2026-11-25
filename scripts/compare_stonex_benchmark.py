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


def score(trajectory, baseline, vendor, time, estimate, epochs):
    expected, expected_rotation = interpolate(time, vendor["xyz"], vendor["xyzw"], epochs)
    base_xyz, base_rotation = interpolate(baseline[:, 0], baseline[:, 1:4], baseline[:, 4:], epochs)
    xyz, rotation = interpolate(estimate[:, 0], estimate[:, 1:4], estimate[:, 4:], epochs)
    published = [len(estimate), len(epochs), epochs[-1] - epochs[0], epochs[0] - baseline[0, 0], epochs[-1] - baseline[0, 0]]
    observed = metrics(epochs, xyz, rotation, expected, expected_rotation)
    control = metrics(epochs, base_xyz, base_rotation, expected, expected_rotation)
    return [str(trajectory), *published, *observed, *control]


def overlap(grid, *timelines):
    start = max(times[0] for times in timelines)
    end = min(times[-1] for times in timelines)
    epochs = grid[(grid >= start) & (grid <= end)]
    if len(epochs) < 2:
        raise ValueError("Insufficient common pose epochs")
    return epochs


def compare(reference, baseline, trajectory, offset):
    vendor, time, estimate = read_trajectories(reference, trajectory, offset)
    epochs = overlap(estimate[:, 0], time, baseline[:, 0])
    return score(trajectory, baseline, vendor, time, estimate, epochs)


def compare_common(reference, baseline, trajectories, offset):
    vendor, time, first = read_trajectories(reference, trajectories[0], offset)
    estimates = [first, *(read_estimate(path) for path in trajectories[1:])]
    epochs = overlap(first[:, 0], time, baseline[:, 0], *(estimate[:, 0] for estimate in estimates))
    return [score(path, baseline, vendor, time, estimate, epochs) for path, estimate in zip(trajectories, estimates)]


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("reference", type=Path)
    parser.add_argument("baseline", type=Path)
    parser.add_argument("replays", type=Path, nargs="+")
    parser.add_argument("--reference-minus-utc", type=float, required=True)
    parser.add_argument("--common-epochs", action="store_true",
                        help="score every replay on the first replay's epochs covered by all trajectories")
    args = parser.parse_args()
    try:
        baseline = read_estimate(args.baseline)
        if args.common_epochs:
            rows = compare_common(args.reference, baseline, args.replays, args.reference_minus_utc)
        else:
            rows = [compare(args.reference, baseline, path, args.reference_minus_utc) for path in args.replays]
    except (ValueError, OSError) as error:
        parser.exit(1, f"{error}\n")
    writer = csv.writer(sys.stdout, lineterminator="\n")
    names = ["rms_m", "peak_m", "endpoint_m", "worst_100m_m", "worst_500m_m"]
    writer.writerow(["replay", "poses", "common_poses", "duration_s", "start_s", "end_s",
                     *names, *(f"vehicle_turn_{name}" for name in names)])
    for row in rows:
        writer.writerow([f"{value:.6f}" if isinstance(value, (float, np.floating)) else value for value in row])
