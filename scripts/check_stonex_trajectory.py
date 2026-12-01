"""Compare a CloudScope trajectory with X200GO REAL_SLAM or GOpost odometry."""

import argparse
from pathlib import Path

import numpy as np
from scipy.spatial.transform import Rotation, Slerp


REFERENCE = np.dtype([("index", "<u4"), ("time", "<f8"), ("xyz", "<f8", 3), ("xyzw", "<f4", 4)])
WEEK_SECONDS = 7 * 86400


def read_estimate(trajectory_file):
    with trajectory_file.open(encoding="utf-8-sig") as csv:
        if csv.readline().strip() != "unix_time_utc,x_m,y_m,z_m,qx,qy,qz,qw":
            raise ValueError("Expected a CloudScope trajectory.csv header")
        estimated = np.loadtxt(csv, delimiter=",", ndmin=2)
    if len(estimated) < 2 or estimated.shape[1] != 8 or not np.isfinite(estimated).all():
        raise ValueError("Expected at least two finite CloudScope poses")
    if np.any(np.diff(estimated[:, 0]) <= 0) or not np.allclose(np.linalg.norm(estimated[:, 4:], axis=1), 1, atol=.01):
        raise ValueError("Invalid CloudScope pose timestamp or quaternion")
    return estimated


def read_trajectories(reference_file, trajectory_file, reference_minus_utc):
    if not np.isfinite(reference_minus_utc):
        raise ValueError("The reference clock offset must be finite")
    if reference_file.suffix.lower() == ".txt":
        rows = np.loadtxt(reference_file, ndmin=2)
        if rows.shape[1] != 12 or not np.isfinite(rows).all():
            raise ValueError("Expected 12 finite columns in GOpost odometry")
        # GOpost writes the quaternion after the Euler angles, scalar first.
        ref = np.empty(len(rows), dtype=REFERENCE)
        if np.any((rows[:, 0] < 0) | (rows[:, 0] > np.iinfo(np.uint32).max) | (rows[:, 0] != np.floor(rows[:, 0]))):
            raise ValueError("Invalid GOpost pose index")
        ref["index"], ref["time"], ref["xyz"], ref["xyzw"] = rows[:, 0], rows[:, 1], rows[:, 2:5], rows[:, [9, 10, 11, 8]]
    else:
        if reference_file.stat().st_size % REFERENCE.itemsize:
            raise ValueError("Expected complete 52-byte vendor pose records")
        ref = np.fromfile(reference_file, dtype=REFERENCE)
    estimated = read_estimate(trajectory_file)
    if len(ref) < 2 or not all(np.isfinite(ref[key]).all() for key in ("time", "xyz", "xyzw")):
        raise ValueError("Expected at least two finite manufacturer poses")
    if not np.all((ref["time"] >= 0) & (ref["time"] < WEEK_SECONDS)):
        raise ValueError("Expected vendor timestamps in seconds of week")
    if not np.allclose(np.linalg.norm(ref["xyzw"], axis=1), 1, atol=.01):
        raise ValueError("Invalid orientation quaternion")

    # The vendor pose lacks a calendar date. Use the UTC Sunday nearest the recording.
    reference_time = np.unwrap(ref["time"], period=WEEK_SECONDS) - reference_minus_utc
    sunday_epoch = -4 * 86400
    week = round((estimated[0, 0] - sunday_epoch - reference_time[0]) / WEEK_SECONDS)
    reference_time += sunday_epoch + week * WEEK_SECONDS
    if np.any(np.diff(reference_time) <= 0):
        raise ValueError("Pose times must be strictly increasing")
    return ref, reference_time, estimated


def segment_errors(times, expected_xyz, expected_q, actual_xyz, actual_q, length):
    """3D endpoint differences after resetting position and attitude at each distance mark."""
    distance = np.r_[0., np.cumsum(np.linalg.norm(np.diff(expected_xyz, axis=0), axis=1))]
    marks = length * np.arange(1, int(distance[-1] // length) + 1)
    if not len(marks):
        return np.empty(0)
    # First arrival at each mark, including when the reference subsequently stops there.
    right = np.searchsorted(distance, marks)
    left = right - 1
    fraction = (marks - distance[left]) / (distance[right] - distance[left])
    boundaries = np.r_[times[0], times[left] + fraction * (times[right] - times[left])]

    def body_displacements(xyz, attitude):
        positions = np.column_stack([np.interp(boundaries, times, axis) for axis in xyz.T])
        starts = Slerp(times, attitude)(boundaries[:-1])
        return starts.inv().apply(np.diff(positions, axis=0))

    return np.linalg.norm(body_displacements(expected_xyz, expected_q) -
                          body_displacements(actual_xyz, actual_q), axis=1)


def stationary_stops(path, times):
    """Yield midpoint times, body up vectors and durations of contiguous stationary blocks."""
    columns = ("start_unix_time_utc", "end_unix_time_utc", "body_ax_m_s2", "body_ay_m_s2", "body_az_m_s2")
    rows = np.genfromtxt(path, names=True, delimiter=",", encoding="utf-8-sig", ndmin=1)
    if not all(c in (rows.dtype.names or ()) for c in columns):
        raise ValueError("Expected Stonex stationary_imu.csv columns")
    start, end = (rows[c] for c in columns[:2])
    acceleration = np.column_stack([rows[c] for c in columns[2:]])
    magnitude = np.linalg.norm(acceleration, axis=1)
    if (not all(np.isfinite(a).all() for a in (start, end, magnitude)) or np.any(end <= start)
            or np.any(start[1:] < end[:-1] - .0001) or np.any(magnitude <= 0)):
        raise ValueError("Invalid stationary IMU interval or acceleration")
    mid = (start + end) / 2
    keep = (mid >= times[0]) & (mid <= times[-1])
    if not keep.any():
        return
    start, end, mid = start[keep], end[keep], mid[keep]
    body_up = acceleration[keep] / magnitude[keep, None]
    stops = np.split(np.arange(len(mid)), np.flatnonzero(start[1:] - end[:-1] > .0001) + 1)
    for group in stops:
        yield mid[group], body_up[group], end[group] - start[group]


def compare_stationary_up(path, times, reference_at, estimated_at):
    """Measure changes in apparent up between stops using the same accelerometer blocks."""
    stops = list(stationary_stops(path, times))
    if len(stops) < 2:
        return
    for name, rotation_at in (("manufacturer", reference_at), ("CloudScope", estimated_at)):
        directions = np.array([np.average(rotation_at(t).apply(up), axis=0, weights=w) for t, up, w in stops])
        directions /= np.linalg.norm(directions, axis=1)[:, None]
        angles = np.degrees(np.arctan2(np.linalg.norm(np.cross(directions, directions[0]), axis=1),
                                      directions @ directions[0]))
        print(f"Stationary apparent up in {name} frame, {len(stops)} stops "
              f"(maximum / final angle to first) {angles.max():.3f} / {angles[-1]:.3f} deg")


def compare(reference_file, trajectory_file, reference_minus_utc, stationary_imu=None, alignment_sensitivity=False, plot=None):
    ref, reference_time, estimated = read_trajectories(reference_file, trajectory_file, reference_minus_utc)
    covered = estimated[(estimated[:, 0] >= reference_time[0]) & (estimated[:, 0] <= reference_time[-1])]
    if len(covered) < 2:
        raise ValueError("The two trajectories have insufficient time overlap")

    times = covered[:, 0]
    expected_xyz = np.column_stack([np.interp(times, reference_time, axis) for axis in ref["xyz"].T])
    reference_at = Slerp(reference_time, Rotation.from_quat(ref["xyzw"]))
    expected_q = reference_at(times)
    actual_q = Rotation.from_quat(covered[:, 4:])
    if stationary_imu is not None:
        compare_stationary_up(stationary_imu, times, reference_at, Slerp(times, actual_q))
    # Compare in the first shared body frame. No fitted scale or whole-track registration.
    expected_xyz = expected_q[0].inv().apply(expected_xyz - expected_xyz[0])
    actual_xyz = actual_q[0].inv().apply(covered[:, 1:4] - covered[0, 1:4])
    expected_q = expected_q[0].inv() * expected_q
    actual_q = actual_q[0].inv() * actual_q
    position_errors = np.linalg.norm(actual_xyz - expected_xyz, axis=1)
    rotation_errors = np.degrees((expected_q.inv() * actual_q).magnitude())
    if plot is not None:
        import matplotlib.pyplot as plt

        # Show plan coordinates in the manufacturer's map axes, relative to the common start.
        first = reference_at(times[0])
        fig, (plan, drift) = plt.subplots(1, 2, figsize=(10, 4), layout="constrained")
        for xyz, label, style in ((expected_xyz, "Manufacturer", "-"), (actual_xyz, "CloudScope", "--")):
            path = first.apply(xyz)
            plan.plot(path[:, 0], path[:, 1], style, label=label)
        plan.set(xlabel="Map X (m)", ylabel="Map Y (m)", aspect="equal", title="Trajectory from shared start")
        plan.legend()
        drift.plot((times-times[0])/60, position_errors)
        drift.set(xlabel="Elapsed time (min)", ylabel="3D difference (m)", title="Position difference")
        for panel in (plan, drift):
            panel.grid(alpha=.25)
        fig.savefig(plot, dpi=160)
        plt.close(fig)
    print(f"Compared {len(covered)}/{len(estimated)} poses over {times[-1] - times[0]:.3f} s")
    print(f"Endpoint displacement (estimated / reference) {np.linalg.norm(actual_xyz[-1]):.3f} / {np.linalg.norm(expected_xyz[-1]):.3f} m")
    print(f"Endpoint rotation (estimated / reference) {np.degrees(actual_q[-1].magnitude()):.3f} / {np.degrees(expected_q[-1].magnitude()):.3f} deg")
    print(f"3D position difference (RMS / endpoint) {np.sqrt(np.mean(position_errors**2)):.3f} / {position_errors[-1]:.3f} m")
    peak = int(np.argmax(position_errors))
    print(f"Maximum 3D position difference {position_errors[peak]:.3f} m at {times[peak] - times[0]:.3f} s from first common pose")
    print(f"Orientation difference (RMS / endpoint) {np.sqrt(np.mean(rotation_errors**2)):.3f} / {rotation_errors[-1]:.3f} deg")
    for length in (100, 500):
        errors = segment_errors(times, expected_xyz, expected_q, actual_xyz, actual_q, length)
        if len(errors):
            print(f"{len(errors)} non-overlapping {length} m segments (median / worst endpoint) "
                  f"{np.median(errors):.3f} / {np.max(errors):.3f} m")
    if alignment_sensitivity:
        last_frame = expected_q[-1] * actual_q[-1].inv()
        difference = last_frame.apply(actual_xyz - actual_xyz[-1]) - (expected_xyz - expected_xyz[-1])
        errors = np.linalg.norm(difference, axis=1)
        print(f"Last-pose alignment (RMS / first-point difference) "
              f"{np.sqrt(np.mean(errors**2)):.3f} / {errors[0]:.3f} m")
        source = actual_xyz - actual_xyz.mean(axis=0)
        target = expected_xyz - expected_xyz.mean(axis=0)
        if np.linalg.matrix_rank(target.T @ source) >= 2:
            fit, _ = Rotation.align_vectors(target, source)
            errors = np.linalg.norm(fit.apply(source) - target, axis=1)
            print(f"Diagnostic rigid fit to all reference positions (RMS / peak) "
                  f"{np.sqrt(np.mean(errors**2)):.3f} / {errors.max():.3f} m, "
                  f"rotation from first-pose alignment {np.degrees(fit.magnitude()):.3f} deg")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("reference", type=Path)
    parser.add_argument("trajectory", type=Path)
    parser.add_argument("--reference-minus-utc", required=True, type=float, metavar="SECONDS")
    parser.add_argument("--stationary-imu", type=Path, help="compare apparent up between stops in stationary_imu.csv")
    parser.add_argument("--alignment-sensitivity", action="store_true",
                        help="also evaluate last-pose alignment and a diagnostic rigid fit to all reference positions")
    parser.add_argument("--plot", type=Path, help="save a plan view and the 3D error over time")
    args = parser.parse_args()
    try:
        compare(args.reference, args.trajectory, args.reference_minus_utc, args.stationary_imu, args.alignment_sensitivity, args.plot)
    except (ValueError, OSError) as exc:
        parser.exit(1, f"{exc}\n")
