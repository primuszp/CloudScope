"""Audit X200GO YAML axes from raw I2000, IMUPOS, static return windows and paired SlamCoreV1 runs.

The subcommands only read measurement files. See Docs/StonexPclFrame.md and Docs/StonexFactoryYaml.md.
"""
import argparse
import csv
import json
from pathlib import Path
import re
import sys

import laspy
import numpy as np
from scipy.spatial import cKDTree
from scipy.spatial.transform import Rotation, Slerp

from check_stonex_map import lower_bound, vendor_points
from check_stonex_trajectory import REFERENCE, WEEK_SECONDS
from stonex_reference import REFERENCE_MOUNT

BASIS = Rotation.from_euler("xy", [180, 16.5], degrees=True)
HEAD = np.dtype([("time", "<f8"), ("xyz", "<f4", 3), ("angle", "<f4")])


def calibration(path, rotation_key="pcl2imuR"):
    text = path.read_text(encoding="utf-8-sig")

    def read(key, length):
        matches = re.findall(r"^\s*" + key + r":\s*(\[.*?\])", text, re.M)
        if len(matches) != 1:
            raise ValueError(f"Expected one {key} in {path}")
        value = np.asarray(json.loads(matches[0]), float)
        if value.shape != (length,) or not np.isfinite(value).all():
            raise ValueError(f"Invalid {key}")
        return value

    q = read(rotation_key, 4)
    if abs(q @ q - 1) > .02:
        raise ValueError(f"Non-unit {rotation_key}")
    return Rotation.from_quat(q), read("pcl2imuT", 3)


def angle(a, b):
    return np.degrees((a * b.inv()).magnitude())


def axis_fit(raw, states, acceleration=False):
    # The timestamp closes a four-sample group. Differentiate rate to suppress slow
    # drift, gravity updates and gyro bias. Do not initialize with any mounting profile.
    clock = (raw[:, 0] + 4 * 86400 + 18) % WEEK_SECONDS
    clock = np.unwrap(clock, period=WEEK_SECONDS)
    times = np.unwrap(states[:, 0], period=WEEK_SECONDS)
    times += round((clock[0] - times[0]) / WEEK_SECONDS) * WEEK_SECONDS
    if not (np.all(np.diff(times) > 0) and np.all(np.diff(clock) > 0)):
        raise ValueError("Nonmonotone IMU timestamps")
    idx = np.clip(np.searchsorted(clock, times), 1, len(clock) - 1)
    idx -= abs(clock[idx - 1] - times) < abs(clock[idx] - times)
    paired = abs(clock[idx] - times) < 2e-6
    ok = paired[:-1] & paired[1:] & (np.diff(idx) == 4) & (abs(np.diff(times) - .004) < .0002)
    consecutive = ok[:-1] & ok[1:]
    if consecutive.sum() < 200:
        raise ValueError("Insufficient synchronous four-sample IMU intervals")
    r = Rotation.from_euler("xyz", states[:, [3, 2, 1]])
    dt = np.diff(times)[:, None]
    if acceleration:
        # Independent check from the world-frame velocity columns. Consecutive
        # differences largely cancel the local gravity approximation and slow bias.
        force = np.diff(states[:, 4:7], axis=0) / dt + [0, 0, 9.81]
        observed = r[:-1].inv().apply(force)
        channels = slice(4, 7)
    else:
        observed = (r[:-1].inv() * r[1:]).as_rotvec() / dt
        channels = slice(1, 4)
    v = np.diff(observed, axis=0)[consecutive]
    j = idx[:-1][ok]
    means = np.zeros_like(observed)
    means[ok] = np.mean([raw[j + k, channels] for k in range(1, 5)], axis=0)
    u = np.diff(means, axis=0)[consecutive]
    train = np.arange(len(u)) < len(u) // 2
    keep = train.copy()
    for _ in range(5):
        if keep.sum() < 100 or np.linalg.matrix_rank(u[keep]) < 3:
            raise ValueError("Not enough independent rate changes")
        rotation, _ = Rotation.align_vectors(v[keep], u[keep])
        error = np.linalg.norm(v - rotation.apply(u), axis=1)
        keep = train & (error <= max(1e-10, 3 * np.median(error[train])))
    return rotation, u[~train], v[~train]


def axes(raw_path, state_path, yaml):
    q, _ = calibration(yaml)
    raw = np.memmap(raw_path, dtype="<f8", mode="r").reshape(-1, 7)
    states = np.fromfile(state_path, dtype="<f8").reshape(-1, 22)
    measured, u, v = axis_fit(raw, states)
    result = dict(held_out=len(u))
    for label, model in (("inverse_q_basis", q.inv() * BASIS), ("q_basis", q * BASIS),
                         ("basis_inverse_q", BASIS * q.inv()), ("basis", BASIS)):
        result[label + "_deg"] = angle(measured, model)
        result[label + "_median_rad_s"] = np.median(np.linalg.norm(v - model.apply(u), axis=1))
    measured, u, v = axis_fit(raw, states, acceleration=True)
    model = q.inv() * BASIS
    result["accel_deg"] = angle(measured, model)
    result["accel_median_m_s2"] = np.median(np.linalg.norm(v - model.apply(u), axis=1))
    return result


def read_head(path, count):
    with path.open("rb") as stream:
        if stream.read(8) != b"X200HEAD" or (path.stat().st_size - 8) % HEAD.itemsize:
            raise ValueError("Invalid head export")
    data = np.memmap(path, dtype=HEAD, mode="r", offset=8)
    selected = np.random.default_rng(42).choice(len(data), count, replace=False)
    return data[selected], data["time"][0], data["time"][-1]


def phase(head, yaml):
    """Compare two static half-windows before applying any common rigid transform."""
    data, first, last = read_head(head, 200_000)
    if not 2.95 <= last - first <= 3.05:
        raise ValueError("Expected a stationary three-second head export")
    early = data["time"] - first < 1.5
    axis = Rotation.from_euler("x", data["angle"].astype(float)[:, None])
    a, _ = calibration(yaml, "lidar2rasterR")
    spindle = Rotation.from_euler("x", 90, degrees=True) * a
    result = {}
    for angle_deg in (107.35, 107.45, 107.50, 107.55, 107.60, 107.65, 107.75):
        zero = spindle * Rotation.from_euler("z", angle_deg, degrees=True)
        xyz = axis.apply(zero.apply(data["xyz"].astype(float)))
        distances = cKDTree(xyz[early]).query(xyz[~early])[0]
        result[f"deg_{angle_deg:.2f}_mm"] = np.median(distances) * 1000
    return result


def fit_translation(normals, points, observations):
    # The nuisance rotation accounts for local attitude error in the interpolated track.
    design = np.column_stack((normals, np.cross(points, normals)))
    if np.linalg.matrix_rank(design) < 6:
        raise ValueError("Unobservable translation or rotation")
    x = np.zeros(6)
    for _ in range(10):
        w = 1 / np.sqrt(1 + ((design @ x - observations) / .019) ** 2)
        x = np.linalg.lstsq(design * w[:, None], observations * w, rcond=None)[0]
    return x


def surfaces(head, reference, yaml, anchor_shift_mm=(0., 0., 0.), factory_returns=None):
    q, t = calibration(yaml)
    rows, start, end = read_head(head, 45000)
    first = (start + 4 * 86400 + 18) % WEEK_SECONDS
    last = first + end - start
    poses = np.fromfile(reference, dtype=REFERENCE)
    if not np.all(np.diff(poses["time"]) > 0) or not poses["time"][0] <= first < last <= poses["time"][-1]:
        raise ValueError("Expected a single, time-matched GPS week")
    times = (rows["time"] - start) + first
    att = Slerp(poses["time"], Rotation.from_quat(poses["xyzw"]))(times)
    shift = np.column_stack([np.interp(times, poses["time"], v) for v in poses["xyz"].T])
    points, _ = vendor_points(reference, first - .5, last + .6, 650000, np.random.default_rng(78))
    # Freeze head/encoder geometry from the prior reference. Use the same planes for every hypothesis.
    h = Rotation.from_quat(REFERENCE_MOUNT["headAtZero"]).apply(rows["xyz"].astype(float))
    h = Rotation.from_rotvec(rows["angle"].astype(float)[:, None] * REFERENCE_MOUNT["rotorAxis"]).apply(h)
    prior = np.array(REFERENCE_MOUNT["offsetMeters"])
    anchor = prior + np.asarray(anchor_shift_mm) * .001
    dist, ix = cKDTree(points).query(att.apply(h + anchor) + shift, k=18, workers=2)
    cloud = points[ix]
    centre = cloud.mean(axis=1)
    x = cloud - centre[:, None, :]
    ev, vec = np.linalg.eigh(x.transpose(0, 2, 1) @ x / 18)
    use = ((dist[:, 0] < .16) & (dist[:, -1] < .35) & (ev[:, 1] > .0001)
           & (ev[:, 0] < .08 * ev[:, 1]) & (np.linalg.norm(h, axis=1) < 25))
    if use.sum() < 500:
        raise ValueError("Insufficient planar support")
    normals = att[use].inv().apply(vec[use, :, 0])
    model = att[use].inv().apply(centre[use] - shift[use])
    observations = np.sum(normals * (model - h[use]), axis=1)
    fit = fit_translation(normals, h[use], observations)
    result = dict(points=use.sum(), x_mm=fit[0]*1000, y_mm=fit[1]*1000, z_mm=fit[2]*1000,
                  fit_minus_yaml_mm=np.linalg.norm(fit[:3] - t)*1000, correction_deg=np.degrees(np.linalg.norm(fit[3:])))
    for name, vector in (("plus", t), ("minus", -t), ("zero", np.zeros(3)), ("q_t", q.apply(t)),
                         ("inv_q_t", q.inv().apply(t)), ("prior", prior)):
        result[name + "_median_mm"] = 1000 * np.median(abs(observations - normals @ vector))
    if factory_returns is not None:
        # Compare actual C# output on the very same returns and LAS neighbourhoods.
        from export_stonex_factory import read_scans, scan_index
        scans = list(read_scans(factory_returns, scan_index(factory_returns)))
        xyz = np.concatenate([s["xyz"] for _, _, s in scans])
        times = np.concatenate([a + s["dt"].astype(float) for a, _, s in scans])
        if len(xyz) != (head.stat().st_size - 8) // HEAD.itemsize:
            raise ValueError("The exports contain different point counts")
        selected = np.random.default_rng(42).choice(len(xyz), len(rows), replace=False)
        if np.max(abs(times[selected] - rows["time"])) > .000001:
            raise ValueError("Head and FactoryYaml firing times disagree")
        error = np.abs(np.sum(normals * (model - xyz[selected][use]), axis=1))
        result["factory_yaml_median_mm"] = 1000 * np.median(error)
        result["factory_yaml_p90_mm"] = 1000 * np.percentile(error, 90)
        result["prior_p90_mm"] = 1000 * np.percentile(abs(observations - normals @ prior), 90)
    return result


def frame(folder, index):
    binary, = folder.glob("optimised*.bin")
    las, = folder.glob("optimised*.las")
    pose = np.fromfile(binary, dtype=REFERENCE)[index]
    with laspy.open(las) as reader:
        h = reader.header
        if h.are_points_compressed or h.point_format.id != 3:
            raise ValueError("Expected one uncompressed type 3 LAS")
        records = np.memmap(las, dtype=h.point_format.dtype(), offset=h.offset_to_point_data,
                            mode="r", shape=(h.point_count,))
        start = lower_bound(records["gps_time"], pose["time"])
        end = lower_bound(records["gps_time"], pose["time"], include_equal=True)
        s = records[start:end]
        xyz = np.column_stack([s[k] for k in ("X", "Y", "Z")]) * h.scales + h.offsets
        return pose["time"], Rotation.from_quat(pose["xyzw"]).inv().apply(xyz - pose["xyz"]), s["intensity"]


def unique_runs(intensity):
    # The scanner reports one byte per intensity. Removing points changes the LAS row numbers.
    if len(intensity) < 8 or intensity.max() > 255:
        raise ValueError("Expected 8-bit intensities")
    seq = np.lib.stride_tricks.sliding_window_view(intensity.astype(np.uint8), 8).copy().view("<u8").ravel()
    keys, first, count = np.unique(seq, return_index=True, return_counts=True)
    return keys[count == 1], first[count == 1] + 4


def corresponding(a, b):
    ka, ia = unique_runs(a)
    kb, ib = unique_runs(b)
    _, i, j = np.intersect1d(ka, kb, assume_unique=True, return_indices=True)
    return ia[i], ib[j]


def rigid(x, y):
    use = np.ones(len(x), bool)
    for tolerance in (.1, .025, .01, None):
        if use.sum() < 1000:
            raise ValueError("Insufficient corresponding returns")
        p, q = x[use], y[use]
        a, b = p.mean(0), q.mean(0)
        rot, _ = Rotation.align_vectors(q - b, p - a, return_sensitivity=False)
        t = b - rot.apply(a)
        if tolerance is not None:
            use = np.linalg.norm(y - rot.apply(x) - t, axis=1) < tolerance
    return rot, t, use.sum()


def control(before, after, count=10):
    moves, turns, matches = [], [], []
    for i in range(count):
        u, x, e = frame(before, i)
        v, y, f = frame(after, i)
        if abs(u-v) > .005:
            raise ValueError("Unmatched keyframes")
        j, k = corresponding(e, f)
        rotation, delta, n = rigid(x[j], y[k])
        moves.append(delta)
        turns.append(np.degrees(rotation.magnitude()))
        matches.append(n)
    return dict(pairs=sum(matches), frames=count, median_rotation_deg=np.median(turns),
                **dict(zip(("dx_mm", "dy_mm", "dz_mm"), 1000*np.median(moves, axis=0))))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="action", required=True)
    for name, keys in [("axes", ["raw_imu", "imupos", "yaml"]),
                       ("phase", ["head", "yaml"]),
                       ("surfaces", ["head", "reference", "yaml"]),
                       ("control", ["before", "after"])]:
        cmd = commands.add_parser(name)
        for key in keys:
            cmd.add_argument(key, type=Path)
        if name == "surfaces":
            cmd.add_argument("--anchor-shift-mm", type=float, nargs=3, default=(0., 0., 0.),
                             help="Perturb only the initial neighbourhood search in pose axes")
            cmd.add_argument("--factory-returns", type=Path,
                             help="FactoryYaml X200XYZI export with the same start and duration as the head file")
    args = vars(parser.parse_args())
    fn = {"axes": axes, "surfaces": surfaces, "control": control, "phase": phase}[args.pop("action")]
    result = fn(*args.values())
    writer = csv.DictWriter(sys.stdout, fieldnames=result, lineterminator="\n")
    writer.writeheader()
    writer.writerow(result)


if __name__ == "__main__":
    main()
