"""Readers for GOpost inputs, SlamCore outputs and GOpost project folders."""

from dataclasses import dataclass
from pathlib import Path
import re
import xml.etree.ElementTree as ET

import numpy as np

from match_stonex_targets import gga  # noqa: F401  (re-exported: NMEA GGA from *_Rtk.dfnav)
from perturb_stonex_imu import ACC, GYRO, first_anchor
from score_stonex_engine_runs import POSE, Poses, similarity  # noqa: F401

# IMUPOS.bin: 22 little-endian doubles per HF sample. Known columns: 0 time, 1-3 attitude
# (z, y, x Euler, rad), 7-9 position; the rest are filter states (see diagnose_stonex_imupos.py).
IMUPOS_COLUMNS = 22


def read_poses(path):
    """optimised_*.bin keyframes: index, GPS time of week, xyz, xyzw quaternion."""
    data = np.fromfile(path, POSE)
    if Path(path).stat().st_size != data.nbytes:
        raise ValueError(f"{path} is not a whole number of 52-byte pose records")
    return data


def read_imupos(path):
    raw = np.fromfile(path, "<f8")
    if not len(raw) or len(raw) % IMUPOS_COLUMNS:
        raise ValueError(f"{path} is not a whole number of 176-byte IMUPOS records")
    return raw.reshape(-1, IMUPOS_COLUMNS)


def read_odometry(path):
    """HF_odometry.txt / optimised_odometry.txt: index, time, xyz, three Euler angles (deg), wxyz."""
    return np.loadtxt(path, ndmin=2)


def read_rtk_odometry(path):
    """odometer/RTK_odometry.txt: GPS week, time of week, lon, lat, ellipsoidal height, fix quality."""
    return np.loadtxt(path, comments="#", ndmin=2)


def read_stops(path):
    """gcp/local_benchmark.txt: stop id, local xyz, start and end GPS time of the standstill."""
    return np.loadtxt(path, ndmin=2)


def read_camera_poses(path):
    """pos/camera_pos*.txt: image path, time, xyz and three angles (rad)."""
    names = np.loadtxt(path, usecols=0, dtype=str, ndmin=1)
    return names, np.loadtxt(path, usecols=range(1, 8), ndmin=2)


def read_imu(path):
    """*_Hp_Imu.fmimr 1 kHz samples: relative time (s), accel (m/s^2), gyro (rad/s)."""
    buf = Path(path).read_bytes()
    pos, at = first_anchor(buf), []
    while pos + 5 <= len(buf):
        if buf[pos:pos+2] != b"FM":
            raise ValueError(f"lost sync at {pos}")
        length = buf[pos+4] + 6
        if pos + length > len(buf):
            break
        if buf[pos+3] == 0x39 and buf[pos+4] == 0x1b:
            at.append(pos)
        pos += length
    raw = np.frombuffer(buf, np.uint8)
    at = np.array(at)
    ticks = raw[at+5].astype(np.int64) | raw[at+6].astype(np.int64) << 8 | raw[at+7].astype(np.int64) << 16
    # Six 32-bit words after the tick: accel xyz, gyro xyz, each a 28-bit signed value.
    words = raw[(at+8)[:, None] + np.arange(24)].copy().view("<u4").astype(np.int64)
    values = ((words & 0x0FFFFFFF) ^ 0x08000000).astype(np.int64) - 0x08000000
    t = np.unwrap(ticks.astype(float), period=1 << 24) * 1e-6
    return t - t[0], values[:, :3] * ACC, values[:, 3:] * GYRO


def read_project(path):
    """GOpost .sprj: the recording files, coordinate system and output folder."""
    root = ET.parse(path).getroot()
    out = {e.tag: (e.text or "") for e in root.find("Data")}
    out["EPSGCode"] = int(root.findtext("Coordinate/EPSGCode", "-1"))
    out["GCPFile"] = root.findtext("GroundControlPoint/GCPFile", "")
    out["OutputPath"] = root.findtext("Output/OutputPath", "")
    return out


def read_log(path):
    """SlamCore log: version, command line, stage stamps, stage times (s) and error lines."""
    text = Path(path).read_text(encoding="utf-8", errors="replace")
    find = lambda pattern: (m := re.search(pattern, text)) and m.group(1).strip()
    return {
        "version": find(r"I version: ([^\r\n]+)"),
        "input": find(r"I input: ([^\r\n]+)"),
        "span": tuple(map(float, re.search(r"I data from ([\d.]+) to ([\d.]+)", text).groups()))
        if "I data from" in text else None,
        "stages": {int(s): float(c) for s, c in re.findall(r"update st (\d+) c ([\d.]+)", text)},
        "times": {k: float(v) for k, v in re.findall(r"I (A1|B|C|D|T0|T1) +c ([\d.]+)", text)},
        "loops": int(find(r"Got loop (\d+)") or 0),
        "errors": sorted(set(re.findall(r"^\s*E ([^\r\n]+)", text, re.M))),
        "finished": "I exit" in text,
    }


@dataclass
class SlamRun:
    """A SlamCore outcome folder, or a GOpost project's temp\\ folder."""
    root: Path

    def __post_init__(self):
        self.root = Path(self.root)
        if not list(self.root.glob("optimised_*.bin")) and (self.root/"temp").is_dir():
            self.root = self.root/"temp"

    def _one(self, pattern):
        hits = sorted(self.root.glob(pattern))
        if len(hits) != 1:
            raise ValueError(f"Expected one {pattern} in {self.root}, found {len(hits)}")
        return hits[0]

    @property
    def poses_file(self): return self._one("optimised_*.bin")
    @property
    def las_files(self): return sorted(self.root.glob("optimised_*.las"))
    @property
    def log_file(self): return self._one("log_*.log")

    def poses(self): return read_poses(self.poses_file)
    def imupos(self): return read_imupos(self.root/"IMUPOS.bin")
    def log(self): return read_log(self.log_file)


def compare_poses(reference, estimate):
    """Similarity-fit `estimate` onto `reference` at the reference keyframe times."""
    a, b = Poses(Path(reference)), Poses(Path(estimate))
    t = a.t[(a.t >= b.t[0]) & (a.t <= b.t[-1])]
    ref, est = a.at(t)[0], b.at(t)[0]
    fit, scale = similarity(est, ref)
    error = np.linalg.norm(fit(est) - ref, axis=1)
    return {"samples": len(t), "scale": scale, "rms_m": float(np.sqrt(np.mean(error**2))),
            "max_m": float(error.max()), "path_m": float(np.linalg.norm(np.diff(ref, axis=0), axis=1).sum())}
