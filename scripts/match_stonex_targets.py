"""Find when each X200GO survey passed the surveyed EOV targets, using the raw 1 Hz GGA track."""

import argparse
import csv
from functools import reduce
from operator import xor
from pathlib import Path
import re

import numpy as np

from stonex_eov import wgs84_to_eov


def gga_fields(path):
    for msg in re.finditer(rb"\$[A-Z]{2}GGA,([^*\r\n]+)\*([0-9A-F]{2})", path.read_bytes()):
        if reduce(xor, msg[0][1:-3], 0) != int(msg[2], 16):
            continue
        yield msg[1].decode("ascii", "replace").split(",")


def gga(path):
    rows = []
    for f in gga_fields(path):
        try:
            t = int(f[0][:2])*3600+int(f[0][2:4])*60+float(f[0][4:])
            lat = (int(f[1][:2])+float(f[1][2:])/60)*(1 if f[2] == "N" else -1)
            lon = (int(f[3][:3])+float(f[3][3:])/60)*(1 if f[4] == "E" else -1)
            rows.append((t, lat, lon, float(f[8]), float(f[10]), int(f[5])))
        except (ValueError, IndexError):
            continue
    a = np.array(sorted(rows))
    if not len(a):
        raise ValueError(f"No GGA fixes in {path}")
    return a[a[:, 5] > 0]


def dated_gga(rmc, fixes):
    """Match undated GGA fixes to valid RMC epochs, including surveys crossing midnight."""
    if rmc[-1] - rmc[0] >= 86400:
        raise ValueError("Expected a survey shorter than a day")
    _, i, j = np.intersect1d(np.round(rmc % 86400, 3), np.round(fixes[:, 0], 3), return_indices=True)
    order = np.argsort(rmc[i])
    return rmc[i[order]], fixes[j[order]]


def main(args):
    with args.targets.open() as f:
        targets = [(r["id"], float(r["eov_y"]), float(r["eov_x"]), float(r["h"])) for r in csv.DictReader(f)]
    out = []
    for survey in args.surveys:
        nav, = survey.glob("*_Rtk.dfnav")
        g = gga(nav)
        y, x, _ = wgs84_to_eov(g[:, 1], g[:, 2], g[:, 3]+g[:, 4])
        t = g[:, 0]-g[0, 0]
        speed = np.hypot(np.gradient(y, g[:, 0]), np.gradient(x, g[:, 0]))
        name = survey.name if survey.parent.name != "SN_00056" else "SN56_"+survey.name[-3:]
        print(f"{name}: {len(g)} fixes, {t[-1]:.0f} s, quality {sorted(set(g[:, 5].astype(int)))}")
        for tid, ty, tx, th in targets:
            d = np.hypot(y-ty, x-tx)
            i = int(d.argmin())
            if d[i] > args.radius:
                continue
            near = np.flatnonzero(d < args.radius)
            # Height of the receiver over the target (GGA MSL vs Baltic height, about 0.1-0.5 m apart).
            out.append(dict(survey=name, id=tid, distance_m=round(float(d[i]), 2), t_s=round(float(t[i]), 1),
                            utc_s=round(float(g[i, 0]), 1), speed_ms=round(float(speed[i]), 2),
                            stopped_s=int((speed[near] < .2).sum()), dh_m=round(float(g[i, 3]-th), 2)))
            print("  " + " ".join(f"{k}={v}" for k, v in out[-1].items() if k != "survey"))
    with args.out.open("w", newline="") as f:
        w = csv.DictWriter(f, fieldnames=out[0])
        w.writeheader()
        w.writerows(out)


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("targets", type=Path)
    p.add_argument("out", type=Path)
    p.add_argument("surveys", type=Path, nargs="+")
    p.add_argument("--radius", type=float, default=15)
    main(p.parse_args())
