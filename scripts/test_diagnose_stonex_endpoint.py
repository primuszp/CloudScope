import io
import tempfile
import unittest
from contextlib import redirect_stdout
from pathlib import Path
from types import SimpleNamespace

import numpy as np
from numpy.testing import assert_allclose
from scipy.spatial.transform import Rotation, Slerp

from benchmark_stonex_fast_lio import BIAS_SERIES_HEADER, pin_prediction_gyro_bias, read_prediction_bias_series
from diagnose_stonex_endpoint import attitude_controls, diagnose, endpoint_terms, held_position_intervals
from diagnose_stonex_gyro import integrate, rotation_prefix, split_vertical
from diagnose_stonex_motion_tilt import classify, tilt_degrees
from check_stonex_trajectory import REFERENCE, compare_stationary_up, segment_errors
from compare_stonex_directions import compare_directions, first_sustained
from check_stonex_submaps import differences


class EndpointDiagnosticsTests(unittest.TestCase):
    def test_prediction_bias_series_uses_scan_midpoint_and_explicit_fallback(self):
        class Processor:
            def process(self, measurement, state):
                return state.bg.copy()

        bias = np.array([.001, .002, .003])
        rows = np.array([[1005, .004, .005, .006], [1007, .006, .007, .008]])
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "bias.csv"
            np.savetxt(path, rows, delimiter=",", header=BIAS_SERIES_HEADER, comments="")
            series = read_prediction_bias_series(path)
            pin_prediction_gyro_bias(SimpleNamespace(ImuProcess=Processor), bias, series, 1000)
            processor = Processor()
            state = SimpleNamespace(bg=np.zeros(3))
            assert_allclose(processor.process({"lidar_beg": 5, "lidar_end": 7}, state), [.005, .006, .007])
            assert_allclose(processor.process({"lidar_beg": 7, "lidar_end": 8}, state), bias)
            np.savetxt(path, rows[::-1], delimiter=",", header=BIAS_SERIES_HEADER, comments="")
            with self.assertRaisesRegex(ValueError, "strictly ordered"):
                read_prediction_bias_series(path)

    def test_gyro_integration_keeps_body_rotation_order(self):
        steps = Rotation.from_euler("xyz", [[30, 0, 0], [0, 40, 0], [0, 0, 50], [8, 9, 7]], degrees=True)
        actual = Rotation.from_quat(rotation_prefix(steps.as_quat()))
        expected = [steps[0]]
        for step in steps[1:]:
            expected.append(expected[-1] * step)
        assert_allclose((actual.inv() * Rotation.concatenate(expected)).magnitude(), 0, atol=1e-12)
        integrated = integrate(np.arange(6.), np.tile([0, .2, 0], (6, 1)))
        assert_allclose(integrated([2.5, 5]).as_rotvec(), [[0, .5, 0], [0, 1, 0]], atol=1e-12)

    def test_constant_inherited_tilt_is_charged_to_the_start_of_a_window(self):
        t = np.arange(4.)
        att = Rotation.from_euler("y", [0., 10., 10., 10.], degrees=True)
        body_steps = np.tile([1., 0., 0.], (3, 1))
        xyz = np.vstack(([0, 0, 0], np.cumsum(att[:-1].apply(body_steps), axis=0)))
        poses = np.column_stack((t, xyz, att.as_quat()))
        reference = {"xyz": np.column_stack((t, np.zeros((4, 2)))), "xyzw": Rotation.identity(4).as_quat()}
        assert_allclose(split_vertical(t, poses, reference, t, 1, 3), [-2*np.sin(np.radians(10)), 0], atol=1e-12)

    def test_motion_sign_is_relative_to_the_rigs_dominant_body_axis(self):
        attitude = Rotation.from_euler("xyz", [20, -30, 40], degrees=True)
        body_velocity = np.vstack((np.tile([0, -2, 0], (12, 1)), [0, .8, 0], [0, 0, 0], [.45, .3, 0]))
        motions, signed, axis, support = classify(attitude.apply(body_velocity), attitude)
        self.assertEqual(motions[-3:].tolist(), ["reverse", "stop", "other"])
        self.assertTrue(np.all(motions[:12] == "forward"))
        assert_allclose(signed[-3:], [-.8, 0, -.3], atol=1e-12)
        assert_allclose(axis, [0, -1, 0], atol=1e-12)
        self.assertAlmostEqual(support, 1.)

    def test_motion_tilt_ignores_yaw_and_an_arbitrary_estimator_world_frame(self):
        ref = Rotation.from_euler("xyz", [[25, 15, 7], [25, 15, 12], [15, 25, 22]], degrees=True)
        world = Rotation.from_euler("y", 73, degrees=True)
        roll = Rotation.from_euler("x", [0, 0, 9], degrees=True)
        yaw = Rotation.from_euler("z", [0, 95, 150], degrees=True)
        assert_allclose(tilt_degrees(world * yaw * roll * ref, ref), [0, 0, 9], atol=1e-12)

    def test_held_positions_measure_reference_motion_over_each_complete_interval(self):
        x = np.array([0, 0, 0, 1, 2, 2])
        times = np.arange(len(x)) / 5
        xyz = np.column_stack((x, np.zeros((len(x), 2))))
        intervals = list(held_position_intervals(times, xyz, np.column_stack((times, times * 0, times * 0))))
        assert_allclose(intervals, [[1, 0, 2, .4], [1, 4, 5, .2]])

    def test_common_interval_anchors_at_first_covered_scan(self):
        with tempfile.TemporaryDirectory() as folder:
            vendor, estimate = Path(folder) / "ref.bin", Path(folder) / "trajectory.csv"
            ref = np.zeros(2, dtype=REFERENCE)
            ref["time"] = [1, 3]
            ref["xyzw"][:, 3] = 1
            ref.tofile(vendor)
            t = np.arange(5) - 4 * 86400
            np.savetxt(estimate, np.column_stack((t, [90, 2, 4, 3, 99], np.zeros((5, 5)), np.ones(5))),
                       delimiter=",", header="unix_time_utc,x_m,y_m,z_m,qx,qy,qz,qw", comments="")
            with self.assertRaisesRegex(ValueError, "complete estimated run"):
                diagnose(vendor, estimate, 0, None)
            out = io.StringIO()
            with redirect_stdout(out):
                diagnose(vendor, estimate, 0, None, common_interval=True)
            self.assertIn("Using 3/5 poses", out.getvalue())
            self.assertIn("Maximum position difference 2.000 m at 1.00 s", out.getvalue())
            self.assertIn("Body translation contribution (m) +1.000", out.getvalue())

    def test_submap_contrasts_use_world_up_and_preserve_signed_tilt(self):
        def fit(rotation, x):
            return dict(zip(("qx", "qy", "qz", "qw", "x_m", "y_m", "z_m"),
                            (np.array([v]) for v in [*rotation.as_quat(), x, 0, 0])))

        # Yaw about world Y leaves up unchanged, even with a tilted source pose.
        up = np.array([0., 1., 0.])
        base = Rotation.from_euler("x", 43, degrees=True)

        def compare(angle, axis):
            other = fit(Rotation.from_euler(axis, angle, degrees=True) * base, 2)
            return differences(fit(base, 0), other, up)[0]

        assert_allclose(compare(70, "y"), [0, 2, 0, 0, 0], atol=1e-12)
        assert_allclose(compare(-7, "z"), [7, 2, 0, 0, -7], atol=1e-12)

    def test_sustained_tilt_skips_transient_crossings_and_missing_scans(self):
        times = np.r_[np.arange(20) / 5, 10 + np.arange(40) / 5]
        above = np.ones(len(times), dtype=bool)
        above[22] = False
        self.assertEqual(first_sustained(times, above), 23)

    def test_direction_check_uses_shared_timestamps_and_separates_tilt_from_yaw(self):
        times = np.arange(6.) * .2
        xyz = np.column_stack((times, np.zeros((6, 2))))
        forward = np.column_stack((times, xyz, Rotation.identity(6).as_quat()))
        frame = Rotation.from_euler("x", 70, degrees=True)
        twist = Rotation.from_euler("z", (times * 10)[:, None], degrees=True)
        reverse = np.column_stack((times, frame.apply(xyz) + 7, (frame * twist).as_quat()))
        with tempfile.TemporaryDirectory() as folder:
            csv = Path(folder) / "stationary_imu.csv"
            csv.write_text("start_unix_time_utc,end_unix_time_utc,body_ax_m_s2,body_ay_m_s2,body_az_m_s2\n"
                           ".25,.35,0,0,1\n.65,.75,0,0,1\n", encoding="utf-8")
            out = io.StringIO()
            with redirect_stdout(out):
                compare_directions(forward[1:], reverse[:-1], csv)
        lines = out.getvalue().splitlines()
        self.assertTrue(lines[0].startswith("4 shared poses"))
        self.assertIn("6.000 / 6.000 deg", lines[1])
        assert_allclose([float(v) for v in lines[-1].split("|")[-2:]], [0, 0], atol=.001)

    def test_apparent_up_groups_consecutive_blocks_and_uses_common_times(self):
        times = np.array([0., 5., 10.])
        estimated = Slerp(times, Rotation.from_euler("x", [[0.], [0.], [20.]], degrees=True))
        reference = Slerp(times, Rotation.identity(len(times)))
        with tempfile.TemporaryDirectory() as folder:
            csv = Path(folder) / "stationary_imu.csv"
            csv.write_text("start_unix_time_utc,end_unix_time_utc,body_ax_m_s2,body_ay_m_s2,body_az_m_s2\n"
                           "-3,-1,1,0,0\n0,1,0,0,9.8\n1,2,0,0,9.8\n8,9,0,0,9.8\n", encoding="utf-8")
            out = io.StringIO()
            with redirect_stdout(out):
                compare_stationary_up(csv, times, reference, estimated)
        self.assertIn("manufacturer frame, 2 stops (maximum / final angle to first) 0.000 / 0.000", out.getvalue())
        self.assertIn("CloudScope frame, 2 stops (maximum / final angle to first) 14.000 / 14.000", out.getvalue())

    def test_distance_segments_reset_at_first_arrival_and_skip_partial_tail(self):
        times = np.arange(5.)
        expected = np.column_stack(([0, 100, 100, 175, 225], np.zeros((5, 2))))
        identity = Rotation.identity(len(times))
        frame = Rotation.from_euler("z", 90, degrees=True)
        actual = frame.apply(expected * 1.01) + [17, 3, -1]
        attitude = frame * identity
        # The estimated sensor turns during the stop, after first reaching 100 m.
        attitude[2] = Rotation.identity()
        errors = segment_errors(times, expected, identity, actual, attitude, 100)
        assert_allclose(errors, [1., 1.], atol=1e-12)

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
