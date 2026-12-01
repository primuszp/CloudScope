"""Score four completed dense replays, holding out the entire survey being evaluated."""

import argparse
import csv
import json
from pathlib import Path
from tempfile import TemporaryDirectory

import numpy as np
from scipy.spatial.transform import Rotation, Slerp

from check_stonex_trajectory import read_trajectories
from diagnose_stonex_endpoint import endpoint_terms
from stonex_factory_trajectory import Replay, fit


def metrics(reference, path, since=0):
    ref, rt, est = read_trajectories(reference, path, 18)
    est = est[(est[:, 0]>=rt[0]) & (est[:, 0]<=rt[-1])]
    t = est[:, 0]
    if len(t)<2:
        raise ValueError("Insufficient shared pose coverage")
    q = Rotation.from_quat(est[:, 4:])
    target = Slerp(rt,Rotation.from_quat(ref["xyzw"]))(t)
    pos = np.column_stack([np.interp(t,rt,col) for col in ref["xyz"].T])
    align = target[0]*q[0].inv()
    error = np.linalg.norm(align.apply(est[:,1:4]-est[0,1:4])-(pos-pos[0]), axis=1)
    angle = (align*q*target.inv()).magnitude()*180/np.pi
    keep = t>=t[0]+since
    rot, body = endpoint_terms(est[:,1:4],q,pos,target)
    return dict(seconds=float(t[-1]-t[0]), rms_m=float(np.sqrt(np.mean(error[keep]**2))),
                max_m=float(error[keep].max()), endpoint_m=float(error[-1]),
                attitude_rms_deg=float(np.sqrt(np.mean(angle[keep]**2))),
                body_m=float(np.linalg.norm(body[-1])), rotation_m=float(np.linalg.norm(rot[-1])))


def study(args):
    folders = {s:args.study/("dense57" if s=="57_002" else "dense"+s) for s in ("56_002","56_003","56_004","57_002")}
    refs = {s:next(((args.sn57 if s=="57_002" else args.sn56/("SLAM_PRJ_"+s[3:]))/"REAL_SLAM").glob("optimised_*.bin"))
            for s in folders}
    limits = {"56_002":5.75,"56_003":2.82,"56_004":.88,"57_002":5.}
    results=[]
    for s, folder in folders.items():
        training = [(f,refs[k]) for k,f in folders.items() if k!=s]
        coefficients = fit(training)
        candidate = args.study/f"factorylike_{s}.csv"
        with TemporaryDirectory(dir=args.study) as tmp:
            staged=Path(tmp)/candidate.name
            Replay(folder).apply(coefficients,staged)
            staged.replace(candidate)
        (args.study/f"profile_{s}.json").write_text(json.dumps(dict(
            coefficients=coefficients.tolist(),training=[str(f) for f,r in training]),indent=2))
        for mode,path in (("dense",folder/"trajectory.csv"),("factorylike",candidate)):
            result = metrics(refs[s],path)
            passed = result["attitude_rms_deg"] < .5 and result["endpoint_m"] <= limits[s]
            if s=="57_002":
                passed &= result["body_m"]<=1 and result["endpoint_m"]<5
            results.append(dict(survey=s,mode=mode,**result,passed=passed))
            print(s,mode,result,"passed",passed,flush=True)
    with (args.study/"dense_scores.csv").open("w", newline="") as f:
        w=csv.DictWriter(f,fieldnames=results[0])
        w.writeheader()
        w.writerows(results)
    return results


if __name__ == "__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for name in ("study","sn56","sn57"):
        p.add_argument(name,type=Path)
    study(p.parse_args())
