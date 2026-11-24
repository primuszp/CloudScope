"""Compare a CloudScope trajectory with the observed X200GO REAL_SLAM .bin layout."""

import argparse
from pathlib import Path

import numpy as np
from scipy.spatial.transform import Rotation, Slerp


REFERENCE = np.dtype([("index", "<u4"), ("time", "<f8"), ("xyz", "<f8", 3), ("xyzw", "<f4", 4)])
WEEK_SECONDS = 7 * 86400


def read_trajectories(reference_file, trajectory_file, reference_minus_utc):
    if not np.isfinite(reference_minus_utc):
        raise ValueError("The reference clock offset must be finite")
    if reference_file.stat().st_size % REFERENCE.itemsize:
        raise ValueError("Expected complete 52-byte vendor pose records")
    ref = np.fromfile(reference_file, dtype=REFERENCE)
    with trajectory_file.open(encoding="utf-8-sig") as csv:
        if csv.readline().strip() != "unix_time_utc,x_m,y_m,z_m,qx,qy,qz,qw":
            raise ValueError("Expected a CloudScope trajectory.csv header")
        estimated = np.loadtxt(csv, delimiter=",", ndmin=2)
    if len(ref) < 2 or len(estimated) < 2 or estimated.shape[1] != 8:
        raise ValueError("Both trajectories must contain at least two poses")
    if not all(np.isfinite(array).all() for array in (estimated, ref["time"], ref["xyz"], ref["xyzw"])):
        raise ValueError("Invalid non-finite pose")
    if not np.all((ref["time"] >= 0) & (ref["time"] < WEEK_SECONDS)):
        raise ValueError("Expected vendor timestamps in seconds of week")
    if not all(np.allclose(np.linalg.norm(q, axis=1), 1, atol=.01) for q in (ref["xyzw"], estimated[:, 4:])):
        raise ValueError("Invalid orientation quaternion")

    # The vendor pose lacks a calendar date. Use the UTC Sunday nearest the recording.
    reference_time = np.unwrap(ref["time"], period=WEEK_SECONDS) - reference_minus_utc
    sunday_epoch = -4 * 86400
    week = round((estimated[0, 0] - sunday_epoch - reference_time[0]) / WEEK_SECONDS)
    reference_time += sunday_epoch + week * WEEK_SECONDS
    if np.any(np.diff(reference_time) <= 0) or np.any(np.diff(estimated[:, 0]) <= 0):
        raise ValueError("Pose times must be strictly increasing")
    return ref, reference_time, estimated


def compare(reference_file, trajectory_file, reference_minus_utc):
    ref, reference_time, estimated = read_trajectories(reference_file, trajectory_file, reference_minus_utc)
    covered = estimated[(estimated[:, 0] >= reference_time[0]) & (estimated[:, 0] <= reference_time[-1])]
    if len(covered) < 2:
        raise ValueError("The two trajectories have insufficient time overlap")

    times = covered[:, 0]
    expected_xyz = np.column_stack([np.interp(times, reference_time, axis) for axis in ref["xyz"].T])
    expected_q = Slerp(reference_time, Rotation.from_quat(ref["xyzw"]))(times)
    actual_q = Rotation.from_quat(covered[:, 4:])
    # Compare in the first shared body frame. No fitted scale or whole-track registration.
    expected_xyz = expected_q[0].inv().apply(expected_xyz - expected_xyz[0])
    actual_xyz = actual_q[0].inv().apply(covered[:, 1:4] - covered[0, 1:4])
    expected_q = expected_q[0].inv() * expected_q
    actual_q = actual_q[0].inv() * actual_q
    position_errors = np.linalg.norm(actual_xyz - expected_xyz, axis=1)
    rotation_errors = np.degrees((expected_q.inv() * actual_q).magnitude())
    print(f"Compared {len(covered)}/{len(estimated)} poses over {times[-1] - times[0]:.3f} s")
    print(f"Endpoint displacement (estimated / reference) {np.linalg.norm(actual_xyz[-1]):.3f} / {np.linalg.norm(expected_xyz[-1]):.3f} m")
    print(f"Endpoint rotation (estimated / reference) {np.degrees(actual_q[-1].magnitude()):.3f} / {np.degrees(expected_q[-1].magnitude()):.3f} deg")
    print(f"3D position difference (RMS / endpoint) {np.sqrt(np.mean(position_errors**2)):.3f} / {position_errors[-1]:.3f} m")
    peak = int(np.argmax(position_errors))
    print(f"Maximum 3D position difference {position_errors[peak]:.3f} m at {times[peak] - times[0]:.3f} s from first common pose")
    print(f"Orientation difference (RMS / endpoint) {np.sqrt(np.mean(rotation_errors**2)):.3f} / {rotation_errors[-1]:.3f} deg")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("reference", type=Path)
    parser.add_argument("trajectory", type=Path)
    parser.add_argument("--reference-minus-utc", required=True, type=float, metavar="SECONDS")
    args = parser.parse_args()
    try:
        compare(args.reference, args.trajectory, args.reference_minus_utc)
    except (ValueError, OSError) as exc:
        parser.exit(1, f"{exc}\n")
