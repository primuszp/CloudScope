"""Measure heading drift of Stonex trajectories against the raw GNSS course over ground.

Each trajectory is levelled with its own accelerometer up vector at the first
verified stop. Its horizontal travel direction is compared with the RMC course
while both report a clear speed. The constant mounting offset is removed with
the circular mean over the first moving interval, so the remaining difference
is the heading drift. The drift is then regressed on elapsed time (a gyro bias
signature) and on the signed accumulated heading change (a scale signature).
"""

import argparse
from pathlib import Path

import numpy as np
from scipy.spatial.transform import Rotation, Slerp

from check_stonex_trajectory import read_estimate, read_trajectories
from diagnose_stonex_motion_tilt import read_gnss
from diagnose_stonex_overlap_pair import stop_centres
from stonex_stationary_update import unit, verified_blocks


MIN_SPEED = 2.0  # m/s for both the trajectory and GNSS
RADIUS = 1.0  # s, half window for trajectory velocity
TURN_RATE = np.radians(3.)  # rad/s; exclude epochs where course lag matters


def horizontal_course(times, xyz, epochs, up):
    before, after = epochs - RADIUS, epochs + RADIUS
    displacement = np.column_stack([np.interp(after, times, c) - np.interp(before, times, c) for c in xyz.T])
    east = unit(np.cross([0., 1., 0.], up)) if abs(up[1]) < .9 else unit(np.cross(up, [1., 0., 0.]))
    north = np.cross(up, east)
    flat = np.column_stack([displacement @ east, displacement @ north])
    return np.arctan2(flat[:, 1], flat[:, 0]), np.linalg.norm(flat, axis=1) / (2 * RADIUS)


def wrap(angle):
    return np.angle(np.exp(1j * angle))


def run(args):
    gps = read_gnss(args.gnss)
    stops = stop_centres(verified_blocks(args.stationary))
    vendor, ref_time, _ = read_trajectories(args.reference, args.trajectories[0], args.reference_minus_utc)
    tracks = {"factory": (ref_time, vendor["xyz"], vendor["xyzw"], np.array([0., 0., 1.]))}
    for path in args.trajectories:
        name = path.parent.name if path.name == "trajectory.csv" else path.stem
        pose = read_estimate(path)
        centre = .5 * (stops[:, 0] + stops[:, 1])
        first = np.flatnonzero((centre >= pose[0, 0]) & (centre <= pose[-1, 0]))[0]
        attitude = Slerp(pose[:, 0], Rotation.from_quat(pose[:, 4:]))(centre[first])
        tracks[name] = (pose[:, 0], pose[:, 1:4], pose[:, 4:], unit(attitude.apply(stops[first, 2:5])))
    start = max(track[0][0] for track in tracks.values()) + RADIUS
    end = min(track[0][-1] for track in tracks.values()) - RADIUS
    data = gps[(gps[:, 0] >= start) & (gps[:, 0] <= end)]
    course = np.pi / 2 - np.radians(data[:, 2])
    turn_rate = np.gradient(np.unwrap(course), data[:, 0])
    steady = (data[:, 1] >= MIN_SPEED) & (np.abs(turn_rate) <= TURN_RATE)
    elapsed = data[:, 0] - data[0, 0]
    # Signed heading change since the start, from the GNSS course while moving.
    moving = data[:, 1] >= MIN_SPEED
    turned = np.r_[0., np.cumsum(np.where(moving[1:] & moving[:-1], wrap(np.diff(course)), 0.))]
    print(f"{len(data)} GNSS epochs over {elapsed[-1]:.0f} s, {steady.sum()} steady moving; "
          f"signed accumulated turn {np.degrees(turned[-1]):+.0f} deg, absolute "
          f"{np.degrees(np.abs(np.diff(turned)).sum()):.0f} deg")
    bins = np.arange(0, elapsed[-1] + args.bin, args.bin)
    print(f"Heading drift vs GNSS course, median per {args.bin:.0f} s bin (deg); bins start at s: "
          + " ".join(f"{b:.0f}" for b in bins[:-1]))
    for name, (times, xyz, _, up) in tracks.items():
        local, speed = horizontal_course(times, xyz, data[:, 0], up)
        use = steady & (speed >= MIN_SPEED)
        delta = wrap(local - course)
        reference = use & (elapsed <= elapsed[use][0] + args.calibrate)
        offset = np.angle(np.mean(np.exp(1j * delta[reference])))
        drift = np.degrees(wrap(delta - offset))
        medians = [np.median(drift[use & (elapsed >= a) & (elapsed < b)]) if (use & (elapsed >= a) & (elapsed < b)).sum() >= 5
                   else np.nan for a, b in zip(bins[:-1], bins[1:])]
        design = np.column_stack([np.ones(use.sum()), elapsed[use] / 1000, np.degrees(turned[use]) / 360])
        coefficients, *_ = np.linalg.lstsq(design, drift[use], rcond=None)
        residual = drift[use] - design @ coefficients
        late = use & (elapsed >= elapsed[-1] - args.bin)
        print(f"  {name}: end {np.median(drift[late]):+.2f}, max |bin| {np.nanmax(np.abs(medians)):.2f}; "
              f"fit {coefficients[1]:+.2f} deg/1000 s {coefficients[2]:+.2f} deg/turn, residual RMS "
              f"{np.sqrt(np.mean(residual**2)):.2f}")
        print("    " + " ".join(f"{m:+.2f}" for m in medians))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("reference", type=Path)
    parser.add_argument("stationary", type=Path)
    parser.add_argument("gnss", type=Path)
    parser.add_argument("trajectories", type=Path, nargs="+")
    parser.add_argument("--reference-minus-utc", type=float, required=True)
    parser.add_argument("--bin", type=float, default=120.)
    parser.add_argument("--calibrate", type=float, default=120., help="seconds of moving data for the offset")
    args = parser.parse_args()
    try:
        run(args)
    except (OSError, ValueError) as error:
        parser.exit(1, f"{error}\n")
