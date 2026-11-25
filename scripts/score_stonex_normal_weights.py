"""Score paired LiDAR updates against short-arc raw gyro and stationary gravity."""

import argparse
from pathlib import Path

import numpy as np
from scipy.spatial.transform import Rotation, Slerp

from check_stonex_trajectory import read_estimate, read_trajectories, stationary_stops
from compare_stonex_benchmark import interpolate
from diagnose_stonex_gyro import angle, make_gyro_tracks
from diagnose_stonex_motion_tilt import classify, velocity
from stonex_normal_weights import FIELDS, GROUPS, PHASES


def columns(rows, names):
    return np.column_stack([rows[name] for name in names])


def rms(values):
    return np.sqrt(np.mean(values**2, axis=0))


def deviations(candidate, expected, axes):
    world = np.degrees((candidate * expected.inv()).as_rotvec())
    return np.einsum("nij,nj->ni", axes, world)


def stop_errors(times, rotations, stops, up):
    errors = {phase: [] for phase in rotations}
    count = 0
    for center, body_up, duration in stops:
        used = (np.abs(times[:, None] - center) < duration / 2)
        index, block = np.nonzero(used)
        if len(index):
            count += 1
            for phase, attitude in rotations.items():
                errors[phase].append(rms(angle(attitude[index].apply(body_up[block]), up)))
    if count:
        print(f"Stationary tilt RMS, equal weight per stop, {count} stops (deg): " +
              ", ".join(f"{phase} {rms(np.asarray(values)):.5f}" for phase, values in errors.items()))
    else:
        print("No verified later stationary blocks in the comparison window")


def score(args):
    timeline = read_estimate(args.trajectory)
    rows = np.genfromtxt(args.pairs, names=True, delimiter=",", encoding="utf-8-sig", ndmin=1)
    fields = ("unix_time_utc", "seconds", *GROUPS, *(f"{p}_{f}" for p in PHASES for f in FIELDS))
    if len(rows) < 2 or not set(fields).issubset(rows.dtype.names or ()):
        raise ValueError("Expected at least two paired update rows")
    times = rows["unix_time_utc"]
    match = np.searchsorted(timeline[:, 0], times - 1e-6)
    if (np.any(np.diff(times) <= 0) or np.any(match == len(timeline)) or
            np.any(np.abs(timeline[match, 0] - times) > 1e-6)):
        raise ValueError("Paired updates must match their baseline trajectory epochs")
    keep = match > 0  # No previous posterior for the first output pose.
    rows, times, match = rows[keep], times[keep], match[keep]
    if len(times) < 2:
        raise ValueError("Too few paired updates with a previous posterior")
    previous = timeline[match - 1]
    previous_rotation = Rotation.from_quat(previous[:, 4:])
    rotations, bias, positions = {}, {}, {}
    for phase in PHASES:
        values = columns(rows, (f"{phase}_{f}" for f in FIELDS))
        rotations[phase] = Rotation.from_quat(values[:, :4])
        bias[phase], positions[phase] = values[:, 4:7], values[:, 7:]

    stops = list(stationary_stops(args.stationary, timeline[:, 0]))
    if not stops:
        raise ValueError("Expected at least one verified stationary stop in the replay")
    first_times, first_up, duration = stops[0]
    at = Slerp(timeline[:, 0], Rotation.from_quat(timeline[:, 4:]))
    up = np.average(at(first_times).apply(first_up), weights=duration, axis=0)
    up /= np.linalg.norm(up)
    vehicle = read_estimate(args.vehicle)
    _, _, body_axis, support = classify(*velocity(vehicle[:, 0], vehicle[:, 1:4], vehicle[:, 4:], vehicle[:, 0], 1.))
    if body_axis is None:
        raise ValueError("Insufficient vehicle motion to measure roll and pitch")
    forward = rotations["pred"].apply(body_axis)
    forward -= (forward @ up)[:, None] * up
    forward /= np.linalg.norm(forward, axis=1)[:, None]
    axes = np.stack((forward, np.cross(up, forward), np.broadcast_to(up, forward.shape)), axis=1)

    shares = columns(rows, GROUPS)
    share_percent = 100 * shares / shares.sum(axis=1, keepdims=True)
    arcs = times - previous[:, 0]
    print(f"{len(times)} paired arcs, {rows['seconds'][0]:.3f}–{rows['seconds'][-1]:.3f} s; "
          f"median / longest arc {np.median(arcs):.3f} / {arcs.max():.3f} s; body-axis support {support:.4f}")
    print("Normal groups vertical / oblique / horizontal, median shares (%): " +
          " / ".join(f"{v:.1f}" for v in np.median(share_percent, axis=0)) +
          f"; all three occupied on {100*np.mean(np.all(shares > 0, axis=1)):.1f}% of arcs")
    gyro_times = np.array([previous[0, 0], times[-1]])
    tracks, initial_bias = make_gyro_tracks(args.imu, args.stationary, gyro_times, args.rate)
    for name, track in tracks.items():
        before, after = track(previous[:, 0] - gyro_times[0]), track(times - gyro_times[0])
        expected = previous_rotation * (before.inv() * after)
        print(f"Short-arc {name}, RMS roll / pitch / tilt / yaw (deg):")
        tilt_errors = {}
        for phase, attitude in rotations.items():
            error = deviations(attitude, expected, axes)
            roll, pitch, yaw = rms(error)
            tilt_errors[phase] = np.sum(error[:, :2]**2, axis=1)
            print(f"  {phase}: {roll:.5f} / {pitch:.5f} / {np.hypot(roll, pitch):.5f} / {yaw:.5f}")
        difference = tilt_errors["balanced"] - tilt_errors["uniform"]
        blocks = ((rows["seconds"] - rows["seconds"][0]) / 20).astype(int)
        sums = np.bincount(blocks, weights=difference)
        print(f"  Lower tilt error in {100*np.mean(difference < 0):.1f}% of arcs, "
              f"and {np.count_nonzero(sums < 0)}/{len(np.unique(blocks))} 20 s blocks")
    print("Short-arc LiDAR corrections, mean roll / pitch and RMS position (deg, deg, mm):")
    for phase in PHASES[1:]:
        change = deviations(rotations[phase], rotations["pred"], axes)
        shift = np.linalg.norm(positions[phase] - positions["pred"], axis=1)
        print(f"  {phase}: {change[:, 0].mean():+.6f} / {change[:, 1].mean():+.6f} / {1000*rms(shift):.3f}")
    print("LiDAR bias steps, RMS magnitude / signed sum along roll / pitch (mrad/s):")
    for phase in PHASES[1:]:
        step = bias[phase] - bias["pred"]
        world = rotations["pred"].apply(step)
        signed = np.einsum("nij,nj->ni", axes, world).sum(axis=0) * 1000
        print(f"  {phase}: {1000*rms(np.linalg.norm(step, axis=1)):.5f} / {signed[0]:+.4f} / {signed[1]:+.4f}")
    print("Distance to first measured gyro bias, RMS (mrad/s): " + ", ".join(
        f"{phase} {1000*rms(np.linalg.norm(value - initial_bias, axis=1)):.5f}" for phase, value in bias.items()))
    stop_errors(times, rotations, stops[1:], up)

    vendor, vendor_times, _ = read_trajectories(args.reference, args.trajectory, args.reference_minus_utc)
    common = (previous[:, 0] >= vendor_times[0]) & (times <= vendor_times[-1])
    if not common.any():
        raise ValueError("No factory overlap for local translation check")
    before, attitude = interpolate(vendor_times, vendor["xyz"], vendor["xyzw"], previous[common, 0])
    after, _ = interpolate(vendor_times, vendor["xyz"], vendor["xyzw"], times[common])
    expected = attitude.inv().apply(after - before)
    print(f"Factory local translation RMS, {common.sum()} shared arcs (mm):")
    into_body = previous_rotation[common].inv()
    for phase, value in positions.items():
        observed = into_body.apply(value[common] - previous[common, 1:4])
        print(f"  {phase}: {1000*rms(np.linalg.norm(observed - expected, axis=1)):.3f}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("pairs", "trajectory", "imu", "stationary", "vehicle", "reference"):
        parser.add_argument(name, type=Path)
    parser.add_argument("--reference-minus-utc", type=float, required=True)
    parser.add_argument("--rate", type=float, default=500.)
    args = parser.parse_args()
    if not np.isfinite(args.rate) or args.rate <= 0:
        parser.error("expected a positive gyro sample rate")
    try:
        score(args)
    except (OSError, ValueError) as error:
        parser.exit(1, f"{error}\n")
