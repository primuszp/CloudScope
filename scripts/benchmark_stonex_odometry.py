"""Replay exported raw X200GO scans through isolated external odometry benchmarks."""

import argparse
from importlib.metadata import version
from itertools import islice
from pathlib import Path
import struct
from time import perf_counter

import numpy as np
from scipy.spatial.transform import Rotation


SCAN_HEADER = struct.Struct("<ddi")
POSE_HEADER = "unix_time_utc,x_m,y_m,z_m,qx,qy,qz,qw"


def scan_records(path):
    with path.open("rb") as stream:
        if stream.read(8) != b"X200XYZ1":
            raise ValueError("Expected an X200GO scan export")
        previous_end = -np.inf
        while header := stream.read(SCAN_HEADER.size):
            start, end, count = SCAN_HEADER.unpack(header)
            if not (np.isfinite(start) and np.isfinite(end) and previous_end <= end and start < end and 0 < count < 10**7):
                raise ValueError("Invalid scan extent or sample count")
            data = np.fromfile(stream, dtype="<f4", count=count * 4)
            if data.size != count * 4:
                raise ValueError("Truncated scan payload")
            previous_end = end
            yield start, end, data.reshape(-1, 4)


def scans(path, group=1):
    if group == 1:
        yield from scan_records(path)
        return
    records = scan_records(path)
    while chunk := list(islice(records, group)):
        start, end = chunk[0][0], chunk[-1][1]
        for scan_start, _, data in chunk:
            data[:, 3] += scan_start - start
        yield start, end, np.concatenate([data for _, _, data in chunk])


def kiss_icp(voxel, threads):
    from kiss_icp.config import KISSConfig
    from kiss_icp.kiss_icp import KissICP

    config = KISSConfig()
    config.data.min_range = 0.5
    config.data.max_range = 60
    config.mapping.voxel_size = voxel
    config.registration.max_num_threads = threads
    odometry = KissICP(config)
    print(f"KISS-ICP {version('kiss-icp')}, voxel {voxel} m, threads {threads}", flush=True)
    while True:
        points, times = yield odometry.last_pose
        odometry.register_frame(points, times)


def small_gicp(voxel, threads):
    import small_gicp as gicp

    target = gicp.GaussianVoxelMap(voxel)
    target.set_lru(100, 10)
    pose, delta = np.eye(4), np.eye(4)
    frame = 0
    print(f"small_gicp {version('small-gicp')}, Gaussian voxel {voxel} m, threads {threads}", flush=True)
    while True:
        points, fractions = yield pose
        # Constant velocity compensation to the scan end, matching the KISS-ICP time convention.
        age = 1 - fractions
        rotation = Rotation.from_matrix(delta[:3, :3]).as_rotvec()
        points = Rotation.from_rotvec(-age[:, None] * rotation).apply(points)
        points -= age[:, None] * (delta[:3, :3].T @ delta[:3, 3])
        cloud, _ = gicp.preprocess_points(points, downsampling_resolution=.18, num_neighbors=10, num_threads=threads)
        if frame:
            result = gicp.align(target, cloud, pose @ delta, max_correspondence_distance=.8,
                                num_threads=threads, max_iterations=20)
            if result.num_inliers < max(20, .2 * cloud.size()):
                raise ValueError(f"VGICP lost overlap at scan {frame}: {result.num_inliers}/{cloud.size()}")
            delta = np.linalg.inv(pose) @ result.T_target_source
            pose = result.T_target_source.copy()
        target.insert(cloud, pose)
        frame += 1


def inputs(args):
    for index, (start, end, scan) in enumerate(scans(args.scans, args.group)):
        if index == 0:
            origin = start
        if args.seconds and end - origin > args.seconds + 1e-6:
            break
        xyz = np.ascontiguousarray(scan[:, :3], dtype=np.float64)
        times = np.ascontiguousarray(scan[:, 3], dtype=np.float64)
        times -= times.min()
        if not np.isfinite(xyz).all() or not np.isfinite(times).all() or times.max() <= 0:
            raise ValueError(f"Invalid returns in scan {index}")
        times /= times.max()
        yield end, xyz, times


def kiss_slam(args, voxel):
    from kiss_slam.config import KissSLAMConfig
    from kiss_slam.slam import KissSLAM

    config = KissSLAMConfig()
    config.odometry.preprocessing.min_range = .5
    config.odometry.preprocessing.max_range = 60
    config.odometry.mapping.voxel_size = voxel
    config.odometry.registration.max_num_threads = args.threads
    slam = KissSLAM(config)
    epochs = []
    for end, points, time in inputs(args):
        slam.process_scan(points, time)
        epochs.append(end)
    if len(epochs) < 2:
        raise ValueError("Expected at least two processed scans")
    slam.generate_new_node()
    slam.local_map_graph.erase_last_local_map()
    poses, _ = slam.fine_grained_optimization()
    print(f"KISS-SLAM {version('kiss-slam')}, {len(slam.closures)} loop closures", flush=True)
    return epochs, poses


def replay(args):
    voxel = args.voxel if args.voxel is not None else (.8 if args.engine == "small-gicp" else .6)
    started = perf_counter()
    if args.engine == "kiss-slam":
        epochs, poses = kiss_slam(args, voxel)
    else:
        engine = {"kiss-icp": kiss_icp, "small-gicp": small_gicp}[args.engine]
        runner = engine(voxel, args.threads)
        next(runner)
        epochs, poses = [], []
        for end, xyz, time in inputs(args):
            pose = runner.send((xyz, time))
            if not np.isfinite(pose).all():
                raise ValueError(f"Invalid pose in scan {len(epochs)}")
            epochs.append(end)
            poses.append(pose.copy())
            if len(epochs) % 1000 == 0:
                print(f"{len(epochs)} scans in {perf_counter() - started:.1f}s", flush=True)
    if len(epochs) < 2:
        raise ValueError("Expected at least two processed scans")
    poses = np.asarray(poses)
    if poses.shape != (len(epochs), 4, 4) or not np.isfinite(poses).all():
        raise ValueError("The solver must return one finite pose per processed scan")
    rows = np.column_stack([epochs, poses[:, :3, 3], Rotation.from_matrix(poses[:, :3, :3]).as_quat()])
    with args.output.open("x", encoding="utf-8", newline="") as stream:
        np.savetxt(stream, rows, delimiter=",", header=POSE_HEADER, comments="", fmt="%.12f")
    print(f"{len(rows)} scans in {perf_counter() - started:.1f}s")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("engine", choices=["kiss-icp", "small-gicp", "kiss-slam"])
    parser.add_argument("scans", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--seconds", type=float, default=0)
    parser.add_argument("--voxel", type=float)
    parser.add_argument("--threads", type=int, default=2)
    parser.add_argument("--group", type=int, default=1, help="number of successive 0.2 s scans per input frame")
    args = parser.parse_args()
    if not np.isfinite(args.seconds) or args.seconds < 0 or args.threads < 1 or args.group < 1:
        parser.error("expected nonnegative duration and positive thread and scan-group counts")
    if args.voxel is not None and (not np.isfinite(args.voxel) or args.voxel <= 0):
        parser.error("expected a positive voxel size")
    try:
        replay(args)
    except (OSError, ValueError, struct.error) as error:
        parser.exit(1, f"{error}\n")
