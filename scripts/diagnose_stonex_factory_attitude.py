"""Compare VehicleTurn and raw gyros at factory keyframes on a common clock."""

import argparse
import csv
from pathlib import Path

import numpy as np
from scipy.spatial.transform import Rotation, Slerp

from check_stonex_trajectory import read_trajectories, stationary_stops
from diagnose_stonex_endpoint import endpoint_terms
from diagnose_stonex_gyro import UP, angle, integrate, read_raw_gyro, stop_bias_knots
from diagnose_stonex_motion_tilt import classify, velocity


def project(vectors, forward):
    left = np.cross(UP, forward)
    return np.column_stack((vectors[:, 2], np.sum(vectors * forward, axis=1),
                            np.sum(vectors * left, axis=1)))


def forward_axes(pose, axis):
    forward = pose.apply(axis)
    forward[:, 2] = 0
    return forward / np.linalg.norm(forward, axis=1)[:, None]


def save_csv(path, names, rows):
    with path.open("w", newline="", encoding="utf-8") as output:
        writer = csv.writer(output)
        writer.writerow(names)
        writer.writerows(rows)


def native_gyro(samples, utc, knots, bias):
    """Preserve native sample times and bound temporary rotation arrays to 32 keyframes."""
    q = np.empty((len(utc), 4))
    q[0] = Rotation.identity().as_quat()
    clock = samples[:, 0]
    for first in range(0, len(utc)-1, 32):
        last = min(first+32, len(utc)-1)
        a, b = utc[[first, last]]
        lo, hi = np.searchsorted(clock, [a, b])
        lo = max(0, lo-1)
        hi = min(len(clock), hi+1)
        section = clock[lo:hi]
        grid = np.r_[a, section[(section > a) & (section < b)], b]
        rate = np.column_stack([np.interp(grid, section, col) for col in samples[lo:hi, 1:4].T])
        zero = np.column_stack([np.interp(grid, knots, col) for col in bias.T])
        track = integrate(grid-a, rate-zero)
        q[first+1:last+1] = (Rotation.from_quat(q[first]) * track(utc[first+1:last+1]-a)).as_quat()
    return Rotation.from_quat(q)


def yaw_control(t, dense_t, target_q, vehicle_q, world_steps, reference_xyz):
    # Extract only the map-Z twist, then rotate each unchanged world step.
    delta = (target_q * vehicle_q.inv()).as_quat()
    if np.any(np.linalg.norm(delta[:, 2:], axis=1) < 1e-8):
        raise ValueError("Undefined yaw twist near a horizontal half-turn")
    yaw = np.unwrap(2*np.arctan2(delta[:, 2], delta[:, 3]))
    twist = Rotation.from_rotvec(np.interp(dense_t[:-1], t, yaw)[:, None] * UP)
    path = np.cumsum(twist.apply(world_steps), axis=0)
    distance = np.linalg.norm(path - (reference_xyz[1:] - reference_xyz[0]), axis=1)
    return np.sqrt(np.sum(distance**2)/(len(distance)+1)), distance[-1]


def run(args):
    ref, rt, est = read_trajectories(args.reference, args.vehicle, args.reference_minus_utc)
    covered = est[(est[:, 0] >= rt[0]) & (est[:, 0] <= rt[-1])]
    if len(covered) < 2:
        raise ValueError("No shared trajectory interval")
    start, end = covered[[0, -1], 0]
    utc = np.r_[start, rt[(rt > start) & (rt < end)], end]
    t = utc - start
    factory_at = Slerp(rt-start, Rotation.from_quat(ref["xyzw"]))
    vehicle_at = Slerp(covered[:, 0]-start, Rotation.from_quat(covered[:, 4:]))
    factory = factory_at(t)
    align = factory[0] * vehicle_at(0).inv()
    samples = read_raw_gyro(args.imu, utc)
    knots, bias = stop_bias_knots(args.stationary)
    gyro = {"gyro_initial": native_gyro(samples, utc, knots[:1], bias[:1]),
            "gyro_stops": native_gyro(samples, utc, knots, bias)}
    tracks = {"vehicle": align * vehicle_at(t)}
    tracks.update({name: factory[0] * q for name, q in gyro.items()})
    # Identify one candidate constant bias along initial body up on the first half only.
    # Integrate again with the fitted bias, keeping the second half as a holdout.
    training = t <= t[-1]/2
    _, initial_up, initial_w = next(stationary_stops(args.stationary, [samples[0, 0], samples[-1, 0]]))
    initial_up = np.average(initial_up, axis=0, weights=initial_w)
    initial_up /= np.linalg.norm(initial_up)
    trial = 1e-5
    base_yaw = (tracks["gyro_initial"] * factory.inv()).as_rotvec()[:, 2]
    shifted = native_gyro(samples, utc[training], knots[:1], bias[:1] + trial * initial_up)
    shifted_yaw = (factory[0] * shifted * factory[training].inv()).as_rotvec()[:, 2]
    sensitivity = (shifted_yaw - base_yaw[training])/trial
    correction = -np.linalg.lstsq(sensitivity[:, None], base_yaw[training], rcond=None)[0][0]
    fitted = native_gyro(samples, utc, knots[:1], bias[:1] + correction * initial_up)
    tracks["gyro_fitted"] = factory[0] * fitted
    print("First-half fitted vertical bias addition (rad/s)", round(correction, 9))
    drift, local = {}, {}
    vel, att = velocity(rt, ref["xyz"], ref["xyzw"], utc, 1.)
    _, _, axis, support = classify(vel, att)
    if axis is None:
        raise ValueError("Insufficient motion to identify a travel axis")
    forward = forward_axes(factory, axis)
    # Classify each interval independently of the VehicleTurn or gyro residual.
    mid = (t[1:] + t[:-1]) / 2
    dt = np.diff(t)
    mid_vel, _ = velocity(rt, ref["xyz"], ref["xyzw"], start + mid, 1.)
    speed = np.linalg.norm(mid_vel[:, :2], axis=1)
    course = np.unwrap(np.arctan2(forward[:, 1], forward[:, 0]))
    turn = np.degrees(np.diff(course)) / dt
    motion = np.select([speed <= .15, speed < .35, np.abs(turn) >= 3],
                       ["stop", "slow", "turn"], default="straight")
    forward_mid = forward_axes(factory_at(mid), axis)
    for name, poses in tracks.items():
        error = poses * factory.inv()
        drift[name] = project(error.as_rotvec(degrees=True), forward)
        # Restart each source at the factory orientation at each interval start.
        prediction = factory[:-1] * poses[:-1].inv() * poses[1:]
        local[name] = project((prediction * factory[1:].inv()).as_rotvec(degrees=True), forward_mid)
    weights = np.r_[dt[0], dt[:-1]+dt[1:], dt[-1]] / 2
    print("Travel axis support", round(support, 5), "first epoch vs recording", round(start-est[0, 0], 3))
    for name, data in drift.items():
        rms = np.sqrt(np.average(data**2, axis=0, weights=weights))
        print(name, "component RMS, final (deg)", rms.round(3), data[-1].round(3))
        print("  holdout yaw RMS", round(np.sqrt(np.average(data[~training, 0]**2, weights=weights[~training])), 3))
    # Compare gyro yaw against both tracks in the same fixed factory map frame.
    for name in gyro:
        delta = (tracks[name] * tracks["vehicle"].inv()).as_rotvec(degrees=True)
        print(name, "vs vehicle yaw RMS", round(np.sqrt(np.average(delta[:, 2]**2, weights=weights)), 3))
    dense_q = vehicle_at(covered[:, 0]-start)
    xyz = np.column_stack([np.interp(covered[:, 0], rt, col) for col in ref["xyz"].T])
    rot, body = endpoint_terms(covered[:, 1:4], dense_q, xyz, factory_at(covered[:, 0]-start))
    print("Endpoint orientation, body, total (m)",
          [round(float(np.linalg.norm(v)), 3) for v in (rot[-1], body[-1], rot[-1]+body[-1])])
    world_steps = align.apply(np.diff(covered[:, 1:4], axis=0))
    for name, target_q in (("vehicle", tracks["vehicle"]), ("gyro_fitted", tracks["gyro_fitted"]),
                           ("factory", factory)):
        rms, final = yaw_control(t, covered[:, 0]-start, target_q, tracks["vehicle"], world_steps, xyz)
        print(f"Yaw-only control {name}: position RMS {rms:.3f}, endpoint {final:.3f} m")
    for key in ("stop", "slow", "straight", "turn"):
        pick = motion == key
        if pick.any():
            print(key, "seconds", round(dt[pick].sum(), 1), "net map yaw drift (deg)",
                  round(np.diff(drift["vehicle"][:, 0])[pick].sum(), 3), "local RMS yaw/roll/pitch rate",
                  np.sqrt(np.average((local["vehicle"][pick]/dt[pick, None])**2,
                                     weights=dt[pick], axis=0)).round(3))
    stops = list(stationary_stops(args.stationary, utc))
    stop_rows = []
    for at in (factory_at, vehicle_at):
        directions = np.array([np.average(at(s-start).apply(up), axis=0, weights=w) for s, up, w in stops])
        if at is vehicle_at:
            directions = align.apply(directions)
        stop_rows.append((angle(directions, UP), angle(directions, directions[0])))
    target = args.output
    target.mkdir(parents=True, exist_ok=True)
    components = ("yaw", "roll", "pitch")
    columns = [f"{name}_{c}_deg" for name in drift for c in components]
    save_csv(target / "attitude.csv", ["utc", "elapsed_s", *columns],
             np.column_stack([utc, t, *drift.values()]))
    save_csv(target / "intervals.csv", ["start_s", "end_s", "speed_m_s", "turn_deg_s", "motion",
             *columns], zip(t[:-1], t[1:], speed, turn, motion, *np.column_stack(list(local.values())).T))
    centers = [np.average(s-start, weights=w) for s, _, w in stops]
    save_csv(target / "stops.csv", ["center_s", "block_duration_s", "factory_to_z_deg",
             "factory_to_first_deg", "vehicle_to_z_deg", "vehicle_to_first_deg"],
             zip(centers, [sum(w) for _, _, w in stops], *stop_rows[0], *stop_rows[1]))
    plot(target, t, drift, centers, stop_rows)


def plot(target, t, drift, centers, stops):
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt

    fig, axes = plt.subplots(3, 1, figsize=(10, 7), sharex=True, layout="constrained")
    for name, label in [("gyro_initial", "Giroszkóp, indulási nullpont"),
                        ("gyro_stops", "Giroszkóp, megállásonkénti nullpont"),
                        ("gyro_fitted", "Giroszkóp, első félútra illesztett nullpont"), ("vehicle", "VehicleTurn")]:
        axes[0].plot(t, drift[name][:, 0], label=label, linewidth=1.3)
    for i, label in [(1, "Hossztengely körül"), (2, "Kereszttengely körül")]:
        axes[1].plot(t, drift["vehicle"][:, i], label=label, linewidth=1.3)
    for (_, data), label in zip(stops, ("Gyári", "VehicleTurn")):
        axes[2].plot(centers, data, ".-", label=label)
    for ax, label in zip(axes, ("Irányszögeltérés (°)", "Dőléseltérés (°)", "Függőleges változása (°)")):
        ax.set_ylabel(label)
        ax.grid(alpha=.2)
        ax.legend(loc="best", ncols=2, fontsize=8)
    axes[2].set_xlabel("Idő az első közös póztól (s)")
    fig.suptitle("SN57/002  ·  Orientáció a gyári pályához és a megállási függőlegeshez képest")
    fig.savefig(target / "orientation.png", dpi=160)
    plt.close(fig)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("reference", "vehicle", "imu", "stationary", "output"):
        parser.add_argument(name, type=Path)
    parser.add_argument("--reference-minus-utc", required=True, type=float)
    run(parser.parse_args())
