"""Stream calibrated X200XYZI returns into a local X200GO keyframe trajectory and LAS 1.2 parts."""

import argparse
import ast
from contextlib import ExitStack
from datetime import datetime, timezone
from pathlib import Path
import re
import struct
import tempfile

import cv2
import laspy
import numpy as np
from scipy.spatial.transform import Rotation

from check_stonex_trajectory import REFERENCE, WEEK_SECONDS, read_estimate
from georeference_stonex_trajectory import add_epsg


RETURNS = np.dtype([("xyz", "<f4", 3), ("dt", "<f4"), ("intensity", "u1")])


def scan_index(path):
    entries = []
    size = path.stat().st_size
    with path.open("rb") as f:
        if f.read(8) != b"X200XYZI":
            raise ValueError("Expected --stonex-export-returns output")
        previous = -np.inf
        while header := f.read(20):
            start, end, count = struct.unpack("<ddi", header)
            if not previous <= start < end or not 0 < count < 10_000_000:
                raise ValueError("Invalid scan header")
            offset = f.tell()
            if offset + count*RETURNS.itemsize > size:
                raise ValueError("Incomplete return stream")
            entries.append((start, end, count, offset))
            f.seek(count*RETURNS.itemsize, 1)
            previous = start
    return np.asarray(entries)


def read_scans(path, index):
    with path.open("rb") as f:
        for start, end, count, offset in index:
            f.seek(int(offset))
            yield start, end, np.fromfile(f, RETURNS, int(count))


class Trajectory:
    def __init__(self, path):
        p = read_estimate(path)
        self.t, self.xyz, self.q = p[:, 0], p[:, 1:4], p[:, 4:]
        self.q = self.q / np.linalg.norm(self.q, axis=1)[:, None]
        self.q[1:] *= np.cumprod(np.where(np.sum(self.q[1:]*self.q[:-1], axis=1)<0, -1, 1))[:, None]

    def at(self, times):
        times = np.asarray(times)
        i = np.clip(self.t.searchsorted(times)-1, 0, len(self.t)-2)
        f = np.clip((times-self.t[i])/(self.t[i+1]-self.t[i]), 0, 1)[..., None]
        xyz = self.xyz[i] + f*(self.xyz[i+1]-self.xyz[i])
        # Normalized linear quaternion interpolation over individual 0.1 or 0.2 s scans.
        q = self.q[i] + f*(self.q[i+1]-self.q[i])
        return xyz, Rotation.from_quat(q)


def keyframes(survey, track, logged):
    sunday = -4*86400 + np.floor((track.t[0]+4*86400)/WEEK_SECONDS)*WEEK_SECONDS
    if logged:
        log, = (survey/"REAL_SLAM").glob("log-*.log")
        stamps = np.array([float(s) for s in re.findall(rb"\bstamp ([\d.]+) cpu", log.read_bytes())])
        gps = np.unwrap(stamps, period=WEEK_SECONDS)[9:-10:10]
        if not len(gps) or np.any(np.diff(gps)<=0):
            raise ValueError("Invalid acquisition log keyframe times")
        utc = gps + sunday - 18
        utc = utc[(utc>=track.t[0]) & (utc<=track.t[-1])]
    else:
        utc = np.arange(track.t[0], track.t[-1], 1.005)
    if len(utc)<2:
        raise ValueError("Insufficient overlapping keyframes")
    return sunday, utc


class Camera:
    def __init__(self, survey, index, calibration, week, video):
        suffix = ("left_cam00", "right_cam01")[index-1]
        self.intr = calibration["camera_instrinsic_parameters_"+suffix]
        self.extr = np.linalg.inv(calibration["T_imu2"+suffix.replace("_", "")+"_refine"].reshape(4, 4))
        base = survey/"COLOR_CAM"/f"corcam_{index}"
        self.utc = np.unwrap(np.loadtxt(base.with_suffix(".ts")), period=WEEK_SECONDS)+week
        if len(self.utc) < 2 or not np.isfinite(self.utc).all() or np.any(np.diff(self.utc)<0):
            raise ValueError("Invalid camera timing")
        self.cap = cv2.VideoCapture(str(video or base.with_suffix(".h265")), cv2.CAP_FFMPEG,
                                    [cv2.CAP_PROP_N_THREADS, 3])
        if not self.cap.isOpened():
            raise ValueError(f"Cannot decode camera {index}")
        self.index = -1
        self.images = {}

    def nearest(self, times):
        r = np.clip(self.utc.searchsorted(times), 1, len(self.utc)-1)
        return np.where(times-self.utc[r-1] <= self.utc[r]-times, r-1, r)

    def frame(self, index):
        if index in self.images:
            return self.images[index]
        if index < self.index or self.index == -1 and index>15 and self.cap.get(cv2.CAP_PROP_FRAME_COUNT)>0:
            if not self.cap.set(cv2.CAP_PROP_POS_FRAMES, int(index)):
                raise ValueError("Camera stream does not support indexed seeking")
            self.index = index-1
        while self.index < index:
            if not self.cap.grab():
                raise ValueError(f"Video ended before camera timestamp {index}")
            self.index += 1
        ok, image = self.cap.retrieve()
        if not ok or tuple(image.shape[1::-1]) != tuple(self.intr[:2]):
            raise ValueError(f"Frame {index} differs from camera calibration")
        if len(self.images) >= 3:
            del self.images[next(iter(self.images))]
        self.images[index] = image
        return image

    def project(self, body):
        p = body @ self.extr[:3, :3].T + self.extr[:3, 3]
        rho = np.hypot(p[:, 0], p[:, 1])
        theta = np.arctan2(rho, p[:, 2])
        width, height, _, cx, cy, fx, fy, k1, k2, k3, k4 = self.intr
        t2 = theta**2
        radius = theta*(1+t2*(k1+t2*(k2+t2*(k3+t2*k4))))
        uv = np.rint([cx, cy]+p[:, :2]*(radius/np.maximum(rho, 1e-12))[:, None]*[fx, fy]).astype(int)
        good = ((theta < np.deg2rad(100)) & (uv[:, 0]>=0) & (uv[:, 1]>=0) &
                (uv[:, 0]<width) & (uv[:, 1]<height))
        return uv, theta, np.linalg.norm(p, axis=1), good


def colour(cameras, track, world, times):
    rgb = np.zeros((len(times), 3), dtype=np.uint16)
    best = np.full(len(times), np.inf)
    for camera in cameras:
        frames = camera.nearest(times)
        for frame in np.unique(frames):
            idx = np.flatnonzero((frames==frame) & (abs(times-camera.utc[frame])<=.1))
            if not len(idx):
                continue
            xyz, pose = track.at(camera.utc[frame])
            uv, theta, depth, visible = camera.project(pose.inv().apply(world[idx]-xyz))
            # Reject returns behind a nearer surface within the same camera cell.
            j = np.flatnonzero(visible)
            cell = (uv[j, 1]//8)*int(np.ceil(camera.intr[0]/8)) + uv[j, 0]//8
            cells, inv = np.unique(cell, return_inverse=True)
            nearest = np.full(len(cells), np.inf)
            np.minimum.at(nearest, inv, depth[j])
            keep = j[(depth[j] <= nearest[inv]+np.maximum(.25, .02*depth[j])) & (theta[j]<best[idx[j]])]
            if len(keep):
                img = camera.frame(int(frame))
                rgb[idx[keep]] = img[uv[keep, 1], uv[keep, 0], ::-1].astype(np.uint16)*257
                best[idx[keep]] = theta[keep]
    return rgb, np.isfinite(best)


def export(args):
    track = Trajectory(args.trajectory)
    week, utc = keyframes(args.survey, track, args.logged_timing)
    if args.window:
        a, b = args.window
        utc = utc[(utc>=a+track.t[0]) & (utc<=b+track.t[0])]
    if len(utc)<2 or args.rate <= 0 or not np.isfinite(args.rate):
        raise ValueError("At least two keyframes and a positive point rate are required")
    poses = np.zeros(len(utc), dtype=REFERENCE)
    poses["time"] = (utc-week+18)%WEEK_SECONDS
    poses["index"] = np.arange(len(utc))
    positions, rotations = track.at(utc)
    poses["xyz"], poses["xyzw"] = positions, rotations.as_quat()
    parts = max(1, int(np.floor((utc[-1]-utc[0])/550+.5)))
    groups = np.array_split(np.arange(len(utc)), parts)
    part_for_key = np.repeat(np.arange(parts), [len(g) for g in groups])
    boundaries = (utc[:-1]+utc[1:])/2
    first = max(track.t[0],utc[0]-(utc[1]-utc[0])/2)
    last = min(track.t[-1],utc[-1]+(utc[-1]-utc[-2])/2)
    index = scan_index(args.returns)
    eligible = index[(index[:, 1]>=first-.01)&(index[:, 0]<=last+.01)]
    if not len(eligible):
        raise ValueError("No return data in the selected interval")
    seconds = np.maximum(0, np.minimum(eligible[:, 1],last)-np.maximum(eligible[:, 0],first))
    available = np.sum(eligible[:, 2]*seconds/(eligible[:, 1]-eligible[:, 0]))
    ratio = min(1., args.rate*(last-first)/available)
    selected_parts = range(parts) if args.part is None else [args.part-1]
    if any(i<0 or i>=parts for i in selected_parts):
        raise ValueError("Invalid LAS part number")
    selected_keys = np.concatenate([groups[i] for i in selected_parts])
    if selected_keys[0]:
        first = boundaries[selected_keys[0]-1]
    if selected_keys[-1] < len(utc)-1:
        last = boundaries[selected_keys[-1]]
    stem = "optimised_"+datetime.fromtimestamp(utc[0], timezone.utc).strftime("%Y-%m-%d_%H-%M-%S")
    args.output.parent.mkdir(parents=True, exist_ok=True)
    if args.output.exists():
        raise FileExistsError(args.output)
    with tempfile.TemporaryDirectory(dir=args.output.parent, prefix=".factory-") as tmp, ExitStack() as handles:
        stage = Path(tmp)/"result"
        stage.mkdir()
        poses.tofile(stage/(stem+".bin"))
        cameras = []
        if args.rgb:
            calibration = {a.strip(): np.array(ast.literal_eval(b)) for line in (args.survey/"slam_calib.yaml").read_text().splitlines()
                           if ": [" in line for a, b in [line.split(":", 1)]}
            for i in (1, 2):
                cam = Camera(args.survey, i, calibration, week, args.videos[i-1] if args.videos else None)
                cameras.append(cam)
                handles.callback(cam.cap.release)
        header = laspy.LasHeader(point_format=3, version="1.2")
        header.scales = np.full(3, .0001)
        # Georeferenced coordinates exceed the 32-bit range at 0.1 mm without an offset.
        header.offsets = np.floor(track.xyz.min(0)/1000)*1000
        if args.epsg:
            add_epsg(header, args.epsg)
        writers = {i:handles.enter_context(laspy.open(stage/f"{stem}_{parts}_{i+1}.las", mode="w", header=header)) for i in selected_parts}
        n = matched = 0
        seen = np.zeros(len(utc), dtype=np.int64)
        pending = {}

        def flush(key):
            for records in pending.pop(key):
                writers[part_for_key[key]].write_points(records)

        for a,b,raw in read_scans(args.returns, eligible[(eligible[:, 1]>=first-.01)&(eligible[:, 0]<=last+.01)]):
            if b < first-.01:
                continue
            if a > last+.01:
                break
            firing = a + raw["dt"].astype(float)
            keep = (firing>=first) & (firing<=last)
            count = max(1, round(len(raw)*ratio))
            sample = ((np.arange(count)+.5)*len(raw)/count).astype(int)
            raw = raw[sample[keep[sample]]]
            if not len(raw):
                continue
            times = a+raw["dt"].astype(float)
            location, rotation = track.at(times)
            world = location+rotation.apply(raw["xyz"])
            keys = boundaries.searchsorted(times)
            inside = (keys>=selected_keys[0]) & (keys<=selected_keys[-1])
            keys, raw, world, times = keys[inside], raw[inside], world[inside], times[inside]
            if not len(keys):
                continue
            rec = laspy.ScaleAwarePointRecord.zeros(len(raw), header=header)
            rec.x, rec.y, rec.z = world.T
            rec.gps_time = poses["time"][keys]
            rec.intensity = raw["intensity"]
            rec.array["bit_fields"] = 9  # Return 1 of 1 in LAS format 3.
            if cameras:
                rgb, valid = colour(cameras, track, world, times)
                rec.red, rec.green, rec.blue = rgb.T
                matched += valid.sum()
            # Firing order within a packet can cross the keyframe boundary.
            for key in np.unique(keys):
                pending.setdefault(key, []).append(rec[keys==key])
            for key in sorted(pending):
                if key < keys.max()-1:
                    flush(key)
            np.add.at(seen, keys, 1)
            n += len(raw)
        if not seen[selected_keys].all():
            raise ValueError("Return stream missed one or more selected keyframes")
        for key in sorted(pending):
            flush(key)
        handles.close()
        stage.rename(args.output)
        print(f"{len(utc)} keys, {parts} LAS parts, {n} returns, {matched} camera-coloured")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("survey", "trajectory", "returns", "output"):
        parser.add_argument(name, type=Path)
    parser.add_argument("--logged-timing", action="store_true", help="use onboard acquisition timestamps only")
    parser.add_argument("--rate", type=float, default=275000., help="maximum selected returns per second")
    parser.add_argument("--window", type=float, nargs=2, metavar=("START", "END"))
    parser.add_argument("--part", type=int, help="export only one numbered LAS part with the common trajectory")
    parser.add_argument("--rgb", action="store_true")
    parser.add_argument("--epsg", type=int, default=0, help="CRS key, e.g. 23700 for a georeferenced EOV trajectory")
    parser.add_argument("--videos", type=Path, nargs=2, help="optional seekable lossless remuxes of the two H.265 streams")
    export(parser.parse_args())
