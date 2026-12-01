"""Fit slow heading changes to GNSS horizontal positions, validating on withheld stretches."""

import argparse
from pathlib import Path

import numpy as np
from scipy.spatial.transform import Rotation, Slerp

from check_stonex_trajectory import read_estimate
from crop_stonex_targets import rigid2d
from diagnose_stonex_motion_tilt import read_gnss
from diagnose_stonex_overlap_pair import stop_centres
from diagnose_stonex_rotation_stages import midpoint
from match_stonex_targets import gga
from stonex_eov import wgs84_to_eov
from stonex_stationary_update import unit, verified_blocks


def dated_fixes(path):
    # GGA carries no date. Join the fixes to valid RMC epochs on the same UTC clock.
    rmc = read_gnss(path)[:, 0]
    fixes = gga(path)
    if rmc[-1]-rmc[0] >= 86400:
        raise ValueError("Expected a survey shorter than a day")
    _, i, j = np.intersect1d(np.round(rmc % 86400, 3), np.round(fixes[:, 0], 3), return_indices=True)
    xy = np.column_stack(wgs84_to_eov(fixes[j, 1], fixes[j, 2])[:2])
    order = np.argsort(rmc[i])
    return rmc[i][order], xy[order]


def solve(design, observed, prior, train):
    a = design[train]
    b = observed[train]
    weights = np.ones(len(b))
    for _ in range(5):
        matrix = (a * weights[:, None, None]).reshape(-1, a.shape[-1])
        target = (b * weights[:, None]).ravel()
        fit = np.linalg.lstsq(np.vstack((matrix, prior)), np.r_[target, np.zeros(len(prior))], rcond=None)[0]
        residual = np.linalg.norm(a @ fit-b, axis=1)
        weights = np.sqrt(np.minimum(1, 2/np.maximum(residual, 1e-12)))
    return fit


def correct(poses, blocks, epochs, gnss):
    times, xyz = poses[:, 0], poses[:, 1:4]
    q = Rotation.from_quat(poses[:, 4:])
    s = np.r_[0., np.linalg.norm(np.diff(xyz, axis=0), axis=1).cumsum()]
    stops = stop_centres(blocks)
    stop_epochs = stops[:, :2].mean(axis=1)
    shared = np.flatnonzero((stop_epochs >= times[0]) & (stop_epochs <= times[-1]))
    use = (epochs >= times[0]) & (epochs <= times[-1])
    if not len(shared) or use.sum() < 12 or s[-1] < 250:
        return poses.copy(), {"applied": False, "reason": "insufficient coverage"}
    first = shared[0]
    up = unit(Slerp(times, q)(stop_epochs[first]).apply(stops[first, 2:5]))
    east = unit(np.cross([0, 1, 0], up)) if abs(up[1]) < .9 else unit(np.cross(up, [1, 0, 0]))
    plane = np.array([east, np.cross(up, east)])
    epochs, gnss = epochs[use], gnss[use]
    xy = xyz @ plane.T
    along = np.interp(epochs, times, s)
    bins = np.floor(along/25).astype(int)
    groups = [np.flatnonzero(bins == b) for b in np.unique(bins)]
    if len(groups) < 12:
        return poses.copy(), {"applied": False, "reason": "too few position windows"}

    def at_fixes(values):
        return np.column_stack([np.interp(epochs, times, col) for col in values.T])

    def average(values):
        return np.array([np.mean(values[idx], axis=0) for idx in groups])

    fixes = average(at_fixes(xy))
    target = average(gnss)
    # A preliminary yaw only conditions the linearization. Each fold estimates its own
    # translation, yaw, small tilt and body-fixed antenna offset from its training rows.
    def geometry(train):
        rot, shift = rigid2d(fixes[train], target[train])
        return (target-shift) @ rot-fixes

    knots = np.linspace(0, s[-1], int(np.ceil(s[-1]/250))+1)
    centre_s = (s[1:]+s[:-1])/2
    width = knots[1]
    dx = np.diff(xy, axis=0)
    perp = np.column_stack((-dx[:, 1], dx[:, 0]))
    columns = [np.tile(v, (len(fixes),1)) for v in np.eye(2)]
    columns.append(np.column_stack((-fixes[:, 1], fixes[:, 0])))
    height = average(np.interp(epochs, times, xyz @ up))
    columns.extend(height[:, None]*axis for axis in np.eye(2))
    q_fix = Slerp(times, q)(epochs)
    columns.extend(average(q_fix.apply(axis) @ plane.T) for axis in np.eye(3))
    base = len(columns)
    for knot in knots[1:]:
        weights = np.maximum(0, 1-abs(centre_s-knot)/width)
        accumulated = np.vstack((np.zeros(2), np.cumsum(perp*weights[:, None], axis=0)))
        columns.append(average(at_fixes(accumulated)))
    design = np.stack(columns, axis=-1)
    # Position noise ~2 m per 25 m window. Tilt and lever arm are nuisance terms;
    # only changing yaw is transferred to the LiDAR trajectory.
    prior = np.zeros((5+len(knots)-1, len(columns)))
    prior[:2, 3:5] = np.eye(2) * 2/np.deg2rad(1)
    prior[2:5, 5:8] = np.eye(3)*2
    prior[5:, base:] = np.diff(np.vstack((np.zeros(len(knots)-1), np.eye(len(knots)-1))), axis=0) * 2/np.deg2rad(.5)
    fold = (np.floor(average(along)/150).astype(int) % 3)
    fixed_error, trial_error, votes = [], [], 0
    for k in range(3):
        test = fold == k
        train = ~test
        if test.sum() < 3 or train.sum() < 6:
            return poses.copy(), {"applied": False, "reason": "insufficient spatial validation"}
        obs = geometry(train)
        constant = solve(design[:, :, :base], obs, prior[:5, :base], train)
        varying = solve(design, obs, prior, train)
        a = np.linalg.norm(design[test, :, :base] @ constant-obs[test], axis=1)
        b = np.linalg.norm(design[test] @ varying-obs[test], axis=1)
        votes += int(np.median(b) < np.median(a))
        fixed_error.extend(a)
        trial_error.extend(b)
    before, after = np.median(fixed_error), np.median(trial_error)
    report = dict(bins=len(groups), votes=votes, fixed_m=float(before), varying_m=float(after),
                  applied=bool(votes >= 2 and after < before))
    if not report["applied"]:
        return poses.copy(), report
    all_rows = np.ones(len(fixes), bool)
    fit = solve(design, geometry(all_rows), prior, all_rows)
    angle = np.interp(s, knots, np.r_[0.,fit[base:]])
    att = Rotation.from_rotvec(angle[:, None]*up)*q
    body = midpoint(q).inv().apply(np.diff(xyz, axis=0))
    out = poses.copy()
    out[1:, 1:4] = xyz[0]+np.cumsum(midpoint(att).apply(body), axis=0)
    out[:, 4:] = att.as_quat()
    report.update(min_deg=float(np.rad2deg(angle.min())), max_deg=float(np.rad2deg(angle.max())))
    return out, report


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("trajectory", "stationary_imu", "dfnav", "output"):
        parser.add_argument(name, type=Path)
    args = parser.parse_args()
    out, report = correct(read_estimate(args.trajectory), verified_blocks(args.stationary_imu), *dated_fixes(args.dfnav))
    with args.output.open("x") as stream:
        np.savetxt(stream, out, delimiter=",", fmt="%.12f", comments="", header="unix_time_utc,x_m,y_m,z_m,qx,qy,qz,qw")
    print(report)
