"""Score vendor SLAM engine runs (optimised_*.bin) or CloudScope trajectory.csv files against the surveyed plates.

The factory returns on each confirmed plate were projected with the REAL_SLAM keyframe pose
of their timestamp. Every return is moved into the body frame with that pose and back out
with the pose of the run at the same instant, so the plate centre is re-placed in each run
without re-detection. A 7-parameter similarity to the survey gives the fit residual and the
leave-one-out error of every plate.
"""

import argparse
import csv
from pathlib import Path

import numpy as np
from scipy.spatial.transform import Rotation, Slerp

POSE = np.dtype([("index", "<u4"), ("time", "<f8"), ("xyz", "<f8", 3), ("xyzw", "<f4", 4)])
GPS_EPOCH, WEEK = 315964800, 7*86400


class Poses:
    def __init__(self, path, reference_minus_utc=18):
        if path.suffix.lower() == ".csv":
            # CloudScope trajectory.csv: UTC unix time, position, xyzw quaternion.
            rows = np.loadtxt(path, delimiter=",", skiprows=1, ndmin=2)
            self.t = (rows[:, 0] + reference_minus_utc - GPS_EPOCH) % WEEK
            self.xyz, quats = rows[:, 1:4], rows[:, 4:8]
        else:
            p = np.fromfile(path, POSE)
            p = p[np.argsort(p["time"])]
            self.t, self.xyz, quats = p["time"], p["xyz"], p["xyzw"].astype(float)
        self.slerp = Slerp(self.t, Rotation.from_quat(quats))

    def at(self, t):
        t = np.clip(t, self.t[0], self.t[-1])
        return np.array([np.interp(t, self.t, a) for a in self.xyz.T]).T, self.slerp(t)


def similarity(src, dst):
    cs, cd = src.mean(0), dst.mean(0)
    a, b = src-cs, dst-cd
    u, s, vt = np.linalg.svd(b.T @ a)
    d = np.diag([1, 1, np.sign(np.linalg.det(u @ vt))])
    r = u @ d @ vt
    k = (s * np.diag(d)).sum() / (a**2).sum()
    return lambda x: k * (x-cs) @ r.T + cd, k


def main(args):
    with args.surveyed.open() as f:
        survey = {r["id"]: np.array([float(r[k]) for k in ("eov_y", "eov_x", "h")]) for r in csv.DictReader(f)}
    with args.matches.open() as f:
        centres = {r["id"]: np.array([float(r["local_"+k]) for k in "xyz"]) for r in csv.DictReader(f)}
    ids = [i for i in centres if i in survey]
    ref = Poses(args.reference)
    returns = {}
    for tid in ids:
        with np.load(args.crops/f"target_{tid}.npz") as crop:
            near = np.linalg.norm(crop["xyz"]-centres[tid], axis=1) < args.radius
            xyz, t = crop["xyz"][near], crop["t"][near]
        loc, rot = ref.at(t)
        returns[tid] = (t, rot.inv().apply(xyz-loc), xyz.mean(0))
    truth = np.array([survey[i] for i in ids])
    rows = []
    for run in args.runs:
        poses = Poses(run)
        placed = []
        for tid in ids:
            t, body, mean = returns[tid]
            loc, rot = poses.at(t)
            placed.append(centres[tid] + (loc + rot.apply(body)).mean(0) - mean)
        placed = np.array(placed)
        fit, scale = similarity(placed, truth)
        res = fit(placed) - truth
        loo = np.array([similarity(np.delete(placed, i, 0), np.delete(truth, i, 0))[0](placed[i]) - truth[i]
                        for i in range(len(ids))])
        rms = lambda e, s: float(np.sqrt((e[:, s]**2).sum(1).mean()))
        row = dict(run=Path(run).parent.name if run.suffix == ".bin" or run.name == "trajectory.csv" else run.stem, plates=len(ids), scale_ppm=round((scale-1)*1e6),
                   fit_h=rms(res, slice(0, 2)), fit_v=rms(res, slice(2, 3)),
                   loo_h=rms(loo, slice(0, 2)), loo_v=rms(loo, slice(2, 3)), loo_3d=rms(loo, slice(0, 3)))
        row.update({f"loo_{i}": float(np.linalg.norm(e)) for i, e in zip(ids, loo)})
        rows.append(row)
        print(" ".join(f"{k} {v:.3f}" if isinstance(v, float) else f"{k} {v}" for k, v in row.items()), flush=True)
    if args.output:
        with args.output.open("w", newline="") as f:
            w = csv.DictWriter(f, fieldnames=rows[0])
            w.writeheader()
            w.writerows(rows)


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    for key in ("reference", "surveyed", "matches", "crops"):
        p.add_argument(key, type=Path)
    p.add_argument("runs", nargs="+", type=Path)
    p.add_argument("--radius", type=float, default=.12)
    p.add_argument("--output", type=Path)
    main(p.parse_args())
