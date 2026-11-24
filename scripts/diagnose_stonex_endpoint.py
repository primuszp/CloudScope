"""Decompose X200GO endpoint drift and prepare headless orientation-control replays."""

import argparse
from pathlib import Path

import numpy as np
from scipy.spatial.transform import Rotation, Slerp

from check_stonex_trajectory import read_trajectories


def endpoint_terms(estimated_xyz, estimated_q, reference_xyz, reference_q):
    """Exact sums in vendor map axes, using the previous body frame for each step."""
    world_from_local = reference_q[0] * estimated_q[0].inv()
    estimated_steps = np.diff(estimated_xyz, axis=0)
    reference_steps = np.diff(reference_xyz, axis=0)
    body_steps = estimated_q[:-1].inv().apply(estimated_steps)
    with_reference_attitude = reference_q[:-1].apply(body_steps)
    rotation = world_from_local.apply(estimated_steps) - with_reference_attitude
    translation = with_reference_attitude - reference_steps
    return np.cumsum(rotation, axis=0), np.cumsum(translation, axis=0)


def held_position_intervals(times, xyz, reference_xyz):
    """Reference chord speed on each contiguous sequence of identical estimated positions."""
    steps = np.flatnonzero(np.all(np.diff(xyz, axis=0) == 0, axis=1))
    for group in np.split(steps, np.flatnonzero(np.diff(steps) != 1) + 1):
        if not len(group):
            continue
        first, last = group[0], group[-1] + 1
        distance = np.linalg.norm(reference_xyz[last] - reference_xyz[first])
        yield distance / (times[last] - times[first]), first, last, distance


def attitude_controls(times, estimated_q, vendor_times, vendor_q):
    """Correct the slow attitude error at vendor pose times, retaining inter-pose motion."""
    reference = Slerp(vendor_times, vendor_q)
    first = reference(times[0])
    world_from_local = first * estimated_q[0].inv()
    observed = world_from_local * estimated_q
    inner = vendor_times[(vendor_times > times[0]) & (vendor_times < times[-1])]
    knots = np.r_[times[0], inner, times[-1]]
    observed_at_knots = world_from_local * Slerp(times, estimated_q)(knots)
    correction = Slerp(knots, reference(knots) * observed_at_knots.inv())(times)
    # Factor the correction into a swing followed by a twist about vendor Z.
    # Applying only the swing makes the body's estimate of vendor Z agree at each knot.
    twist_q = correction.as_quat()
    twist_q[:, :2] = 0
    if np.any(np.linalg.norm(twist_q, axis=1) < 1e-8):
        raise ValueError("Tilt and yaw are ambiguous at a 180-degree horizontal rotation")
    yaw = Rotation.from_quat(twist_q)
    tilt = yaw.inv() * correction
    adjustments = {"control": Rotation.identity(), "tilt": tilt, "yaw": yaw, "full": correction}
    return {name: first.inv() * adjustment * observed for name, adjustment in adjustments.items()}


def diagnose(reference_file, trajectory_file, offset, controls_dir, common_interval=False):
    ref, rt, est = read_trajectories(reference_file, trajectory_file, offset)
    recording_pose_start = est[0, 0]
    if common_interval:
        total = len(est)
        est = est[(est[:, 0] >= rt[0]) & (est[:, 0] <= rt[-1])]
        if len(est) < 2:
            raise ValueError("Fewer than two poses overlap the vendor reference")
        print(f"Using {len(est)}/{total} poses on the common interval")
    times, xyz = est[:, 0], est[:, 1:4]
    if times[0] < rt[0] or times[-1] > rt[-1]:
        raise ValueError("The complete estimated run must be covered by the vendor reference")
    eq = Rotation.from_quat(est[:, 4:])
    vendor_q = Rotation.from_quat(ref["xyzw"])
    interpolate_q = Slerp(rt, vendor_q)

    def reference_positions(t):
        return np.column_stack([np.interp(t, rt, axis) for axis in ref["xyz"].T])

    positions, rq = reference_positions(times), interpolate_q(times)
    held = sorted(held_position_intervals(times, xyz, positions), reverse=True)
    if held:
        print("Highest reference chord speeds while the estimated position is held "
              "(seconds from first exported pose, metres, m/s)")
        for speed, first, last, distance in held[:3]:
            print(f"  {times[first]-recording_pose_start:.1f} to {times[last]-recording_pose_start:.1f}: "
                  f"{distance:.3f} m, {speed:.3f} m/s")
    rotation, translation = endpoint_terms(xyz, eq, positions, rq)
    error = np.vstack(([0, 0, 0], rotation + translation))
    chord = positions[-1] - positions[0]

    def vector(values):
        return " ".join(f"{v:+.3f}" for v in values)

    print("Seconds | accumulated endpoint difference in vendor XYZ (m)")
    checkpoints = np.searchsorted(times, np.arange(times[0] + 30, times[-1], 30))
    for index in np.unique(np.r_[checkpoints, len(times) - 1]):
        print(f"{times[index] - times[0]:7.2f} | {vector(error[index])}")
    distances = np.linalg.norm(error, axis=1)
    peak = np.argmax(distances)
    print(f"Maximum position difference {distances[peak]:.3f} m at {times[peak] - times[0]:.2f} s")
    if peak > 0:
        print(f"Peak orientation / body translation contributions (m): {vector(rotation[peak-1])} / {vector(translation[peak-1])}")
    print(f"Orientation contribution (m) {vector(rotation[-1])}")
    print(f"Body translation contribution (m) {vector(translation[-1])}")
    if np.linalg.norm(chord) > 1e-6:
        print(f"Along endpoint chord (m) {np.dot(error[-1], chord) / np.linalg.norm(chord):+.3f}")

    # Vary only the reference clock. Anchor both endpoints anew for every shift.
    shifts = np.linspace(-.2, .2, 81)
    shifts = shifts[(times[0] + shifts >= rt[0]) & (times[-1] + shifts <= rt[-1])]
    local_chord = eq[0].inv().apply(xyz[-1] - xyz[0])
    errors = interpolate_q(times[0] + shifts).apply(local_chord) - (
        reference_positions(times[-1] + shifts) - reference_positions(times[0] + shifts))
    lengths = np.linalg.norm(errors, axis=1)
    best = np.argmin(lengths)
    print(f"Clock sensitivity ({shifts[0]:+.3f} to {shifts[-1]:+.3f} s): "
          f"minimum endpoint difference {lengths[best]:.3f} m at additional offset {shifts[best]:+.3f} s")

    if controls_dir is not None:
        controls = attitude_controls(times, eq, rt, vendor_q)
        controls_dir.mkdir(parents=True, exist_ok=False)
        for name, q in controls.items():
            np.savetxt(controls_dir / f"{name}.csv", np.column_stack((times, q.as_quat())),
                       fmt="%.17g", delimiter=",", header="unix_time_utc,qx,qy,qz,qw", comments="")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("reference", type=Path)
    parser.add_argument("trajectory", type=Path)
    parser.add_argument("--reference-minus-utc", type=float, required=True)
    interval = parser.add_mutually_exclusive_group()
    interval.add_argument("--write-controls", type=Path, metavar="NEW_DIRECTORY")
    interval.add_argument("--common-interval", action="store_true", help="evaluate only scan epochs covered by the reference")
    args = parser.parse_args()
    try:
        diagnose(args.reference, args.trajectory, args.reference_minus_utc, args.write_controls, args.common_interval)
    except (ValueError, OSError) as exc:
        parser.exit(1, f"{exc}\n")
