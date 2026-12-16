"""Find the GOpost install and run its command-line programs as black boxes."""

from dataclasses import dataclass
import os
from pathlib import Path
import subprocess

HOME = Path(os.environ.get("GOPOST_HOME", r"C:\Program Files\GOpost\GOpost"))

# name: (path under HOME, known call, opens a window). Calls come from help text, error text and the
# project logs; positional tools without a known call are listed so they can be probed by hand.
TOOLS = {
    "SlamCoreV1": ("slamtool/SlamCoreV1.exe", "--data-path DIR/ --lidar F --imu F --raster F --calib F --outcome-path DIR/ ...", False),
    "SlamCoreV1_uav": ("slamtool/SlamCoreV1_uav.exe", "as SlamCoreV1", False),
    "SlamCoreV2": ("slamtool/SlamCoreV2.exe", "as SlamCoreV1", False),
    "SlamCoreV2-V60": ("slamtool/SlamCoreV2-V60.exe", "as SlamCoreV1", False),
    "SlamCoreV2-old": ("slamtool/SlamCoreV2-old.exe", "as SlamCoreV1", False),
    "SlamCoreV3": ("slamtool/SlamCoreV3.exe", "as SlamCoreV1 (tunnel)", False),
    "SlamCoreV4": ("slamtool/SlamCoreV4.exe", "as SlamCoreV1 (tunnel)", False),
    "SlamCoreP3D": ("slamtool/SlamCoreP3D.exe", "as SlamCoreV1", False),
    "SLAM-Nonrigid": ("slamtool/SLAM-Nonrigid.exe", "positional, unknown; needs >=3 GCPs, writes IMUPOS_CTL.bin", False),
    "LidarDynamicObjFilter": ("slamtool/LidarDynamicObjFilter.exe", "positional, unknown; LAS in, LAS out", False),
    "SLAM_MultiDataFusion": ("slamtool/SLAM_MultiDataFusion.exe", "positional, unknown", False),
    "TimeMatch_Gyro": ("sfmtool/TimeMatch_Gyro.exe", "IMU.bin insv_path yaml_path | sparse IMU.bin pano_cam_path yaml_path [output_path]", False),
    "DataConverter": ("sfmtool/DataConverter.exe", "images_path pos.txt yaml_path output_path [las_path]", False),
    "las2point3d": ("sfmtool/las2point3d.exe", "-i input.las -o points3D.bin [-s step_0.5cm]", False),
    "image_processor": ("sfmtool/image_processor.exe", "images_dir masks_dir output_dir", False),
    "ImageMatcher": ("sfmtool/ImageMatcher.exe", "COLMAP-style: --database_path --image_path --gps_path --output_path", False),
    "PostRefine": ("sfmtool/PostRefine.exe", "COLMAP-style: --image_path --input_path --output_path", False),
    "PoseRefine_slam100": ("sfmtool/PoseRefine_slam100.exe", "colmap <command> [options]", False),
    "PoseRefine_slam200": ("sfmtool/PoseRefine_slam200.exe", "colmap <command> [options]", False),
    "3dgs_fish": ("sfmtool/3dgs_fish.exe", "Project_path 3dgs_raw_ply_path output_path", False),
    "3dgs_pre": ("sfmtool/3dgs_pre.exe", "PyInstaller script, unknown", False),
    "gyro2bb": ("sfmtool/gyro2bb-windows64.exe", "input [-d] [--imuo axes]", False),
    "dense": ("densetool/dense.exe", "-i LAS_dir | -l LAS, -o model.onnx, -s save_dir, -t steps", False),
    "fmdetect": ("densetool/fmdetect.exe", "mode(0 dir|1 image) config_file img_path save_path [privacy_filter]", False),
    "ppksolver": ("utility/ppksolver.exe", "RINEX observations, unknown order", False),
    "fmtool_001": ("utility/fmtool_001.exe", "-inputs F -output F [-bitrate] [-output_size 1920x960] [-image_sequence_dir D]", False),
    "crx2rnx": ("converter/NVC/hatanaka/crx2rnx.exe", "[file] [-] [-f] [-s] [-h]", False),
    "GOpost": ("GOpost.exe", "GUI", True),
    "3DGS": ("3DGS/3DGS.exe", "GUI", True),
    "ucc": ("converter/UCC/ucc.exe", "GUI", True),
    "nvc": ("converter/NVC/nvc.exe", "GUI", True),
    "licenceGui": ("license/licenceGui.exe", "GUI", True),
}

# The X200GO factory call recorded in the GOpost log (`I input:` line).
FACTORY = {"time_offset": 1, "duration": 0, "range_min": "0.300", "range_max": "100.000", "stable_level": 1}


@dataclass
class Recording:
    root: Path
    lidar: Path
    imu: Path
    raster: Path
    calib: Path
    rtk: Path | None

    @classmethod
    def find(cls, root):
        root = Path(root)

        def one(pattern, required=True):
            hits = sorted(root.glob(pattern))
            if len(hits) > 1 or (required and not hits):
                raise ValueError(f"Expected one {pattern} in {root}, found {len(hits)}")
            return hits[0] if hits else None
        return cls(root, one("*_SLAM_Pandar_*.fmlidar"), one("*_Hp_Imu.fmimr"), one("*_Ec_Data.fmraster"),
                   one("slam_calib.yaml"), one("*_Rtk.dfnav", False))


def tool_path(name, home=HOME):
    return Path(home)/TOOLS[name][0]


def run_tool(name, *args, home=HOME, timeout=None, allow_gui=False, log_dir=None):
    """Run a tool from its own folder (SlamCore reads config\\ by relative path)."""
    if TOOLS[name][2] and not allow_gui:
        raise ValueError(f"{name} opens a window; pass allow_gui=True to start it anyway")
    exe = tool_path(name, home)
    r = subprocess.run([str(exe), *map(str, args)], cwd=exe.parent, capture_output=True, timeout=timeout)
    if log_dir:
        Path(log_dir).mkdir(parents=True, exist_ok=True)
        (Path(log_dir)/"stdout.txt").write_bytes(r.stdout)
        (Path(log_dir)/"stderr.txt").write_bytes(r.stderr)
    return r


def slam_command(recording, out, engine="SlamCoreV1", home=HOME, **options):
    """Build a SlamCore command line; options use underscores (range_max=50, rtk_path=...)."""
    rec = recording if isinstance(recording, Recording) else Recording.find(recording)
    opts = {**FACTORY, **options}
    cmd = [str(tool_path(engine, home)), "--data-path", f"{rec.root.as_posix()}/", "--lidar", rec.lidar.name,
           "--imu", rec.imu.name, "--raster", rec.raster.name, "--calib", rec.calib.name,
           "--outcome-path", f"{Path(out).as_posix()}/"]
    for key, value in opts.items():
        if value is False or value is None:
            continue
        cmd += [f"--{key.replace('_', '-')}"] + ([] if value is True else [str(value)])
    return cmd


def run_slam(recording, out, engine="SlamCoreV1", home=HOME, timeout=None, **options):
    """Run a SlamCore engine; returns the run folder (read it with gopost.data.SlamRun)."""
    out = Path(out)
    out.mkdir(parents=True, exist_ok=True)
    cmd = slam_command(recording, out, engine, home, **options)
    with open(out/"stdout.txt", "wb") as so, open(out/"stderr.txt", "wb") as se:
        subprocess.run(cmd, cwd=Path(cmd[0]).parent, stdout=so, stderr=se, timeout=timeout, check=True)
    return out
