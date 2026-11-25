"""Measure the persistence of two isolated stationary updates on shared epochs."""

import argparse
import csv
from pathlib import Path

import numpy as np
from scipy.spatial.transform import Rotation, Slerp

from check_stonex_trajectory import read_estimate, read_trajectories, segment_errors
from compare_stonex_benchmark import interpolate, overlap
from diagnose_stonex_endpoint import endpoint_terms
from diagnose_stonex_gyro import angle, make_gyro_tracks
from stonex_stationary_update import unit, verified_blocks


Q_FIELDS = ("qx", "qy", "qz", "qw")
BIAS_FIELDS = ("bg_x", "bg_y", "bg_z")


def read_update(path):
    with path.open(encoding="utf-8-sig", newline="") as stream:
        before, after = csv.DictReader(stream)
    if (before["phase"], after["phase"]) != ("before", "after"):
        raise ValueError("Expected one stationary update with before and after states")
    return before, after


def vector(row, fields):
    return np.array([float(row[field]) for field in fields])


def interpolate_bias(rows, epochs):
    times = rows["unix_time_utc"]
    return np.stack([np.interp(epochs, times, rows[f"post_{field}"]) for field in BIAS_FIELDS], axis=-1)


def report_first_updates(base, aligned, event, hold_end, up):
    """Decompose the change in tilt separation while the platform is still stationary."""
    times = aligned["unix_time_utc"]
    start = np.searchsorted(times, event - 1e-6)
    trial = aligned[start:start + 6]
    if len(trial) < 6 or abs(trial["unix_time_utc"][0] - event) > 1e-6:
        raise ValueError("Missing update or subsequent trace rows")
    times = trial["unix_time_utc"]
    if times[-1] > hold_end:
        raise ValueError("The first five post-update scans must remain inside the verified stop")
    index = np.searchsorted(base["unix_time_utc"], times - 1e-6)
    if np.any(index == len(base)) or np.any(np.abs(base["unix_time_utc"][index] - times) > 1e-6):
        raise ValueError("Baseline and positive control must share the first post-update trace epochs")
    base = base[index]
    distance = {}
    for phase in ("pred", "post"):
        fields = [f"{phase}_{field}" for field in Q_FIELDS]
        body_up = [Rotation.from_quat(np.column_stack([rows[field] for field in fields])).inv().apply(up)
                   for rows in (base, trial)]
        distance[phase] = angle(*body_up)
    pred, post = distance["pred"][1:], distance["post"]
    print(f"First five scans after full alignment ({times[-1]-event:.2f} s), separation vs baseline "
          f"{post[0]:.5f} → {post[-1]:.5f} deg; summed IMU / LiDAR changes "
          f"{(pred-post[:-1]).sum():+.5f} / {(post[1:]-pred).sum():+.5f} deg")


def run(args):
    dirs = {"baseline": args.baseline, "gravity": args.gravity, "bias": args.bias}
    if args.gravity_align is not None:
        dirs["gravity-align"] = args.gravity_align
    trajectories = {name: read_estimate(path / "trajectory.csv") for name, path in dirs.items()}
    sensor_end = min(poses[-1, 0] for poses in trajectories.values())
    updates = {name: read_update(path / "stationary-update.csv") for name, path in dirs.items() if name != "baseline"}
    first = updates["gravity"][0]
    metadata = ("unix_time_utc", "anchor_start_utc", "anchor_end_utc", "block_start_utc", "block_end_utc",
                "holdout_start_utc", "holdout_end_utc", "up_x", "up_y", "up_z")
    if any(row[column] != first[column] for record in updates.values() for row in record for column in metadata):
        raise ValueError("All replays must use the same stationary blocks, epoch and vertical reference")
    before_state = vector(first, Q_FIELDS + BIAS_FIELDS)
    if any(not np.array_equal(vector(before, Q_FIELDS + BIAS_FIELDS), before_state) for before, _ in updates.values()):
        raise ValueError("Replays must agree on the attitude and gyro bias immediately before the update")
    event, _, _, _, _, hold_start, hold_end, *up = vector(first, metadata)
    up = unit(np.asarray(up))
    base = trajectories["baseline"]
    prior = base[base[:, 0] < event - 1e-6]
    for name in updates:
        poses = trajectories[name]
        before = poses[poses[:, 0] < event - 1e-6]
        if before.shape != prior.shape or not np.allclose(before, prior, rtol=0, atol=1e-8):
            raise ValueError(f"{name} did not reproduce the baseline before the stationary update")
    if not len(prior):
        raise ValueError("Expected a baseline pose before the update")

    print(f"Matched {len(prior)} pre-update poses in every trial. Update UTC {event:.6f}, "
          f"held-out block UTC {hold_start:.6f} to {hold_end:.6f}")
    for name, (before, after) in updates.items():
        old, new = (Rotation.from_quat(vector(row, Q_FIELDS)) for row in (before, after))
        b0, b1 = (vector(row, BIAS_FIELDS) for row in (before, after))
        print(f"  {name} immediate attitude change {np.degrees((new * old.inv()).magnitude()):.5f} deg; "
              f"gyro bias change {1000*np.linalg.norm(b1-b0):.5f} mrad/s")

    reference, rt, _ = read_trajectories(args.reference, args.baseline / "trajectory.csv", args.reference_minus_utc)
    times = overlap(base[:, 0], rt, *(poses[:, 0] for poses in trajectories.values()))
    end = min(times[-1], event + args.follow_seconds)
    window = times[(times >= prior[-1, 0]) & (times <= end + 1e-6)]
    if len(window) < 2 or window[0] != prior[-1, 0] or window[-1] <= hold_end:
        raise ValueError("Factory overlap must cover the last pre-update pose and the held-out block")
    expected, expected_q = interpolate(rt, reference["xyz"], reference["xyzw"], window)
    print(f"Factory comparison over {window[-1]-window[0]:.2f} s from the last pre-update pose")
    for name, poses in trajectories.items():
        xyz, q = interpolate(poses[:, 0], poses[:, 1:4], poses[:, 4:], window)
        local = q[0].inv().apply(xyz - xyz[0])
        reference_local = expected_q[0].inv().apply(expected - expected[0])
        error = np.linalg.norm(local - reference_local, axis=1)
        segments = segment_errors(window, expected, expected_q, xyz, q, 100.)
        worst_segment = segments.max() if len(segments) else np.nan
        tilt_term, position_term = endpoint_terms(xyz, q, expected, expected_q)
        print(f"  {name} RMS / endpoint / worst 100 m: {rms(error):.3f} / {error[-1]:.3f} / {worst_segment:.3f} m; "
              f"endpoint Z attitude / translation: {tilt_term[-1,2]:+.3f} / {position_term[-1,2]:+.3f} m")

    rotations = {name: Slerp(poses[:, 0], Rotation.from_quat(poses[:, 4:])) for name, poses in trajectories.items()}
    traces = {name: np.genfromtxt(path / "updates.csv", names=True, delimiter=",", encoding="utf-8-sig", ndmin=1)
              for name, path in dirs.items()}
    blocks = verified_blocks(args.stationary)
    later = blocks[(blocks[:, 0] >= hold_start - 1e-4) & (blocks[:, 1] <= sensor_end)]
    first_blocks = later[np.abs(later[:, 0] - hold_start) <= 1e-4]
    later_blocks = later[1:][later[1:, 0] - later[:-1, 1] > 1e-4]
    if len(first_blocks) != 1 or not len(later_blocks):
        raise ValueError("Expected the held-out measurement and a later stationary control")
    for label, block in (("held-out", first_blocks[0]), ("next stop", later_blocks[0])):
        center = (block[0] + block[1]) * .5
        print(f"Independent {label} at +{center-event:.2f} s, tilt (deg) / gyro bias deviation (mrad/s):")
        for name, attitude in rotations.items():
            error = angle(attitude(center).apply(unit(block[2:5])), up)
            estimate = interpolate_bias(traces[name], center)
            print(f"  {name}: {error:.5f} / {1000*np.linalg.norm(estimate-block[5:]):.5f}")

    center = .5 * (hold_start + hold_end)
    follow = window[window >= center]
    gyro_times = np.array([center, follow[-1]])
    tracks, _ = make_gyro_tracks(args.imu, args.stationary, gyro_times, 500.)
    body_up = unit(first_blocks[0, 2:5])
    for name, track in tracks.items():
        expected_body_up = track(follow - center).inv().apply(body_up)
        print(f"Tilt from held-out up transported by {name}, RMS / at end (deg):")
        for trial, attitude in rotations.items():
            error = angle(attitude(follow).apply(expected_body_up), up)
            print(f"  {trial}: {rms(error):.5f} / {error[-1]:.5f}")
    sample = event + np.array([0., 1., 10., 30., 120., window[-1] - event])
    sample = sample[sample <= window[-1] + 1e-6]
    print("Tilt difference between stationary trial and baseline at " + ", ".join(f"+{t-event:.1f} s" for t in sample))
    base_up = rotations["baseline"](sample).inv().apply(up)
    for name in updates:
        errors = angle(rotations[name](sample).inv().apply(up), base_up)
        print(f"  {name}: " + ", ".join(f"{v:.5f} deg" for v in errors))
    baseline_bias = interpolate_bias(traces["baseline"], sample)
    bias_difference = 1000 * np.linalg.norm(interpolate_bias(traces["bias"], sample) - baseline_bias, axis=1)
    print("Bias trial deviation from baseline at the same epochs: " + ", ".join(f"{v:.5f} mrad/s" for v in bias_difference))
    if "gravity-align" in traces:
        report_first_updates(traces["baseline"], traces["gravity-align"], event, hold_end, up)


def rms(values):
    return np.sqrt(np.mean(values**2))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("baseline", "gravity", "bias", "stationary", "imu", "reference"):
        parser.add_argument(name, type=Path)
    parser.add_argument("--gravity-align", type=Path, help="optional full tilt correction replay directory")
    parser.add_argument("--reference-minus-utc", type=float, required=True)
    parser.add_argument("--follow-seconds", type=float, default=160.)
    args = parser.parse_args()
    if not np.isfinite(args.follow_seconds) or args.follow_seconds <= 0:
        parser.error("expected a positive follow-up in seconds")
    try:
        run(args)
    except (OSError, ValueError) as error:
        parser.exit(1, f"{error}\n")
