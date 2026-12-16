"""Compare forward VehicleTurn rotation stages at shared X200GO pose times.

Use --trace-rotations during replay to measure the gyro prediction and accepted
ICP pose directly. For older loop-free runs from the same X200GO2601217 mount,
reconstruct the gyro step from the exported raw delta and survey bias.
"""

import argparse
import csv
from pathlib import Path

import numpy as np
from scipy.spatial.transform import Rotation, Slerp
from stonex_reference import REFERENCE_MOUNT

from check_stonex_trajectory import read_trajectories
from diagnose_stonex_gyro import rotation_prefix
from stonex_stationary_update import unit, verified_blocks


def quaternions(values):
    if not np.isfinite(values).all() or not np.allclose(np.linalg.norm(values, axis=1), 1, atol=1e-4):
        raise ValueError("Missing or invalid rotation in a moving interval")
    return Rotation.from_quat(values)


def check_epochs(rows, times):
    if (len(rows) != len(times) or not np.allclose(rows[:, 1], times, rtol=0, atol=2e-6)
            or not np.allclose(rows[1:, 0], times[:-1], rtol=0, atol=2e-6)):
        raise ValueError("Stage analysis requires consecutive scans on the pose clock")


def gyro_steps(folder, poses, final_step):
    times = poses[:, 0]
    trace = folder / "rotation_trace.csv"
    values = Rotation.identity(len(times)-1).as_quat()
    if trace.exists():
        rows = np.genfromtxt(trace, delimiter=",", skip_header=1, ndmin=2)
        if rows.shape[1] != 11 or not np.isin(rows[:, 2], [0, 1]).all():
            raise ValueError("Invalid rotation trace")
        check_epochs(rows, times)
        moving = rows[1:, 2] == 0
        icp = quaternions(rows[:, 7:11])
        if moving.any():
            # Each prediction was made from the preceding accepted ICP orientation.
            predicted = quaternions(rows[1:, 3:7][moving])
            values[moving] = (icp[:-1][moving].inv() * predicted).as_quat()
        return Rotation.from_quat(values), icp, moving

    raw = np.genfromtxt(folder / "gyro_deltas.csv", delimiter=",", skip_header=1, ndmin=2)
    if raw.shape[1] != 6:
        raise ValueError("Expected raw X200GO IMU scan deltas")
    check_epochs(raw, times)
    blocks = np.loadtxt(folder / "stationary_imu.csv", delimiter=",", skiprows=1, ndmin=2)
    if (blocks.shape[1] != 8 or not len(blocks) or not np.isfinite(blocks).all()
            or np.any(blocks[:, 1] <= blocks[:, 0])):
        raise ValueError("Expected complete stationary bias observations")
    bias = np.average(blocks[:, 5:8], axis=0, weights=blocks[:, 1]-blocks[:, 0])
    held = np.all(np.diff(poses[:, 1:4], axis=0) == 0, axis=1) & (final_step.magnitude() < 1e-12)
    moving = ~held
    if moving.any():
        mount = Rotation.from_quat(REFERENCE_MOUNT["imuToBody"])
        measured = mount * quaternions(raw[1:, 2:][moving]) * mount.inv()
        correction = Rotation.from_rotvec(-np.diff(times)[moving, None] * bias)
        values[moving] = (measured * correction).as_quat()
    return Rotation.from_quat(values), None, moving


def accumulate(step, first):
    return first * Rotation.from_quat(np.vstack(([0, 0, 0, 1], rotation_prefix(step.as_quat()))))


def midpoint(q):
    step = q[:-1].inv() * q[1:]
    return q[:-1] * Rotation.from_rotvec(.5 * step.as_rotvec())


def save_reprojection(path, poses, final, attitude):
    body_steps = midpoint(final).inv().apply(np.diff(poses[:, 1:4], axis=0))
    displacements = midpoint(attitude).apply(body_steps)
    positions = poses[0, 1:4] + np.vstack(([0, 0, 0], np.cumsum(displacements, axis=0)))
    with path.open("x") as stream:
        np.savetxt(stream, np.column_stack((poses[:, 0], positions, attitude.as_quat())),
                   delimiter=",", fmt="%.12f", header="unix_time_utc,x_m,y_m,z_m,qx,qy,qz,qw", comments="")


def analyze(reference, folder, clock_offset, window_seconds, output, half_trajectory=None, yaw_half_trajectory=None,
            motion_yaw_dir=None):
    ref, clock, poses = read_trajectories(reference, folder / "trajectory.csv", clock_offset)
    times = poses[:, 0]
    use = (times >= clock[0]) & (times <= clock[-1])
    if use.sum() < 2:
        raise ValueError("Insufficient shared coverage")
    final = Rotation.from_quat(poses[:, 4:])
    step = final[:-1].inv() * final[1:]
    imu, icp, moving = gyro_steps(folder, poses, step)
    tracks = {"gyro": accumulate(imu, final[0]), "vehicle": final}
    if icp is not None:
        tracks["icp"] = icp
        innovation = (imu.inv() * icp[:-1].inv() * icp[1:]).magnitude()[moving]
        if len(innovation):
            # Same rad/s allowance as StonexSlam.GyroRefinementRadiansPerSecond.
            at_bound = innovation >= .99 * .00873 * np.diff(times)[moving]
            print("Accepted ICP update from one-step prediction (median / max deg):",
                  *np.round(np.degrees([np.median(innovation), innovation.max()]), 5))
            print(f"At least 99% of angular allowance: {at_bound.sum()}/{len(innovation)} moving updates")

    # Counterfactual: apply half the residual rotation with the same midpoint
    # body displacements as the final trajectory. No reference enters the blend.
    residual = (imu.inv() * step).as_rotvec()
    half = imu * Rotation.from_rotvec(.5 * residual)
    tracks["half"] = accumulate(half, final[0])
    if half_trajectory:
        save_reprojection(half_trajectory, poses, final, tracks["half"])
    if yaw_half_trajectory or motion_yaw_dir:
        blocks = verified_blocks(folder / "stationary_imu.csv")
        mid = blocks[:, :2].mean(axis=1)
        common = np.flatnonzero((mid >= times[0]) & (mid <= times[-1]))
        if not len(common):
            raise ValueError("No stationary gravity observation in the replay")
        first = common[0]
        up = Slerp(times, final)(mid[first]).apply(unit(blocks[first, 2:5]))
        # Residuals are right increments after the gyro prediction.
        axis = (final[:-1] * imu).inv().apply(up)
        yaw_angle = np.sum(axis * residual, axis=1)
        yaw = axis * yaw_angle[:, None]
        tracks["yaw_half"] = accumulate(imu * Rotation.from_rotvec(residual - .5*yaw), final[0])
        if yaw_half_trajectory:
            save_reprojection(yaw_half_trajectory, poses, final, tracks["yaw_half"])
        if motion_yaw_dir:
            motion_yaw_dir.mkdir(parents=True, exist_ok=True)
            dt = np.diff(times)
            speed = np.linalg.norm(np.diff(poses[:, 1:4], axis=0), axis=1)/dt
            yaw_rate = np.abs(np.sum(axis*imu.as_rotvec(), axis=1))/dt
            straight = moving & (speed >= .35) & (yaw_rate <= .06)
            for name, mask in (("straight", straight), ("other_moving", moving & ~straight)):
                correction = residual - .5*yaw*mask[:, None]
                attitude = accumulate(imu * Rotation.from_rotvec(correction), final[0])
                save_reprojection(motion_yaw_dir/f"{name}.csv", poses, final, attitude)
                print(f"{name}: {mask.sum()} steps, signed yaw residual {np.degrees(yaw_angle[mask].sum()):+.3f} deg")
    t = times[use]
    xyz = poses[use, 1:4]
    body = midpoint(final[use]).inv().apply(np.diff(xyz, axis=0))
    expected = Slerp(clock, Rotation.from_quat(ref["xyzw"]))(t)
    target = np.column_stack([np.interp(t, clock, col) for col in ref["xyz"].T])
    cuts = np.unique(np.r_[np.searchsorted(t, np.arange(0, t[-1]-t[0], window_seconds)+t[0]), len(t)-1])
    rows = []
    for name, attitude in tracks.items():
        q = attitude[use]
        aligned = expected[0] * q[0].inv() * q
        angle = np.degrees((aligned * expected.inv()).magnitude())
        position = np.cumsum(midpoint(aligned).apply(body), axis=0)
        endpoint = np.linalg.norm(position[-1] - (target[-1]-target[0]))
        print(f"{name}: 3D attitude RMS {np.sqrt(np.mean(angle**2)):.4f} deg, "
              f"final {angle[-1]:.4f} deg; reprojected endpoint {endpoint:.3f} m")
        for a, b in zip(cuts[:-1], cuts[1:]):
            local = expected[a] * q[a].inv() * q[b] * expected[b].inv()
            rows.append((name, t[a]-times[0], t[b]-times[0], np.degrees(local.magnitude()),
                         *local.as_rotvec(degrees=True), angle[a], angle[b]))
    if output:
        with output.open("w", newline="") as stream:
            writer = csv.writer(stream)
            writer.writerow(("stage", "start_from_first_pose_s", "end_from_first_pose_s", "local_3d_deg",
                             "local_map_x_deg", "local_map_y_deg", "local_map_z_deg", "start_error_deg", "end_error_deg"))
            writer.writerows(rows)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("reference", type=Path)
    parser.add_argument("replay", type=Path)
    parser.add_argument("--reference-minus-utc", type=float, required=True)
    parser.add_argument("--window-seconds", type=float, default=30)
    parser.add_argument("--windows", type=Path, help="write errors after resetting each stage at each window start")
    parser.add_argument("--half-trajectory", type=Path, help="save the reprojected half-correction trajectory")
    parser.add_argument("--yaw-half-trajectory", type=Path, help="halve only the gyro residual about measured gravity")
    parser.add_argument("--motion-yaw-dir", type=Path, help="export independent straight-only and other-moving yaw ablations")
    args = parser.parse_args()
    if not np.isfinite(args.window_seconds) or args.window_seconds <= 0:
        parser.error("Expected a positive window duration")
    analyze(args.reference, args.replay, args.reference_minus_utc, args.window_seconds, args.windows,
            args.half_trajectory, args.yaw_half_trajectory, args.motion_yaw_dir)
