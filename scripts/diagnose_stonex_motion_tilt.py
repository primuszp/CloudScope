"""Compare Stonex attitude drift with forward travel, reverse candidates and stops."""

import argparse
from datetime import datetime, timezone
from functools import reduce
import operator
from pathlib import Path
import re

import numpy as np

from check_stonex_trajectory import read_estimate, read_trajectories, stationary_stops
from compare_stonex_benchmark import interpolate, overlap
from diagnose_stonex_endpoint import endpoint_terms


METHODS = ("cpp", "python", "vehicle")
MOTIONS = ("forward", "reverse", "stop", "other")
UP = np.array([0., 0., 1.])
MOVING_SPEED = .35
STOP_SPEED = .15
AXIS_AGREEMENT = .90


def velocity(times, xyz, quaternions, epochs, radius):
    before = np.maximum(times[0], epochs - radius)
    after = np.minimum(times[-1], epochs + radius)
    displacement = np.column_stack([np.interp(after, times, col) - np.interp(before, times, col)
                                    for col in xyz.T])
    att = interpolate(times, xyz, quaternions, epochs)[1]
    return displacement / (after - before)[:, None], att


def classify(v, att):
    body = att.inv().apply(v)
    speed = np.linalg.norm(body, axis=1)
    fast = speed >= 1
    motion = np.full(len(v), "other", dtype="U7")
    motion[speed <= STOP_SPEED] = "stop"
    if fast.sum() < 10:
        return motion, np.full(len(v), np.nan), None, np.nan
    unit = body[fast] / speed[fast, None]
    # Fit the unsigned travel axis without weighting by speed, then orient it
    # toward the dominant direction. No scanner mounting sign is assumed.
    _, basis = np.linalg.eigh(unit.T @ unit)
    axis = basis[:, -1]
    if np.median(unit @ axis) < 0:
        axis = -axis
    support = float(np.mean((unit @ axis)**2))
    if support < .95:
        raise ValueError(f"Ambiguous vehicle travel axis, squared directional support {support:.3f}")
    signed = body @ axis
    longitudinal = (np.abs(signed) >= MOVING_SPEED) & (np.abs(signed) >= AXIS_AGREEMENT * speed)
    motion[longitudinal & (signed > 0)] = "forward"
    motion[longitudinal & (signed < 0)] = "reverse"
    return motion, signed, axis, support


def read_gnss(path):
    """Read valid, checksummed RMC epochs embedded in the Stonex .dfnav file."""
    samples = {}
    for msg in re.finditer(rb"\$[A-Z]{2}RMC,([^*\r\n]+)\*([0-9A-F]{2})", path.read_bytes()):
        if reduce(operator.xor, msg[0][1:-3], 0) != int(msg[2], 16):
            continue
        fields = msg[1].decode("ascii").split(",")
        if len(fields) < 9 or fields[1] != "A" or not (fields[6] and fields[7]):
            continue
        clock = fields[0]
        date = datetime.strptime(fields[8] + clock[:6], "%d%m%y%H%M%S").replace(tzinfo=timezone.utc)
        utc = date.timestamp() + float(clock[6:] or 0)
        samples[utc] = float(fields[6]) * 1852 / 3600, float(fields[7])
    if not samples:
        raise ValueError(f"No usable RMC epochs in {path}")
    result = np.asarray([(utc, *samples[utc]) for utc in sorted(samples)])
    if not np.isfinite(result).all() or np.any(result[:, 1] < 0):
        raise ValueError(f"Invalid RMC speed or course in {path}")
    return result


def check_gnss(gps, times, xyz, q, radius):
    data = gps[(gps[:, 0] >= times[0] + radius) & (gps[:, 0] <= times[-1] - radius)]
    if len(data) == 0:
        raise ValueError("No GNSS epochs overlap the pose interval")
    v, att = velocity(times, xyz, q, data[:, 0], radius)
    _, _, axis, _ = classify(v, att)
    if axis is None:
        print(f"GNSS {len(data)} epochs, speed above {MOVING_SPEED} m/s: {(data[:, 1] >= MOVING_SPEED).sum()}")
        return
    fast = (np.linalg.norm(v[:, :2], axis=1) >= 1) & (data[:, 1] >= 1)
    if fast.sum() < 10:
        raise ValueError("Too few moving GNSS epochs to align courses")
    course = np.pi / 2 - np.radians(data[:, 2])
    local = np.arctan2(v[:, 1], v[:, 0])
    alignment = np.angle(np.mean(np.exp(1j * (local[fast] - course[fast]))))
    delta = np.angle(np.exp(1j * (local - course - alignment)))
    forward = att.apply(np.broadcast_to(axis, v.shape))
    ahead = np.arctan2(forward[:, 1], forward[:, 0])
    moving = data[:, 1] >= MOVING_SPEED
    opposite = np.cos(course + alignment - ahead) <= -AXIS_AGREEMENT
    error = np.percentile(np.abs(np.degrees(delta[fast])), [50, 95])
    print(f"GNSS {len(data)} epochs, {moving.sum()} moving, {(moving & opposite).sum()} opposite, "
          f"course residual median/p95 {error[0]:.2f}/{error[1]:.2f} deg")


def tilt_degrees(actual, reference):
    up = (reference[0] * actual[0].inv() * actual * reference.inv()).apply(UP)
    return np.degrees(np.arctan2(np.linalg.norm(up[:, :2], axis=1), up[:, 2]))


def runs(mask):
    indices = np.flatnonzero(mask)
    return (run for run in np.split(indices, np.flatnonzero(np.diff(indices) != 1) + 1) if len(run))


def report_tilt(name, times, tilt, cumulative_z, motions, stops):
    print(f"{name}: final tilt {tilt[-1]:.3f} deg, peak {tilt.max():.3f} at {times[tilt.argmax()]:.2f} s")
    for threshold in (.5, 1., 2., 3., 5.):
        start = next((r[0] for r in runs(tilt >= threshold) if times[r[-1]] - times[r[0]] >= 5), None)
        if start is not None:
            print(f"  {threshold:g} deg for >=5 s starting at {times[start]:.2f} s")
    # Fixed windows avoid counting the same event repeatedly. Report the
    # share of time spent in forward motion, independently of the tilt error.
    edges = np.searchsorted(times, np.arange(times[0], times[-1], 10))
    first = edges[:-1]
    last = edges[1:]
    dt = np.diff(times)
    for i in np.argsort(tilt[last] - tilt[first])[-3:][::-1]:
        a, b = first[i], last[i]
        forward = dt[a:b][motions[a:b] == "forward"].sum() / (times[b] - times[a])
        print(f"  {times[a]:.2f} to {times[b]:.2f} s: tilt {tilt[a]:.3f} -> {tilt[b]:.3f} deg, "
              f"{forward:.0%} forward")
    contributions = [np.diff(cumulative_z)[motions == key].sum() for key in MOTIONS]
    print("  Orientation Z (m) " + " ".join(f"{key}={value:+.3f}" for key, value in zip(MOTIONS, contributions)))
    if stops:
        changes = [(np.interp(b, times, tilt) - np.interp(a, times, tilt), a, b) for a, b in stops]
        change, a, b = max(changes, key=lambda row: abs(row[0]))
        print(f"  Largest tilt change over an IMU stop: {change:+.3f} deg at {a:.2f} to {b:.2f} s")


def diagnose(args):
    ref, rt, cpp = read_trajectories(args.reference, args.cpp, args.reference_minus_utc)
    py, vehicle = read_estimate(args.python), read_estimate(args.vehicle)
    origin = vehicle[0, 0]
    times = overlap(py[:, 0], rt, cpp[:, 0], vehicle[:, 0])
    midpoints = (times[:-1] + times[1:]) / 2
    reference_xyz, reference_q = interpolate(rt, ref["xyz"], ref["xyzw"], times)
    rv, ra = velocity(rt, ref["xyz"], ref["xyzw"], midpoints, args.radius)
    vv, va = velocity(vehicle[:, 0], vehicle[:, 1:4], vehicle[:, 4:], midpoints, args.radius)
    motions, signed, _, support = classify(rv, ra)
    vm, vsigned, _, vsupport = classify(vv, va)
    print(f"{len(times)} common poses, {times[-1]-times[0]:.2f} s, centered {2*args.radius:g} s motion window")
    dt = np.diff(times)
    for name, labels, strength in (("reference", motions, support), ("VehicleTurn", vm, vsupport)):
        print(f"{name} axis support {strength:.5f}, " +
              ", ".join(f"{key} {dt[labels==key].sum():.2f} s" for key in MOTIONS))
        for group in runs(labels == "reverse"):
            print(f"  reverse candidate {times[group[0]]-origin:.2f} to {times[group[-1]+1]-origin:.2f} s")

    stops = [(max(times[0], t[0] - w[0]/2) - origin, min(times[-1], t[-1] + w[-1]/2) - origin)
             for t, _, w in stationary_stops(args.stationary_imu, times)]
    print(f"{len(stops)} accepted IMU stops covering {sum(end-start for start,end in stops):.2f} s")
    if args.gnss:
        gps = read_gnss(args.gnss)
        for name, data in (("reference", (rt, ref["xyz"], ref["xyzw"])),
                           ("VehicleTurn", (vehicle[:, 0], vehicle[:, 1:4], vehicle[:, 4:]))):
            print(f"{name}:", end=" ")
            check_gnss(gps, *data, args.radius)

    fields = ["start_s", "end_s", "reference_motion", "reference_signed_m_s", "vehicle_signed_m_s"]
    columns = [times[:-1]-origin, times[1:]-origin, motions, signed, vsigned]
    formats = ["%.6f", "%.6f", "%s", "%.6f", "%.6f"]
    for name, estimate in zip(METHODS, (cpp, py, vehicle)):
        xyz, att = interpolate(estimate[:, 0], estimate[:, 1:4], estimate[:, 4:], times)
        z, _ = endpoint_terms(xyz, att, reference_xyz, reference_q)
        z = np.r_[0., z[:, 2]]
        tilt = tilt_degrees(att, reference_q)
        report_tilt(name, times-origin, tilt, z, motions, stops)
        fields.extend((f"{name}_tilt_deg", f"{name}_orientation_z_m"))
        columns.extend((tilt[1:], z[1:]))
        formats.extend(("%.6f", "%.6f"))

    if args.output:
        with args.output.open("x", encoding="utf-8", newline="") as stream:
            np.savetxt(stream, np.column_stack([c.astype(object) for c in columns]), fmt=formats,
                       delimiter=",", header=",".join(fields), comments="")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("reference", "cpp", "python", "vehicle", "stationary_imu"):
        parser.add_argument(name, type=Path)
    parser.add_argument("--reference-minus-utc", type=float, required=True)
    parser.add_argument("--gnss", type=Path)
    parser.add_argument("--radius", type=float, default=1., help="half width of the velocity window in seconds")
    parser.add_argument("--output", type=Path, help="new CSV with per-interval motion and attitude")
    args = parser.parse_args()
    if not np.isfinite(args.radius) or args.radius <= 0:
        parser.error("expected a positive velocity-window radius")
    try:
        diagnose(args)
    except (OSError, ValueError) as error:
        parser.exit(1, f"{error}\n")
