"""Compare forward and reverse Vehicle estimates on their common UTC scan boundaries."""

import argparse
from pathlib import Path

import numpy as np
from scipy.spatial.transform import Rotation, Slerp

from check_stonex_trajectory import read_estimate, stationary_stops
from diagnose_stonex_endpoint import endpoint_terms


def first_sustained(times, above):
    indices = np.flatnonzero(above)
    if len(indices) == 0:
        return None
    breaks = (np.diff(indices) != 1) | (np.diff(times[indices]) > .201)
    for run in np.split(indices, np.flatnonzero(breaks) + 1):
        if times[run[-1]] - times[run[0]] >= 5:
            return run[0]
    return None


def compare_directions(forward, reverse, observations, tilt_threshold=None):
    if tilt_threshold is not None and (not np.isfinite(tilt_threshold) or not 0 < tilt_threshold <= 180):
        raise ValueError("Tilt threshold must be in (0, 180] degrees")
    times, i, j = np.intersect1d(forward[:, 0], reverse[:, 0], return_indices=True)
    if len(times) < 2:
        raise ValueError("The replays must share at least two UTC scan boundaries")
    f, r = forward[i], reverse[j]
    fq, rq = Rotation.from_quat(f[:, 4:]), Rotation.from_quat(r[:, 4:])
    alignment = fq[0] * rq[0].inv()
    fx = f[:, 1:4] - f[0, 1:4]
    rx = alignment.apply(r[:, 1:4] - r[0, 1:4])
    separation = np.linalg.norm(rx - fx, axis=1)
    distance = np.r_[0., np.cumsum(np.linalg.norm(np.diff(fx, axis=0), axis=1))]
    angle = np.degrees((fq.inv() * alignment * rq).magnitude())
    print(f"{len(times)} shared poses. Forward/reverse 3D difference "
          f"(RMS / peak / endpoint) {np.sqrt(np.mean(separation**2)):.3f} / "
          f"{separation.max():.3f} / {separation[-1]:.3f} m")
    print(f"Attitude difference (peak / endpoint) {angle.max():.3f} / {angle[-1]:.3f} deg")
    forward_at, reverse_at = Slerp(times, fq), Slerp(times, rq)
    stops = list(stationary_stops(observations, times))
    if stops:
        mid, up, weights = stops[0]
        vertical = np.average(forward_at(mid).apply(up), axis=0, weights=weights)
        vertical /= np.linalg.norm(vertical)
        attitude, displacement = endpoint_terms(r[:, 1:4], rq, f[:, 1:4], fq)
        a, d = attitude[-1] @ vertical, displacement[-1] @ vertical
        print(f"Reverse minus forward endpoint along first-stop up "
              f"(attitude + body displacement) {a:+.3f} m + ({d:+.3f} m) = {a+d:+.3f} m")
        if tilt_threshold is not None:
            other_up = (alignment * rq * fq.inv()).apply(vertical)
            tilt = np.degrees(np.arctan2(np.linalg.norm(np.cross(other_up, vertical), axis=1), other_up @ vertical))
            k = first_sustained(times, tilt >= tilt_threshold)
            if k is not None:
                print(f"Tilt gap relative to first-stop up exceeded or equalled {tilt_threshold:g} deg "
                      f"for 5 s beginning at {times[k]-times[0]:.1f} s / {distance[k]:.1f} m")
            else:
                print(f"No continuous 5 s interval reached {tilt_threshold:g} deg")
    elif tilt_threshold is not None:
        raise ValueError("Tilt threshold comparison requires a stationary up observation")
    print("Stop | UTC (s) | Elapsed (s) | Forward distance (m) | Position gap (m) | "
          "Tilt gap (deg) | Tilt gap from previous stop (deg)")
    previous_alignment = alignment
    for n, (mid, up, weights) in enumerate(stops, 1):
        # Refuse to interpolate across missing scan epochs in a stationary observation.
        right = np.searchsorted(times, mid)
        left = np.where(times[right] == mid, right, np.maximum(0, right - 1))
        if np.any(times[right] - times[left] > .201):
            raise ValueError("Missing shared scan boundaries at a stationary IMU observation")
        t = np.average(mid, weights=weights)
        a = np.average(forward_at(mid).apply(up), axis=0, weights=weights)
        b = np.average(reverse_at(mid).apply(up), axis=0, weights=weights)

        def tilt_gap(frame):
            v = frame.apply(b)
            return np.degrees(np.arctan2(np.linalg.norm(np.cross(a, v)), np.dot(a, v)))

        print(f"{n:3d} | {t:.3f} | {t-times[0]:8.1f} | {np.interp(t, times, distance):10.1f} | "
              f"{np.interp(t, times, separation):8.3f} | {tilt_gap(alignment):7.3f} | "
              f"{tilt_gap(previous_alignment):7.3f}")
        previous_alignment = forward_at(t) * reverse_at(t).inv()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("forward", type=Path, help="Vehicle replay directory")
    parser.add_argument("reverse", type=Path, help="ReverseVehicle replay directory for the same raw interval")
    parser.add_argument("--tilt-threshold-deg", type=float, help="locate the first 5 s of continuous tilt disagreement")
    args = parser.parse_args()
    try:
        compare_directions(read_estimate(args.forward / "trajectory.csv"),
                           read_estimate(args.reverse / "trajectory.csv"), args.forward / "stationary_imu.csv",
                           args.tilt_threshold_deg)
    except (OSError, ValueError) as exc:
        parser.exit(1, f"{exc}\n")
