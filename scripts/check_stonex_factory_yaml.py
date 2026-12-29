"""Compare X200GO geometry or trajectory variants on the same held-out plates."""
import argparse
import csv
from pathlib import Path
import subprocess
import tempfile

import numpy as np
from scipy.spatial.transform import Rotation, Slerp

from check_stonex_surveyed_targets import detect_in_replay, held_out_errors
from check_stonex_trajectory import read_trajectories
from export_stonex_factory import Trajectory, scan_index

REFERENCE = Path(__file__).resolve().parents[1] / "Docs/Reference"
MODES = ("Calibrated", "FactoryYaml")


def read(path):
    with path.open(encoding="utf-8-sig") as f:
        return list(csv.DictReader(f))


def write(path, rows):
    with path.open("x", newline="", encoding="utf-8") as f:
        writer = csv.DictWriter(f, fieldnames=rows[0], lineterminator="\n")
        writer.writeheader()
        writer.writerows(rows)


def scores(points, surveyed):
    errors = held_out_errors(points, surveyed)
    mse = np.mean(errors**2, axis=0)
    return errors, dict(horizontal_m=np.sqrt(mse[:2].sum()), height_m=np.sqrt(mse[2]), spatial_m=np.sqrt(mse.sum()))


def compare(args):
    control = args.reference / "Jeltarcsak"
    epochs = [r for r in read(args.reference / "StonexCalibration/factory_yaml_epochs.csv") if r["survey"] == args.survey]
    identifiers = [r["id"] for r in epochs]
    source = {r["id"]: [float(r[k]) for k in ("x_m", "y_m", "z_m")]
              for r in read(control / "strain_gnss_targets.csv")
              if r["survey"] == args.survey and r["run"] == "factory" and r["test"] == "loo"}
    survey = {r["id"]: [float(r[k]) for k in ("eov_y", "eov_x", "h")]
              for r in read(control / "jeltarcsak_eov.csv")}
    if len(epochs) < 4 or len(set(identifiers)) != len(epochs) or set(identifiers) != set(source):
        raise ValueError("Expected the complete, unique reference set")
    surveyed = np.array([survey[k] for k in identifiers])
    factory = np.array([source[k] for k in identifiers])
    positions = {"REAL_SLAM": factory}
    quality = {"REAL_SLAM": [("", "")] * len(factory)}
    pose_stats = {"REAL_SLAM": dict(poses="", shared_s="", trajectory_rms_m="", endpoint_m="", rotation_rms_deg="")}
    binary, = (args.raw / "REAL_SLAM").glob("optimised*.bin")
    runs = list(zip(MODES, (args.first, args.second)))
    if args.fusion:
        runs = [("FactoryYaml", args.first), ("FactoryGnss", args.second)]
    if args.inertial:
        if not args.fusion:
            raise ValueError("--inertial requires --fusion")
        runs.append(("FactoryGnssNoRmc", args.inertial))
    for mode, trajectory in runs:
        geometry = "FactoryYaml" if args.fusion else mode
        ref, clock, estimate = read_trajectories(binary, trajectory, 18)
        track = Trajectory(trajectory)
        attitude = Slerp(clock, Rotation.from_quat(ref["xyzw"]))
        common = (track.t >= clock[0]) & (track.t <= clock[-1])
        times = track.t[common]
        # Align the first shared pose only. No fitted scale or surveyed constraints.
        pq = attitude(times)
        eq = Rotation.from_quat(estimate[common, 4:])
        p = np.column_stack([np.interp(times, clock, v) for v in ref["xyz"].T])
        e = estimate[common, 1:4]
        distance = np.linalg.norm(pq[0].inv().apply(p-p[0]) - eq[0].inv().apply(e-e[0]), axis=1)
        rotation = np.degrees(((pq[0].inv()*pq).inv() * (eq[0].inv()*eq)).magnitude())
        pose_stats[mode] = dict(poses=len(estimate), shared_s=times[-1]-times[0],
                                trajectory_rms_m=np.sqrt(np.mean(distance**2)), endpoint_m=distance[-1],
                                rotation_rms_deg=np.sqrt(np.mean(rotation**2)))
        points, measures = [], []
        for row, centre in zip(epochs, factory):
            lo, mid, hi = [float(row[k])-ref["time"][0]+clock[0] for k in ("lo_gps_s","mid_gps_s","hi_gps_s")]
            if lo < max(clock[0], track.t[0])-.00001 or hi > min(clock[-1],track.t[-1])+.00001:
                raise ValueError("Plate outside replay coverage")
            own, orient = track.at(mid)
            frame = orient * attitude(mid).inv()
            ref_pos = np.array([np.interp(mid, clock, v) for v in ref["xyz"].T])
            seed = own + frame.apply(centre - ref_pos)
            # Round outwards to the original 0.1 s export grid; keep only the original interval for detection.
            start = max(0, np.floor((lo-track.t[0]+.2)*10)/10 - .1)
            length = hi-lo+.4
            with tempfile.TemporaryDirectory(dir=args.output) as folder:
                stream = Path(folder) / "returns.bin"
                subprocess.run(["dotnet", str(args.cli), "--stonex-export-returns", str(args.raw), str(stream),
                                str(length), str(start), geometry], check=True, stdout=subprocess.DEVNULL)
                xyz, score, black = detect_in_replay(stream, scan_index(stream), track, seed, frame, lo, hi,
                                                     cell=.02, verify_weak=True)
            print(args.survey, mode, row["id"], "found" if np.isfinite(xyz).all() else "missing", flush=True)
            points.append(xyz)
            measures.append((score, black))
        positions[mode] = np.asarray(points)
        quality[mode] = measures
    common = np.logical_and.reduce([np.isfinite(points).all(axis=1) for points in positions.values()])
    if args.fusion and not common.all():
        raise ValueError("Incomplete paired plate set. Review missing detections before comparing fusion.")
    if common.sum() < 4:
        raise ValueError("Fewer than four common detections")
    summary, details = [], []
    for mode, cloud in positions.items():
        errors = np.full_like(cloud, np.nan)
        errors[common], result = scores(cloud[common], surveyed[common])
        print(args.survey, mode, result, flush=True)
        summary.append(dict(survey=args.survey, mode=mode, targets=int(common.sum()), **result, **pose_stats[mode]))
        for identifier, v, err, pair in zip(identifiers, cloud, errors, quality[mode]):
            details.append(dict(survey=args.survey, mode=mode, id=identifier, x=v[0], y=v[1], z=v[2],
                                score=pair[0], black=pair[1], east_m=err[0], north_m=err[1], height_m=err[2]))
    name = args.survey.replace("/", "_")
    write(args.output / (name + "_summary.csv"), summary)
    write(args.output / (name + "_targets.csv"), details)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--reference", type=Path, default=REFERENCE,
                        help="Directory containing Jeltarcsak and StonexCalibration (see Docs/Reference/README.md)")
    parser.add_argument("survey", choices=("SN56/002", "SN56/003", "SN56/004", "SN57/002"))
    parser.add_argument("--fusion", action="store_true",
                        help="Compare FactoryYaml and FactoryGnss instead of Calibrated and FactoryYaml")
    parser.add_argument("--inertial", type=Path, help="Also measure a --no-gnss trajectory with --fusion")
    for name in ("raw", "first", "second", "cli", "output"):
        parser.add_argument(name, type=Path)
    args = parser.parse_args()
    if not (args.reference / "StonexCalibration/factory_yaml_epochs.csv").is_file():
        parser.error("Supply the survey data with --reference (see Docs/Reference/README.md)")
    compare(args)
