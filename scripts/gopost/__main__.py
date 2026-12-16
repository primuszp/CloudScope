"""python -m gopost {tools|info|slam|compare} ...  (run from scripts/)"""

import argparse
import json
from pathlib import Path
import shlex

from .data import SlamRun, compare_poses, read_project
from .tools import HOME, TOOLS, run_slam, slam_command, tool_path


def info(path):
    path = Path(path)
    for sprj in sorted(path.glob("*.sprj")):
        print(sprj.name, json.dumps(read_project(sprj), ensure_ascii=False))
    run = SlamRun(path)
    poses, log = run.poses(), run.log()
    print(f"run {run.root}\n  {len(poses)} keyframes, {poses['time'][0]:.3f}..{poses['time'][-1]:.3f} s of week")
    for key in ("version", "input", "loops", "finished", "times", "errors"):
        print(f"  {key}: {log[key]}")
    for sub in ("odometer", "gcp", "frames", "pos", "optimizer", "texture"):
        if (path/sub).is_dir():
            print(f"  {sub}/: {', '.join(p.name for p in sorted((path/sub).iterdir())[:6])}")


def main():
    ap = argparse.ArgumentParser(prog="gopost")
    sub = ap.add_subparsers(dest="cmd", required=True)
    sub.add_parser("tools", help="list the GOpost programs and their known calls")
    p = sub.add_parser("info", help="summarise a SlamCore outcome folder or GOpost project")
    p.add_argument("path")
    p = sub.add_parser("slam", help="run a SlamCore engine on a recording folder")
    p.add_argument("recording"); p.add_argument("out")
    p.add_argument("--engine", default="SlamCoreV1")
    p.add_argument("--set", action="append", default=[], metavar="KEY=VALUE",
                   help="engine option, e.g. range_max=50 or start_same_to_end=1")
    p.add_argument("--dry-run", action="store_true")
    p = sub.add_parser("compare", help="similarity-fit an estimate onto reference keyframes")
    p.add_argument("reference"); p.add_argument("estimate")
    a = ap.parse_args()
    if a.cmd == "tools":
        for name, (rel, call, gui) in TOOLS.items():
            mark = "" if tool_path(name).exists() else "  [missing]"
            print(f"{name:22} {'GUI ' if gui else ''}{call}{mark}\n{'':22} {HOME/rel}")
    elif a.cmd == "info":
        info(a.path)
    elif a.cmd == "slam":
        options = dict(s.split("=", 1) for s in a.set)
        if a.dry_run:
            print(shlex.join(slam_command(a.recording, a.out, a.engine, **options)))
        else:
            print(run_slam(a.recording, a.out, a.engine, **options))
    else:
        print(json.dumps(compare_poses(a.reference, a.estimate), indent=1))


if __name__ == "__main__":
    main()
