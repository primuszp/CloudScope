"""Score whole Stonex replays against the factory path, stop tilt and stop-to-stop heights.

Every trajectory is evaluated on the same pose epochs. Besides the factory
comparison (first common pose alignment) the script reports two checks that
do not depend on the factory attitude:

* tilt at every verified stop: the accelerometer up vector, rotated with the
  trajectory attitude, against the same vector at the first stop;
* the height change between consecutive stops along that first-stop up vector,
  compared with raw GNSS and the factory path separately.
"""

import argparse
from pathlib import Path

import numpy as np
from scipy.spatial.transform import Rotation, Slerp

from check_stonex_trajectory import read_estimate, read_trajectories
from compare_stonex_benchmark import interpolate, metrics, overlap
from diagnose_stonex_gyro import angle, gnss_heights
from diagnose_stonex_overlap_pair import fit_mounting, stop_centres
from stonex_stationary_update import unit, verified_blocks


def stop_heights(times, heights, centre, stops):
    """Median height inside each stop interval, from samples or interpolation."""
    values = []
    for (start, end, *_), middle in zip(stops, centre):
        inside = (times >= start) & (times <= end)
        values.append(np.median(heights[inside]) if inside.sum() >= 3 else np.nan)
    return np.array(values)


def rms(values):
    values = values[np.isfinite(values)]
    return np.sqrt(np.mean(values**2)) if len(values) else np.nan


def run(args):
    names = [path.name if path.name != "trajectory.csv" else path.parent.name for path in args.trajectories]
    vendor, ref_time, first = read_trajectories(args.reference, args.trajectories[0], args.reference_minus_utc)
    estimates = [first, *(read_estimate(path) for path in args.trajectories[1:])]
    epochs = overlap(first[:, 0], ref_time, *(estimate[:, 0] for estimate in estimates))
    expected, expected_q = interpolate(ref_time, vendor["xyz"], vendor["xyzw"], epochs)
    print(f"{len(epochs)} common poses over {epochs[-1]-epochs[0]:.1f} s, factory path "
          f"{np.linalg.norm(np.diff(expected, axis=0), axis=1).sum():.1f} m")
    print("Factory comparison, RMS / max / endpoint / worst 100 m / worst 500 m (m):")
    for name, estimate in zip(names, estimates):
        xyz, q = interpolate(estimate[:, 0], estimate[:, 1:4], estimate[:, 4:], epochs)
        print(f"  {name}: " + " / ".join(f"{value:.3f}" for value in metrics(epochs, xyz, q, expected, expected_q)))

    stops = stop_centres(verified_blocks(args.stationary))
    centre = .5 * (stops[:, 0] + stops[:, 1])
    keep = (stops[:, 0] >= epochs[0]) & (stops[:, 1] <= epochs[-1])
    stops, centre = stops[keep], centre[keep]
    if len(stops) < 2:
        raise ValueError("Expected at least two verified stops inside the common interval")
    body_up = unit(stops[:, 2:5])
    attitudes = {name: Slerp(estimate[:, 0], Rotation.from_quat(estimate[:, 4:]))(centre)
                 for name, estimate in zip(names, estimates)}
    print(f"Tilt at {len(stops)} verified stops relative to the first stop up vector (deg):")
    print("  stop offsets (s): " + " ".join(f"{c-centre[0]:.0f}" for c in centre))
    world_up = {}
    for name, attitude in attitudes.items():
        up = attitude.apply(body_up)
        world_up[name] = up[0]
        tilt = angle(up, up[0])
        print(f"  {name}: RMS {rms(tilt[1:]):.3f}, max {tilt.max():.3f}, last {tilt[-1]:.3f}; "
              + " ".join(f"{value:.2f}" for value in tilt))
    if len(stops) >= 4:
        factory = Slerp(ref_time, Rotation.from_quat(vendor["xyzw"]))(centre)
        mount, tilt = fit_mounting(factory, body_up, np.array([0., 0., 1.]))
        print(f"  factory vs +Z, constant body mounting {np.degrees(mount.magnitude()):.2f} deg fitted: "
              f"RMS {rms(tilt):.3f}, max {tilt.max():.3f}, last {tilt[-1]:.3f}; "
              + " ".join(f"{value:.2f}" for value in tilt))

    print("Height change between consecutive stops (m), along each path's first-stop up vector:")
    sources = {}
    if args.gnss is not None:
        gps = gnss_heights(args.gnss)
        sources["raw GNSS"] = stop_heights(gps[:, 0], gps[:, 1], centre, stops)
    sources["factory"] = stop_heights(ref_time, vendor["xyz"] @ np.array([0., 0., 1.]), centre, stops)
    for name, estimate in zip(names, estimates):
        sources[name] = stop_heights(estimate[:, 0], estimate[:, 1:4] @ unit(world_up[name]), centre, stops)
    steps = {name: np.diff(values) for name, values in sources.items()}
    references = [name for name in ("raw GNSS", "factory") if name in steps]
    for name, step in steps.items():
        line = f"  {name}: total {np.nansum(step):+.3f}"
        for reference in references:
            if reference != name:
                difference = step - steps[reference]
                line += (f"; vs {reference} RMS {rms(difference):.3f}, cumulative end "
                         f"{np.nansum(difference):+.3f}")
        print(line)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("reference", type=Path)
    parser.add_argument("stationary", type=Path)
    parser.add_argument("trajectories", type=Path, nargs="+")
    parser.add_argument("--gnss", type=Path)
    parser.add_argument("--reference-minus-utc", type=float, required=True)
    args = parser.parse_args()
    try:
        run(args)
    except (OSError, ValueError) as error:
        parser.exit(1, f"{error}\n")
