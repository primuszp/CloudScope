"""Research helpers around the GOpost (Stonex X200GO) command-line programs.

Run from scripts/ (or with scripts/ on PYTHONPATH), because the readers reuse sibling scripts:

    from gopost import Recording, run_slam, SlamRun, compare_poses
    out = run_slam(Recording.find(r"D:/SN_00056/SLAM_PRJ_002"), r"D:/runs/rmax50", range_max=50)
    print(SlamRun(out).log()["times"], compare_poses(reference_bin, SlamRun(out).poses_file))
"""

from .data import (SlamRun, compare_poses, gga, read_camera_poses, read_imu, read_imupos, read_log,  # noqa: F401
                   read_odometry, read_poses, read_project, read_rtk_odometry, read_stops)
from .tools import FACTORY, HOME, TOOLS, Recording, run_slam, run_tool, slam_command, tool_path  # noqa: F401
