"""Offline GNSS course drift experiment for a forward VehicleTurn trajectory."""

import argparse
import json
from pathlib import Path

import numpy as np
from scipy.spatial.transform import Rotation, Slerp
from scipy.stats import theilslopes

from check_stonex_trajectory import read_estimate
from diagnose_stonex_heading import MIN_SPEED, RADIUS, TURN_RATE, horizontal_course, wrap
from diagnose_stonex_motion_tilt import read_gnss
from diagnose_stonex_overlap_pair import stop_centres
from diagnose_stonex_rotation_stages import midpoint
from stonex_stationary_update import unit, verified_blocks


def compare_models(active_time, difference, train, validation):
    # Centre on the training directions before fitting to handle the +/-pi boundary.
    centre = np.angle(np.exp(1j * difference[train]).mean())
    angles = wrap(difference - centre)
    rate = theilslopes(angles[train], active_time[train]).slope
    offset = np.median(angles[train] - rate * active_time[train])
    constant = np.median(angles[train])
    base = np.median(abs(wrap(angles[validation] - constant)))
    trial = np.median(abs(wrap(angles[validation] - offset - rate * active_time[validation])))
    return rate, base, trial


def estimate_rate(active_time, difference, train):
    """Compare a constant mounting offset with offset + drift on later course observations."""
    validation = ~train
    if train.sum() < 3 or validation.sum() < 3:
        return 0., {"decision": "insufficient temporal coverage"}
    if np.ptp(active_time[train]) <= 0:
        return 0., {"decision": "no moving-time span"}
    rate, base, trial = compare_models(active_time, difference, train, validation)
    accept = trial < base
    report = {
        "decision": "accepted" if accept else "constant preferred",
        "fitted_deg_per_1000s": np.degrees(rate) * 1000,
        "validation_constant_deg": np.degrees(base), "validation_drift_deg": np.degrees(trial),
    }
    if train.sum() >= 4:
        rates = []
        supported = 0
        for index in np.flatnonzero(train):
            reduced = train.copy()
            reduced[index] = False
            if np.ptp(active_time[reduced]) == 0:
                continue
            slope, fixed_error, drift_error = compare_models(active_time, difference, reduced, validation)
            rates.append(np.degrees(slope) * 1000)
            supported += int(drift_error < fixed_error and np.sign(slope) == np.sign(rate))
        if rates:
            report.update(omissions_tested=len(rates), omissions_supporting_drift=supported,
                          min_deg_per_1000s=min(rates), max_deg_per_1000s=max(rates))
    return (rate if accept else 0.), report


def correct(poses, gps, blocks):
    times, xyz = poses[:, 0], poses[:, 1:4]
    attitude = Rotation.from_quat(poses[:, 4:])
    stops = stop_centres(blocks)
    centres = stops[:, :2].mean(axis=1)
    shared = np.flatnonzero((centres >= times[0]) & (centres <= times[-1]))
    if not len(shared):
        return poses.copy(), {"decision": "no shared stationary gravity observation"}
    first = shared[0]
    up = unit(Slerp(times, attitude)(centres[first]).apply(stops[first, 2:5]))
    gps = gps[(gps[:, 0] >= times[0]+RADIUS) & (gps[:, 0] <= times[-1]-RADIUS)]
    if len(gps) < 3:
        return poses.copy(), {"decision": "insufficient common GNSS epochs"}
    t, speed, bearing = gps.T
    course = np.pi/2 - np.radians(bearing)
    local, local_speed = horizontal_course(times, xyz, t, up)
    # Use both adjoining GNSS intervals, rejecting stops, gaps and turns. A centred
    # difference alone can cancel a rapid left-right turn at the middle epoch.
    gaps = np.diff(t)
    straight = ((gaps > 0) & (gaps <= 2*RADIUS) & (abs(wrap(np.diff(course))) <= TURN_RATE*gaps)
                & (speed[:-1] >= MIN_SPEED) & (speed[1:] >= MIN_SPEED))
    use = np.r_[False, straight[:-1] & straight[1:], False] & (local_speed >= MIN_SPEED)
    step = attitude[:-1].inv() * attitude[1:]
    moving = np.any(np.diff(xyz, axis=0) != 0, axis=1) | (step.magnitude() > 1e-12)
    active = np.r_[0., np.cumsum(np.diff(times) * moving)]
    # Each 30 s interval supplies one vote, irrespective of how many RMC fixes it contains.
    epochs = []
    offsets = []
    bins = np.floor((t - times[0])/30).astype(int)
    for window in np.unique(bins[use]):
        mask = use & (bins == window)
        if mask.sum() < 3:
            continue
        angles = wrap(local[mask] - course[mask])
        centre = np.angle(np.exp(1j * angles).mean())
        offsets.append(wrap(centre + np.median(wrap(angles-centre))))
        epochs.append(np.median(t[mask]))
    epochs = np.asarray(epochs)
    split = times[0] + (times[-1]-times[0])/2
    # Exclude an interval straddling the split (including the centred velocity support).
    starts = times[0] + 30*np.floor((epochs-times[0])/30)
    train = starts + 30 + 2*RADIUS <= split
    validate = starts - 2*RADIUS >= split
    keep = train | validate
    rate, report = estimate_rate(np.interp(epochs[keep], times, active), np.asarray(offsets)[keep], train[keep])
    report.update(train_bins=int(train.sum()), validation_bins=int(validate.sum()), steady_epochs=int(use.sum()))
    if rate == 0:
        return poses.copy(), report
    corrected = Rotation.from_rotvec((-rate * active)[:, None] * up) * attitude
    body = midpoint(attitude).inv().apply(np.diff(xyz, axis=0))
    steps = midpoint(corrected).apply(body)
    out = poses.copy()
    out[1:, 1:4] = xyz[0] + np.cumsum(steps, axis=0)
    out[:, 4:] = corrected.as_quat()
    return out, report


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("trajectory", "stationary_imu", "dfnav", "output"):
        parser.add_argument(name, type=Path)
    args = parser.parse_args()
    result, report = correct(read_estimate(args.trajectory), read_gnss(args.dfnav), verified_blocks(args.stationary_imu))
    print(json.dumps(report, indent=2))
    with args.output.open("x") as stream:
        np.savetxt(stream, result, delimiter=",", fmt="%.12f", comments="",
                   header="unix_time_utc,x_m,y_m,z_m,qx,qy,qz,qw")
