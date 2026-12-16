import unittest

import numpy as np
from calibrate_stonex_video import reproject, sample, select_edges
from scipy.spatial.transform import Rotation


class VideoCalibrationTests(unittest.TestCase):
    def test_distance_interpolation_and_gradient_in_camera_pixels(self):
        image = np.array([[0, 4], [8, 12]], dtype=np.uint8)
        d, grad = sample(image, np.array([[0.25, 0.75], [-0.1, 0.2], [1.0, 1.0]]))
        np.testing.assert_allclose(d, [1.75, 63.75, 63.75])
        np.testing.assert_allclose(grad, [[1, 2], [0, 0], [0, 0]])

    def test_depth_jump_selects_foreground_only(self):
        uv = np.array([[600 + 6 * x, 600 + 6 * y] for x in range(5) for y in range(12)])
        depth = np.where(uv[:, 0] < 618, 3.0, 12.0)
        valid = np.ones(len(uv), dtype=bool)
        selected = select_edges(uv, depth, valid)
        self.assertEqual(len(selected), 12)
        self.assertTrue(np.all(uv[selected, 0] == 612))
        self.assertEqual(len(select_edges(uv, depth * 0 + 1, valid)), 0)

    def test_camera_rotation_and_exposure_offset_use_correct_axes_and_units(self):
        class Moving:
            @staticmethod
            def at(t):
                return np.array([t, 0, 0]), Rotation.identity()

        c = (np.eye(3), np.zeros(3), np.array([50, 50]), np.array([40, 40]), np.zeros(4))
        params = np.array([0, 10, 0, 0, 0, 0, 20])
        point = np.array([[0.02, 0, 2]])
        left, _, _ = reproject(point, Moving(), 0, c, params, 0)
        right, _, _ = reproject(point, Moving(), 0, c, params, 1)
        np.testing.assert_allclose(left, [[50.4, 50]])
        np.testing.assert_allclose(right, [[50.0, 50.0]])
