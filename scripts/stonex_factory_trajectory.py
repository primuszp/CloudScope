"""Fit a gyro/VehicleTurn rotation blend on other recordings, or apply a saved profile."""

import argparse
import json
from pathlib import Path

import numpy as np
from scipy.optimize import lsq_linear
from scipy.spatial.transform import Rotation, Slerp
from stonex_reference import REFERENCE_MOUNT

from check_stonex_trajectory import read_estimate, read_trajectories
from diagnose_stonex_gyro import rotation_prefix, stop_bias_knots
from diagnose_stonex_motion_tilt import classify
from stonex_stationary_update import unit, verified_blocks


class Replay:
    def __init__(self, folder):
        path = folder / "trajectory.csv"
        self.poses = read_estimate(path)
        self.times = self.poses[:, 0]
        self.q = Rotation.from_quat(self.poses[:, 4:])
        self.dt = np.diff(self.times)
        step = self.q[:-1].inv() * self.q[1:]
        self.half = Rotation.from_rotvec(.5 * step.as_rotvec())
        motion = np.diff(self.poses[:, 1:4], axis=0)
        self.body_steps = (self.q[:-1]*self.half).inv().apply(motion)
        _, _, axis, _ = classify(motion/self.dt[:, None], self.q[:-1]*self.half)
        if axis is None:
            raise ValueError("A moving vehicle survey is required")
        stationary = folder / "stationary_imu.csv"
        up = unit(verified_blocks(stationary)[0, 2:5])
        left = unit(np.cross(up, axis))
        self.axes = np.array([up, np.cross(left, up), left])
        # The C# replay exports raw IMU rotations, before its calibrated IMU-to-body transform.
        gyro = np.genfromtxt(folder / "gyro_deltas.csv", delimiter=",", skip_header=1)
        if len(gyro) != len(self.times) or not np.allclose(gyro[:, 1], self.times, rtol=0, atol=2e-5):
            raise ValueError("Gyro and pose epochs differ")
        good = np.isfinite(gyro[1:, 2:]).all(axis=1) & (abs(gyro[1:, 0]-self.times[:-1]) < 2e-5)
        # VehicleTurn holds the entire pose when it classifies a scan as stationary.
        # A synchronized raw gyro sample still exists at these epochs. Keep both
        # the gyro innovation and the fitted rate correction out of held steps.
        held = np.all(motion == 0, axis=1) & (step.magnitude() < 1e-12)
        good &= ~held
        mount = Rotation.from_quat(REFERENCE_MOUNT["imuToBody"])
        _, bias = stop_bias_knots(stationary)
        measured = mount * Rotation.from_quat(gyro[1:, 2:][good]) * mount.inv()
        measured *= Rotation.from_rotvec(-self.dt[good, None] * bias[0])
        self.innovation = np.zeros_like(motion)
        half = self.half[good]
        self.innovation[good] = (half.inv()*measured*half.inv()).as_rotvec() @ self.axes.T
        self.bias_time = np.where(good, self.dt, 0) * np.pi/180/1000

    def training_rows(self, reference, trajectory, seconds=None):
        ref, clock, _ = read_trajectories(reference, trajectory, 18)
        indices = np.flatnonzero((self.times >= clock[0]) & (self.times <= clock[-1]))
        if len(indices) < 2:
            raise ValueError("No shared trajectory interval")
        if seconds is not None:
            indices = indices[self.times[indices] <= self.times[indices[0]] + seconds]
            if len(indices) < 2:
                raise ValueError("Calibration interval is too short")
        idx = indices[::max(1, int(round(1/np.median(self.dt))))]
        expected = Slerp(clock, Rotation.from_quat(ref["xyzw"]))(self.times[idx])
        expected = self.q[idx[0]] * expected[0].inv() * expected
        target = (expected*self.q[idx].inv()).as_rotvec()
        mid = self.q[:-1]*self.half
        cols = []
        for values in (self.innovation, np.broadcast_to(self.bias_time[:, None], self.innovation.shape)):
            for k in range(3):
                world = mid.apply(self.axes[k]) * values[:, k, None]
                total = np.vstack((np.zeros(3), np.cumsum(world, axis=0)))[idx]
                cols.append(total-total[0])
        return np.stack(cols, axis=-1).reshape(-1, 6)/np.sqrt(len(idx)), target.ravel()/np.sqrt(len(idx))

    def apply(self, coefficients, output):
        correction = (self.innovation*coefficients[:3] + self.bias_time[:, None]*coefficients[3:]) @ self.axes
        step = self.half * Rotation.from_rotvec(correction) * self.half
        q = self.q[0] * Rotation.from_quat(np.vstack(([0, 0, 0, 1], rotation_prefix(step.as_quat()))))
        midpoint = q[:-1]*Rotation.from_rotvec(.5*step.as_rotvec())
        xyz = self.poses[0, 1:4] + np.vstack(([0, 0, 0], np.cumsum(midpoint.apply(self.body_steps), axis=0)))
        with output.open("x") as f:
            np.savetxt(f, np.column_stack((self.times, xyz, q.as_quat())), delimiter=",", fmt="%.12f",
                       header="unix_time_utc,x_m,y_m,z_m,qx,qy,qz,qw", comments="")


def fit(pairs, seconds=None):
    blocks = [Replay(folder).training_rows(ref, folder/"trajectory.csv", seconds) for folder, ref in pairs]
    design, target = (np.concatenate(items) for items in zip(*blocks))
    result = lsq_linear(design, target, bounds=([0]*3+[-30]*3, [1]*3+[30]*3))
    if not result.success:
        raise ValueError(result.message)
    return result.x


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest="mode", required=True)
    train = sub.add_parser("fit")
    train.add_argument("profile", type=Path)
    train.add_argument("--calibration-seconds", type=float)
    train.add_argument("--training", type=Path, nargs=2, action="append", required=True, metavar=("REPLAY", "REFERENCE"))
    apply = sub.add_parser("apply")
    apply.add_argument("profile", type=Path)
    apply.add_argument("replay", type=Path)
    apply.add_argument("output", type=Path)
    args = parser.parse_args()
    if args.mode == "fit":
        coefficients = fit(args.training, args.calibration_seconds)
        with args.profile.open("x") as f:
            json.dump(dict(coefficients=coefficients.tolist(), training=[[str(p) for p in row] for row in args.training],
                           calibration_seconds=args.calibration_seconds), f, indent=2)
    else:
        Replay(args.replay).apply(np.array(json.loads(args.profile.read_text())["coefficients"]), args.output)
