import tempfile
import unittest
from pathlib import Path

import cv2
import numpy as np
from check_stonex_pano import (
    F,
    boards,
    fit,
    grid,
    normxy,
    pixxy,
    radial_ceiling,
    read_tags,
    stereo,
)


class PanoramaTests(unittest.TestCase):
    def setUp(self):
        self.camera = (
            np.eye(3),
            np.zeros(3),
            np.array([1480.0, 1490.0]),
            np.array([822.0, 820.0]),
            np.array([0.005, -0.002, -0.001, 0.0001]),
        )

    def test_pano_and_fisheye_round_trips(self):
        q = np.array([[0.0, 0.0], [0.08, 0.24], [-0.17, -0.62]])
        for name in ["pano", "flat", "equidistant", "fish"]:
            uv = pixxy(q, self.camera, name)
            np.testing.assert_allclose(normxy(uv + [3000, 0], self.camera, name), q, atol=1e-8)

    def test_held_out_pano_rows(self):
        tags = {i: np.zeros(2) for i in [*range(50), *range(169, 174), *range(537, 587)]}
        for xy, _, ids in boards(tags):
            tags.update(zip(ids, pixxy(xy * 0.08, self.camera, "pano"), strict=True))
        for _, error in grid(tags, self.camera, "pano"):
            self.assertLess(float(error.max()), 1e-4)

    def test_stereo_rejects_bad_pair_on_disjoint_groups(self):
        def pixels(points):
            x, y, z = points.T
            return np.c_[np.arctan2(x, z), np.arctan2(y, np.hypot(x, z))] * F + [3000, 1500]

        rng = np.random.default_rng(42)
        points = rng.uniform(-1, 1, (100, 3)) * [0.3, 0.7, 0.15]
        points[:, 0] += np.where(np.arange(100) % 2, 1.8, -1.8)
        left = pixels(points)
        right = pixels((points + [0, 0, 0.1]) * [-1, 1, -1])
        right[23, 1] += 150
        ids, errors, _ = stereo(dict(enumerate(left)), dict(enumerate(right)))
        self.assertLess(np.median(errors), 0.5)
        self.assertGreater(errors[ids == 23][0], 100)

    def test_malformed_pairs_and_serial_mismatch(self):
        with tempfile.TemporaryDirectory() as tmp:
            d = Path(tmp)
            fs = cv2.FileStorage(str(d / "pano_calib.yaml"), cv2.FILE_STORAGE_WRITE)
            fs.write("sn", "demo")
            fs.write("leftTagId", np.array([[1.0, 1.0]]))
            fs.write("leftTagPixel", np.zeros((1, 4)))
            fs.release()
            (d / "slam_calib.yaml").write_text("sn: other")
            with self.assertRaisesRegex(ValueError, "serial"):
                read_tags(d)
            (d / "slam_calib.yaml").write_text("sn: demo")
            with self.assertRaisesRegex(ValueError, "duplicate"):
                read_tags(d)

    def test_radial_ceiling_covers_a_known_constant_shift(self):
        c = (np.eye(3), np.zeros(3), np.array([60.0, 60.0]), np.array([50.0, 50.0]), np.zeros(4))
        field = np.full((120, 120), 255, dtype=np.uint8)
        field[:, 80:82] = 0
        view = (6, np.array([[0.2, 0.0]]), np.array([0.2]), field)
        self.assertEqual(radial_ceiling([view], c), 1)
        self.assertEqual(radial_ceiling([(*view[:3], np.full_like(field, 255))], c), 0)

    def test_holdout_cannot_change_fit(self):
        # The optimizer sees only the first six frames per camera.
        view = (0, np.array([[0.2, 0.0]]), np.array([0.2]), np.zeros((128, 128), dtype=np.uint8))
        camera = (np.eye(3), np.zeros(3), np.array([60.0, 60.0]), np.array([50.0, 50.0]), np.zeros(4))
        np.testing.assert_array_equal(fit([view, (6, None, None, None)], camera), np.zeros(6))
