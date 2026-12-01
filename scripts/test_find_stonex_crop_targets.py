import unittest

import numpy as np

from check_stonex_surveyed_targets import repeated_plate
from find_stonex_crop_targets import candidates


class CropTargetChecks(unittest.TestCase):
    def test_sloping_road_with_stronger_unrelated_dark_patch(self):
        x, y = np.meshgrid(np.arange(-1.3, 1.3, .006), np.arange(-.65, .65, .006))
        height = .15*x-.12*y
        xyz = np.column_stack((x.ravel(), y.ravel(), height.ravel()))
        centre = np.array([-.65, .12])
        a, b = x-centre[0], y-centre[1]
        plate = (abs(a) < .14) & (abs(b) < .14)
        intensity = np.full(x.shape, 18)
        intensity[(abs(x-.65) < .19) & (abs(y) < .19)] = 1
        self.assertEqual(candidates(xyz, intensity.ravel(), np.zeros(2)), [])
        intensity[plate & (a*b < 0)] = 1
        intensity[plate & (a*b >= 0)] = 32
        hits = candidates(xyz, intensity.ravel(), np.zeros(2))
        self.assertEqual(len(hits), 1)
        np.testing.assert_allclose(hits[0][0][:2], centre, atol=.012)
        self.assertAlmostEqual(hits[0][0][2], .15*centre[0]-.12*centre[1], delta=.01)

    def test_split_check_accepts_repeatable_contrast_and_rejects_moving_centre(self):
        x, y = np.meshgrid(np.arange(-.45, .45, .008), np.arange(-.45, .45, .008))
        xyz = np.column_stack((x.ravel(), y.ravel(), .1*x.ravel()))
        groups = np.repeat([0, 1], len(xyz))
        intensities = np.full(x.shape, 16)
        patch = (abs(x) < .14) & (abs(y) < .14)
        intensities[patch & (x*y >= 0)] = 26
        intensities[patch & (x*y < 0)] = 6
        for offset, accepted in ((0., True), (.07, False)):
            pts = np.vstack((xyz, xyz+[offset, 0, .1*offset]))
            centre, _, _ = repeated_plate(pts, np.tile(intensities.ravel(), 2), groups, .02,
                                          force_split=True, min_black=0.)
            self.assertEqual(np.isfinite(centre).all(), accepted)


if __name__ == "__main__":
    unittest.main()
