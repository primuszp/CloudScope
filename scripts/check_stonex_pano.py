"""Audit X200GO panorama tag coordinates separately from raw fisheye intrinsics.

Use the study directories from calibrate_stonex_video.py prepare. No target
positions, surveyed control or fitted camera poses are imported from GOpost.
"""

import argparse
import hashlib
import json
from pathlib import Path

import calibrate_stonex_video as ca
import cv2
import numpy as np
import refine_stonex_video as refine
from scipy.ndimage import maximum_filter1d
from scipy.optimize import least_squares, minimize
from scipy.spatial.transform import Rotation


def read_tags(raw):
    path = raw / "pano_calib.yaml"
    fs = cv2.FileStorage(str(path), cv2.FILE_STORAGE_READ)
    try:
        if not fs.isOpened():
            raise ValueError(f"Cannot read {path}")
        sn = fs.getNode("sn").string()
        serials = [
            s.split(":", 1)[1].strip()
            for s in (raw / "slam_calib.yaml").read_text().splitlines()
            if s.strip().startswith("sn:")
        ]
        if not sn or serials != [sn]:
            raise ValueError("Panorama and SLAM serials must match")
        sides = []
        for side in ["left", "right"]:
            ids = fs.getNode(side + "TagId").mat()
            pixels = fs.getNode(side + "TagPixel").mat()
            if ids is None or pixels is None or ids.size == 0 or pixels.size != 2 * ids.size:
                raise ValueError(f"Invalid tag counts on the {side}")
            ids = ids.ravel()
            if (
                not np.isfinite(ids).all()
                or (ids < 0).any()
                or (ids != np.floor(ids)).any()
                or len(np.unique(ids)) != len(ids)
                or not np.isfinite(pixels).all()
            ):
                raise ValueError(f"Invalid or duplicate tag IDs or invalid pixels on the {side}")
            pixels = pixels.reshape(-1, 2).astype(float)
            if (pixels < 0).any() or (pixels >= [6000, 3000]).any():
                raise ValueError(f"{side}: tag coordinates outside the tested panorama model")
            sides.append(dict(zip(ids.astype(int).tolist(), pixels, strict=True)))
        return sn, sides
    finally:
        fs.release()


F = 3000 / np.pi


def boards(P):
    # Hypotheses about the two regular five-column sectors in the observed X200GO data.
    # Keep all observed tags in the selected rows, even gross outliers.
    for first in (0, 537):
        indices = np.arange(first, first + 50).reshape(10, 5)
        if first == 0:
            indices = np.vstack((indices, np.arange(169, 174)))
        xy = []
        uv = []
        ids = []
        for j, row in enumerate(indices):
            for i, tag in enumerate(row):
                if tag in P:
                    xy.append([i - 2, j - 5])
                    uv.append(P[tag])
                    ids.append(tag)
        if len(xy) < 12:
            raise ValueError("Missing or incomplete five-column calibration sector")
        yield np.array(xy, dtype=float), np.array(uv), np.array(ids)


def normxy(uv, cam, model):
    u, v = uv.T
    x = (u % 3000 - 1500) / F
    y = (v - 1500) / F
    if model == "pano":
        return np.c_[np.tan(x), np.tan(y) / np.cos(x)]
    if model == "flat":
        return np.c_[x, y]
    if model == "fish":
        return cv2.fisheye.undistortPoints(
            (uv % [3000, 3000]).reshape(-1, 1, 2),
            np.array([[cam[3][0], 0, cam[2][0]], [0, cam[3][1], cam[2][1]], [0, 0, 1.0]]),
            cam[4],
        ).reshape(-1, 2)
    if model == "equidistant":
        r = np.hypot(x, y)
        return np.c_[x, y] * np.divide(np.tan(r), r, out=np.ones_like(r), where=r != 0)[:, None]
    raise ValueError(model)


def pixxy(q, c, model):
    x, y = q.T
    if model == "flat":
        return q * F + 1500
    if model == "pano":
        return np.c_[np.arctan(x), np.arctan(y / np.hypot(1, x))] * F + 1500
    if model == "fish":
        return ca.project(np.c_[q, np.ones(len(q))], c)[0]
    if model == "equidistant":
        r = np.hypot(x, y)
        return q * np.divide(np.arctan(r), r, out=np.ones_like(r), where=r != 0)[:, None] * F + 1500
    raise ValueError(model)


def homography(xy, uv, c, model, select):
    q = normxy(uv, c, model)

    def predict(flat):
        h = np.r_[flat, 1].reshape(3, 3)
        v = np.c_[xy, np.ones(len(xy))] @ h.T
        return pixxy(v[:, :2] / v[:, 2:], c, model)

    if select.sum() < 6:
        raise ValueError("Insufficient grid support")
    h, _ = cv2.findHomography(xy[select], q[select], cv2.LMEDS)
    if h is None:
        raise ValueError("Degenerate tag layout")
    sol = least_squares(
        lambda par: (predict(par) - uv % 3000)[select].ravel(), h.ravel()[:8], loss="soft_l1", f_scale=1.0
    )
    return predict(sol.x) - uv % 3000


def grid(P, c, model):
    for xy, uv, tags in boards(P):
        res = np.zeros_like(uv)
        for fold in range(3):
            test = xy[:, 1] % 3 == fold
            res[test] = homography(xy, uv, c, model, ~test)[test]
        yield tags, np.linalg.norm(res, axis=1)


def pano_rays(uv):
    x, y = ((uv - [3000, 1500]) / F).T
    return np.c_[np.sin(x) * np.cos(y), np.sin(y), np.cos(x) * np.cos(y)]


def epipolar_error(a, b, params):
    # Unit baseline: epipolar direction is observable but its magnitude is not.
    rot = Rotation.from_rotvec(params[:3]).as_matrix() @ np.diag([-1, 1, -1])
    t = np.r_[params[3:], -1]
    normal = np.cross(t, a)
    sine = np.sum(normal * (b @ rot.T), axis=1) / np.maximum(np.linalg.norm(normal, axis=1), 1e-12)
    return F * np.arcsin(np.clip(sine, -1, 1))


def stereo(left, right):
    ids = np.array(sorted(left.keys() & right.keys()))
    if len(ids) < 25:
        raise ValueError("Insufficient paired panorama tags")
    a, b = [pano_rays(np.array([tags[j] for j in ids])) for tags in (left, right)]
    errors = np.zeros(len(ids))
    # Hold out complete groups of consecutive IDs. Never use a held-out pair to find the pose.
    for fold in range(5):
        test = (ids // 5) % 5 == fold
        if not test.any():
            continue
        fit = least_squares(
            lambda h, keep=~test: epipolar_error(a[keep], b[keep], h), np.zeros(5), loss="soft_l1", f_scale=1.0
        )
        if not fit.success:
            raise RuntimeError(fit.message)
        errors[test] = abs(epipolar_error(a[test], b[test], fit.x))
    angles = np.arccos(np.clip(np.c_[a[:, 2], b[:, 2]], -1, 1))
    return ids, errors, angles


def panorama(folders, out):
    fingerprints = set()
    for folder in folders:
        meta = json.loads((folder / "study.json").read_text())
        raw = Path(meta["survey"])
        fingerprints.add(
            tuple(
                hashlib.sha256((raw / name).read_bytes()).hexdigest()
                for name in ["pano_calib.yaml", "slam_calib.yaml"]
            )
        )
    if len(fingerprints) != 1:
        raise ValueError("Separate the studies by calibration file before comparing")
    sn, sides = read_tags(raw)
    cams = list(ca.cams(raw))
    ids, residuals, angles = stereo(*sides)
    groups = []
    for model in ["flat", "equidistant", "fish", "pano"]:
        rows = [r for tags, cam in zip(sides, cams, strict=True) for _, r in grid(tags, cam, model)]
        r = np.concatenate(rows)
        groups.append(
            {
                "model": model,
                "count": len(r),
                "median_px": float(np.median(r)),
                "p90_px": float(np.quantile(r, 0.9)),
                "worst_px": float(r.max()),
            }
        )
    refine.write_table(out / "grids.csv", groups)
    summary = {
        "serial": sn,
        "pano_sha256": next(iter(fingerprints))[0],
        "left": len(sides[0]),
        "right": len(sides[1]),
        "common": len(ids),
        "epipolar_median_px": float(np.median(residuals)),
        "epipolar_p90_px": float(np.quantile(residuals, 0.9)),
        "epipolar_outliers_over_5px": ids[residuals > 5].tolist(),
        "median_bearing_deg": np.degrees(np.median(angles, axis=0)).tolist(),
        "pairs_in_both_active_fields": int(np.sum((angles <= 1.5).all(1))),
        "ids_in_both_active_fields": ids[(angles <= 1.5).all(1)].tolist(),
    }
    with (out / "panorama.json").open("x") as f:
        json.dump(summary, f, indent=2, allow_nan=False)
    return cams


def study(d, ci, p):
    meta = json.loads((d / "study.json").read_text())
    raw = Path(meta["survey"])
    tr = ca.ex.Trajectory(Path(meta["track"]))
    c = list(ca.cams(raw))[ci]
    ts = meta["origin"] + np.loadtxt(d / f"cam{ci + 1}.txt")[:, 1]
    for n, t in enumerate(ts):
        with np.load(d / f"edges{ci}_{n}.npz") as data:
            points = data["P"]
            field = data["d"]
        cam = c[:2] + (np.zeros(2), np.ones(2), np.zeros(4))
        unit, theta, _ = ca.reproject(points, tr, t, cam, p, ci)
        yield n, unit, theta, field


def project_field(view, c):
    _, unit, t, _ = view
    return c[2] + unit * c[3] * (1 + np.polynomial.polynomial.polyval(t * t, np.r_[0, c[4]]))[:, None]


def apply(c, dp):
    return c[:2] + (
        c[2] + dp[:2],
        c[3] + dp[2:4],
        c[4] + np.r_[dp[4:] / (np.mean(c[3]) * 1.5 ** np.array([2, 4])), 0.0, 0.0],
    )


def fit(views, c):
    def objective(dp):
        lens = apply(c, dp)
        loss = 0.5 * ((dp / scale) ** 2).sum()
        grad = dp / scale**2
        for view in train:
            _, unit, t, field = view
            uv = project_field(view, lens)
            dist, d = ca.sample(field, uv)
            z = np.exp(-0.5 * (dist / s) ** 2)
            loss += 1.0 - z.mean()
            g = d * (z * dist / (s * s))[:, None]
            grad[:2] += g.mean(0)
            grad[2:4] += (g * (uv - lens[2]) / lens[3]).mean(0)
            grad[4:] += np.mean(
                ((unit * lens[3] * g).sum(1) / np.mean(c[3]))[:, None] * (t[:, None] / 1.5) ** np.array([2, 4]), 0
            )
        return loss, grad

    train = [v for v in views if v[0] < ca.FIT]
    scale = np.array([9.0, 9.0, 10.0, 10.0, 14.0, 10.0])
    dp = np.zeros(6)
    for s in [8.0, 4.0, 2.0]:
        opt = minimize(
            objective,
            dp,
            jac=True,
            method="L-BFGS-B",
            bounds=list(zip(-scale, scale)),
            options={"maxiter": 80, "gtol": 1e-7},
        )
        if not opt.success:
            raise RuntimeError(opt.message)
        dp = opt.x
    return dp


def measure(views, c, train=False):
    return np.concatenate([ca.sample(v[3], project_field(v, c))[0] for v in views if (v[0] < ca.FIT) == train])


def radial_ceiling(views, c):
    # Optimistic bound, not a deployed camera model. Even allow the unknown
    # correction to be chosen using the test data independently for every survey.
    width = 0.002
    step = 0.125
    max_slope = 60.0
    delta = np.arange(-24, 24 + step / 2, step)
    bins = np.zeros((int(1.5 / width) + 1, len(delta)), dtype=np.int32)
    for v in views:
        if v[0] not in ca.TEST:
            continue
        _, unit, t, field = v
        base = project_field(v, c)
        # Express the common radial displacement at the mean focal length, preserving fx/fy.
        direction = unit / np.maximum(t[:, None], 1e-12) * (c[3] / np.mean(c[3]))
        if (t > 1.5).any() or (base < 26).any() or (base >= np.array(field.shape[::-1]) - 27).any():
            raise ValueError("The bound requires all trial rays to remain within the sampled image")
        index = (t / width).astype(int)
        # A bilinear lookup has gradient norm at most sqrt(2)*max adjacent slope.
        adjacent = max(np.abs(np.diff(field.astype(np.int16), axis=a)).max() for a in range(2)) / 4
        slack = (step / 2 + max_slope * width / 2) * np.sqrt(2) * adjacent * max(c[3]) / np.mean(c[3])
        for i, shift in enumerate(delta):
            e = ca.sample(field, base + direction * shift)[0]
            bins[:, i] += np.bincount(index[e < 3 + slack], minlength=len(bins)).astype(np.int32)
    jumps = int(np.ceil((max_slope * width + step) / step))
    best = bins[0]
    for counts in bins[1:]:
        best = counts + maximum_filter1d(best, size=2 * jumps + 1, mode="nearest")
    return int(best.max())


def diagnose(folders, p, out):
    cams = panorama(folders, out)
    lenses = []
    radii = []
    results = {d: [[], [], []] for d in folders}
    bound = {d: 0 for d in folders}
    for ci, c in enumerate(cams):
        groups = [list(study(d, ci, p)) for d in folders]
        dp = fit([view for group in groups for view in group], c)
        trial = apply(c, dp)
        lenses.append(np.concatenate(trial[2:]).tolist())
        for label, lens in zip(["nominal", "trial"], [c, trial], strict=True):
            t = np.linspace(0, 1.5, 1501)
            k = lens[4]
            slopes = 1 + np.polynomial.polynomial.polyval(t * t, np.r_[0, k * np.array([3, 5, 7, 9])])
            radii.append(
                {
                    "camera": ci + 1,
                    "model": label,
                    "min_slope": slopes.min(),
                    "max_slope": slopes.max(),
                    "radius_at_1_5_px": 1.5
                    * lens[3].mean()
                    * (1 + np.polynomial.polynomial.polyval(2.25, np.r_[0, k])),
                }
            )
        for d, views in zip(folders, groups, strict=True):
            bound[d] += radial_ceiling(views, c)
            for j, lens in enumerate([c, c[:4] + (np.zeros(4),), trial]):
                results[d][j].append(measure(views, lens))
    with (out / "lenses.json").open("x") as f:
        json.dump(lenses, f, indent=2, allow_nan=False)
    refine.write_table(out / "radial.csv", radii)
    rows = []
    for folder, values in results.items():
        nominal, flat, trial = [np.concatenate(group) for group in values]
        rows.append(
            {
                "survey": folder.name,
                "edges": len(nominal),
                "previous_px": np.median(nominal),
                "equidistant_px": np.median(flat),
                "trial_px": np.median(trial),
                "previous_lt3": np.mean(nominal < 3),
                "trial_lt3": np.mean(trial < 3),
                "radial_bound_lt3": bound[folder] / len(nominal),
            }
        )
    refine.write_table(out / "geometry.csv", rows)


def coverage(folder):
    old = ca.read_cloud(folder / "extended.ply")
    trial = ca.read_cloud(folder / "lens.ply")
    if not np.array_equal(old["xyz"], trial["xyz"]) or not np.array_equal(old["i"], trial["i"]):
        raise ValueError(f"{folder}: the XYZ and intensity records must match")
    return {
        "survey": folder.name,
        "points": len(old),
        "previous_valid": int(old["v"].sum()),
        "trial_valid": int(trial["v"].sum()),
        "gained": int(((old["v"] == 0) & (trial["v"] == 1)).sum()),
        "lost": int(((old["v"] == 1) & (trial["v"] == 0)).sum()),
        "previous_coverage": old["v"].mean(),
        "trial_coverage": trial["v"].mean(),
    }


def main():
    cv2.setNumThreads(1)
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("command", choices=["audit", "coverage"])
    ap.add_argument("output", type=Path)
    ap.add_argument("folders", type=Path, nargs="+")
    ap.add_argument(
        "--pose",
        type=Path,
        default=Path(__file__).resolve().parents[1] / "Docs/Reference/StonexVideo/parameters.txt",
    )
    args = ap.parse_args()
    if args.command == "audit" and not args.pose.is_file():
        ap.error("Supply the calibrated parameters.txt with --pose (see Docs/Reference/README.md)")
    args.output.mkdir(exist_ok=True, parents=True)
    if args.command == "audit":
        diagnose(args.folders, np.loadtxt(args.pose), args.output)
    else:
        refine.write_table(args.output / "coverage.csv", [coverage(d) for d in args.folders])


if __name__ == "__main__":
    main()
