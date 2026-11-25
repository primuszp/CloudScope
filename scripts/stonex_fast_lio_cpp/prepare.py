"""Extract the offline replay's core from a pinned FAST-LIO checkout."""

from pathlib import Path
import subprocess
import sys
from textwrap import dedent, indent


REVISION = "7cc4175de6f8ba2edf34bab02a42195b141027e9"
TREE_REVISION = "e2e3f4e9d3b95a9e66b1ba83dc98d4a05ed8a3c4"


def section(source, start, end):
    first = source.index(start)
    return source[first:source.index(end, first + len(start))]


def require_revision(directory, revision):
    head = subprocess.check_output(["git", "-C", str(directory), "rev-parse", "HEAD"], text=True).strip()
    diff = subprocess.run(["git", "-C", str(directory), "diff", "--quiet", "HEAD", "--"], check=False)
    if head != revision or diff.returncode:
        raise SystemExit(f"Expected a clean checkout of {revision} in {directory}")


upstream, generated = map(Path, sys.argv[1:])
require_revision(upstream, REVISION)
require_revision(upstream / "include/ikd-Tree", TREE_REVISION)
source = (upstream / "src/laserMapping.cpp").read_text(encoding="utf-8")

core = "\n".join(section(source, start, end) for start, end in (
    ("// This is an advanced implementation", "#include <omp.h>"),
    ("#define INIT_TIME", "#define MAXN"),
    ("void pointBodyToWorld(PointType", "void RGBpointBodyToWorld"),
    ("void points_cache_collect()", "void standard_pcl_cbk"),
    ("void map_incremental()", "PointCloudXYZI::Ptr pcl_wait_pub"),
    ("void h_share_model(", "int main("),
))
# The original writes indexed entries immediately after clear(). Keep those
# entries live and leave the Jacobian's effective-feature count intact.
core = core.replace("laserCloudOri->clear();", "laserCloudOri->resize(feats_down_size);")
core = core.replace("corr_normvect->clear();", "corr_normvect->resize(feats_down_size);")
core = core.replace("ikdtree.", "map_tree->")
generated.mkdir(parents=True, exist_ok=True)
(generated / "mapping_core.hpp").write_text(core, encoding="utf-8")

# ROS is only needed here for the timestamps, message fields and logging.
shims = {
    "fast_lio/Pose6D.h": 'namespace fast_lio { struct Pose6D { double offset_time, acc[3], gyr[3], vel[3], pos[3], rot[9]; }; }',
    "sensor_msgs/Imu.h": '''#include <memory>
namespace sensor_msgs {
struct Imu {
    using ConstPtr = std::shared_ptr<const Imu>;
    struct Stamp { double time; double toSec() const { return time; } };
    struct { Stamp stamp; } header;
    struct Vector { double x, y, z; };
    Vector angular_velocity, linear_acceleration;
};
using ImuConstPtr = Imu::ConstPtr;
}''',
    "ros/ros.h": '''#include <cstdio>
#include <cstdlib>
#define ROS_INFO(...) std::fprintf(stderr, __VA_ARGS__); std::fputc('\x5cn', stderr)
#define ROS_WARN(...) std::fprintf(stderr, __VA_ARGS__)
#define ROS_ASSERT(value) do { if (!(value)) std::abort(); } while (0)''',
    "nav_msgs/Odometry.h": "",
    "tf/transform_broadcaster.h": "",
    "eigen_conversions/eigen_msg.h": "",
    "pcl_conversions/pcl_conversions.h": "",
    "sensor_msgs/PointCloud2.h": "",
    "geometry_msgs/Vector3.h": "",
}
for name, code in shims.items():
    target = generated / name
    target.parent.mkdir(parents=True, exist_ok=True)
    target.write_text("#pragma once\n" + code + "\n", encoding="utf-8")

# Copy the upstream IMU processor into the build. Its only dependency on the
# LiDAR driver header is the enum that selects the simulator-specific branch.
imu = (upstream / "src/IMU_Processing.hpp").read_text(encoding="utf-8")
imu = imu.replace('#include "preprocess.h"', 'enum LID_TYPE { AVIA = 1, VELO16, OUST64, MARSIM };')
(generated / "IMU_Processing.hpp").write_text(imu, encoding="utf-8")

if sys.platform == "win32":
    # Avoid the asynchronous rebuild stalls observed under Windows. Use the
    # upstream synchronous rebuild path for all tree sizes.
    tree = (upstream / "include/ikd-Tree/ikd_Tree.cpp").read_text(encoding="utf-8")
    tree = tree.replace('    pthread_create(&rebuild_thread, NULL, multi_thread_ptr, (void *)this);\n'
                        '    printf("Multi thread started \\n");\n', "")
    tree = tree.replace("    if (rebuild_thread)\n        pthread_join(rebuild_thread, NULL);\n", "")
    dispatch = section(tree, "    if ((*root)->TreeSize >= Multi_Thread_Rebuild_Point_Num)",
                       "    return;\n}")
    synchronous = section(dispatch, "        father_ptr = (*root)->father_ptr;", "\n    }\n")
    tree = tree.replace(dispatch, indent(dedent(synchronous), "    ") + "\n")
    (generated / "ikd_Tree.cpp").write_text(tree, encoding="utf-8")
