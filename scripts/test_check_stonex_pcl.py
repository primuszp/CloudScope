import tempfile
import unittest
from pathlib import Path

import numpy as np
from scipy.spatial.transform import Rotation

from check_stonex_pcl import angle, axis_fit, calibration, corresponding, fit_translation, rigid


class PclCalibrationTests(unittest.TestCase):
    def test_raw_gyro_to_pose_uses_ending_samples_across_gps_week(self):
        rng = np.random.default_rng(108)
        raw = np.zeros((2001, 7))
        raw[:, 0] = 3*86400 - 19 + .001*np.arange(len(raw))
        raw[:, 1:4] = rng.normal(size=(len(raw), 3))
        rates = raw[1:, 1:4].reshape(-1, 4, 3).mean(axis=1)
        transform = Rotation.from_rotvec([.31, .75, -.48])
        moves = Rotation.from_rotvec(.004 * (transform.apply(rates) + [.02, -.04, .01]))
        states = np.zeros((len(rates)+1, 22))
        states[:, 0] = (raw[::4, 0] + 4*86400 + 18) % 604800
        orientation = Rotation.identity()
        for i, step in enumerate(moves):
            orientation = orientation * step
            states[i+1, 1:4] = orientation.as_euler("xyz")[::-1]
        q, u, v = axis_fit(raw, states)
        self.assertLess(angle(q, transform), .00001)
        np.testing.assert_allclose(q.apply(u), v, atol=1e-6)
        raw[:, 4:] = raw[:, 1:4]
        start = Rotation.from_euler("xyz", states[:-1, [3, 2, 1]])
        force = start.apply(transform.apply(rates))
        states[1:, 4:7] = np.cumsum(.004 * (force - [0, 0, 9.81]), axis=0)
        q, u, v = axis_fit(raw, states, acceleration=True)
        self.assertLess(angle(q, transform), .00001)
        np.testing.assert_allclose(q.apply(u), v, atol=1e-6)
        raw[:, 1:4] = 0
        with self.assertRaises(ValueError):
            axis_fit(raw, states)

    def test_point_pairs_are_not_las_row_numbers(self):
        rng = np.random.default_rng(456)
        intensity = rng.integers(0, 256, 2000)
        cloud = rng.normal(size=(len(intensity), 3))
        keep = np.arange(len(intensity)) % 43 != 0
        left, right = corresponding(intensity, intensity[keep])
        np.testing.assert_array_equal(cloud[left], cloud[keep][right])
        r, t, count = rigid(cloud[left], cloud[keep][right] + [.3, -.05, .02])
        self.assertGreater(count, 1000)
        self.assertLess(r.magnitude(), 1e-8)
        np.testing.assert_allclose(t, [.3, -.05, .02], atol=1e-8)

    def test_plane_fit_separates_translation_and_attitude(self):
        rng = np.random.default_rng(9)
        p = rng.normal(size=(500, 3))
        n = rng.normal(size=p.shape)
        n /= np.linalg.norm(n, axis=1)[:, None]
        truth = [.074, -.002, .125, -.0002, .0005, -.0007]
        distance = np.column_stack((n, np.cross(p, n))) @ truth
        np.testing.assert_allclose(fit_translation(n, p, distance), truth, atol=1e-9)
        with self.assertRaises(ValueError):
            fit_translation(np.tile([0, 0, 1], (500, 1)), p, distance)

    def test_reject_ambiguous_yaml(self):
        with tempfile.TemporaryDirectory() as folder:
            y = Path(folder) / "slam_calib.yaml"
            y.write_text("pcl2imuR: [0,0,0,1]\npcl2imuT: [1,2,3]\npcl2imuT: [4,5,6]\n")
            with self.assertRaises(ValueError):
                calibration(y)
