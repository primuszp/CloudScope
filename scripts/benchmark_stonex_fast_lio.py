"""Adapt the X200GO export to the offline FAST_LIO_PY inputs."""

import argparse
import csv
from contextlib import ExitStack
from itertools import chain
from pathlib import Path
import struct
import sys
from types import SimpleNamespace

import numpy as np
from scipy.spatial.transform import Rotation

from benchmark_stonex_odometry import POSE_HEADER, scans
from stonex_normal_weights import compare_normal_updates
from stonex_relevel import install_relevel
from stonex_stationary_update import install_stationary_update


LIDAR_TOPIC, IMU_TOPIC = "/points", "/imu"
POINT = np.dtype([("ns", "<u4"), ("xyz", "<f4", 3), ("metadata", "u1", 3)])
BIAS_SERIES_HEADER = "unix_time_utc,bg_x_rad_s,bg_y_rad_s,bg_z_rad_s"


def header(time):
    ns = round(time * 1e9)
    seconds, remainder = divmod(ns, 10**9)
    return struct.pack("<IIII", 0, seconds, remainder, 0), ns


class StonexInput:
    def __init__(self, lidar, imu, group, duration):
        self.group = group
        frames = scans(lidar, group)
        first = next(frames)
        self.frames = chain([first], frames)
        self.origin = first[0]
        self.first_end = first[1]
        # The upstream scan end arithmetic includes float32 offsets. Use a
        # local clock so adding an offset cannot round Unix epochs to 128 s.
        self.clock = self.origin - 1
        self.duration = duration
        if imu.stat().st_size % (7 * 8):
            raise ValueError("Truncated X200GO IMU export")
        self.imu = np.memmap(imu, dtype="<f8", mode="r").reshape(-1, 7)
        if not np.isfinite(self.imu).all() or np.any(np.diff(self.imu[:, 0]) <= 0):
            raise ValueError("Invalid IMU samples")
        self.first_imu = np.searchsorted(self.imu[:, 0], self.origin - .005)
        last = self.origin + duration + .01 if duration else self.imu[-1, 0]
        self.last_imu = min(len(self.imu), np.searchsorted(self.imu[:, 0], last, side="right"))

    def read_messages(self, **_):
        index = self.first_imu
        imu_message = np.zeros(37, dtype="<f8")
        imu_message[4] = -1  # Input supplies angular rate and specific force.
        for start, end, points in self.frames:
            if self.duration and end - self.origin > self.duration + 1e-6:
                break
            points = points[np.argsort(points[:, 3], kind="stable")]
            # Preserve measured timing, including firings just outside a nominal boundary.
            beginning = start + float(points[0, 3])
            stamp, ns = header(beginning - self.clock)
            payload = np.zeros(len(points), dtype=POINT)
            payload["xyz"] = points[:, :3]
            payload["ns"] = np.rint((points[:, 3].astype(np.float64) - points[0, 3]) * 1e9).astype("<u4")
            metadata = struct.pack("<QIB3xI", ns, len(points), 0, len(points))
            yield LIDAR_TOPIC, (None, stamp + metadata + payload.tobytes()), None
            last_firing = beginning + float(payload["ns"][-1]) / 1e9
            bound = min(self.last_imu, np.searchsorted(self.imu[:, 0], last_firing, side="right") + 1)
            for time, *channels in self.imu[index:bound]:
                stamp, _ = header(time - self.clock)
                imu_message[13:16] = channels[:3]
                imu_message[25:28] = channels[3:]
                yield IMU_TOPIC, (None, stamp + imu_message.tobytes()), None
            index = bound

    def get_message_count(self, **_):
        # Progress denominator. IMU messages dominate at approximately 1 kHz.
        return max(1, self.last_imu - self.first_imu)

    def close(self):
        pass


def trace_lidar_updates(fastlio, utc_offset, stream):
    """Record the states on either side of the unmodified LiDAR update."""
    writer = csv.writer(stream, lineterminator="\n")
    writer.writerow(["unix_time_utc", "matches", "rotation_info_ratio",
                     *(f"{phase}_{field}" for phase in ("pred", "post") for field in
                       ("qx", "qy", "qz", "qw", "bg_x", "bg_y", "bg_z", "ba_x", "ba_y", "ba_z",
                        "gravity_x", "gravity_y", "gravity_z"))])
    process = fastlio.ImuProcess.process
    update = fastlio.update_iterated
    time = None

    def record_time(processor, measurement, state):
        nonlocal time
        time = measurement["lidar_end"] + utc_offset
        return process(processor, measurement, state)

    def state_row(state):
        return [*Rotation.from_matrix(state.rot).as_quat(), *state.bg, *state.ba, *state.grav]

    def record_update(state, propagated, measure, *args, **kwargs):
        predicted = state_row(propagated)
        jacobian = None

        def record_measurement(state, converge):
            nonlocal jacobian
            h, residual, valid = measure(state, converge)
            if valid:
                jacobian = h
            return h, residual, valid

        result = update(state, propagated, record_measurement, *args, **kwargs)
        ratio = np.nan
        matches = 0 if jacobian is None else len(jacobian)
        if matches:
            # Remove translation from the point-to-plane angular information.
            information = jacobian[:, :6].T @ jacobian[:, :6]
            cross = information[:3, 3:]
            angular = information[3:, 3:] - cross.T @ np.linalg.pinv(information[:3, :3]) @ cross
            eigen = np.linalg.eigvalsh(angular)
            if eigen[-1] > 0:
                ratio = max(0., eigen[0]) / eigen[-1]
        writer.writerow([time, matches, ratio, *predicted, *state_row(result)])
        return result

    fastlio.ImuProcess.process = record_time
    fastlio.update_iterated = record_update


def read_prediction_bias_series(path):
    with path.open(encoding="utf-8-sig") as stream:
        if stream.readline().strip() != BIAS_SERIES_HEADER:
            raise ValueError("Expected UTC timestamps and three gyro biases in rad/s")
        samples = np.loadtxt(stream, delimiter=",", ndmin=2)
    if (len(samples) < 2 or samples.shape[1] != 4 or not np.isfinite(samples).all()
            or np.any(np.diff(samples[:, 0]) <= 0)):
        raise ValueError("Expected at least two finite, strictly ordered gyro-bias rows")
    return samples


def pin_prediction_gyro_bias(fastlio, bias, series=None, utc_offset=0):
    process = fastlio.ImuProcess.process

    def predict_with_bias(processor, measurement, state):
        # Keep the filter's update and covariance intact. Override only the
        # nominal bias used to propagate and deskew the next scan.
        value = bias
        if series is not None:
            midpoint = utc_offset + .5 * (measurement["lidar_beg"] + measurement["lidar_end"])
            if series[0, 0] <= midpoint <= series[-1, 0]:
                value = np.array([np.interp(midpoint, series[:, 0], axis) for axis in series[:, 1:].T])
        if value is not None:
            state.bg = value.copy()
        return process(processor, measurement, state)

    fastlio.ImuProcess.process = predict_with_bias


GRAVITY = slice(21, 23)
FROZEN_GRAVITY_VARIANCE = 1e-10  # rad^2 on the S2 tangent


def freeze_gravity(fastlio):
    """Hold the initialized world gravity fixed in every later predict and update.

    Upstream estimates gravity as a free S2 state. LiDAR then pins the attitude
    to the local map, and the tilting map is absorbed by a rotating gravity
    estimate. Clearing its covariance makes its gain negligible, so a tilt error must be
    explained by the attitude instead.
    """
    process, update = fastlio.ImuProcess.process, fastlio.update_iterated
    fixed = None

    def hold(state):
        nonlocal fixed
        if getattr(state, "P", None) is None or len(state.P) <= GRAVITY.start:
            return
        if fixed is None:
            fixed = state.grav.copy()
        state.grav = fixed.copy()
        state.P[GRAVITY, :] = 0
        state.P[:, GRAVITY] = 0
        # Upstream inverts P in the update, so keep a negligible variance.
        state.P[GRAVITY, GRAVITY] = FROZEN_GRAVITY_VARIANCE * np.eye(2)

    def predict(processor, measurement, state):
        result = process(processor, measurement, state)
        if not processor.imu_need_init_:
            hold(state)
        return result

    def correct(state, propagated, *args, **kwargs):
        hold(state)
        hold(propagated)
        result = update(state, propagated, *args, **kwargs)
        hold(result)
        return result

    fastlio.ImuProcess.process = predict
    fastlio.update_iterated = correct


def replay(args):
    sys.path.insert(0, str(args.upstream.resolve()))
    import fastlio

    capture = StonexInput(args.scans, args.imu, args.group, args.seconds)
    fastlio._try_import_rosbag = lambda: SimpleNamespace(Bag=lambda _: capture)
    if args.imu_prior_seconds:
        # Offline ablation: change only the initial observations. The map still
        # starts at the same scan and process() retains the real IMU boundary.
        first, stop = np.searchsorted(capture.imu[:, 0], [capture.origin, capture.origin + args.imu_prior_seconds])
        prior = capture.imu[first:stop]
        if len(prior) <= args.imu_init_samples:
            raise ValueError("The stationary interval has too few IMU samples")
        original_init = fastlio.ImuProcess.imu_init

        def init_from_prior(processor, measurement, state):
            seeded = dict(measurement, imu_acc=prior[:, 4:], imu_gyro=prior[:, 1:4])
            return original_init(processor, seeded, state)

        fastlio.ImuProcess.imu_init = init_from_prior
    # LiDAR points and IMU axes are already rotated into the same calibrated frame.
    lever_arm = np.asarray(args.lever_arm, dtype=np.float64)
    bias = None if args.prediction_gyro_bias is None else np.asarray(args.prediction_gyro_bias)
    series = None if args.prediction_gyro_bias_series is None else read_prediction_bias_series(args.prediction_gyro_bias_series)
    if bias is not None or series is not None:
        pin_prediction_gyro_bias(fastlio, bias, series, capture.clock)
    if args.freeze_gravity:
        # Innermost hook: traces and stationary updates see the held gravity.
        freeze_gravity(fastlio)
    args.output.mkdir()
    with ExitStack() as stack:
        applied_stationary_update = None
        if args.relevel_stops or args.stop_gyro_bias:
            stream = stack.enter_context((args.output / "relevel.csv").open("x", encoding="utf-8", newline=""))
            install_relevel(fastlio, capture.clock, capture.first_end, args.stationary_imu,
                            args.stationary_after or 0, stream, use_filter_gravity=args.freeze_gravity,
                            tilt=args.relevel_stops, bias=args.stop_gyro_bias)
        if args.stationary_update:
            stream = stack.enter_context((args.output / "stationary-update.csv").open("x", encoding="utf-8", newline=""))
            applied_stationary_update = install_stationary_update(
                fastlio, capture.clock, capture.first_end, args.stationary_update, args.stationary_imu,
                args.stationary_after, stream, args.submap_overlap_radius)
        if args.compare_normal_weights:
            stream = stack.enter_context((args.output / "normal-pairs.csv").open("x", encoding="utf-8", newline=""))
            compare_normal_updates(fastlio, capture.clock, capture.first_end, args.compare_normal_weights, stream)
        if args.trace_updates:
            stream = stack.enter_context((args.output / "updates.csv").open("x", encoding="utf-8", newline=""))
            trace_lidar_updates(fastlio, capture.clock, stream)
        fastlio.run(str(args.scans), LIDAR_TOPIC, IMU_TOPIC, str(args.output), det_range=60,
                    point_filter_num=1, extrinsic_T=lever_arm, extrinsic_R=np.eye(3), extrinsic_est_en=False,
                    num_max_init=args.imu_init_samples, b_acc_cov=args.acc_bias_walk)
        if applied_stationary_update is not None and not applied_stationary_update():
            raise ValueError("Replay ended before the requested stationary update")
    trajectory = np.loadtxt(args.output / "Log/trajectory_py_tum.txt", ndmin=2)
    if len(trajectory) < 2 or trajectory.shape[1] != 8 or not np.isfinite(trajectory).all():
        raise ValueError("FAST_LIO_PY did not produce a usable trajectory")
    trajectory[:, 0] += capture.clock
    if lever_arm.any():
        # Score the LiDAR origin in every run, including nonzero translations.
        trajectory[:, 1:4] += Rotation.from_quat(trajectory[:, 4:]).apply(lever_arm)
    np.savetxt(args.output / "trajectory.csv", trajectory, delimiter=",", header=POSE_HEADER,
               comments="", fmt="%.12f")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("upstream", "scans", "imu", "output"):
        parser.add_argument(name, type=Path)
    parser.add_argument("--group", type=int, default=1)
    parser.add_argument("--seconds", type=float, default=0)
    parser.add_argument("--imu-init-samples", type=int, default=10,
                        help="minimum raw IMU samples to accumulate on a stationary start")
    parser.add_argument("--imu-prior-seconds", type=float, default=0,
                        help="use this verified stationary prefix for offline IMU initialization")
    parser.add_argument("--lever-arm", nargs=3, type=float, default=(0, 0, 0), metavar=("X", "Y", "Z"),
                        help="LiDAR origin in the aligned IMU axes, in meters")
    parser.add_argument("--trace-updates", action="store_true", help="write IMU prediction and LiDAR update states")
    parser.add_argument("--freeze-gravity", action="store_true",
                        help="keep the initialized world gravity fixed instead of estimating it")
    parser.add_argument("--acc-bias-walk", type=float, default=1e-4, metavar="VARIANCE",
                        help="accelerometer bias random-walk variance passed to FAST_LIO_PY (upstream 1e-4)")
    parser.add_argument("--stop-gyro-bias", action="store_true",
                        help="update the gyro bias from the measured angular rate at every later verified stop")
    parser.add_argument("--relevel-stops", action="store_true",
                        help="rotate attitude and local map to the verified stop up vector at every later stop")
    parser.add_argument("--compare-normal-weights", nargs=2, type=float, metavar=("START", "END"),
                        help="compare a single uniform and balanced LiDAR update, seconds from first nominal scan end")
    parser.add_argument("--stationary-update", choices=("gravity", "bias", "gravity-align", "submap", "submap-gravity"),
                        help="inject a stationary observation or restart the local map with optional gravity alignment")
    parser.add_argument("--stationary-imu", type=Path, help="verified VehicleTurn stationary IMU CSV")
    parser.add_argument("--stationary-after", type=float, help="earliest eligible stop in seconds from first scan end")
    parser.add_argument("--submap-overlap-radius", type=float, default=0, metavar="METERS",
                        help="transfer previous map points within this LiDAR radius into the restart pose frame")
    parser.add_argument("--prediction-gyro-bias", nargs=3, type=float, metavar=("X", "Y", "Z"),
                        help="use this fixed bias in rad/s for scan propagation and deskew")
    parser.add_argument("--prediction-gyro-bias-series", type=Path,
                        help="interpolate an offline UTC bias CSV at scan midpoints; use fixed or estimated bias outside its range")
    args = parser.parse_args()
    if args.group < 1 or args.group > 20 or not np.isfinite(args.seconds) or args.seconds < 0:
        parser.error("expected 1–20 source scans per frame and a nonnegative duration")
    if args.imu_init_samples < 1:
        parser.error("expected a positive IMU initialization sample count")
    if not np.isfinite(args.imu_prior_seconds) or args.imu_prior_seconds < 0:
        parser.error("expected a nonnegative stationary IMU prior duration")
    if not np.isfinite(args.acc_bias_walk) or args.acc_bias_walk <= 0:
        parser.error("expected a positive accelerometer bias random-walk variance")
    if not np.isfinite(args.lever_arm).all():
        parser.error("expected a finite lever arm")
    if args.prediction_gyro_bias is not None and not np.isfinite(args.prediction_gyro_bias).all():
        parser.error("expected a finite gyro bias")
    if args.compare_normal_weights is not None:
        start, end = args.compare_normal_weights
        if not np.isfinite([start, end]).all() or not 0 <= start < end:
            parser.error("expected a nonnegative, ordered normal-weight comparison window")
    stop_updates = args.relevel_stops or args.stop_gyro_bias
    if stop_updates and (args.stationary_imu is None or args.stationary_update):
        parser.error("stop re-levelling requires --stationary-imu and excludes --stationary-update")
    if args.stationary_update:
        if (args.stationary_imu is None or args.stationary_after is None or
                not np.isfinite(args.stationary_after) or args.stationary_after < 0):
            parser.error("stationary update requires an IMU log and a nonnegative stop search time")
    elif not stop_updates and (args.stationary_imu is not None or args.stationary_after is not None):
        parser.error("stationary IMU log and search time require a stationary update mode")
    if not np.isfinite(args.submap_overlap_radius) or args.submap_overlap_radius < 0:
        parser.error("expected a finite nonnegative map overlap radius")
    if args.submap_overlap_radius and args.stationary_update not in ("submap", "submap-gravity"):
        parser.error("map overlap requires a submap restart")
    try:
        replay(args)
    except (OSError, ValueError) as error:
        parser.exit(1, f"{error}\n")
