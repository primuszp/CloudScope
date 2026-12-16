import unittest

import numpy as np
from refine_stonex_video import coherence, linearize, segments


class LandmarkTests(unittest.TestCase):
    def test_linear_support_must_be_continuous_in_depth(self):
        xy = np.column_stack((np.arange(9) * 4, np.ones(9)))
        self.assertTrue(coherence(xy, np.ones(9)).all())
        self.assertFalse(coherence(xy, 2.0 + np.arange(9)).any())
        self.assertFalse(coherence(xy[:2], np.ones(2)).any())

    def test_mask_and_range_discontinuities_exclude_false_line_matches(self):
        image = np.zeros((160, 160), np.uint8)
        image[:, 80:] = 255
        xy = np.column_stack((np.full(20, 80.0), np.arange(20) * 7 + 5))
        world = np.column_stack((xy, np.ones(len(xy))))
        self.assertTrue(list(segments(world, xy, np.ones(20), image, np.zeros_like(image))))
        self.assertFalse(list(segments(world, xy, np.ones(20), image, np.ones_like(image))))
        self.assertFalse(list(segments(world, xy, np.arange(20) * 4.0, image, np.zeros_like(image))))

    def test_holdout_frame_is_never_used_for_estimation(self):
        def forbidden(q):
            raise AssertionError("Holdout passed to the optimizer")

        data = [(n, forbidden, None, None, None, None) for n in (6, 7, 8)]
        self.assertEqual(list(linearize(data, np.zeros(10))), [])
