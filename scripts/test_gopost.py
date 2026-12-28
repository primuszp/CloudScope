"""Self-checks for the gopost package; real-data checks skip when the SN_00056 recording is absent."""

from pathlib import Path
import tempfile
import unittest

import numpy as np

from gopost import (Recording, SlamRun, read_imu, read_imupos, read_log, read_odometry, read_poses, slam_command)
from gopost.data import POSE

RECORDING = Path("D:/SN_00056/SLAM_PRJ_002")
PROJECT = Path("D:/SN_00056/Ultra_teszt_leNORTK")
LOG = """ I version: Release V5 20251106-1515
 I input: --data-path X/ --lidar L
 I data from 100.5 to 200.25
 I update st 1 c 10.5 t 100
 E gcp file wrong!!!
 I Got loop 2
 I A1  c 652.354000  i 435.5
 I B  c 2.024000
 I exit
"""


class GopostTests(unittest.TestCase):
    def test_log(self):
        with tempfile.TemporaryDirectory() as d:
            (Path(d)/"log_x.log").write_text(LOG)
            log = read_log(Path(d)/"log_x.log")
        self.assertEqual(log["version"], "Release V5 20251106-1515")
        self.assertEqual((log["span"], log["stages"], log["loops"]), ((100.5, 200.25), {1: 10.5}, 2))
        self.assertEqual((log["times"], log["errors"], log["finished"]), ({"A1": 652.354, "B": 2.024}, ["gcp file wrong!!!"], True))

    def test_poses_round_trip_and_truncation(self):
        poses = np.zeros(3, POSE)
        poses["time"] = [1, 2, 3]
        with tempfile.TemporaryDirectory() as d:
            path = Path(d)/"optimised_1.bin"
            poses.tofile(path)
            self.assertEqual(POSE.itemsize, 52)
            np.testing.assert_array_equal(read_poses(path)["time"], [1, 2, 3])
            path.write_bytes(path.read_bytes()[:-1])
            with self.assertRaises(ValueError):
                read_poses(path)

    def test_imu_wraparound_and_flagged_signed_channels(self):
        anchor = b"FM\0A\x10" + bytes(16) + b"\xe4"
        # Ticks are 500 us either side of the wrap. The high nibble is a flag.
        first = bytes.fromhex("464d00391b0cfeff 010000b0 feffffbf 030000b0 fcffffbf 000000b8 ffffffb7 34")
        last = bytes.fromhex("464d00391bf40100 0a0000b0 140000b0 1e0000b0 280000b0 320000b0 3c0000b0 ce")
        with tempfile.TemporaryDirectory() as d:
            path = Path(d)/"samples.fmimr"
            path.write_bytes(bytes(1029) + anchor + first + anchor + last + last[:17])
            t, acc, gyro = read_imu(path)
        np.testing.assert_allclose(t, [0, .001])
        np.testing.assert_allclose(acc, np.array([[1, -2, 3], [10, 20, 30]]) * .00015322890249)
        np.testing.assert_allclose(gyro, np.array([[-4, -2**27, 2**27 - 1], [40, 50, 60]]) * 6.10865e-7)

    @unittest.skipUnless(PROJECT.exists(), "GOpost project not available")
    def test_factory_command_matches_logged_call(self):
        logged = SlamRun(PROJECT).log()["input"].replace("  ", " ").removesuffix(" nullptr").split()
        built = slam_command(Recording.find(RECORDING), "OUT")[1:]
        drop = lambda args: [a for i, a in enumerate(args) if i == 0 or args[i-1] not in ("--data-path", "--outcome-path")]
        self.assertEqual(drop(built), drop(logged))

    @unittest.skipUnless(PROJECT.exists(), "GOpost project not available")
    def test_imupos_matches_hf_odometry(self):
        imupos = read_imupos(PROJECT/"temp"/"IMUPOS.bin")
        hf = read_odometry(PROJECT/"odometer"/"HF_odometry.txt")
        np.testing.assert_array_equal(imupos[:, 0], hf[:, 1])
        self.assertLess(np.abs(imupos[:, 7:10] - hf[:, 2:5]).max(), .000501)

    @unittest.skipUnless(RECORDING.exists(), "recording not available")
    def test_imu_rate_and_gravity(self):
        t, acc, gyro = read_imu(Recording.find(RECORDING).imu)
        self.assertAlmostEqual(np.median(np.diff(t)), .001, places=5)
        self.assertAlmostEqual(np.linalg.norm(acc[:2000].mean(0)), 9.81, delta=.05)
        self.assertLess(np.abs(gyro[:2000].mean(0)).max(), .01)


if __name__ == "__main__":
    unittest.main()
