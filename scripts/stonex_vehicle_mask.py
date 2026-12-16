"""Create an offline two-camera mask editor for a Stonex survey. Requires ffmpeg on PATH."""
import argparse
import base64
import hashlib
import json
from pathlib import Path
import subprocess

from stonex_reference import REFERENCE_MASK, REFERENCE_MOUNT


def initial_masks(survey):
    custom = survey / "COLOR_CAM/vehicle-mask.json"
    if custom.exists():
        return json.loads(custom.read_text(encoding="utf-8-sig"))
    calibration = survey / "slam_calib.yaml"
    if (calibration.exists() and not (survey / "cloudscope-calibration.json").exists()
            and hashlib.sha256(calibration.read_bytes()).hexdigest().upper() == REFERENCE_MOUNT["calibrationSha256"]):
        return json.loads(REFERENCE_MASK.read_text(encoding="utf-8"))
    # Unknown vehicle geometry: start with everything excluded and let the operator expose safe areas.
    return {f"corcam_{i}": [[[0,0],[1,0],[1,1],[0,1]]] for i in (1,2)}


def preview(video, frame):
    image = subprocess.run([
        "ffmpeg", "-nostdin", "-loglevel", "error", "-threads", "3", "-i", str(video),
        "-vf", f"trim=start_frame={frame},scale=1200:1200", "-frames:v", "1",
        "-c:v", "mjpeg", "-q:v", "2", "-f", "image2pipe", "pipe:1"
    ], stdout=subprocess.PIPE, check=True).stdout
    if not image:
        raise ValueError(f"{video}: missing frame {frame}")
    return base64.b64encode(image).decode("ascii")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("survey", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--frame", type=int, default=0, help="zero-based frame in each video")
    args = parser.parse_args()
    if args.frame < 0 or args.output.suffix.lower() != ".html":
        parser.error("Choose a non-negative frame and a new .html file")
    folder = args.survey / "COLOR_CAM"
    masks = initial_masks(args.survey)
    data = json.dumps(masks, allow_nan=False).replace("<", r"\u003c")
    html = Path(__file__).with_suffix(".html").read_text(encoding="utf-8")
    for number in (1, 2):
        image = preview(folder / f"corcam_{number}.h265", args.frame)
        html = html.replace(f"CAMERA_{number}_JPEG", image)
    html = html.replace("FRAME_INDEX", str(args.frame)).replace("MASK_JSON", data)
    with args.output.open("x", encoding="utf-8") as output:
        output.write(html)


if __name__ == "__main__":
    main()
