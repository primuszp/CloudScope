"""Detect the square 2x2 checkerboard ground targets in cropped X200GO intensity data.

The targets are about 0.25-0.3 m plates whose diagonal quadrants are black and white; the
centre is the saddle point where the black triangles meet. Ground points are rasterised at
1 cm, a rotation-invariant checker kernel is correlated over the search area, and the peak is
refined to sub-centimetre precision.
"""

import argparse
import csv
from pathlib import Path

import numpy as np
from scipy.ndimage import minimum_filter
from scipy.signal import fftconvolve

CELL = .01


def ground_raster(xyz, intensity, centre, radius, cell=CELL):
    x = xyz-np.r_[centre, 0]
    keep = (np.abs(x[:, 0]) < radius) & (np.abs(x[:, 1]) < radius)
    x, intensity = x[keep], intensity[keep].astype(float)
    coarse, nc = .25, int(np.ceil(2*radius/.25))
    cx = ((x[:, :2]+radius)/coarse).astype(int).clip(0, nc-1)
    low = np.full((nc, nc), np.inf)
    np.minimum.at(low, (cx[:, 1], cx[:, 0]), x[:, 2])
    low = minimum_filter(low, 3)
    ground = x[:, 2]-low[cx[:, 1], cx[:, 0]] < .08
    n = int(round(2*radius/cell))
    ix = ((x[ground, :2]+radius)/cell).astype(int).clip(0, n-1)
    s, c = np.zeros((n, n)), np.zeros((n, n))
    np.add.at(s, (ix[:, 1], ix[:, 0]), intensity[ground])
    np.add.at(c, (ix[:, 1], ix[:, 0]), 1)
    return s, c, x[ground]


def kernels(half, cell=CELL):
    r = np.arange(-half, half+1)*cell
    gx, gy = np.meshgrid(r, r)
    rho, phi = np.hypot(gx, gy), np.arctan2(gy, gx)
    ring = (rho > .02) & (rho < half*cell)
    for theta in np.radians(np.arange(0, 90, 5)):
        quadrant = (np.floor(((phi-theta) % (2*np.pi))/(np.pi/2))).astype(int)
        yield [(ring & (quadrant == q)).astype(float) for q in range(4)]


def detect(xyz, intensity, centre, radius, size, cell=CELL):
    s, c, ground = ground_raster(xyz, intensity, centre, radius, cell)
    half = int(round(size*.4/cell))
    ones = np.ones((2*half+1,)*2)
    count = fftconvolve((c > 0).astype(float), ones, "same")
    filled = np.where(c > 0, s/np.maximum(c, 1), 0)
    w = (c > 0).astype(float)
    best = np.zeros_like(s)
    for quadrants in kernels(half, cell):
        # Both opposite quadrants must be brighter than both of the others: a straight edge or a
        # corner of the road leaves one pair split and scores near zero.
        q = [fftconvolve(filled*w, k[::-1, ::-1], "same")/np.maximum(fftconvolve(w, k[::-1, ::-1], "same"), 1)
             for k in quadrants]
        checker = np.maximum(np.minimum(q[0], q[2])-np.maximum(q[1], q[3]),
                             np.minimum(q[1], q[3])-np.maximum(q[0], q[2]))
        best = np.maximum(best, checker)
    coverage = count/ones.size
    best[coverage < .6] = 0
    n = best.shape[0]
    j, i = np.unravel_index(best.argmax(), best.shape)
    peak = best[j, i]
    # Second best peak at least three target sizes away, as a confidence measure.
    gy, gx = np.mgrid[:n, :n]
    away = np.hypot(gx-i, gy-j) > 3*size/cell
    second = best[away].max() if away.any() else 0
    di = dj = 0.
    if 0 < i < n-1 and 0 < j < n-1:
        l, m, r = best[j, i-1:i+2]
        di = .5*(l-r)/(l-2*m+r) if l-2*m+r < 0 else 0
        l, m, r = best[j-1:j+2, i]
        dj = .5*(l-r)/(l-2*m+r) if l-2*m+r < 0 else 0
    xy = np.array([(i+.5+di)*cell-radius, (j+.5+dj)*cell-radius])
    near = np.hypot(*(ground[:, :2]-xy).T) < size/2
    z = float(np.median(ground[near, 2])) if near.any() else np.nan
    return xy+centre, z, float(peak), float(second), best


def main(args):
    with (args.crops/"crops.csv").open() as f:
        ids = [r["id"] for r in csv.DictReader(f)]
    rows = []
    for tid in ids:
        d = np.load(args.crops/f"target_{tid}.npz")
        xy, z, peak, second, _ = detect(d["xyz"], d["intensity"], d["predicted"], args.radius, args.size)
        rows.append(dict(id=tid, x=round(float(xy[0]), 4), y=round(float(xy[1]), 4), z=round(z, 4),
                         score=round(peak, 2), ratio=round(peak/max(second, 1e-9), 2),
                         offset_m=round(float(np.hypot(*(xy-d["predicted"]))), 2)))
        print(" ".join(f"{k}={v}" for k, v in rows[-1].items()), flush=True)
    with (args.crops/"detections.csv").open("w", newline="") as f:
        w = csv.DictWriter(f, fieldnames=rows[0])
        w.writeheader()
        w.writerows(rows)


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("crops", type=Path, help="crop_stonex_targets.py output folder")
    p.add_argument("--radius", type=float, default=4.5)
    p.add_argument("--size", type=float, default=.28, help="target plate side length (m)")
    main(p.parse_args())
