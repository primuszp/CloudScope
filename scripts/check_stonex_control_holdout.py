"""Re-measure held-out plates on control-adjusted trajectories from the raw returns.

For every `--holdout ID TRAJECTORY` pair, the plate is re-detected in the raw returns projected
with that trajectory (adjusted without the plate), mapped into the survey frame with the
similarity written by `--stonex-control` (`TRAJECTORY.fit.csv`) and compared with its survey
coordinates.
"""

import argparse
import csv
from pathlib import Path

import numpy as np
from scipy.spatial.transform import Rotation, Slerp

from check_stonex_surveyed_targets import detect_in_replay
from check_stonex_trajectory import read_trajectories
from detect_stonex_targets import CELL
from export_stonex_factory import Trajectory, scan_index


def main(args):
    with args.surveyed.open() as f:
        survey = {r["id"]: np.array([float(r[k]) for k in ("eov_y", "eov_x", "h")]) for r in csv.DictReader(f)}
    with args.matches.open() as f:
        factory = {r["id"]: np.array([float(r["local_"+k]) for k in "xyz"]) for r in csv.DictReader(f)}
    index = scan_index(args.returns)
    rows = []
    for tid, path in args.holdout:
        path = Path(path)
        with (path.parent/(path.name+".fit.csv")).open() as f:
            v = np.array([float(x) for x in list(csv.DictReader(f))[0].values()])
        scale, rot, shift = v[0], v[1:10].reshape(3, 3), v[10:13]
        with np.load(args.crops/f"target_{tid}.npz") as crop:
            stamps = crop["t"][np.linalg.norm(crop["xyz"]-factory[tid], axis=1) < .12]
        ref, clock, _ = read_trajectories(args.reference, path, args.reference_minus_utc)
        lo, mid, hi = np.quantile(stamps, [.05, .5, .95]) - ref["time"][0] + clock[0]
        track = Trajectory(path)
        attitudes = Slerp(clock, Rotation.from_quat(ref["xyzw"]))
        ref_xyz = np.array([np.interp(mid, clock, axis) for axis in ref["xyz"].T])
        own_xyz, own_q = track.at(mid)
        axes = own_q * attitudes(mid).inv()
        seed = own_xyz + axes.apply(factory[tid]-ref_xyz)
        xyz, score, black = detect_in_replay(args.returns, index, track, seed, axes, lo, hi, args.cell, args.verify_weak)
        error = scale*rot@xyz + shift - survey[tid]
        rows.append(dict(id=tid, trajectory=str(path), score=round(score, 2), black=round(black, 3),
                         error_e_m=error[0], error_n_m=error[1], error_h_m=error[2]))
        print(f"{tid}: score {score:.2f}, error E {error[0]:.3f} N {error[1]:.3f} H {error[2]:.3f} m", flush=True)
    e = np.array([[r["error_e_m"], r["error_n_m"], r["error_h_m"]] for r in rows])
    print(f"Held-out RMS: horizontal {np.sqrt((e[:, :2]**2).sum(1).mean()):.3f}, height {np.sqrt((e[:, 2]**2).mean()):.3f}, "
          f"3D {np.sqrt((e**2).sum(1).mean()):.3f} m over {len(e)} plates")
    with args.output.open("w", newline="") as f:
        w = csv.DictWriter(f, fieldnames=rows[0])
        w.writeheader()
        w.writerows(rows)


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    for key in ("reference", "returns", "surveyed", "matches", "crops", "output"):
        p.add_argument(key, type=Path)
    p.add_argument("--holdout", nargs=2, action="append", required=True, metavar=("ID", "TRAJECTORY"))
    p.add_argument("--reference-minus-utc", type=float, required=True)
    p.add_argument("--cell", type=float, choices=(.01, .02), default=CELL)
    p.add_argument("--verify-weak", action="store_true")
    main(p.parse_args())
