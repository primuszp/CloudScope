"""Export and verify all LAS parts using completed dense replays and timestamped camera streams."""

import argparse
from concurrent.futures import ThreadPoolExecutor
import csv
import json
from pathlib import Path
import shutil
import subprocess
import sys

from check_stonex_factory_export import compare
from export_stonex_factory import Trajectory, keyframes


def main(args):
    source = Path(__file__).resolve().parent
    study = args.study.resolve()
    scores = study/"dense_scores.csv"
    if not scores.exists():
        subprocess.run([sys.executable,"-B",str(source/"score_stonex_factory_study.py"),
                        str(study),str(args.sn56),str(args.sn57)],check=True)
    with scores.open() as f:
        candidates = [r for r in csv.DictReader(f) if r["mode"]=="factorylike"]
    if len(candidates)!=4:
        raise ValueError("Missing held-out trajectory scores")
    use_profile = all(r["passed"]=="True" for r in candidates)
    trajectory = study/"factorylike_57_002.csv" if use_profile else study/"dense57"/"trajectory.csv"
    reference,=(args.sn57/"REAL_SLAM").glob("optimised_*.bin")
    if args.imu:
        cmd=[sys.executable,"-B",str(source/"diagnose_stonex_factory_attitude.py"),str(reference),
             str(trajectory),str(args.imu),str(study/"dense57"/"stationary_imu.csv"),
             str(study/"dense_orientation"),"--reference-minus-utc","18"]
        subprocess.run(cmd,check=True)
    videos = [study/f"cam{i}.mp4" for i in (1,2)]
    for cam, video in enumerate(videos,1):
        command = ["ffprobe","-v","error","-select_streams","v:0","-show_entries","stream=nb_frames,width,height",
                   "-of","json",str(video)]
        stream = json.loads(subprocess.check_output(command))["streams"][0]
        count = len((args.sn57/"COLOR_CAM"/f"corcam_{cam}.ts").read_text().splitlines())
        if int(stream["nb_frames"])!=count or (stream["width"],stream["height"])!=(3000,3000):
            raise ValueError(f"Camera {cam} video and timestamp counts or dimensions differ")
    _,utc=keyframes(args.sn57,Trajectory(trajectory),True)
    count=max(1,int((utc[-1]-utc[0])/550+.5))
    destination=study/"SN57_factory_output"
    def part(i):
        out=study/f"rgb_part_{i}"
        if not out.exists():
            cmd=[sys.executable,"-B",str(source/"export_stonex_factory.py"),str(args.sn57),str(trajectory),
                 str(study/"returns57.bin"),str(out),"--logged-timing","--rgb","--videos",
                 *map(str,videos),"--part",str(i)]
            subprocess.run(cmd,check=True)
        las,=out.glob("*.las")
        poses,=out.glob("*.bin")
        return las,poses
    if not destination.exists():
        with ThreadPoolExecutor(max_workers=args.workers) as pool:
            outputs=list(pool.map(part,range(1,count+1)))
        poses=outputs[0][1]
        stage=study/"SN57_factory_assembly"
        stage.mkdir(exist_ok=True)
        shutil.copy2(poses,stage/poses.name)
        for las,path in outputs:
            if path.read_bytes()!=poses.read_bytes():
                raise ValueError("LAS parts were generated from different trajectories")
            target=stage/las.name
            if not target.exists():
                target.hardlink_to(las)
        stage.rename(destination)
    estimate,=destination.glob("optimised_*.bin")
    compare(reference,estimate,study/"full_cloud_windows.csv",150000)
    print(f"Verified {destination} using {trajectory}",flush=True)


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for name in ("study","sn56","sn57"):
        p.add_argument(name,type=Path)
    p.add_argument("--workers",type=int,default=2)
    p.add_argument("--imu",type=Path,help="optional raw IMU export for the full orientation time series")
    main(p.parse_args())
