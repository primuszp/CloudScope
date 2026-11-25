"""Test the gyro-bias hypothesis for the GOpost IMUPOS.bin auxiliary columns."""

import argparse
from pathlib import Path

import numpy as np
from scipy.spatial.transform import Rotation, Slerp

from benchmark_stonex_fast_lio import BIAS_SERIES_HEADER
from check_stonex_trajectory import read_trajectories, stationary_stops
from diagnose_stonex_gyro import BIAS_COLUMNS, gravity_residuals, integrate


def read_factory_state(path, hf):
    if not path.stat().st_size or path.stat().st_size % (22 * 8):
        raise ValueError("Expected complete 176-byte IMUPOS records")
    records = np.memmap(path, dtype="<f8", mode="r").reshape(-1, 22)
    text = np.loadtxt(hf, ndmin=2)
    if (len(records) < 2 or text.shape != (len(records), 12) or not np.isfinite(records).all() or not np.isfinite(text).all()
            or not np.all(np.diff(records[:, 0]) > 0)
            or not np.array_equal(records[:, 0], text[:, 1])):
        raise ValueError("IMUPOS sample timestamps do not match HF_odometry.txt")
    attitude = Rotation.from_euler("xyz", records[:, [3, 2, 1]])
    other = Rotation.from_quat(text[:, [9, 10, 11, 8]])
    if np.max(np.abs(records[:, 7:10] - text[:, 2:5])) > .000501 or (
            np.max((attitude.inv() * other).magnitude()) > 1e-6):
        raise ValueError("IMUPOS poses do not match the high-frequency odometry")
    return records, attitude


def initial_stop_bias(path):
    rows = np.genfromtxt(path, names=True, delimiter=",", encoding="utf-8-sig", ndmin=1)
    if not all(c in (rows.dtype.names or ()) for c in (*BIAS_COLUMNS, "start_unix_time_utc", "end_unix_time_utc")):
        raise ValueError("Expected stationary_imu.csv with gyro bias data")
    gaps = np.flatnonzero(rows["start_unix_time_utc"][1:] - rows["end_unix_time_utc"][:-1] > .0001)
    rows = rows[:gaps[0]+1] if len(gaps) else rows
    values = np.column_stack([rows[c] for c in BIAS_COLUMNS])
    if not len(values) or not np.isfinite(values).all():
        raise ValueError("Missing initial stationary gyro bias")
    return np.median(values, axis=0)


def compare_arcs(label, starts, ends, factory, tracks, moving):
    duration = ends - starts
    expected = factory(starts).inv() * factory(ends)
    fourths = np.linspace(starts[0], ends[-1], 5)
    tests = [("all", moving)] + [(f"quarter_{i+1}", moving & (starts >= a) & (starts < b))
                                  for i, (a, b) in enumerate(zip(fourths[:-1], fourths[1:]))]
    for name, at in tracks.items():
        delta = (expected.inv() * at(starts).inv() * at(ends)).as_rotvec()
        rate = delta / duration[:, None]
        for key, use in tests:
            if not use.any():
                continue
            rms = np.sqrt(np.mean(np.sum(rate[use]**2, axis=1)))
            median = np.median(np.abs(rate[use]), axis=0)
            print(f"{label},{key},{name},{use.sum()},{rms:.9f}," + ",".join(f"{v:.9f}" for v in median))


def diagnose(args):
    records, attitude = read_factory_state(args.imupos, args.hf)
    ref, ref_utc, _ = read_trajectories(args.vendor, args.estimate, args.reference_minus_utc)
    origin = records[0, 0] + (ref_utc[0] - ref["time"][0])
    local_time = records[:, 0] - records[0, 0]
    candidate = records[:, 10:13]
    fixed = np.median(candidate, axis=0)
    stationary = initial_stop_bias(args.stationary_imu)

    if not args.imu.stat().st_size or args.imu.stat().st_size % (7 * 8):
        raise ValueError("Expected a complete exported Stonex IMU recording")
    raw = np.memmap(args.imu, dtype="<f8", mode="r").reshape(-1, 7)
    clock = raw[:, 0] - origin
    if clock[0] > 0 or clock[-1] < local_time[-1] or np.any(np.diff(clock) <= 0):
        raise ValueError("Raw IMU does not cover the factory timeline in strict clock order")
    start, end = np.searchsorted(clock, [0, local_time[-1]])
    if np.diff(clock[max(0, start-1):end+1]).max() > .02:
        raise ValueError("More than 20 ms between raw IMU samples in the factory timeline")
    grid = np.linspace(0, local_time[-1], int(np.ceil(local_time[-1] * 500)) + 1)
    rate = np.column_stack([np.interp(grid, clock, axis) for axis in raw[:, 1:4].T])
    time_varying = np.column_stack([np.interp(grid, local_time, axis) for axis in candidate.T])
    shifted_time = (grid + 60) % local_time[-1]
    shifted = np.column_stack([np.interp(shifted_time, local_time, axis) for axis in candidate.T])
    if not np.isfinite(rate).all():
        raise ValueError("Nonfinite measured gyro rate")
    tracks = {name: integrate(grid, rate - correction) for name, correction in (
        ("raw", 0.), ("initial_stop", stationary), ("imupos_median", fixed), ("imupos_series", time_varying),
        ("imupos_shifted_60s", shifted), ("imupos_opposite_sign", -time_varying))}
    factory = Slerp(local_time, attitude)
    speed = np.linalg.norm(rate, axis=1)
    integral = np.r_[0., np.cumsum(.5 * (speed[1:] + speed[:-1]) * np.diff(grid))]
    print(f"Verified {len(records)} factory states over {local_time[-1]:.3f} s")
    print("IMUPOS candidate median (rad/s): " + " ".join(f"{x:.12f}" for x in fixed))
    print("window,subset,correction,intervals,rms_rate_rad_s,median_abs_x,median_abs_y,median_abs_z")
    for seconds in (.1, 1., 5.):
        edges = np.arange(0, local_time[-1], seconds)
        starts, ends = edges[:-1], edges[1:]
        # Identical moving selection for every correction. The short arc itself
        # can cancel turns, so select on mean speed of rotation across samples.
        moving = np.diff(np.interp(edges, grid, integral)) / (ends-starts) >= .025
        compare_arcs(f"{seconds:g}s", starts, ends, factory, tracks, moving)

    stops = [(t-origin, up, w) for t, up, w in stationary_stops(args.stationary_imu, [origin, origin+local_time[-1]])]
    print(f"Gravity agreement on {max(0, len(stops)-1)} consecutive stop pairs")
    gravity_residuals({"factory": factory, **tracks}, stops, local_time)
    if args.export_candidate_bias:
        with args.export_candidate_bias.open("x", encoding="utf-8", newline="") as stream:
            np.savetxt(stream, np.column_stack((origin + local_time, candidate)), delimiter=",",
                       header=BIAS_SERIES_HEADER, comments="", fmt="%.17g")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("imupos", "hf", "vendor", "estimate", "imu", "stationary_imu"):
        parser.add_argument(name, type=Path)
    parser.add_argument("--reference-minus-utc", type=float, required=True)
    parser.add_argument("--export-candidate-bias", type=Path)
    try:
        diagnose(parser.parse_args())
    except (OSError, ValueError) as error:
        parser.exit(1, f"{error}\n")
