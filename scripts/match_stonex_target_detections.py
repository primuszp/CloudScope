"""Pair whole-route checker detections with the surveyed EOV targets and measure trajectory error.

Each target's GNSS-predicted local position (crop_stonex_targets.py) seeds a nearest-candidate
search. With the pairs, a single rigid transform (yaw, translation, height offset) maps the
vendor local frame onto EOV; residuals of that fit are the vendor trajectory's accumulated
error at each target, since the factory solution uses no RTK or control.
"""

import argparse
import csv
from pathlib import Path

import numpy as np

from crop_stonex_targets import rigid2d


def main(args):
    with args.candidates.open() as f:
        cand = np.array([[float(r[k]) for k in ("x", "y", "z", "score", "black")] for r in csv.DictReader(f)])
    cand = cand[(cand[:, 3] >= args.min_score) & (cand[:, 4] >= args.min_black)]
    pairs = []
    for path in sorted(args.crops.glob("target_*.npz")):
        with np.load(path) as d:
            dist = np.hypot(*(cand[:, :2]-d["predicted"]).T)
            k = int(dist.argmin())
            if dist[k] <= args.radius:
                pairs.append((path.stem[7:], d["eov"], cand[k], float(dist[k])))
    print(f"{len(pairs)} targets paired with detections")
    local = np.array([p[2][:3] for p in pairs])
    eov = np.array([p[1] for p in pairs])
    use = np.ones(len(pairs), bool)
    for _ in range(3):
        r, s = rigid2d(local[use, :2], eov[use, :2])
        dz = np.median(eov[use, 2]-local[use, 2])
        res = np.column_stack([local[:, :2]@r.T+s-eov[:, :2], local[:, 2]+dz-eov[:, 2]])
        use = np.hypot(*res[:, :2].T) < max(args.outlier, 3*np.median(np.hypot(*res[use, :2].T)))
    rows = [dict(id=tid, local_x=c[0], local_y=c[1], local_z=c[2], score=c[3], black=c[4], gnss_offset_m=round(g, 2),
                 dE=round(float(e[0]), 3), dN=round(float(e[1]), 3), dH=round(float(e[2]), 3), used=bool(u))
            for (tid, _, c, g), e, u in zip(pairs, res, use)]
    for row in rows:
        print(" ".join(f"{k}={v}" for k, v in row.items() if not k.startswith("local")))
    h = np.hypot(*res[use, :2].T)
    print(f"Rigid fit on {use.sum()} targets: horizontal RMS {np.sqrt(np.mean(h**2)):.3f} m, max {h.max():.3f} m, "
          f"height RMS {np.sqrt(np.mean(res[use, 2]**2)):.3f} m, yaw {np.degrees(np.arctan2(r[1, 0], r[0, 0])):.3f} deg")
    with args.out.open("w", newline="") as f:
        w = csv.DictWriter(f, fieldnames=rows[0])
        w.writeheader()
        w.writerows(rows)


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("candidates", type=Path)
    p.add_argument("crops", type=Path)
    p.add_argument("out", type=Path)
    p.add_argument("--min-score", type=float, default=8)
    p.add_argument("--min-black", type=float, default=.15)
    p.add_argument("--radius", type=float, default=8)
    p.add_argument("--outlier", type=float, default=1.)
    main(p.parse_args())
