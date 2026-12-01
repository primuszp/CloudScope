"""Validate factory-style LAS parts, compare 100-second windows and spatially paired RGB."""

import argparse
import csv
from pathlib import Path

import laspy
import numpy as np
from scipy.spatial import cKDTree
from scipy.spatial.transform import Rotation, Slerp

from check_stonex_map import lower_bound, plane_residuals, stratified_indices
from check_stonex_trajectory import REFERENCE


class Survey:
    def __init__(self, path, verify):
        r = np.fromfile(path, REFERENCE)
        if (path.stat().st_size != len(r)*52 or len(r)<2 or
                not np.array_equal(r["index"], np.arange(len(r))) or
                not np.allclose(np.linalg.norm(r["xyzw"], axis=1), 1, atol=.001)):
            raise ValueError(f"Invalid keyframe records in {path}")
        self.t = r["time"]
        self.xyz = r["xyz"]
        self.rot = Slerp(self.t, Rotation.from_quat(r["xyzw"]))
        self.parts = []
        files = sorted(path.parent.glob(path.stem+"_*.las"), key=lambda p:int(p.stem.split("_")[-1]))
        if not files:
            raise ValueError(f"No LAS parts for {path}")
        seen = set()
        previous = -np.inf
        for i, file in enumerate(files, 1):
            if file.stem != f"{path.stem}_{len(files)}_{i}":
                raise ValueError("Incomplete or misnumbered LAS parts")
            with laspy.open(file) as f:
                h = f.header
                if (str(h.version)!="1.2" or h.point_format.id!=3 or h.point_format.size!=34 or
                        not np.allclose(h.scales, .0001) or h.are_points_compressed or not h.point_count or
                        file.stat().st_size < h.offset_to_point_data + 34*h.point_count):
                    raise ValueError(f"Unexpected LAS layout in {file}")
                pts = np.memmap(file, mode="r", dtype=h.point_format.dtype(), offset=h.offset_to_point_data, shape=(h.point_count,))
                self.parts.append((pts, h.scales, h.offsets))
                if verify:
                    for j in range(0, len(pts), 1_000_000):
                        t = pts["gps_time"][j:j+1_000_000]
                        if t[0]<previous or np.any(t[1:]<t[:-1]):
                            raise ValueError("Disordered LAS keyframe times")
                        seen.update(np.unique(t))
                        previous = t[-1]
        if verify and seen != set(self.t):
            raise ValueError("Trajectory and LAS timestamps differ")

    def position(self, t):
        return np.array([np.interp(t, self.t, c) for c in self.xyz.T])

    def sample(self, start, end, limit, rng):
        chunks = []
        for pts, scales, offsets in self.parts:
            stamps = pts["gps_time"]
            if stamps[-1]<start or stamps[0]>=end:
                continue
            a, b = lower_bound(stamps,start), lower_bound(stamps,end)
            if b>a:
                chunks.append((pts[a:b], scales, offsets))
        total = sum(len(p) for p,_,_ in chunks)
        ids = stratified_indices(total, limit, rng) if total else np.array([], dtype=int)
        xyz, rgb = [], []
        for p, scales, offsets in chunks:
            part = p[ids[(ids>=0)&(ids<len(p))]]
            xyz.append(np.column_stack([part[c] for c in "XYZ"])*scales+offsets)
            rgb.append(np.column_stack([part[c] for c in ("red", "green", "blue")])/257.)
            ids = ids-len(p)
        return (np.vstack(xyz), np.vstack(rgb), total) if chunks else (np.empty((0,3)),np.empty((0,3)),0)


def compare(reference, output, report, limit):
    ref, est = Survey(reference, False), Survey(output, True)
    t0, t1 = max(ref.t[0],est.t[0]), min(ref.t[-1],est.t[-1])
    if t1 <= t0:
        raise ValueError("No overlap")
    align = ref.rot(t0)*est.rot(t0).inv()
    rng = np.random.default_rng(184)
    fields = ["start_gps","end_gps","estimated_points","ref_points","median_nn_m","p90_nn_m",
              "plane_probes","plane_matches","median_plane_m","p90_plane_m","rgb_pairs","median_rgb_mae_8bit"]
    with report.open("w", newline="") as f:
        writer = csv.writer(f)
        writer.writerow(fields)
        for start in np.arange(t0, t1, 100.):
            end = min(start+100,t1+1e-6)
            p, _, n = est.sample(start,end,limit,rng)
            target, _, m = ref.sample(start,end,limit,rng)
            if min(len(p),len(target))<12:
                raise ValueError("Insufficient spatial samples in common window")
            p = align.apply(p-est.position(t0))+ref.position(t0)
            tree = cKDTree(target)
            distances = tree.query(p)[0]
            plane, probes = plane_residuals(p,target,tree)
            errors = []
            # Isolate colour from accumulated trajectory drift with a fresh pose alignment per key.
            keys = np.flatnonzero((est.t>=start)&(est.t<end))
            for k in keys[::max(1,len(keys)//5)]:
                j = int(np.argmin(abs(ref.t-est.t[k])))
                if abs(ref.t[j]-est.t[k])>.1:
                    continue
                a, rgb, _ = est.sample(est.t[k],np.nextafter(est.t[k], np.inf),30000,rng)
                b, rgb_ref, _ = ref.sample(ref.t[j],np.nextafter(ref.t[j], np.inf),80000,rng)
                aligned = (ref.rot(ref.t[j])*est.rot(est.t[k]).inv()).apply(a-est.xyz[k])+ref.xyz[j]
                d, ix = cKDTree(b).query(aligned)
                good = (d<=.05)&np.any(rgb>0,axis=1)&np.any(rgb_ref[ix]>0,axis=1)
                errors.extend(np.mean(abs(rgb[good]-rgb_ref[ix[good]]), axis=1))
            pd = np.percentile(plane,[50,90]) if len(plane) else [np.nan,np.nan]
            row = [start,end,n,m,*np.percentile(distances,[50,90]),probes,len(plane),*pd,len(errors),
                   np.median(errors) if errors else np.nan]
            writer.writerow(row)
            f.flush()
            print(f"{start-t0:.0f} s: median plane {pd[0]:.3f} m ({len(plane)}/{probes}), RGB pairs {len(errors)}",flush=True)


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    for k in ("reference","estimate","report"):
        p.add_argument(k,type=Path)
    p.add_argument("--limit",type=int,default=150000)
    args=p.parse_args()
    compare(args.reference,args.estimate,args.report,args.limit)
