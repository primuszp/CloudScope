"""Integrate per-scan body gyro deltas with a bias schedule; write the attitude diagnostic CSV."""
import sys, numpy as np
from scipy.spatial.transform import Rotation as R
from stonex_reference import REFERENCE_MOUNT
run, sched, out = sys.argv[1:4]
M = R.from_quat(REFERENCE_MOUNT["imuToBody"])
g = np.genfromtxt(f"{run}/gyro_deltas.csv", delimiter=",", skip_header=1)
raw = (M * R.from_quat(g[:, 2:]) * M.inv()).as_matrix()
dt = g[:, 1] - g[:, 0]; tm = (g[:, 0] + g[:, 1]) / 2
k = np.loadtxt(sched, delimiter=",", skiprows=1)
b = np.column_stack([np.interp(tm, k[:, 0], k[:, j]) for j in (1, 2, 3)])
steps = np.einsum("nij,njk->nik", raw, R.from_rotvec(-b * dt[:, None]).as_matrix())
Q = np.empty_like(steps); Q[0] = np.eye(3)
for i in range(1, len(steps)): Q[i] = Q[i - 1] @ steps[i]
q = R.from_matrix(Q).as_quat(); q[q[:, 3] < 0] *= -1
with open(out, "w") as f:
    f.write("unix_time_utc,qx,qy,qz,qw\n")
    for t, (x, y, z, w) in zip(g[:, 1], q):
        f.write(f"{t:.6f},{x:.9f},{y:.9f},{z:.9f},{w:.9f}\n")
