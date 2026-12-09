"""Georeference a levelled CloudScope X200GO trajectory in EOV (EPSG:23700).

Control comes from two sources:

* Surveyed plates (--plates): the EOV coordinates of the targets and their returns found in
  the survey. They are centimetre-level and carry the absolute position and height.
* The survey's own GNSS fixes (GGA): standalone GPS without RTK, metre-level, with a constant
  bias that is estimated when at least two plates are available. They bridge the drift between
  plates and are the only control when there are none.

Model, in the levelled local frame of the trajectory (VehicleTurnLevel replay):

    world(t) = Rz(psi) local(t) + shift + c(t)

with one heading psi and shift, and a piecewise-linear drift shift c(t) (knots every
--knot-seconds) kept smooth by a second-difference prior. Each pose also turns about the
vertical by the heading change that c(t) implies, so the scans follow the bent route; the plate
observations include this turn of their lever arm.

Checks: every plate is withheld in turn and predicted from the rest (absolute EOV error), and
alternate knot intervals of GNSS fixes are withheld and predicted.

Output (new directory): trajectory.csv in EOV (x = EOV Y east, y = EOV X north, z = height),
gnss_fixes.csv, gnss_fixes.las, plates.csv and report.txt.
"""

import argparse
import csv
from pathlib import Path

import laspy
import numpy as np
from scipy.spatial.transform import Rotation, Slerp

from check_stonex_trajectory import REFERENCE, read_estimate
from diagnose_stonex_motion_tilt import read_gnss
from match_stonex_targets import gga
from stonex_eov import wgs84_to_eov

HEADER = "unix_time_utc,x_m,y_m,z_m,qx,qy,qz,qw"
GPS_EPOCH, WEEK, LEAP = 315964800, 7 * 86400, 18


def read_fixes(survey):
    nav, = survey.glob("*_Rtk.dfnav")
    rmc = read_gnss(nav)[:, 0]
    fixes = gga(nav)
    if rmc[-1] - rmc[0] >= 86400:
        raise ValueError("Expected a survey shorter than a day")
    # GGA carries no date. Join the fixes to valid RMC epochs on the same UTC clock.
    _, i, j = np.intersect1d(np.round(rmc % 86400, 3), np.round(fixes[:, 0], 3), return_indices=True)
    order = np.argsort(rmc[i])
    i, j = i[order], j[order]
    east, north = wgs84_to_eov(fixes[j, 1], fixes[j, 2])[:2]
    return rmc[i], np.column_stack([east, north, fixes[j, 3]]), fixes[j, 5]


class Track:
    def __init__(self, t, xyz, q):
        self.t, self.xyz = t, xyz
        self.slerp = Slerp(t, q)

    def at(self, t):
        t = np.clip(t, self.t[0], self.t[-1])
        return np.column_stack([np.interp(t, self.t, a) for a in self.xyz.T]), self.slerp(t)


def read_plates(surveyed, matches, crops, reference, radius=.12):
    """Plate returns in the scanner body frame, from the factory keyframe poses of their time."""
    with surveyed.open() as f:
        truth = {r["id"]: np.array([float(r[k]) for k in ("eov_y", "eov_x", "h")]) for r in csv.DictReader(f)}
    with matches.open() as f:
        centres = {r["id"]: np.array([float(r["local_" + k]) for k in "xyz"]) for r in csv.DictReader(f)}
    ref = np.fromfile(reference, REFERENCE)
    ref = ref[np.argsort(ref["time"])]
    vendor = Track(ref["time"], ref["xyz"], Rotation.from_quat(ref["xyzw"].astype(float)))
    plates = []
    for tid, centre in centres.items():
        if tid not in truth:
            continue
        with np.load(crops / f"target_{tid}.npz") as crop:
            near = np.linalg.norm(crop["xyz"] - centre, axis=1) < radius
            xyz, t = crop["xyz"][near], crop["t"][near]
        loc, rot = vendor.at(t)
        # Body returns plus the offset from their mean to the detected plate centre.
        plates.append((tid, t, rot.inv().apply(xyz - loc), centre - xyz.mean(0), truth[tid]))
    return plates


def huber(residual, scale):
    return np.minimum(1, scale / np.maximum(residual, 1e-12))


def rigid_fit(local, world, weights):
    """Heading about +Z and 3D shift: world = Rz(psi) local + shift."""
    w = weights / weights.sum()
    cl, cw = w @ local, w @ world
    a, b = local[:, :2] - cl[:2], world[:, :2] - cw[:2]
    psi = np.arctan2(np.sum(w * (a[:, 0] * b[:, 1] - a[:, 1] * b[:, 0])), np.sum(w * (a * b).sum(1)))
    return psi, cw - Rotation.from_euler("z", psi).apply(cl)


def design(knots, times):
    k = len(knots)
    idx = np.clip(np.searchsorted(knots, times) - 1, 0, k - 2)
    f = np.clip((times - knots[idx]) / (knots[idx + 1] - knots[idx]), 0, 1)
    a = np.zeros((len(times), k))
    a[np.arange(len(times)), idx] = 1 - f
    a[np.arange(len(times)), idx + 1] = f
    return a


def heading_change(pose_t, before, after, knots, window):
    """Rotation about Z that best maps each windowed path segment before the shift onto after it."""
    angles = np.full(len(knots), np.nan)
    for n, t in enumerate(knots):
        s = (pose_t >= t - window) & (pose_t <= t + window)
        a = before[s, :2] - before[s, :2].mean(0)
        b = after[s, :2] - after[s, :2].mean(0)
        if s.sum() < 3 or (a ** 2).sum() / s.sum() < 25:  # under ~5 m RMS spread: no heading
            continue
        angles[n] = np.arctan2(np.sum(a[:, 0] * b[:, 1] - a[:, 1] * b[:, 0]), np.sum(a * b))
    good = np.isfinite(angles)
    if not good.any():
        return np.zeros(len(pose_t))
    return np.interp(pose_t, knots[good], np.unwrap(angles[good]))


class Solution:
    def __init__(self, track, psi, shift, knots, values, bias, dpsi, weights):
        self.track, self.psi, self.shift, self.knots = track, psi, shift, knots
        self.values, self.bias, self.dpsi, self.weights = values, bias, dpsi, weights

    def poses(self):
        rz = Rotation.from_euler("z", self.psi)
        xyz = rz.apply(self.track.xyz) + self.shift + design(self.knots, self.track.t) @ self.values
        return xyz, Rotation.from_euler("z", (self.psi + self.dpsi)[:, None]) * self.track.slerp(self.track.t)

    def place(self, t, body):
        """World position of body-frame points observed at times t."""
        loc, rot = self.track.at(t)
        turn = Rotation.from_euler("z", (self.psi + np.interp(t, self.track.t, self.dpsi))[:, None])
        return Rotation.from_euler("z", self.psi).apply(loc) + self.shift + design(self.knots, t) @ self.values + \
            turn.apply(rot.apply(body))


def solve(track, fix_t, fix_xyz, use_fix, plates, args):
    """Joint fit; plates are (t, body, centre offset, truth) tuples."""
    local_fix = track.at(fix_t)[0]
    knots = np.arange(track.t[0], track.t[-1] + args.knot_seconds, args.knot_seconds)
    knots[-1] = max(knots[-1], track.t[-1])
    k = len(knots)
    estimate_bias = len(plates) >= 2
    plate_t = np.array([p[0].mean() for p in plates])
    plate_truth = np.array([p[3] for p in plates]).reshape(-1, 3)
    dpsi = np.zeros(len(track.t))
    gw = use_fix.astype(float)

    def plate_local(sol):
        """Plate centre in the levelled local frame, including the turn of its lever arm by dpsi."""
        out = []
        for (t, body, offset, _), tm in zip(plates, plate_t):
            loc, rot = track.at(t)
            turn = Rotation.from_euler("z", np.interp(t, track.t, sol)[:, None])
            out.append((loc + turn.apply(rot.apply(body))).mean(0) + offset)
        return np.array(out).reshape(-1, 3)

    for _ in range(4):
        plocal = plate_local(dpsi)
        if len(plates) >= 2:
            psi, shift = rigid_fit(plocal, plate_truth, np.ones(len(plates)))
        else:
            for _ in range(6):
                psi, shift = rigid_fit(local_fix[use_fix], fix_xyz[use_fix], gw[use_fix])
                r = fix_xyz - (Rotation.from_euler("z", psi).apply(local_fix) + shift)
                gw = use_fix * huber(np.hypot(r[:, 0], r[:, 1]), args.gnss_sigma * 1.5)
        rz = Rotation.from_euler("z", psi)
        # Linear drift and GNSS bias, per axis, with robust GNSS weights.
        a_fix, a_plate = design(knots, fix_t), design(knots, plate_t)
        diff = np.zeros((k - 2, k))
        for r in range(k - 2):
            diff[r, r:r + 3] = (1, -2, 1)
        for _ in range(6):
            values, bias = np.zeros((k, 3)), np.zeros(3)
            for axis in range(3):
                sigma_g = args.gnss_sigma * (2 if axis == 2 else 1)
                wf = np.sqrt(gw[use_fix]) / sigma_g
                af = a_fix[use_fix]
                bcol_f = np.ones((len(af), 1)) if estimate_bias else np.zeros((len(af), 0))
                blocks = [np.hstack([af, bcol_f]) * wf[:, None]]
                targets = [(fix_xyz[use_fix, axis] - rz.apply(local_fix[use_fix])[:, axis] - shift[axis]) * wf]
                if len(plates):
                    bcol_p = np.zeros((len(plates), 1 if estimate_bias else 0))
                    blocks.append(np.hstack([a_plate, bcol_p]) / args.plate_sigma)
                    targets.append((plate_truth[:, axis] - rz.apply(plocal)[:, axis] - shift[axis]) / args.plate_sigma)
                extra = 1 if estimate_bias else 0
                blocks.append(np.hstack([diff, np.zeros((k - 2, extra))]) / args.smooth_sigma)
                targets.append(np.zeros(k - 2))
                if estimate_bias:  # weak prior keeps the bias bounded on short routes
                    prior = np.zeros((1, k + 1))
                    prior[0, -1] = 1 / 10.0
                    blocks.append(prior)
                    targets.append(np.zeros(1))
                x = np.linalg.lstsq(np.vstack(blocks), np.concatenate(targets), rcond=None)[0]
                values[:, axis] = x[:k]
                if estimate_bias:
                    bias[axis] = x[k]
            e = fix_xyz - (rz.apply(local_fix) + shift + a_fix @ values + bias)
            gw = use_fix * huber(np.hypot(e[:, 0], e[:, 1]), 1.5 * args.gnss_sigma) * \
                huber(np.abs(e[:, 2]), 3 * args.gnss_sigma)
        before = rz.apply(track.xyz) + shift
        dpsi = heading_change(track.t, before, before + design(knots, track.t) @ values, knots, args.knot_seconds)
    return Solution(track, psi, shift, knots, values, bias, dpsi, gw)


def write_las(path, xyz, gps_time, epsg):
    header = laspy.LasHeader(point_format=1, version="1.2")
    header.scales = np.full(3, .001)
    header.offsets = np.floor(xyz.min(0) / 1000) * 1000
    if epsg:
        add_epsg(header, epsg)
    las = laspy.LasData(header)
    las.x, las.y, las.z = xyz.T
    las.gps_time = gps_time
    las.write(path)


def add_epsg(header, epsg):
    """GeoTIFF keys of a projected CRS in metres (LAS 1.2 GeoKeyDirectory)."""
    from laspy.vlrs.known import GeoKeyDirectoryVlr, GeoKeyEntryStruct
    vlr = GeoKeyDirectoryVlr()
    vlr.geo_keys_header.number_of_keys = 3
    vlr.geo_keys = []
    for key_id, value in ((1024, 1), (3072, epsg), (3076, 9001)):
        entry = GeoKeyEntryStruct()
        entry.id, entry.tiff_tag_location, entry.count, entry.value_offset = key_id, 0, 1, value
        vlr.geo_keys.append(entry)
    header.vlrs.append(vlr)


def main(args):
    poses = read_estimate(args.trajectory)
    track = Track(poses[:, 0], poses[:, 1:4], Rotation.from_quat(poses[:, 4:]))
    fix_t, fix_xyz, quality = read_fixes(args.survey)
    inside = (fix_t >= track.t[0]) & (fix_t <= track.t[-1])
    fix_t, fix_xyz, quality = fix_t[inside], fix_xyz[inside], quality[inside]
    if len(fix_t) < 30:
        raise ValueError("Fewer than 30 GNSS fixes overlap the trajectory")
    plates = []
    if args.plates:
        week = np.floor((track.t[0] - GPS_EPOCH + LEAP) / WEEK) * WEEK
        for tid, t, body, offset, truth in read_plates(*args.plates):
            unix = t + GPS_EPOCH + week - LEAP
            if unix.min() >= track.t[0] and unix.max() <= track.t[-1]:
                plates.append((tid, unix, body, offset, truth))
    plate_data = [p[1:] for p in plates]
    args.output.mkdir(parents=True, exist_ok=False)
    every = np.ones(len(fix_t), bool)
    sol = solve(track, fix_t, fix_xyz, every, plate_data, args)

    def plate_error(s, plate):
        t, body, offset, truth = plate
        return s.place(t, body).mean(0) + offset - truth

    fitted_plates = np.array([plate_error(sol, p) for p in plate_data]).reshape(-1, 3)
    loo = np.array([plate_error(solve(track, fix_t, fix_xyz, every, plate_data[:i] + plate_data[i + 1:], args), p)
                    for i, p in enumerate(plate_data)]).reshape(-1, 3) if len(plate_data) >= 2 else np.zeros((0, 3))
    # GNSS hold-out: withhold alternate knot intervals in turn.
    block = ((fix_t - track.t[0]) // args.knot_seconds).astype(int) % 2
    holdout = np.zeros((len(fix_t), 3))
    for parity in (0, 1):
        keep = block != parity
        s = solve(track, fix_t, fix_xyz, keep, plate_data, args)
        holdout[~keep] = (fix_xyz - s.place(fix_t, np.zeros((len(fix_t), 3))) - s.bias)[~keep]
    gnss_res = fix_xyz - sol.place(fix_t, np.zeros((len(fix_t), 3))) - sol.bias

    xyz, rot = sol.poses()
    q = rot.as_quat()
    with (args.output / "trajectory.csv").open("w", newline="") as f:
        f.write(HEADER + "\n")
        for t, p, r in zip(track.t, xyz, q):
            f.write(f"{t:.6f},{p[0]:.4f},{p[1]:.4f},{p[2]:.4f},{r[0]:.9f},{r[1]:.9f},{r[2]:.9f},{r[3]:.9f}\n")
    with (args.output / "gnss_fixes.csv").open("w", newline="") as f:
        w = csv.writer(f)
        w.writerow(["unix_time_utc", "eov_y", "eov_x", "h_msl", "gga_quality", "weight", "res_e", "res_n", "res_h"])
        for row in zip(fix_t, *fix_xyz.T, quality, sol.weights, *gnss_res.T):
            w.writerow([f"{row[0]:.3f}", *(f"{x:.3f}" for x in row[1:4]), int(row[4]), f"{row[5]:.3f}",
                        *(f"{x:.3f}" for x in row[6:])])
    write_las(args.output / "gnss_fixes.las", fix_xyz, fix_t, args.epsg)
    if plates:
        with (args.output / "plates.csv").open("w", newline="") as f:
            w = csv.writer(f)
            w.writerow(["id", "fit_de", "fit_dn", "fit_dh", "loo_de", "loo_dn", "loo_dh"])
            for n, (tid, *_ ) in enumerate(plates):
                w.writerow([tid, *(f"{x:.3f}" for x in fitted_plates[n]),
                            *(f"{x:.3f}" for x in (loo[n] if len(loo) else [np.nan] * 3))])

    def rms(e):
        if not len(e):
            return np.nan, np.nan
        return np.sqrt(np.mean(np.hypot(e[:, 0], e[:, 1]) ** 2)), np.sqrt(np.mean(e[:, 2] ** 2))

    path = np.linalg.norm(np.diff(track.xyz, axis=0), axis=1).sum()
    bend = np.linalg.norm(sol.values, axis=1)
    lines = [
        f"Survey {args.survey}, trajectory {args.trajectory}",
        f"{len(track.t)} poses, {path:.0f} m path, {len(fix_t)} GNSS fixes (GGA quality "
        f"{sorted(set(quality.astype(int).tolist()))}), {len(plates)} surveyed plates",
        f"Rigid fit: heading {np.degrees(sol.psi):.3f} deg, shift {sol.shift[0]:.3f} {sol.shift[1]:.3f} {sol.shift[2]:.3f} m",
        f"GNSS bias (fix minus trajectory) E/N/H: {sol.bias[0]:+.2f} {sol.bias[1]:+.2f} {sol.bias[2]:+.2f} m",
        "Plates fit RMS horizontal / vertical (m): {:.3f} / {:.3f}".format(*rms(fitted_plates)),
        "Plates leave-one-out RMS horizontal / vertical (m): {:.3f} / {:.3f}".format(*rms(loo)),
        "GNSS fit / hold-out RMS horizontal / vertical (m): {:.2f} / {:.2f}, {:.2f} / {:.2f}".format(
            *rms(gnss_res), *rms(holdout)),
        f"Drift correction: {len(sol.knots)} knots every {args.knot_seconds:g} s, largest {bend.max():.2f} m, "
        f"heading change {np.degrees(sol.dpsi).min():+.2f} to {np.degrees(sol.dpsi).max():+.2f} deg",
    ]
    for n, (tid, *_ ) in enumerate(plates):
        e = loo[n] if len(loo) else fitted_plates[n]
        lines.append(f"  plate {tid:>3} leave-one-out dE {e[0]:+.3f} dN {e[1]:+.3f} dH {e[2]:+.3f} m")
    (args.output / "report.txt").write_text("\n".join(lines) + "\n", encoding="utf-8")
    print("\n".join(lines))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("survey", type=Path, help="raw X200GO survey with *_Rtk.dfnav")
    parser.add_argument("trajectory", type=Path, help="levelled CloudScope trajectory.csv")
    parser.add_argument("output", type=Path, help="new output directory")
    parser.add_argument("--plates", type=Path, nargs=4, metavar=("SURVEYED_CSV", "MATCHES_CSV", "CROPS_DIR", "REAL_SLAM_BIN"),
                        help="surveyed plate EOV coordinates, their local detections, return crops and the factory poses")
    parser.add_argument("--knot-seconds", type=float, default=60)
    parser.add_argument("--smooth-sigma", type=float, default=.5, help="m per knot^2 of drift curvature")
    parser.add_argument("--gnss-sigma", type=float, default=1.5, help="horizontal GNSS sigma in m (vertical: double)")
    parser.add_argument("--plate-sigma", type=float, default=.03)
    parser.add_argument("--epsg", type=int, default=23700, help="CRS key for the LAS files (0: none)")
    main(parser.parse_args())
