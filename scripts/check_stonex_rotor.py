"""Audit the X200GO rotation chain using short, matched SlamCoreV1 control runs.

This independent decoder only supports the observed single-day, triple-echo controls.
The production reader is in CloudScope.Core. See Docs/StonexFactoryYaml.md.
"""
import argparse
import csv
from datetime import date
from pathlib import Path
import sys

import numpy as np
from scipy.spatial.transform import Rotation

from check_stonex_pcl import calibration, corresponding, frame


def records(raw, extension, size, limit):
    path, = raw.glob("*." + extension)
    count, partial = divmod(path.stat().st_size - 1024, size)
    if count <= 0 or partial:
        raise ValueError(f"Truncated {path}")
    return np.memmap(path, "u1", mode="r", offset=1024, shape=(min(count, limit), size))


def number(data, offset, width):
    return data[:, offset:offset+width].copy().view(f"<u{width}").ravel().astype(float)


def read_control(raw):
    packets = records(raw, "fmlidar", 820, 200_000)
    if (packets[:, :4] != [238, 255, 6, 1]).any() or (packets[:, [6, 7, 9, 10]] != [32, 6, 5, 3]).any():
        raise ValueError("Expected 32-channel triple-echo XT v6.1 packets at 5 mm resolution")
    if (packets[:, 805:808] != packets[0, 805:808]).any():
        raise ValueError("Only single-day controls are supported")
    year, month, day = map(int, packets[0, 805:808])
    weekday = date(1900+year, month, day).isoweekday() % 7
    lidar = (weekday*86400 + packets[:, 808]*3600. + packets[:, 809]*60. + packets[:, 810]
             + number(packets, 811, 4)*1e-6 + 18)
    raster = records(raw, "fmraster", 21, 50_000)
    clock = (raster[:, 5]*86400. + raster[:, 6]*3600. + raster[:, 7]*60. + raster[:, 8]
             + number(raster, 9, 4)*1e-9 + 18)
    if np.any(np.diff(lidar) < 0) or np.any(np.diff(clock) < 0):
        raise ValueError("Non-monotone control clocks")
    return packets, lidar, clock, np.unwrap(number(raster, 14, 2)*np.pi/1024)


def pairs(raw, folder, index, offset):
    packets, lidar, clock, angle = raw
    end, local, intensity = frame(folder, index)
    window = slice(*np.searchsorted(lidar, [end-1.6, end+.65]))
    data = packets[window]
    blocks = data[:, 12:792].reshape(-1, 6, 130)
    echoes = blocks[:, :, 2:].reshape(-1, 2, 3, 32, 4)
    distances = (echoes[..., 0] + echoes[..., 1]*256.)*.005
    signal = echoes[..., 2]
    valid = distances.max(axis=2) > .3
    target, pulse = corresponding(intensity, signal.max(axis=2)[valid])
    i, block, channel = [v[pulse] for v in np.where(valid)]
    strongest = signal[i, block, :, channel].argmax(axis=1)
    distance = distances[i, block, strongest, channel]
    delay = 6 + 2.888*(channel % 16)
    time = lidar[window][i] + ((block-1)*50 + delay)*1e-6
    azimuth = (blocks[i, block*3, 0] + 256.*blocks[i, block*3, 1])*.01
    az = np.deg2rad(azimuth + number(data, 803, 2)[i]*6e-6*delay)
    el = np.deg2rad(19.5-1.3*channel)
    head = np.column_stack((np.sin(az)*np.cos(el), np.cos(az)*np.cos(el), np.sin(el))) * distance[:, None]
    observed = local[target] - offset
    use = ((time >= end-.035) & (time < end+.0005) & (clock[0] <= time) & (time <= clock[-1])
           & (abs(np.linalg.norm(observed, axis=1)-distance) < .07))
    return np.column_stack((head, np.interp(time, clock, angle), observed))[use]


def evaluate(raw, folder, yaml):
    a, offset = calibration(yaml, "lidar2rasterR")
    b, _ = calibration(yaml, "raster2bodyR")
    rows = np.concatenate([pairs(raw, folder, i, offset) for i in range(10)])
    if len(rows) < 100:
        raise ValueError(f"Insufficient correspondences for {folder}")
    head, observed = rows[:, :3], rows[:, 4:]
    encoder = Rotation.from_euler("x", rows[:, 3:4])
    spindle = Rotation.from_euler("x", 90, degrees=True)
    pitch = Rotation.from_euler("y", -15, degrees=True)
    zero = Rotation.from_euler("z", 107.55, degrees=True).apply(head)
    recovered = (spindle*a).inv().apply(encoder.inv().apply((b*pitch).inv().apply(observed)))
    phase = np.degrees(np.arctan2(recovered[:, 1], recovered[:, 0]) - np.arctan2(head[:, 1], head[:, 0])) % 360

    def residual(first=a, last=b, after=False):
        if after:
            points = first.apply(encoder.apply(spindle.apply(zero)))
        else:
            points = encoder.apply((spindle*first).apply(zero))
        return 1000*np.median(np.linalg.norm((last*pitch).apply(points)-observed, axis=1))

    keys = ["Ax_rad", "Ay_rad", "Az_rad", "Bx_rad", "By_rad", "Bz_rad",
            "azimuth_deg", "model_mm", "inverse_A_mm", "inverse_B_mm", "after_encoder_A_mm"]
    values = [*a.as_rotvec(), *b.as_rotvec(), np.median(phase), residual(),
              residual(first=a.inv()), residual(last=b.inv()), residual(after=True)]
    return dict(run=folder.name, pairs=len(rows), **dict(zip(keys, np.round(values, 7))))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("raw", type=Path)
    parser.add_argument("runs", type=Path, nargs="+", help="Each folder needs a matching raw/<name>.yaml")
    args = parser.parse_args()
    control = read_control(args.raw)
    writer = None
    for run in args.runs:
        row = evaluate(control, run, args.raw / (run.name + ".yaml"))
        if writer is None:
            writer = csv.DictWriter(sys.stdout, fieldnames=row, lineterminator="\n")
            writer.writeheader()
        writer.writerow(row)
