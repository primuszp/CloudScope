"""Crop the vendor LAS around each surveyed EOV target, using a local GNSS fit of the vendor trajectory."""

import argparse
from bisect import bisect_left
import csv
from pathlib import Path
import struct

import numpy as np

from match_stonex_targets import gga
from stonex_eov import wgs84_to_eov

POSE = np.dtype([("i", "<u4"), ("t", "<f8"), ("xyz", "<f8", 3), ("q", "<f4", 4)])
LAS3 = np.dtype([("X", "<i4", 3), ("I", "<u2"), ("f", "u1"), ("c", "u1"), ("a", "i1"), ("u", "u1"),
                 ("s", "<u2"), ("t", "<f8"), ("rgb", "<u2", 3)])


def las_parts(folder):
    for path in sorted(folder.glob("*.las")):
        head = path.read_bytes()[:375] if path.stat().st_size < 375 else open(path, "rb").read(375)
        offset, count = struct.unpack_from("<I", head, 96)[0], struct.unpack_from("<I", head, 107)[0]
        if head[104] != 3 or struct.unpack_from("<H", head, 105)[0] != 34:
            raise ValueError(f"{path} is not LAS point format 3")
        scale, shift = np.array(struct.unpack_from("<3d", head, 131)), np.array(struct.unpack_from("<3d", head, 155))
        yield np.memmap(path, LAS3, "r", offset, (count,)), scale, shift


def rigid2d(src, dst):
    """Least-squares yaw and translation mapping src (n,2) onto dst (n,2)."""
    a, b = src-src.mean(0), dst-dst.mean(0)
    yaw = np.arctan2((a[:, 0]*b[:, 1]-a[:, 1]*b[:, 0]).sum(), (a*b).sum())
    r = np.array([[np.cos(yaw), -np.sin(yaw)], [np.sin(yaw), np.cos(yaw)]])
    return r, dst.mean(0)-src.mean(0)@r.T


def main(args):
    with args.targets.open() as f:
        targets = {r["id"]: np.array([float(r["eov_y"]), float(r["eov_x"]), float(r["h"])]) for r in csv.DictReader(f)}
    with args.passes.open() as f:
        passes = [r for r in csv.DictReader(f) if r["survey"] == args.survey]
    poses = np.fromfile(next((args.data/"REAL_SLAM").glob("optimised_*.bin")), POSE)
    g = gga(next(args.data.glob("*_Rtk.dfnav")))
    sow = args.day*86400+g[:, 0]+args.reference_minus_utc
    keep = (sow >= poses["t"][0]) & (sow <= poses["t"][-1])
    g, sow = g[keep], sow[keep]
    eov = np.column_stack(wgs84_to_eov(g[:, 1], g[:, 2])[:2])
    local = np.column_stack([np.interp(sow, poses["t"], poses["xyz"][:, k]) for k in range(3)])
    parts = list(las_parts(args.data/"REAL_SLAM"))
    args.out.mkdir(parents=True, exist_ok=True)
    rows = []
    for p in passes:
        t = args.day*86400+float(p["utc_s"])+args.reference_minus_utc
        w = np.abs(sow-t) <= args.fit_window
        if w.sum() < 20:
            print(p["id"], "outside the vendor trajectory")
            continue
        r, s = rigid2d(local[w, :2], eov[w])
        fit = np.linalg.norm(local[w, :2]@r.T+s-eov[w], axis=1)
        predicted = (targets[p["id"]][:2]-s)@r  # EOV -> vendor local
        chunks = []
        for m, scale, shift in parts:
            # Search the strided timestamp view without copying a whole LAS part.
            times = m["t"]
            lo = bisect_left(times, t-args.time_window)
            hi = bisect_left(times, t+args.time_window)
            if hi <= lo:
                continue
            for start in range(lo, hi, 500000):
                sel = m[start:min(start+500000, hi)]
                xyz = sel["X"]*scale+shift
                near = np.hypot(*(xyz[:, :2]-predicted).T) < args.radius
                if near.any():
                    chunks.append((xyz[near], sel["I"][near], sel["rgb"][near], sel["t"][near]))
        if not chunks:
            print(p["id"], "no LAS returns in the search window")
            continue
        xyz, inten, rgb, pt = (np.concatenate(c) for c in zip(*chunks))
        np.savez_compressed(args.out/f"target_{p['id']}.npz", xyz=xyz, intensity=inten, rgb=rgb, t=pt,
                            predicted=predicted, rotation=r, shift=s, eov=targets[p["id"]])
        bright = inten >= max(np.percentile(inten, 99.5), args.bright)
        offset = np.hypot(*(xyz[bright, :2].mean(0)-predicted)) if bright.any() else np.nan
        rows.append(dict(id=p["id"], points=len(xyz), gnss_fit_rms_m=round(float(np.sqrt(np.mean(fit**2))), 2),
                         intensity_p99=float(np.percentile(inten, 99)), bright_points=int(bright.sum()),
                         bright_offset_m=round(float(offset), 2)))
        print(" ".join(f"{k}={v}" for k, v in rows[-1].items()), flush=True)
    with (args.out/"crops.csv").open("w", newline="") as f:
        w = csv.DictWriter(f, fieldnames=("id", "points", "gnss_fit_rms_m", "intensity_p99",
                                          "bright_points", "bright_offset_m"))
        w.writeheader()
        w.writerows(rows)


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("data", type=Path, help="survey folder with REAL_SLAM and *_Rtk.dfnav")
    p.add_argument("targets", type=Path)
    p.add_argument("passes", type=Path, help="match_stonex_targets.py output")
    p.add_argument("survey")
    p.add_argument("out", type=Path)
    p.add_argument("--day", type=int, required=True, help="GPS day of week of the survey (Sunday=0)")
    p.add_argument("--reference-minus-utc", type=float, default=18)
    p.add_argument("--fit-window", type=float, default=90)
    p.add_argument("--time-window", type=float, default=60)
    p.add_argument("--radius", type=float, default=6)
    p.add_argument("--bright", type=float, default=100)
    main(p.parse_args())
