"""Split the local endpoint change of a paired plain / tilt-corrected overlap replay.

The local factory comparison aligns both replays at the last pre-update pose, so
the comparison frame inherits the estimator's attitude before the correction.
This script separates the paired endpoint difference into

* the same estimated body-frame motion projected with a different attitude,
* the change of the body-frame steps estimated by LiDAR,

reports both in horizontal and vertical components of the factory map, and
checks the factory attitude itself against every verified accelerometer stop.
"""

import argparse
from pathlib import Path

import numpy as np
from scipy.optimize import least_squares
from scipy.spatial.transform import Rotation, Slerp

from check_stonex_trajectory import read_estimate, read_trajectories
from compare_stonex_benchmark import interpolate, overlap
from diagnose_stonex_endpoint import endpoint_terms
from diagnose_stonex_gyro import angle, gnss_heights
from score_stonex_stationary_update import Q_FIELDS, read_update, vector
from stonex_stationary_update import unit, verified_blocks


def split(vectors):
    """Horizontal norm and signed vertical part in factory map axes."""
    vectors = np.atleast_2d(vectors)
    return np.linalg.norm(vectors[:, :2], axis=1), vectors[:, 2]


def describe(label, value):
    horizontal, vertical = split(value)
    print(f"  {label}: |3D| {np.linalg.norm(value):.3f}, horizontal {horizontal[0]:.3f}, vertical {vertical[0]:+.3f} m")


def pair_terms(world_from_local, plain, gravity):
    """Exact pair split of the endpoint difference, in both orders."""
    (_, qp), (_, qg) = plain, gravity
    rp, rg = (world_from_local * q[:-1] for q in (qp, qg))
    bp, bg = (q[:-1].inv().apply(np.diff(xyz, axis=0)) for xyz, q in (plain, gravity))
    projection_on_gravity = (rg.apply(bg) - rp.apply(bg)).sum(axis=0)
    steps_on_plain = (rp.apply(bg) - rp.apply(bp)).sum(axis=0)
    projection_on_plain = (rg.apply(bp) - rp.apply(bp)).sum(axis=0)
    steps_on_gravity = (rg.apply(bg) - rg.apply(bp)).sum(axis=0)
    return (projection_on_gravity, steps_on_plain), (projection_on_plain, steps_on_gravity), bp, bg


def stop_centres(blocks):
    """Merge touching verified blocks into stops and average their body up vectors."""
    groups = np.split(np.arange(len(blocks)), np.flatnonzero(blocks[1:, 0] - blocks[:-1, 1] > 1e-4) + 1)
    stops = []
    for group in groups:
        rows = blocks[group]
        weights = rows[:, 1] - rows[:, 0]
        up = unit((unit(rows[:, 2:5]) * weights[:, None]).sum(axis=0))
        stops.append((rows[0, 0], rows[-1, 1], *up))
    return np.array(stops)


def fit_mounting(attitudes, body_up, world_up):
    """Constant body rotation that best levels every stop; returns it and per-stop tilt."""
    def residual(rotvec):
        mount = Rotation.from_rotvec(rotvec)
        return np.cross((attitudes * mount).apply(body_up), world_up).ravel()

    mount = Rotation.from_rotvec(least_squares(residual, np.zeros(3)).x)
    return mount, angle((attitudes * mount).apply(body_up), world_up)


def run(args):
    plain_dir, gravity_dir = args.overlap
    update = read_update(gravity_dir / "stationary-update.csv")[0]
    event = float(update["unix_time_utc"])
    hold_start, hold_end = float(update["holdout_start_utc"]), float(update["holdout_end_utc"])
    up = unit(vector(update, ("up_x", "up_y", "up_z")))
    plain, gravity = (read_estimate(path / "trajectory.csv") for path in (plain_dir, gravity_dir))
    if not np.allclose(plain[plain[:, 0] < event - 1e-6], gravity[gravity[:, 0] < event - 1e-6], rtol=0, atol=1e-8):
        raise ValueError("The paired replays must agree before the update")
    reference, rt, _ = read_trajectories(args.reference, plain_dir / "trajectory.csv", args.reference_minus_utc)
    prior = plain[plain[:, 0] < event - 1e-6]
    times = overlap(plain[:, 0], rt, gravity[:, 0])
    window = times[(times >= prior[-1, 0]) & (times <= min(times[-1], event + args.follow_seconds) + 1e-6)]
    expected, expected_q = interpolate(rt, reference["xyz"], reference["xyzw"], window)
    runs = {name: interpolate(poses[:, 0], poses[:, 1:4], poses[:, 4:], window)
            for name, poses in (("plain", plain), ("gravity", gravity))}
    world_from_local = expected_q[0] * runs["plain"][1][0].inv()
    path = np.linalg.norm(np.diff(expected, axis=0), axis=1).sum()
    print(f"Window {window[-1]-window[0]:.2f} s, {len(window)} common poses, factory path {path:.1f} m, "
          f"factory chord horizontal {split(expected[-1]-expected[0])[0][0]:.1f} m")

    print("Endpoint error in factory map axes, attitude + body-step terms (endpoint_terms):")
    errors = {}
    for name, (xyz, q) in runs.items():
        attitude_term, step_term = (term[-1] for term in endpoint_terms(xyz, q, expected, expected_q))
        errors[name] = attitude_term + step_term
        print(f" {name}")
        describe("total", errors[name])
        describe("attitude term", attitude_term)
        describe("body-step term", step_term)
    describe("gravity minus plain", errors["gravity"] - errors["plain"])

    (proj_g, steps_p), (proj_p, steps_g), bp, bg = pair_terms(world_from_local, runs["plain"], runs["gravity"])
    print("Paired difference, same motion re-projected + changed body steps:")
    describe("re-projection of gravity-run steps", proj_g)
    describe("body-step change, plain attitude", steps_p)
    describe("re-projection of plain-run steps", proj_p)
    describe("body-step change, gravity attitude", steps_g)
    step_change = bg - bp
    print(f"  body-step change summed |3D| {np.linalg.norm(step_change.sum(axis=0)):.3f} m, "
          f"per-step RMS {1000*np.sqrt(np.mean(np.sum(step_change**2, axis=1))):.2f} mm, "
          f"summed body path {np.linalg.norm(bp, axis=1).sum():.1f} / {np.linalg.norm(bg, axis=1).sum():.1f} m")
    after = np.flatnonzero(window > event + 1e-6)
    relative = (runs["gravity"][1] * runs["plain"][1].inv())[after]
    tilt_axis = relative[0].as_rotvec()
    tilt_axis -= (tilt_axis @ up) * up
    projected = np.degrees(relative.as_rotvec() @ unit(tilt_axis))
    print(f"  world attitude separation along the correction axis: start {projected[0]:+.3f}, "
          f"mean {projected.mean():+.3f}, end {projected[-1]:+.3f} deg")
    horizontal, vertical = split(proj_g)
    chord = split(expected[-1] - expected[0])[0][0]
    print(f"  re-projection vertical / factory chord = {np.degrees(np.arctan2(vertical[0], chord)):+.3f} deg "
          f"along-track pitch, {np.degrees(np.arctan2(horizontal[0], chord)):.3f} deg horizontal")
    level = world_from_local.apply(up)
    print(f"Local alignment at the last pre-update pose turns the estimator up vector "
          f"{angle(level, np.array([0., 0., 1.])):.3f} deg away from factory +Z")
    along = unit(np.r_[(expected[-1] - expected[0])[:2], 0.])
    slope = np.degrees(np.arctan2(level @ along, level[2]))
    print(f"  component along the factory chord {slope:+.3f} deg: a factory-attitude alignment moves a level "
          f"{chord:.1f} m chord by {-np.tan(np.radians(slope))*chord:+.3f} m vertically")

    blocks = verified_blocks(args.stationary)
    stops = stop_centres(blocks)
    centre = .5 * (stops[:, 0] + stops[:, 1])
    inside = (centre >= rt[0]) & (centre <= rt[-1])
    stops, centre = stops[inside], centre[inside]
    factory_attitude = Slerp(rt, Rotation.from_quat(reference["xyzw"]))(centre)
    if len(stops) < 4:
        print(f"Factory attitude vs accelerometer stops: only {len(stops)} stops, mounting not determined")
        factory_tilt = np.full(len(stops), np.nan)
    else:
        mount, factory_tilt = fit_mounting(factory_attitude, stops[:, 2:5], np.array([0., 0., 1.]))
        print(f"Factory attitude vs {len(stops)} verified accelerometer stops, constant body mounting "
              f"{np.degrees(mount.magnitude()):.3f} deg fitted over the whole recording:")
        print(f"  tilt RMS {np.sqrt(np.mean(factory_tilt**2)):.3f}, median {np.median(factory_tilt):.3f}, "
              f"max {factory_tilt.max():.3f} deg")
    estimator = {name: Slerp(poses[:, 0], Rotation.from_quat(poses[:, 4:])) for name, poses in
                 (("plain", plain), ("gravity", gravity))}
    for label, target in (("held-out", .5 * (hold_start + hold_end)), ("next stop", None)):
        if target is None:
            later = centre[(centre > hold_end) & (centre <= plain[-1, 0])]
            if not len(later):
                continue
            target = later[0]
        index = np.argmin(np.abs(centre - target))
        body_up = unit(stops[index, 2:5])
        line = (f"  {label} +{centre[index]-event:.1f} s: factory {factory_tilt[index]:.3f} deg")
        for name, attitude in estimator.items():
            line += f", {name} {angle(attitude(centre[index]).apply(body_up), up):.3f} deg"
        print(line)
    for index in np.flatnonzero((centre >= window[0] - 300) & (centre <= window[-1] + 300)):
        print(f"    stop +{centre[index]-event:7.1f} s ({stops[index,1]-stops[index,0]:.1f} s): "
              f"factory tilt {factory_tilt[index]:.3f} deg")

    if args.gnss is not None:
        gps = gnss_heights(args.gnss)
        first = gps[(gps[:, 0] >= hold_start) & (gps[:, 0] <= hold_end)]
        last = gps[(gps[:, 0] >= window[-1] - 5) & (gps[:, 0] <= window[-1])]
        stop_xyz = np.column_stack([np.interp(.5 * (hold_start + hold_end), rt, axis) for axis in reference["xyz"].T])[0]
        horizontal = np.linalg.norm(expected[-1, :2] - stop_xyz[:2])
        gnss = np.median(last[:, 1]) - np.median(first[:, 1])
        factory = np.median(np.interp(last[:, 0], rt, reference["xyz"][:, 2])) - \
            np.median(np.interp(first[:, 0], rt, reference["xyz"][:, 2]))
        print(f"Raw GNSS minus factory height change {gnss-factory:+.3f} m over {horizontal:.1f} m factory "
              f"horizontal chord: a {np.degrees(np.arctan2(abs(gnss-factory), horizontal)):.3f} deg slope difference")
        for name, poses in (("plain", plain), ("gravity", gravity)):
            height = poses[:, 1:4] @ up
            change = np.median(np.interp(last[:, 0], poses[:, 0], height)) - \
                np.median(np.interp(first[:, 0], poses[:, 0], height))
            print(f"  {name} own height change {change:+.3f} m; minus raw GNSS {change-gnss:+.3f}, "
                  f"minus factory {change-factory:+.3f} m")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("overlap", type=Path, nargs=2, metavar=("PLAIN", "GRAVITY"))
    parser.add_argument("stationary", type=Path)
    parser.add_argument("reference", type=Path)
    parser.add_argument("--gnss", type=Path)
    parser.add_argument("--reference-minus-utc", type=float, required=True)
    parser.add_argument("--follow-seconds", type=float, default=160.)
    args = parser.parse_args()
    try:
        run(args)
    except (OSError, ValueError) as error:
        parser.exit(1, f"{error}\n")
