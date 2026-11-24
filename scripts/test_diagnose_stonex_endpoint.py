import unittest

import numpy as np
from numpy.testing import assert_allclose
from scipy.spatial.transform import Rotation

from diagnose_stonex_endpoint import attitude_controls, endpoint_terms


class EndpointDiagnosticsTests(unittest.TestCase):
    def test_separate_rotation_and_body_translation_in_vendor_axes(self):
        origin = Rotation.from_euler("xyz", [28, -15, 81], degrees=True)
        attitude = Rotation.from_euler("y", [[0], [30], [30]], degrees=True)
        steps = np.array([[2, 0, 0], [3, 0, 0]])
        estimated_steps = attitude[:-1].apply(steps)
        xyz = np.vstack(([0, 0, 0], np.cumsum(estimated_steps, axis=0)))
        translation_errors = np.array([[0, .2, 0], [0, .1, .1]])
        reference_steps = origin.apply(steps - translation_errors)
        reference = [14, -27, 81] + np.vstack(([0, 0, 0], np.cumsum(reference_steps, axis=0)))
        vendor_q = Rotation.concatenate([origin] * 3)
        rot, trans = endpoint_terms(xyz, attitude, reference, vendor_q)
        assert_allclose(rot, origin.apply(np.cumsum(estimated_steps - steps, axis=0)), atol=1e-12)
        assert_allclose(trans, origin.apply(np.cumsum(translation_errors, axis=0)), atol=1e-12)
        assert_allclose(rot + trans, origin.apply(xyz[1:]) - (reference[1:] - reference[0]), atol=1e-12)

    def test_orientation_controls_preserve_initial_frame_and_separate_tilt_from_yaw(self):
        times = np.arange(5.)
        estimated = Rotation.from_euler("zyx", [[i * 8, i * 3, 12] for i in times], degrees=True)
        knots = times[::2]
        vendor = Rotation.from_euler("zyx", [[50 + i, 13 - i, 10 + i] for i in knots], degrees=True)
        controls = attitude_controls(times, estimated, knots, vendor)
        for result in controls.values():
            assert_allclose(result[0].magnitude(), 0, atol=1e-12)
        control = vendor[0] * controls["control"]
        assert_allclose((controls["control"].inv() * estimated[0].inv() * estimated).magnitude(), 0, atol=1e-12)
        assert_allclose(((vendor[0] * controls["full"][::2]).inv() * vendor).magnitude(), 0, atol=1e-12)
        vertical = [0, 0, 1]
        tilt_at_knots = vendor[0] * controls["tilt"][::2]
        assert_allclose(tilt_at_knots.inv().apply(vertical), vendor.inv().apply(vertical), atol=1e-12)
        yaw_only = vendor[0] * controls["yaw"] * control.inv()
        assert_allclose(yaw_only.apply(vertical), np.tile(vertical, (len(times), 1)), atol=1e-12)


if __name__ == "__main__":
    unittest.main()
