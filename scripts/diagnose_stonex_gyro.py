"""Compare short-arc LiDAR attitude with raw gyro and gravity measured at stops."""

import argparse
from functools import reduce
from operator import xor
from pathlib import Path
import re

import numpy as np
from scipy.spatial.transform import Rotation, Slerp

from check_stonex_trajectory import read_estimate, read_trajectories, stationary_stops
from compare_stonex_benchmark import interpolate, overlap
from diagnose_stonex_motion_tilt import read_gnss


UP = np.array([0., 0., 1.])
BIAS_COLUMNS = ("body_wx_rad_s", "body_wy_rad_s", "body_wz_rad_s")


def angle(first, second):
    return np.degrees(np.arctan2(np.linalg.norm(np.cross(first, second), axis=-1),
                                 np.sum(first * second, axis=-1)))


def rotation_prefix(quaternions):
    """Ordered prefix products, with a vectorized recursion over pairs."""
    if len(quaternions) <= 1:
        return quaternions
    paired = len(quaternions) // 2
    even = Rotation.from_quat(quaternions[:2*paired:2])
    odd = Rotation.from_quat(quaternions[1::2])
    odd_prefixes = rotation_prefix((even * odd).as_quat())
    result = np.empty_like(quaternions)
    result[0] = quaternions[0]
    result[1::2] = odd_prefixes
    if len(quaternions) > 2:
        result[2::2] = (Rotation.from_quat(odd_prefixes[:len(result[2::2])]) *
                        Rotation.from_quat(quaternions[2::2])).as_quat()
    return result


def integrate(times, rates):
    increments = Rotation.from_rotvec((rates[:-1] + rates[1:]) * (.5 * np.diff(times))[:, None]).as_quat()
    return Slerp(times, Rotation.from_quat(np.vstack((Rotation.identity().as_quat(), rotation_prefix(increments)))))


def read_raw_gyro(imu_file, times):
    if not imu_file.stat().st_size or imu_file.stat().st_size % (7 * 8):
        raise ValueError("Expected a complete X200GO IMU export")
    data = np.memmap(imu_file, dtype="<f8", mode="r").reshape(-1, 7)
    utc = data[:, 0]
    if times[0] < utc[0] or times[-1] > utc[-1] or np.any(np.diff(utc) <= 0):
        raise ValueError("Invalid IMU time coverage or order")
    lo, hi = np.searchsorted(utc, [times[0], times[-1]])
    largest_gap = np.diff(utc[max(0, lo-1):hi+1]).max()
    print(f"Raw IMU largest sample gap in common interval: {1000*largest_gap:.2f} ms")
    if largest_gap > .02:
        raise ValueError("More than 20 ms between raw IMU samples in common interval")
    return data


def stop_bias_knots(stationary_file):
    samples = np.genfromtxt(stationary_file, names=True, delimiter=",", encoding="utf-8-sig", ndmin=1)
    if not all(c in (samples.dtype.names or ()) for c in BIAS_COLUMNS):
        raise ValueError("Expected gyro bias observations in stationary_imu.csv")
    start, end = samples["start_unix_time_utc"], samples["end_unix_time_utc"]
    if not len(start):
        raise ValueError("No stationary IMU observations")
    first_gap = np.flatnonzero(np.diff(start) - (end-start)[:-1] > .0001)
    groups = np.split(np.arange(len(samples)), first_gap+1)
    mid = (start + end) / 2
    bias = np.column_stack([samples[name] for name in BIAS_COLUMNS])
    if not np.isfinite(bias).all():
        raise ValueError("Invalid stationary gyro bias")
    knots = np.array([np.median(mid[g]) for g in groups])
    bias = np.array([np.median(bias[g], axis=0) for g in groups])
    print("Initial measured bias (rad/s) " + " ".join(f"{v:+.6f}" for v in bias[0]))
    print("Stop bias peak-to-peak (rad/s) " + " ".join(f"{v:.6f}" for v in np.ptp(bias, axis=0)))
    return knots, bias


def make_gyro_tracks(imu_file, stationary_file, times, rate):
    data = read_raw_gyro(imu_file, times)
    utc = data[:, 0]
    knots, bias = stop_bias_knots(stationary_file)
    origin = times[0]
    grid = np.linspace(0, times[-1]-origin, 1 + int(np.ceil((times[-1]-origin)*rate)))
    rates = np.column_stack([np.interp(grid, utc-origin, col) for col in data[:, 1:4].T])
    if not np.isfinite(rates).all():
        raise ValueError("Invalid raw angular rate")
    interpolated = np.column_stack([np.interp(grid, knots-origin, col) for col in bias.T])
    tracks = {"gyro_initial": integrate(grid, rates-bias[0]), "gyro_stops": integrate(grid, rates-interpolated)}
    return tracks, bias[0]


def gravity_residuals(tracks, stops, times):
    # Measure vertical in each stop independently, then compare changes across
    # pairs of neighboring stops. This avoids a fitted map orientation.
    if len(stops) < 2:
        return
    centers = np.array([np.average(t, weights=dt) for t, _, dt in stops])
    for name, attitude in tracks.items():
        observed = []
        for center, (t, up, dt) in zip(centers, stops):
            at_stop = attitude(np.clip(t, times[0], times[-1]))
            in_center = (attitude(center).inv() * at_stop).apply(up)
            observed.append(np.average(in_center, axis=0, weights=dt))
        observed = np.asarray(observed)
        poses = attitude(centers)
        predicted = (poses[1:].inv() * poses[:-1]).apply(observed[:-1])
        residual = angle(predicted, observed[1:])
        largest = residual.argmax()
        print(f"  {name}: median / RMS / max {np.median(residual):.3f} / {np.sqrt(np.mean(residual**2)):.3f} / "
              f"{residual[largest]:.3f} deg; max pair {centers[largest]:.2f} to {centers[largest+1]:.2f} s")


def local_attitude_comparison(tracks, start, end):
    poses = {name: track([start, end]) for name, track in tracks.items()}
    expected = poses["reference"]
    up = {name: (expected[0] * q[0].inv() * q[1]).inv().apply(UP) for name, q in poses.items()}
    return {name: (angle(direction, up["reference"]), angle(direction, up["gyro_stops"]))
            for name, direction in up.items()}


def split_vertical(times, estimate, reference, ref_time, start, end):
    _, original_q = interpolate(estimate[:, 0], estimate[:, 1:4], estimate[:, 4:], times[:1])
    _, ref_q0 = interpolate(ref_time, reference["xyz"], reference["xyzw"], times[:1])
    align = ref_q0[0] * original_q[0].inv()
    t = np.r_[start, times[(times > start) & (times < end)], end]
    xyz, q = interpolate(estimate[:, 0], estimate[:, 1:4], estimate[:, 4:], t)
    _, rq = interpolate(ref_time, reference["xyz"], reference["xyzw"], t)
    body = q[:-1].inv().apply(np.diff(xyz, axis=0))
    with_reference = rq[:-1].apply(body)
    original = align.apply(np.diff(xyz, axis=0))
    carried_rotation = align * q[0] * rq[0].inv()
    carried = carried_rotation.apply(with_reference)
    return float((carried-with_reference)[:, 2].sum()), float((original-carried)[:, 2].sum())


def gnss_heights(path):
    rmc = read_gnss(path)
    utc_by_clock = {round(t % 86400, 3): t for t in rmc[:, 0]}
    if len(utc_by_clock) != len(rmc):
        raise ValueError("Ambiguous GNSS day for GGA times")
    heights = {}
    invalid = 0
    for msg in re.finditer(rb"\$[A-Z]{2}GGA,([^*\r\n]+)\*([0-9A-F]{2})", path.read_bytes()):
        if reduce(xor, msg[0][1:-3], 0) != int(msg[2], 16):
            continue
        fields = msg[1].decode("ascii", errors="replace").split(",")
        if len(fields) < 12 or fields[9] != "M" or fields[11] != "M":
            continue
        try:
            clock = fields[0]
            seconds = round(int(clock[:2])*3600 + int(clock[2:4])*60 + float(clock[4:]), 3)
            quality = int(fields[5])
            height = float(fields[8]) + float(fields[10])
        except ValueError:
            invalid += 1
            continue
        if seconds in utc_by_clock and quality > 0 and np.isfinite(height):
            heights[utc_by_clock[seconds]] = height, quality
    if not heights:
        raise ValueError("No matched GNSS heights")
    print(f"GGA records with malformed numeric fields skipped: {invalid}")
    return np.array([(t, *heights[t]) for t in sorted(heights)])


def height_tracks(gps, sources, tracks, stops, times, origin):
    if not stops:
        raise ValueError("A stationary gravity anchor is required for height comparison")
    gps = gps[(gps[:, 0] >= times[0]) & (gps[:, 0] <= times[-1])]
    if not len(gps):
        raise ValueError("No GNSS heights within the common trajectory coverage")
    t = gps[:, 0] - origin
    quality, count = np.unique(gps[:, 2].astype(int), return_counts=True)
    print("Common GGA height samples by fix quality " + " ".join(f"{a}={b}" for a, b in zip(quality, count)))
    heights = {"gnss": gps[:, 1]}
    for name, (source_time, xyz) in sources.items():
        point = np.column_stack([np.interp(t, source_time-origin, col) for col in xyz.T])
        anchors = [np.average(tracks[name](s).apply(up), axis=0, weights=w) for s, up, w in stops[:3]]
        for label, up in (("first", anchors[0]), ("first3", np.mean(anchors, axis=0))):
            heights[f"{name}_{label}"] = point @ (up/np.linalg.norm(up))
    return t, heights


def tilt_vector(actual, reference):
    up = (actual * reference.inv()).apply(UP)
    axis = np.cross(UP, up)[:, :2]
    length = np.linalg.norm(axis, axis=1)
    degrees = np.degrees(np.arctan2(length, up[:, 2]))
    return axis * np.divide(degrees, length, out=np.zeros_like(length), where=length > 0)[:, None]


def trace_budget(path, tracks, times, origin, windows, initial_bias):
    trace = np.genfromtxt(path, names=True, delimiter=",", encoding="utf-8-sig", ndmin=1)
    trace = trace[(trace["unix_time_utc"] >= times[0]) & (trace["unix_time_utc"] <= times[-1])]
    t = trace["unix_time_utc"] - origin
    if len(t) < 2 or np.any(np.diff(t) <= 0):
        raise ValueError("Insufficient or unordered update trace epochs")

    def rotations(phase):
        return Rotation.from_quat(np.column_stack([trace[f"{phase}_q{axis}"] for axis in "xyzw"]))

    pred, post = rotations("pred"), rotations("post")
    error = np.degrees((tracks["python"](t).inv() * post).magnitude()).max()
    if error > .005:
        raise ValueError(f"Update trace differs from the Python replay by up to {error:.3f} deg")
    ref = tracks["reference"](t)
    align = ref[0] * post[0].inv()
    estimated = tilt_vector(align * post, ref)
    predicted = tilt_vector(align * pred, ref)
    lidar = estimated[1:] - predicted[1:]
    propagation = predicted[1:] - estimated[:-1]
    controls = {}
    prediction_bias = np.column_stack([trace[f"pred_bg_{axis}"] for axis in "xyz"])
    half_bias = Rotation.from_rotvec(-.5 * np.diff(t)[:, None] * (prediction_bias[1:] - initial_bias))
    for name in ("gyro_initial", "gyro_stops"):
        gyro = tracks[name](t)
        delta = gyro[:-1].inv() * gyro[1:]
        from_raw = tilt_vector(align * post[:-1] * delta, ref[1:])
        controls[name] = from_raw - estimated[:-1]
        if name == "gyro_initial":
            # Apply the logged bias difference symmetrically over one scan.
            with_logged_bias = tilt_vector(align * post[:-1] * half_bias * delta * half_bias, ref[1:])
            bias_effect = with_logged_bias - from_raw

    print(f"Update trace matched {len(t)} poses, largest posterior mismatch {error:.6f} deg")
    spans = [(t[0], t[-1]), *windows]
    for start, end in spans:
        pick = (t[:-1] >= start) & (t[1:] <= end)
        if not pick.any():
            continue
        net = (lidar[pick] + propagation[pick]).sum(axis=0)
        magnitude = np.linalg.norm(net)
        direction = net/magnitude if magnitude else np.zeros(2)
        lio = lidar[pick].sum(axis=0) @ direction
        prop = propagation[pick].sum(axis=0) @ direction
        print(f"  {start:.2f} to {end:.2f} s, tilt change along its net direction: "
              f"{magnitude:.3f} = {prop:+.3f} propagation + {lio:+.3f} LiDAR update deg")
        for name, increments in controls.items():
            measured = increments[pick].sum(axis=0) @ direction
            print(f"    {name}: propagation = {measured:+.3f} raw gyro + {prop-measured:+.3f} relative to raw deg")
        from_bias = bias_effect[pick].sum(axis=0) @ direction
        other = prop - controls["gyro_initial"][pick].sum(axis=0) @ direction - from_bias
        print(f"    Difference from initial-bias gyro: {from_bias:+.3f} logged bias + {other:+.3f} remainder deg")
        states = trace[1:][pick]
        bias = np.column_stack([states[f"post_bg_{k}"] for k in "xyz"])
        gravity = np.column_stack([states[f"post_gravity_{k}"] for k in "xyz"])
        print("    Posterior gyro bias median (rad/s) " + " ".join(f"{v:+.6f}" for v in np.median(bias, axis=0)))
        print(f"    Gravity state change {angle(gravity[0],gravity[-1]):.3f} deg, "
              f"median matches {np.median(states['matches']):.0f}, "
              f"median angular information ratio {np.nanmedian(states['rotation_info_ratio']):.4f}")


def diagnose(args):
    reference, rt, cpp = read_trajectories(args.reference, args.cpp, args.reference_minus_utc)
    py, vehicle = read_estimate(args.python), read_estimate(args.vehicle)
    origin = vehicle[0, 0]
    times = overlap(py[:, 0], rt, cpp[:, 0], vehicle[:, 0])
    source = {"reference": (rt, reference["xyzw"]), "cpp": (cpp[:, 0], cpp[:, 4:]),
              "python": (py[:, 0], py[:, 4:]), "vehicle": (vehicle[:, 0], vehicle[:, 4:])}
    tracks = {name: Slerp(t-origin, Rotation.from_quat(q)) for name, (t, q) in source.items()}
    gyro, initial_bias = make_gyro_tracks(args.imu, args.stationary_imu, times, args.rate)
    tracks.update({name: (lambda t, track=track: track(np.asarray(t)-(times[0]-origin)))
                   for name, track in gyro.items()})
    stops = [(t-origin, up, w) for t, up, w in stationary_stops(args.stationary_imu, times)]
    print(f"Gravity agreement on {max(0,len(stops)-1)} consecutive stop pairs")
    gravity_residuals(tracks, stops, times-origin)
    if args.gnss:
        positions = {"reference": (rt, reference["xyz"]), "cpp": (cpp[:, 0], cpp[:, 1:4]),
                     "python": (py[:, 0], py[:, 1:4]), "vehicle": (vehicle[:, 0], vehicle[:, 1:4])}
        gps_t, heights = height_tracks(gnss_heights(args.gnss), positions, tracks, stops, times, origin)
    if args.updates:
        trace_budget(args.updates, tracks, times, origin, args.window or [], initial_bias)

    for start, end in args.window or [(times[0]-origin, times[-1]-origin)]:
        if not (times[0]-origin <= start < end <= times[-1]-origin):
            raise ValueError(f"Window {start:g} to {end:g} s lies outside the shared pose coverage")
        print(f"{start:g} to {end:g} s, local tilt vs reference / vs stop-bias gyro (deg)")
        for name, (ref_error, gyro_error) in local_attitude_comparison(tracks, start, end).items():
            print(f"  {name}: {ref_error:.3f} / {gyro_error:.3f}")
        carried, added = split_vertical(times, cpp, reference, rt, start+origin, end+origin)
        print(f"  C++ orientation Z: {carried+added:+.3f} m = {carried:+.3f} carried + {added:+.3f} change within window")
        if args.gnss:
            a, b = np.abs(gps_t-start) <= 5, np.abs(gps_t-end) <= 5
            if min(a.sum(), b.sum()) >= 3:
                print(f"  Height change (m), GNSS and gravity-aligned trajectories, {a.sum()}/{b.sum()} samples: " +
                      " ".join(f"{name}={np.median(z[b])-np.median(z[a]):+.2f}" for name, z in heights.items()))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("reference", "cpp", "python", "vehicle", "stationary_imu", "imu"):
        parser.add_argument(name, type=Path)
    parser.add_argument("--reference-minus-utc", type=float, required=True)
    parser.add_argument("--window", type=float, nargs=2, action="append", metavar=("START", "END"),
                        help="local attitude comparison in seconds from the first VehicleTurn pose")
    parser.add_argument("--rate", type=float, default=200., help="rate of resampling the raw gyro in Hz")
    parser.add_argument("--gnss", type=Path, help="compare height changes with matching raw GGA fixes")
    parser.add_argument("--updates", type=Path, help="optional update trace from the same FAST_LIO_PY replay")
    args = parser.parse_args()
    if not np.isfinite(args.rate) or not 10 <= args.rate <= 1000:
        parser.error("expected a gyro integration rate from 10 to 1000 Hz")
    try:
        diagnose(args)
    except (OSError, ValueError) as error:
        parser.exit(1, f"{error}\n")
