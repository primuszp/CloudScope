"""Write a perturbed copy of a Feima I2000 .fmimr recording for black-box engine tests.

Sample frames (type 0x1b39) carry 28-bit signed accel (bytes 8..20) and gyro
(bytes 20..32) channels in raw IMU axes; the upper 4 bits of each word are kept.
The 8-bit additive checksum is recomputed.

usage: perturb_stonex_imu.py in.fmimr out.fmimr [--after S] [--until S] [--shift-samples N] [--gyro-offset X Y Z] (rad/s)
       [--gyro-scale X Y Z] [--accel-offset X Y Z] (m/s^2) [--info]
Time is measured in seconds from the first sample frame using a 1 ms nominal grid
derived from the sample count (reported with --info).
"""
import argparse
from pathlib import Path
import struct
import numpy as np

GYRO = 6.10865e-7
ACC = .00015322890249


def frames(buf, pos=1024):
    n = len(buf)
    while pos + 5 <= n:
        if buf[pos:pos + 2] != b"FM":
            raise ValueError(f"lost sync at {pos}")
        typ = buf[pos + 3] | buf[pos + 4] << 8
        length = buf[pos + 4] + 6
        if pos + length > n:
            break
        yield pos, typ, length
        pos += length


def first_anchor(buf):
    for i in range(1024, 1024 + 16384):
        if buf[i:i + 2] == b"FM" and buf[i + 3] == 0x41 and buf[i + 4] == 0x10 and sum(buf[i:i + 21]) & 255 == buf[i + 21]:
            return i
    raise ValueError("no anchor")


def sample_times(buf):
    """Return sample offsets and seconds from the first 24-bit tick, starting at a valid anchor."""
    records = frames(buf, first_anchor(buf))
    at = np.fromiter((pos for pos, typ, _ in records if typ == 0x1b39), dtype=np.intp)
    raw = np.frombuffer(buf, np.uint8)
    ticks = raw[at+5].astype(np.int64) | raw[at+6].astype(np.int64) << 8 | raw[at+7].astype(np.int64) << 16
    t = np.unwrap(ticks.astype(float), period=1 << 24) * 1e-6
    return at, t - t[0]


def signed28(word):
    return ((word & 0x0FFFFFFF) ^ 0x08000000) - 0x08000000


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("src"); ap.add_argument("dst", nargs="?")
    ap.add_argument("--after", type=float, default=0.0)
    ap.add_argument("--until", type=float, default=1e12)
    ap.add_argument("--gyro-offset", type=float, nargs=3, default=[0, 0, 0])
    ap.add_argument("--gyro-scale", type=float, nargs=3, default=[0, 0, 0])
    ap.add_argument("--accel-offset", type=float, nargs=3, default=[0, 0, 0])
    ap.add_argument("--shift-samples", type=int, default=0, help="delay all channel values by N samples (1 ms each)")
    ap.add_argument("--info", action="store_true")
    a = ap.parse_args()
    buf = bytearray(Path(a.src).read_bytes())
    samples, t = sample_times(buf)
    if a.info:
        dt = np.diff(t)
        print(f"{len(samples)} samples, span {t[-1]:.1f} s, median dt {1e3*np.median(dt):.3f} ms")
        return
    samples = samples.tolist()  # Native integer byte offsets for the in-place edits.
    if a.shift_samples:
        k = a.shift_samples
        words = [bytes(buf[p + 8:p + 32]) for p in samples]
        for i, p in enumerate(samples):
            buf[p + 8:p + 32] = words[max(0, min(len(words) - 1, i - k))]
            L = buf[p + 4] + 6
            buf[p + L - 1] = sum(buf[p:p + L - 1]) & 255
        Path(a.dst).write_bytes(buf)
        print(f"shifted {len(samples)} samples by {k}")
        return
    go = np.array(a.gyro_offset) / GYRO
    ao = np.array(a.accel_offset) / ACC
    sc = np.array(a.gyro_scale)
    changed = 0
    for p, ti in zip(samples, t):
        if ti < a.after or ti > a.until:
            continue
        for base, off, scale in ((8, ao, None), (20, go, sc)):
            for k in range(3):
                q = p + base + 4 * k
                word = struct.unpack_from("<i", buf, q)[0]
                val = signed28(word)
                new = val + off[k]
                if scale is not None:
                    new += val * scale[k]
                new = int(round(new))
                new = max(-(1 << 27), min((1 << 27) - 1, new))
                word = (word & ~0x0FFFFFFF) | (new & 0x0FFFFFFF)
                struct.pack_into("<I", buf, q, word & 0xFFFFFFFF)
        L = buf[p + 4] + 6
        buf[p + L - 1] = sum(buf[p:p + L - 1]) & 255
        changed += 1
    Path(a.dst).write_bytes(buf)
    print(f"modified {changed} of {len(samples)} samples")


if __name__ == "__main__":
    main()
