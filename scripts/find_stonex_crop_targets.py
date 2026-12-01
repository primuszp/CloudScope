"""Find checkerboard centres in GNSS-seeded LAS crops for subsequent replay checks."""

import argparse
import csv
from pathlib import Path

import numpy as np
from scipy.spatial import cKDTree

from check_stonex_surveyed_targets import measure_plate
from detect_stonex_targets import CELL


def candidates(xyz, intensity, prediction, raster_cell=CELL, min_score=8.):
    # Dark road returns identify small search areas even on a tilted road.
    cell = .12
    ij = np.floor((xyz[:, :2]-prediction)/cell).astype(int)
    origin = ij.min(axis=0)
    ij -= origin
    width = ij[:, 0].max()+1
    keys = ij[:, 0] + width*ij[:, 1]
    counts = np.bincount(keys)
    floor = np.full(len(counts), np.inf)
    np.minimum.at(floor, keys, xyz[:, 2])
    dark = (intensity <= 2) & (xyz[:, 2] <= floor[keys]+.15)
    weights = np.bincount(keys[dark], minlength=len(counts))
    bins = np.flatnonzero((weights >= 5) & (weights >= .10*counts))
    tree = cKDTree(xyz[:, :2])
    searched, found = [], []
    for key in bins[np.argsort(-weights[bins], kind="stable")]:
        xy = prediction + (origin + [key % width + .5, key // width + .5])*cell
        if any(np.linalg.norm(xy-prev) < .55 for prev in searched):
            continue
        searched.append(xy)
        patch = tree.query_ball_point(xy, .8, p=np.inf)
        centre = np.r_[xy, floor[key]]
        pts = xyz[patch]-centre
        use = abs(pts[:, 2]) < .30
        point, score, black = measure_plate(pts[use], intensity[patch][use], raster_cell, min_score)
        if np.isfinite(point).all():
            found.append((centre+point, score, black))
    unique = []
    for hit in sorted(found, key=lambda x: -x[1]):
        if all(np.linalg.norm(prev[0]-hit[0]) > .12 for prev in unique):
            unique.append(hit)
    return unique


def intensity_patch(xyz, intensity, centre):
    delta = xyz-centre
    near = (np.abs(delta) < [.23, .23, .06]).all(axis=1)
    xy = delta[near, :2].T
    counts, *_ = np.histogram2d(*xy, bins=28, range=[[-.23, .23]]*2)
    sums, *_ = np.histogram2d(*xy, bins=28, range=[[-.23, .23]]*2, weights=intensity[near])
    return np.divide(sums, counts, out=np.full_like(sums, np.nan), where=counts > 0).T


def main(folder, output, preview=None, cell=CELL, min_score=8.):
    with (folder/"crops.csv").open() as f:
        ids = [r["id"] for r in csv.DictReader(f)]
    panels = []
    with output.open("w", newline="") as stream:
        writer = csv.writer(stream)
        writer.writerow("id local_x local_y local_z score black gnss_offset_m".split())
        for tid in ids:
            with np.load(folder/f"target_{tid}.npz") as crop:
                predicted = crop["predicted"]
                xyz, intensity = crop["xyz"], crop["intensity"]
                hits = candidates(xyz, intensity, predicted, cell, min_score)
            for point, score, black in hits:
                writer.writerow([tid, *point, score, black, np.linalg.norm(point[:2]-predicted)])
                if preview:
                    panels.append((tid, score, intensity_patch(xyz, intensity, point)))
            print(f"{tid}: {len(hits)} candidate(s)", flush=True)
    if preview and panels:
        import matplotlib.pyplot as plt
        fig, axes = plt.subplots((len(panels)+3)//4, 4, squeeze=False, layout="constrained",
                                 figsize=(8, 2.2*((len(panels)+3)//4)))
        for ax in axes.flat:
            ax.set_axis_off()
        for ax, (tid, score, patch) in zip(axes.flat, panels):
            ax.imshow(patch, origin="lower", cmap=plt.get_cmap("gray").with_extremes(bad="#a4bdc8"),
                      vmin=0, vmax=np.nanpercentile(patch, 95), interpolation="nearest")
            ax.set_title(f"{tid} ({score:.1f})")
        fig.savefig(preview, dpi=145)
        plt.close(fig)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("crops", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--preview", type=Path, help="save a 46 cm intensity patch for each candidate")
    parser.add_argument("--cell", type=float, choices=(.01, .02), default=CELL, help="intensity raster spacing in metres")
    parser.add_argument("--min-score", type=float, default=8., help="minimum checker contrast for candidate review")
    args = parser.parse_args()
    main(args.crops, args.output, args.preview, args.cell, args.min_score)
