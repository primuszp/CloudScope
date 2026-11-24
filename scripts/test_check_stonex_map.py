import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

import laspy
import numpy as np
from plyfile import PlyData, PlyElement
from scipy.spatial import cKDTree
from scipy.spatial.transform import Rotation

from check_stonex_map import compare_map, plane_residuals, vendor_points
from check_stonex_trajectory import REFERENCE


class MapComparisonTests(unittest.TestCase):
    def test_local_plane_residual_and_coverage(self):
        x, y = np.meshgrid(np.linspace(-2, 2, 40), np.linspace(-2, 2, 40))
        plane = np.column_stack((x.ravel(), y.ravel(), np.zeros(x.size)))
        tree = cKDTree(plane)
        errors, count = plane_residuals(plane + [0, 0, .04], plane, tree)
        self.assertEqual(len(errors), count)
        np.testing.assert_allclose(errors, .04)
        errors, _ = plane_residuals(plane + [0, 0, 2], plane, tree)
        self.assertEqual(len(errors), 0)

    def test_time_selection_across_las_parts_and_first_pose_transform(self):
        rng = np.random.default_rng(8)
        cloud = rng.normal(size=(2000, 3))
        origin = [1200, 4100, 100]
        rotation = Rotation.from_euler("z", 90, degrees=True)
        sunday = 1783209600
        with tempfile.TemporaryDirectory() as directory:
            folder = Path(directory)
            reference = folder / "survey.bin"
            poses = np.zeros(2, dtype=REFERENCE)
            poses["time"] = [100, 105]
            poses["xyz"] = origin
            poses["xyzw"] = rotation.as_quat()
            poses.tofile(reference)
            np.savetxt(folder / "trajectory.csv", [[sunday + t, 0, 0, 0, 0, 0, 0, 1] for t in (82, 87)],
                       delimiter=",", header="unix_time_utc,x_m,y_m,z_m,qx,qy,qz,qw", comments="")
            vertices = np.rec.fromarrays(cloud.T, names="x,y,z", formats="f4,f4,f4")
            PlyData([PlyElement.describe(vertices, "vertex")]).write(folder / "map.ply")
            stamps = np.linspace(99, 106, len(cloud))
            world = rotation.apply(cloud) + origin
            for i, rows in enumerate(np.array_split(np.arange(len(cloud)), 2), 1):
                las = laspy.create(point_format=3, file_version="1.2")
                las.header.scales = np.array([.0001] * 3)
                las.x, las.y, las.z = world[rows].T
                las.gps_time = stamps[rows]
                las.write(folder / f"survey_2_{i}.las")
            selected, total = vendor_points(reference, 100, 105, len(cloud), rng)
            expected = (stamps >= 100) & (stamps <= 105)
            self.assertEqual(total, expected.sum())
            np.testing.assert_allclose(selected, world[expected], atol=.000051, rtol=0)
            # Both maps describe the same points in distinct coordinate frames.
            with patch("check_stonex_map.report") as reports:
                compare_map(reference, folder, 18, len(cloud), fit=False)
            _, _, vendor_test = reports.call_args_list[0].args
            distances, _ = cKDTree(cloud[expected]).query(vendor_test)
            self.assertLess(distances.max(), .0001)
            (folder / "survey_2_2.las").unlink()
            with self.assertRaisesRegex(ValueError, "complete numbered LAS"):
                vendor_points(reference, 100, 105, 1000, rng)


if __name__ == "__main__":
    unittest.main()
