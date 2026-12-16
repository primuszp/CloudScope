"""Evaluate landmark-constrained rig corrections on disjoint X200GO frames.

Input directories are produced by calibrate_stonex_video.py prepare. Research
only: a candidate does not change the renderer or the original survey.
"""

import argparse
import csv
import json
from pathlib import Path

import calibrate_stonex_video as ca
import cv2
import numpy as np
from scipy.optimize import minimize
from scipy.spatial import cKDTree


def survey(d):
    m = json.loads((d / "study.json").read_text())
    return m, Path(m["survey"]), ca.ex.Trajectory(Path(m["track"]))


def segments(world, uv, z, image, mask, coarse=False):
    # locate actual elongated contrast boundaries
    if coarse:
        local = cv2.createCLAHE(clipLimit=3.0, tileGridSize=(16, 16)).apply(image)
        image = cv2.resize(local, (1500, 1500), interpolation=cv2.INTER_AREA)
    lines = cv2.createLineSegmentDetector(1).detect(image)[0]
    if lines is None:
        return
    if coarse:
        lines = lines * 2 + 0.5
    tree = cKDTree(uv)
    for x, y, X, Y in lines.reshape(-1, 4):
        axis = np.array([X - x, Y - y])
        length = np.linalg.norm(axis)
        if length < (30 if coarse else 24):
            continue
        start = np.array([x, y])
        unit = axis / length
        normal = np.array([-unit[1], unit[0]])
        for seg in np.array_split(np.linspace(0, length, round(length) + 1), max(1, round(length / 80))):
            half = (seg[-1] - seg[0]) * 0.5
            center = start + np.mean(seg) * unit
            if mask[int(center[1]), int(center[0])]:
                continue
            idx = np.array(tree.query_ball_point(center, np.hypot(half + 2, 16)), int)
            if len(idx) < 3:
                continue
            rel = uv[idx] - center
            along = rel @ unit
            off = rel @ normal
            ok = np.where((abs(along) <= half + 2) & (abs(off) < 16))[0]
            if len(ok) < 3:
                continue
            # Robust line support among depth discontinuities at a comparable range
            order = ok[np.argsort(z[idx[ok]])]
            d = z[idx[order]]
            candidates = []
            for g in np.split(order, np.where(np.diff(d) > 0.25 + 0.025 * d[:-1])[0] + 1):
                if len(g) < 3:
                    continue
                for j in g:
                    h = g[abs(off[g] - off[j]) < 3]
                    if len(h) < 3 or np.ptp(along[h]) < max(12, half * 0.8):
                        continue
                    a = along[h] - np.mean(along[h])
                    if abs(a @ off[h]) > 0.16 * (a @ a):
                        continue
                    if np.ptp(z[idx[h]]) > 0.55 + np.mean(z[idx[h]]) * 0.07:
                        continue
                    score = np.ptp(along[h]) * np.sqrt(len(h))
                    candidates.append((score, idx[h]))
            if candidates:
                support = max(candidates, key=lambda x: x[0])[1]
                yield np.mean(world[support], 0), center, normal, half


def project(world, track, time, camera, x, ci):
    # Both cameras share the same small lever-arm correction in the scanner body frame.
    model = (camera[0], camera[1] + x[7:10] / 1000, *camera[2:])
    return ca.reproject(world, track, time, model, x[:7], ci)


def coherence(uv, depth):
    # A tree trunk or board edge should have aligned neighbors at similar range.
    if len(uv) < 4:
        return np.zeros(len(uv), bool)
    dist, idx = cKDTree(uv).query(uv, k=min(10, len(uv)))
    keep = (dist < 25) & (abs(depth[idx] - depth[:, None]) < 0.15 + 0.04 * depth[:, None])
    offsets = uv[idx] - uv[:, None]
    offsets = (offsets - (offsets * keep[:, :, None]).sum(1)[:, None] / keep.sum(1)[:, None, None]) * keep[
        :, :, None
    ]
    eig = np.linalg.eigvalsh(offsets.transpose(0, 2, 1) @ offsets)
    return (keep.sum(1) >= 4) & (eig[:, 1] > 150) & (eig[:, 0] < 0.16 * eig[:, 1])


def observations(folder, profile):
    m, raw, tr = survey(folder)
    for ci, c in enumerate(ca.cams(raw)):
        mask = ca.mask_for(raw, ci + 1)
        ts = np.loadtxt(folder / f"cam{ci + 1}.txt")[:, 1] + m["origin"]
        for n, t in enumerate(ts):
            with np.load(folder / f"edges{ci}_{n}.npz") as a:
                w = a["P"]
                dist = a["d"]
            if not len(w):
                raise ValueError(f"No depth edges in {folder}, camera {ci + 1}, frame {n}")
            uv, _, depth = project(w, tr, t, c, profile, ci)
            image = cv2.imread(str(folder / f"cam{ci + 1}_{n}.ppm"), 0)
            matches = [m for coarse in (False, True) for m in segments(w, uv, depth, image, mask, coarse)]
            if matches:
                points, center, normals, _ = map(np.array, zip(*matches))
            else:
                points, center, normals = np.empty((0, 3)), np.empty((0, 2)), np.empty((0, 2))
            allw = np.vstack([w, points])

            def ray(q, world=allw, track=tr, time=t, camera=c, index=ci):
                return project(world, track, time, camera, q, index)[0]

            yield n, ray, coherence(uv, depth), center, normals, dist


def linearize(frames, base):
    for n, ray, good, center, normals, d in frames:
        if n >= ca.FIT:
            continue
        uv = ray(base)
        jac = np.stack([(ray(base + e) - ray(base - e)) / 0.2 for e in np.eye(10) * 0.1], axis=2)
        k = len(good)
        yield uv[:k], jac[:k], good, uv[k:] - center, jac[k:], normals, d


def solve(train, rig=None):
    def obj(dp):
        cost = 0.006 * np.sum((dp / scale) ** 2)
        grad = 0.012 * dp / scale**2
        for u, j, good, b, bj, N, D in train:
            dist, slope = ca.sample(D, u + j @ dp)
            weight = 1 + good * 4.0
            weight /= weight.sum()
            z = weight * np.exp(-0.5 * (dist / 4) ** 2)
            cost += 1 - z.sum()
            grad += np.einsum("ij,ijk->ik", slope, j).T @ (dist * z / 16)
            if len(b):
                h = np.sum((b + bj @ dp) * N, axis=1)
                # soft-L1 on the signed line distances, equal upper bound per view
                weight = 0.10 / max(4, len(h))
                root = np.sqrt(1 + (h / 4) ** 2)
                cost += weight * np.sum(root - 1)
                grad += weight * np.einsum("ij,ijk->ik", N, bj).T @ (h / root) / 16
        return cost, grad

    scale = np.r_[np.full(6, 3), 6, np.full(3, 10)]

    if rig is None:
        fit = minimize(
            obj,
            np.zeros(10),
            method="L-BFGS-B",
            jac=True,
            bounds=list(zip(-scale * 2, scale * 2)),
            options={"maxiter": 80},
        )
        if not fit.success:
            raise RuntimeError(fit.message)
        return fit.x
    a, b = rig
    # Rigid small-angle variant freezes translation and couples both cameras.
    M = np.zeros((10, 4))
    M[:3, :3] = a[0].T
    M[3:6, :3] = b[0].T
    M[6, 3] = 1

    def rigid(v):
        f, g = obj(M @ v)
        return f, M.T @ g

    fit = minimize(
        rigid,
        np.zeros(4),
        method="L-BFGS-B",
        jac=True,
        bounds=[(-6, 6)] * 3 + [(-12, 12)],
        options={"maxiter": 80},
    )
    if not fit.success:
        raise RuntimeError(fit.message)
    return M @ fit.x


def evaluate(frames, q):
    rows = []
    lines = []
    for n, ray, good, center, normals, dist in frames:
        if n not in ca.TEST:
            continue
        uv = ray(q)
        k = len(good)
        rows.append(ca.sample(dist, uv[:k])[0])
        lines.extend(abs(np.sum((uv[k:] - center) * normals, axis=1)))
    r = np.concatenate(rows)
    return {
        "edges": len(r),
        "median_px": float(np.median(r)),
        "within5": float(np.mean(r <= 5)),
        "lines": len(lines),
        "line_median_px": float(np.median(lines)) if lines else None,
    }


def write_table(file, rows):
    with file.open("x", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f, fieldnames=rows[0].keys(), lineterminator="\n")
        writer.writeheader()
        writer.writerows(rows)


def calibrate(folders, profile, out):
    base = np.r_[np.loadtxt(profile), 0.0, 0.0, 0.0]
    if base.shape != (10,) or not np.isfinite(base).all():
        raise ValueError("Invalid parent profile")
    data = [list(observations(d, base)) for d in folders]
    train = [a for group in data for a in linearize(group, base)]
    if not any(len(item[4]) > 0 for item in train):
        raise ValueError("No line correspondences for calibration")
    rig = list(ca.cams(survey(folders[0])[1]))
    models = {"previous": base, "rigid": base + solve(train, rig), "joint": base + solve(train)}
    rows = []
    for folder, frames in zip(folders, data, strict=True):
        count = sum(len(line) for n, _, _, _, line, _ in frames if n < ca.FIT)
        for name, q in models.items():
            row = {"survey": folder.name, "profile": name, "training_segments": count, **evaluate(frames, q)}
            rows.append(row)
            print(row, flush=True)
    write_table(out / "geometry.csv", rows)
    with (out / "profiles.json").open("x") as f:
        json.dump({name: q.tolist() for name, q in models.items()}, f, indent=2, allow_nan=False)


def coverage(d, p):
    meta, raw, tr = survey(d)
    old = ca.read_cloud(d / "fusion.ply")
    new = ca.read_cloud(d / "extended.ply")
    times = np.load(d / "time.npz")["t"]
    if (
        len(times) != len(old)
        or not np.array_equal(old["xyz"], new["xyz"])
        or not np.array_equal(old["i"], new["i"])
    ):
        raise ValueError(f"{d}: point sets must be identical")
    # Reserve an exposure outside the dense window AND outside the 1-in-4 extended schedule.
    # Restrict to points early enough that this frame could not have been sampled.
    samples = []
    added = []
    for ci, c in enumerate(ca.cams(raw)):
        clock = np.loadtxt(d / f"cam{ci + 1}.txt")
        n = next(
            (k for k in reversed(ca.TEST) if int(clock[k, 0]) % 4 != 0 and clock[k, 1] > meta["start"] + 0.65),
            None,
        )
        if n is None:
            continue
        t = clock[n, 1] + p[6] / 1000
        use = (times < min(0.6, t - meta["start"] - 0.50)) & (new["v"] != 0)
        if not np.any(use):
            continue
        im = cv2.imread(str(d / f"cam{ci + 1}_{n}.ppm"))
        visible, rgb = ca.reference(
            new["xyz"][use],
            np.load(d / f"{n}.npz")["world"],
            tr,
            meta["origin"] + clock[n, 1],
            c,
            p,
            ci,
            ca.mask_for(raw, ci + 1),
            im,
        )
        common = visible & (old["v"][use] != 0)
        recovered = visible & ~common
        samples.append(
            np.column_stack([np.mean(abs(data["rgb"][use][common] - rgb[common]), 1) for data in [old, new]])
        )
        added.extend(np.mean(abs(new["rgb"][use][recovered] - rgb[recovered]), 1))
    if not samples:
        raise ValueError(f"{d}: no independent color observations")
    errors = np.vstack(samples)
    if not len(errors):
        raise ValueError(f"{d}: no common observations")
    return {
        "survey": d.name,
        "points": len(old),
        "rgb_before": int(old["v"].sum()),
        "rgb_after": int(new["v"].sum()),
        "gained": int(((old["v"] == 0) & (new["v"] != 0)).sum()),
        "lost": int(((old["v"] != 0) & (new["v"] == 0)).sum()),
        "rgb_common": len(errors),
        "mae_before": errors[:, 0].mean(),
        "mae_after": errors[:, 1].mean(),
        "rgb_added": len(added),
        "mae_added": np.mean(added) if added else None,
    }


def main():
    cv2.setNumThreads(1)
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("command", choices=["fit", "check"])
    ap.add_argument("profile", type=Path)
    ap.add_argument("output", type=Path)
    ap.add_argument("folders", type=Path, nargs="+")
    a = ap.parse_args()
    a.output.mkdir(exist_ok=True, parents=True)
    if a.command == "fit":
        calibrate(a.folders, a.profile, a.output)
    else:
        write_table(a.output / "coverage.csv", [coverage(d, np.loadtxt(a.profile)) for d in a.folders])


if __name__ == "__main__":
    main()
