"""Compare a CloudScope local map to time-matched X200GO REAL_SLAM LAS returns."""

import argparse
from pathlib import Path
import re

import laspy
import numpy as np
from scipy.spatial import cKDTree
from scipy.spatial.transform import Rotation, Slerp

from check_stonex_trajectory import read_trajectories


def stratified_indices(size, limit, rng):
    count = min(limit, size)
    edges = np.linspace(0, size, count + 1, dtype=np.int64)
    return rng.integers(edges[:-1], edges[1:])


def lower_bound(stamps, value, include_equal=False):
    # Binary search directly on strided, memory-mapped LAS records.
    lo, hi = 0, len(stamps)
    while lo < hi:
        mid = (lo + hi) // 2
        if stamps[mid] < value or (include_equal and stamps[mid] == value):
            lo = mid + 1
        else:
            hi = mid
    return lo


def vendor_points(reference_path, first, last, limit, rng):
    pattern = re.compile(re.escape(reference_path.stem) + r"_(\d+)_(\d+)\.las", re.I)
    parts = []
    for path in reference_path.parent.iterdir():
        match = pattern.fullmatch(path.name)
        if match:
            total, number = map(int, match.groups())
            parts.append((number, total, path))
    parts.sort()
    if not parts or any(n != i or total != len(parts) for i, (n, total, _) in enumerate(parts, 1)):
        raise ValueError("Expected the complete numbered LAS set belonging to the vendor .bin file")
    chunks = []
    for _, _, path in parts:
        with laspy.open(path) as las:
            h = las.header
            if h.point_format.id != 3 or h.are_points_compressed or not h.point_count:
                raise ValueError(f"{path.name}: expected nonempty uncompressed X200GO LAS format 3")
            records = np.memmap(path, mode="r", dtype=h.point_format.dtype(), offset=h.offset_to_point_data,
                                shape=(h.point_count,))
            if records["gps_time"][0] > records["gps_time"][-1]:
                raise ValueError("Expected LAS returns sorted by vendor time of week")
            start = lower_bound(records["gps_time"], first)
            end = lower_bound(records["gps_time"], last, include_equal=True)
            if start < end:
                chunks.append((records[start:end], h.scales, h.offsets))
    total = sum(len(rows) for rows, _, _ in chunks)
    if total < 100:
        raise ValueError("Insufficient vendor LAS coverage for the selected reconstruction")
    indices = stratified_indices(total, limit, rng)
    xyz = []
    offset = 0
    for rows, scale, origin in chunks:
        selected = indices[(indices >= offset) & (indices < offset + len(rows))] - offset
        sample = rows[selected]
        if np.any((sample["gps_time"] < first) | (sample["gps_time"] > last)):
            raise ValueError("Sampled LAS timestamps are outside the requested interval")
        xyz.append(np.column_stack([sample[k] for k in ("X", "Y", "Z")]) * scale + origin)
        offset += len(rows)
    return np.vstack(xyz), total


def split_sample(points, rng):
    if len(points) < 100 or not np.isfinite(points).all():
        raise ValueError("Expected at least 100 finite sampled points in each map")
    order = rng.permutation(len(points))
    return np.split(points[order], [len(points) // 3])


def plane_residuals(query, target, tree):
    # Estimate planes in a bounded footprint so distant or nearly collinear samples
    # cannot provide a surface normal. Subsample queries to bound PCA memory.
    probes = query[np.linspace(0, len(query) - 1, min(25000, len(query)), dtype=int)]
    distances, indices = tree.query(probes, k=12)
    nearby = distances[:, -1] <= 1.
    patches = target[indices[nearby]]
    centers = patches.mean(axis=1)
    centered = patches - centers[:, None, :]
    values, axes = np.linalg.eigh(centered.transpose(0, 2, 1) @ centered)
    planar = (values[:, 1] > 1e-8) & (values[:, 1] >= .1 * values[:, 2]) & (values[:, 0] <= .1 * values[:, 1])
    residuals = np.abs(np.einsum("ij,ij->i", (probes[nearby] - centers)[planar], axes[planar, :, 0]))
    return residuals, len(probes)


def report(title, query, target):
    tree = cKDTree(target)
    distances, _ = tree.query(query)
    median, p90 = np.percentile(distances, [50, 90])
    print(f"{title}: median {median:.3f} m, P90 {p90:.3f} m, within 0.20 m {np.mean(distances <= .20):.1%}")
    errors, probes = plane_residuals(query, target, tree)
    if len(errors):
        median, p90 = np.percentile(errors, [50, 90])
        print(f"  Local plane distance: median {median:.3f} m, P90 {p90:.3f} m on {len(errors)}/{probes} probes")
    else:
        print(f"  No eligible local plane among {probes} probes")


def compare_map(reference, reconstruction, clock_offset, limit, fit):
    ref, times, poses = read_trajectories(reference, reconstruction / "trajectory.csv", clock_offset)
    t0, t1 = poses[[0, -1], 0]
    if t0 < times[0] or t1 > times[-1]:
        raise ValueError("The complete estimated trajectory must overlap the vendor trajectory")
    # LAS frame timestamps use the same seconds-of-week clock as the reference trajectory.
    first, last = (np.interp(t, times, np.unwrap(ref["time"], period=604800)) for t in (t0, t1))
    if last >= 604800:
        raise ValueError("LAS map comparison across a vendor week rollover is unsupported")
    rng = np.random.default_rng(2701)
    vendor, count = vendor_points(reference, first, last, limit, rng)
    origin = np.array([np.interp(t0, times, axis) for axis in ref["xyz"].T])
    orientation = Slerp(times, Rotation.from_quat(ref["xyzw"]))(t0)
    vendor = orientation.inv().apply(vendor - origin)

    # Only the reconstruction comparison reads PLY; the shared helpers work without plyfile.
    from plyfile import PlyData
    vertices = PlyData.read(str(reconstruction / "map.ply"), mmap="r")["vertex"].data
    sample = vertices[stratified_indices(len(vertices), limit, rng)]
    xyz = np.column_stack([sample[k] for k in ("x", "y", "z")])
    xyz = Rotation.from_quat(poses[0, 4:]).inv().apply(xyz - poses[0, 1:4])
    vendor_fit, vendor_test = split_sample(vendor, rng)
    cloud_fit, cloud_test = split_sample(xyz, rng)
    print(f"Sampled {len(vendor)}/{count} vendor returns and {len(xyz)}/{len(vertices)} reconstructed points")
    report("First-pose frame, CloudScope to vendor", cloud_test, vendor_test)
    report("First-pose frame, vendor to CloudScope", vendor_test, cloud_test)
    if fit:
        import small_gicp

        result = small_gicp.align(vendor_fit, cloud_fit, registration_type="GICP", downsampling_resolution=.25,
                                  max_correspondence_distance=.8, max_iterations=40, num_threads=1)
        if not result.converged or result.num_inliers < 30:
            raise ValueError("Diagnostic GICP fit did not converge with enough matches")
        transform = result.T_target_source
        rotation = Rotation.from_matrix(transform[:3, :3])
        adjusted = rotation.apply(cloud_test) + transform[:3, 3]
        print(f"GICP rigid correction: {np.linalg.norm(transform[:3, 3]):.3f} m at scan origin, "
              f"{np.degrees(rotation.magnitude()):.3f} deg, {result.num_inliers} fit inliers")
        report("Held-out GICP, CloudScope to vendor", adjusted, vendor_test)
        report("Held-out GICP, vendor to CloudScope", vendor_test, adjusted)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("reference", type=Path, help="Vendor REAL_SLAM trajectory .bin next to the numbered LAS files")
    parser.add_argument("reconstruction", type=Path, help="Directory containing map.ply and trajectory.csv")
    parser.add_argument("--reference-minus-utc", type=float, required=True, metavar="SECONDS")
    parser.add_argument("--max-points", type=int, default=300000, help="Maximum sample size per cloud")
    parser.add_argument("--fit-gicp", action="store_true", help="Also estimate a rigid correction on separate points")
    args = parser.parse_args()
    if args.max_points < 100:
        parser.error("--max-points must be at least 100")
    try:
        compare_map(args.reference, args.reconstruction, args.reference_minus_utc, args.max_points, args.fit_gicp)
    except (ValueError, OSError, KeyError, ImportError) as exc:
        parser.exit(1, f"{exc}\n")
