"""Turn plate centres measured on a replay trajectory into body-frame control observations.

The observation time is the median firing time of the factory returns on the plate; the
body vector is the measured centre seen from the replay pose at that instant. The output is
the input of `--stonex-control`.
"""

import argparse
import csv
from pathlib import Path

import numpy as np

from check_stonex_trajectory import read_trajectories
from export_stonex_factory import Trajectory


def main(args):
    with args.surveyed.open() as f:
        survey = {r["id"]: [float(r[k]) for k in ("eov_y", "eov_x", "h")] for r in csv.DictReader(f)}
    with args.matches.open() as f:
        factory = {r["id"]: np.array([float(r["local_"+k]) for k in "xyz"]) for r in csv.DictReader(f)}
    with args.check.open() as f:
        measured = {r["id"]: np.array([float(r[k]) for k in ("x_m", "y_m", "z_m")])
                    for r in csv.DictReader(f) if r["run"] == args.run}
    ref, clock, _ = read_trajectories(args.reference, args.trajectory, args.reference_minus_utc)
    track = Trajectory(args.trajectory)
    rows = []
    for tid, centre in measured.items():
        if not np.isfinite(centre).all():
            continue
        with np.load(args.crops/f"target_{tid}.npz") as crop:
            stamps = crop["t"][np.linalg.norm(crop["xyz"]-factory[tid], axis=1) < .12]
        if not len(stamps):
            raise ValueError(f"No factory returns on target {tid}")
        t = float(np.median(stamps) - ref["time"][0] + clock[0])
        loc, q = track.at(t)
        body = q.inv().apply(centre - loc)
        rows.append([tid, f"{t:.6f}", *(f"{v:.6f}" for v in body), *(f"{v:.4f}" for v in survey[tid])])
    with args.output.open("w", newline="") as f:
        w = csv.writer(f)
        w.writerow("id unix_time_utc body_x_m body_y_m body_z_m survey_e_m survey_n_m survey_h_m".split())
        w.writerows(rows)
    print(f"{len(rows)} control observations from run {args.run}")


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    for key in ("reference", "trajectory", "surveyed", "matches", "crops", "check", "output"):
        p.add_argument(key, type=Path)
    p.add_argument("--run", required=True, help="run label in the check CSV measured on this trajectory")
    p.add_argument("--reference-minus-utc", type=float, required=True)
    main(p.parse_args())
