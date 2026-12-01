"""Search a whole X200GO LAS export for square checkerboard ground targets.

Pass 1 keeps near-black returns (intensity <= 2) on the ground close to the scanner and
clusters them into blobs the size of a target's black triangles. Pass 2 gathers every return
around each blob and runs the checker detector, so only the black/white saddle pattern
survives. Output: candidates.csv with local x, y, z, score and the black fraction.
"""

import argparse
import csv
from pathlib import Path

import numpy as np
from scipy.sparse import coo_matrix
from scipy.sparse.csgraph import connected_components
from scipy.spatial import cKDTree

from crop_stonex_targets import POSE, las_parts
from detect_stonex_targets import detect

CHUNK = 20_000_000


def chunks(folder):
    for m, scale, shift in las_parts(folder):
        for lo in range(0, len(m), CHUNK):
            c = m[lo:lo+CHUNK]
            yield c, c["X"]*scale+shift


def blobs(folder, poses, args):
    dark = []
    for c, xyz in chunks(folder):
        sel = c["I"] <= args.black
        c, xyz = c[sel], xyz[sel]
        p = poses["xyz"][np.searchsorted(poses["t"], c["t"]).clip(0, len(poses)-1)]
        near = (np.hypot(*(xyz[:, :2]-p[:, :2]).T) < args.range) & (xyz[:, 2] < p[:, 2]-args.below)
        dark.append(xyz[near])
    dark = np.concatenate(dark)
    cell = .04
    u, count = np.unique(np.floor(dark[:, :2]/cell).astype(np.int64), axis=0, return_counts=True)
    u, count = u[count >= 3], count[count >= 3]
    pairs = cKDTree(u).query_pairs(1.5, output_type="ndarray")
    _, label = connected_components(coo_matrix((np.ones(len(pairs)), (pairs[:, 0], pairs[:, 1])),
                                               shape=(len(u),)*2), directed=False)
    area, weight = np.bincount(label)*cell*cell, np.bincount(label, weights=count)
    centre = np.column_stack([np.bincount(label, weights=(u[:, k]+.5)*cell*count) for k in (0, 1)])/weight[:, None]
    keep = (area >= .004) & (area <= .15) & (weight >= 60)
    centre = centre[keep]
    # The two black triangles of one plate can form separate blobs: merge blobs closer than 0.5 m.
    pairs = cKDTree(centre).query_pairs(.5, output_type="ndarray")
    _, label = connected_components(coo_matrix((np.ones(len(pairs)), (pairs[:, 0], pairs[:, 1])),
                                               shape=(len(centre),)*2), directed=False)
    centre = np.column_stack([np.bincount(label, weights=centre[:, k])/np.bincount(label) for k in (0, 1)])
    print(f"{len(dark)} dark ground returns, {len(centre)} target-sized blobs", flush=True)
    return centre


def main(args):
    folder = args.data/"REAL_SLAM"
    poses = np.fromfile(next(folder.glob("optimised_*.bin")), POSE)
    centres = blobs(folder, poses, args)
    tree = cKDTree(centres)
    found = [[] for _ in centres]
    cells = np.unique(np.floor(centres).astype(np.int64)@[1, 1 << 32])
    for c, xyz in chunks(folder):
        keys = np.floor(xyz[:, :2]).astype(np.int64)
        near = np.zeros(len(xyz), bool)
        for dx in (-1, 0, 1):
            for dy in (-1, 0, 1):
                near |= np.isin((keys+[dx, dy])@[1, 1 << 32], cells)
        idx = np.flatnonzero(near)
        dist, k = tree.query(xyz[idx, :2])
        idx, k = idx[dist < args.window], k[dist < args.window]
        for j in np.unique(k):
            sel = idx[k == j]
            found[j].append(np.column_stack([xyz[sel], c["I"][sel]]))
    out = []
    for centre, points in zip(centres, found):
        a = np.concatenate(points)
        xy, z, score, _, _ = detect(a[:, :3], a[:, 3], centre, args.window, args.size)
        near = np.hypot(*(a[:, :2]-xy).T) < args.size*.4
        ground = near & (a[:, 2] < z+.05)
        out.append(dict(x=round(float(xy[0]), 4), y=round(float(xy[1]), 4), z=round(z, 4), score=round(score, 2),
                        black=round(float((a[ground, 3] <= args.black).mean()) if ground.any() else 0., 3)))
    out.sort(key=lambda r: -r["score"])
    with args.out.open("w", newline="") as f:
        w = csv.DictWriter(f, fieldnames=out[0])
        w.writeheader()
        w.writerows(out)
    print(f"{sum(r['score'] >= args.min_score for r in out)} candidates with score >= {args.min_score}")


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("data", type=Path, help="survey folder with REAL_SLAM")
    p.add_argument("out", type=Path)
    p.add_argument("--black", type=float, default=2)
    p.add_argument("--range", type=float, default=12)
    p.add_argument("--below", type=float, default=.4, help="minimum depth of ground below the pose (m)")
    p.add_argument("--window", type=float, default=.6)
    p.add_argument("--size", type=float, default=.28)
    p.add_argument("--min-score", type=float, default=8)
    main(p.parse_args())
