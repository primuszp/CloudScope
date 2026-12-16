"""Batch gyro-bias smoothing with gravity consistency between stops.

Unknowns: piecewise-linear body gyro bias (3 axes at knots), accelerometer
bias and, with GNSS, one constant course offset. Residuals:
  * LiDAR per-scan rotation residuals (robust, weak),
  * stop-block mean rates (strong),
  * gravity: the gyro rotation between consecutive stops must carry the
    accelerometer vertical of one stop onto the next (tilt, strong),
  * optional GNSS RMC course at >= 1 m/s and < 0.05 rad/s turn rate against
    the heading of the vehicle travel axis about the first stop's vertical,
  * random-walk smoothness prior between knots, weak accelerometer-bias prior.
Solved by Gauss-Newton with IRLS weights.

usage: smooth_stonex_gyro_bias.py run_dir out_csv [knot_s] [rw] [grav_sigma_m_s2] [lidar_weight] [Rtk.dfnav|-] [course_sigma_deg]
"""
import sys
import numpy as np
from scipy.spatial.transform import Rotation as R
from stonex_reference import REFERENCE_MOUNT

run, out = sys.argv[1:3]
KNOT = float(sys.argv[3]) if len(sys.argv) > 3 else 30.0
RW = float(sys.argv[4]) if len(sys.argv) > 4 else 2e-6
GSIG = float(sys.argv[5]) if len(sys.argv) > 5 else 5e-3   # m/s^2
LW = float(sys.argv[6]) if len(sys.argv) > 6 else 1.0
GNSS = sys.argv[7] if len(sys.argv) > 7 and sys.argv[7] != "-" else None
CSIG = np.radians(float(sys.argv[8]) if len(sys.argv) > 8 else 2.0)   # course noise
sys.path.insert(0, "D:/Repositories/CloudScope/scripts")
STOP_SIGMA = 1e-4
ABSIG = .05

M = R.from_quat(REFERENCE_MOUNT["imuToBody"])
g = np.genfromtxt(f"{run}/gyro_deltas.csv", delimiter=",", skip_header=1)
t = np.genfromtxt(f"{run}/trajectory.csv", delimiter=",", skip_header=1)
raw = M * R.from_quat(g[:, 2:]) * M.inv()
rawm = raw.as_matrix()
tend0 = g[0, 1]
dt = g[:, 1] - g[:, 0]; tm = (g[:, 0] + g[:, 1]) / 2
pose = R.from_quat(t[:, 4:8])
res = np.vstack([np.zeros(3), ((pose[:-1].inv() * pose[1:]).inv() * raw[1:]).as_rotvec()])

st = np.genfromtxt(f"{run}/stationary_imu.csv", names=True, delimiter=",")
s, e = st["start_unix_time_utc"], st["end_unix_time_utc"]
w = np.column_stack([st[c] for c in ("body_wx_rad_s", "body_wy_rad_s", "body_wz_rad_s")])
acc = np.column_stack([st[c] for c in ("body_ax_m_s2", "body_ay_m_s2", "body_az_m_s2")])
d = e - s
inside = np.zeros(len(tm), bool)
for a, b in zip(s, e):
    inside |= (tm >= a) & (tm <= b)
use = ~inside; use[0] = False

# Stops: contiguous blocks merged; gravity direction from the duration-weighted mean.
groups = np.split(np.arange(len(s)), np.flatnonzero(np.abs(s[1:] - e[:-1]) >= .01) + 1)
stops = []
for gr in groups:
    a = (acc[gr] * d[gr, None]).sum(0)
    mid = (s[gr[0]] + e[gr[-1]]) / 2
    stops.append((int(np.clip(np.searchsorted(g[:, 1], mid), 0, len(g) - 1)), a / d[gr].sum()))

t0, t1 = g[0, 0], g[-1, 1]
knots = np.linspace(t0, t1, max(2, int(np.ceil((t1 - t0) / KNOT)) + 1))
K = len(knots); N = 3 * K + 3 + 1   # + accelerometer bias + course offset
IC = 3 * K + 3


def hat(times):
    j = np.clip(np.searchsorted(knots, times) - 1, 0, K - 2)
    f = np.clip((times - knots[j]) / (knots[j + 1] - knots[j]), 0, 1)
    A = np.zeros((len(times), K))
    A[np.arange(len(times)), j] = 1 - f
    A[np.arange(len(times)), j + 1] = f
    return A


def expand(A, ax):
    """Single-axis rows onto the interleaved 3K unknown vector."""
    B = np.zeros((A.shape[0], N)); B[:, ax:3 * K:3] = A
    return B


Hs = hat(tm)                       # all scans
Ascan = Hs[use] * dt[use, None]
Astop = hat((s + e) / 2)
h = np.diff(knots)
D = (np.eye(K, k=1) - np.eye(K))[:-1] / (RW * np.sqrt(h))[:, None]


def cumulative(x):
    b = Hs @ x[:3 * K].reshape(K, 3)
    corr = R.from_rotvec(-b * dt[:, None]).as_matrix()
    steps = np.einsum("nij,njk->nik", rawm, corr)
    Q = np.empty_like(steps); Q[0] = steps[0]
    for i in range(1, len(steps)):
        Q[i] = Q[i - 1] @ steps[i]
    return Q


def skew(v):
    return np.array([[0, -v[2], v[1]], [v[2], 0, -v[0]], [-v[1], v[0], 0]])


course = None
if GNSS:
    from pathlib import Path
    from diagnose_stonex_motion_tilt import read_gnss
    gps = read_gnss(Path(GNSS))
    # Vehicle travel axis in the body from the pass-1 trajectory velocities.
    pt = t[:, 0]; xyz = t[:, 1:4]
    vel = np.gradient(xyz, pt, axis=0)
    body = pose.inv().apply(vel); sp = np.linalg.norm(body, axis=1); f = sp > 1
    u = body[f] / sp[f, None]; axis = np.linalg.eigh(u.T @ u)[1][:, -1]
    if np.median(u @ axis) < 0: axis = -axis
    rate_z = np.abs(np.gradient(np.unwrap(np.arctan2(vel[:, 1], vel[:, 0])), pt))
    sel = (gps[:, 0] > tend0 + 1) & (gps[:, 0] < g[-1, 1] - 1) & (gps[:, 1] >= 1)
    gt = gps[sel, 0]
    turn = np.interp(gt, tm, np.linalg.norm(raw.as_rotvec(), axis=1) / dt)
    keep = turn < .05
    gt = gt[keep]; course = np.pi / 2 - np.radians(gps[sel, 2][keep])
    gidx = np.clip(np.searchsorted(g[:, 1], gt), 1, len(g) - 1)
    print(f"GNSS {len(gt)} course samples; body travel axis {np.round(axis, 3)}")
x = np.zeros(N)
wc = None
sig = None; ws = np.ones((len(w), 3)); wg = np.ones(len(stops) - 1)
for it in range(8):
    Q = cumulative(x)
    rows, rhs = [], []
    # LiDAR scans
    for ax in range(3):
        y = res[use, ax]
        if sig is None or it == 0:
            sc = 1.4826 * np.median(np.abs(y - np.median(y))); sg = np.full(len(y), sc)
        else:
            sg = sig[ax]
        rows.append(expand(Ascan, ax) * (LW / sg)[:, None]); rhs.append(LW * y / sg)
    # Stop rates
    for ax in range(3):
        rows.append(expand(Astop, ax) * (ws[:, ax] / STOP_SIGMA)[:, None]); rhs.append(w[:, ax] * ws[:, ax] / STOP_SIGMA)
    # Smoothness
    for ax in range(3):
        rows.append(expand(D, ax)); rhs.append(np.zeros(K - 1))
    # Weak prior on the accelerometer bias.
    P = np.zeros((3, N)); P[:, 3 * K:3 * K + 3] = np.eye(3) / ABSIG
    rows.append(P); rhs.append(np.zeros(3))
    # Gravity between consecutive stops (linearised at x).
    grow, gres = [], []
    for k, ((ia, ga), (ib, gb)) in enumerate(zip(stops[:-1], stops[1:])):
        if ib <= ia:
            continue
        Qa, Qb = Q[ia], Q[ib]
        Dt = Qb.T @ Qa
        ba = x[3 * K:3 * K + 3]
        v = Dt @ (ga - ba)                       # stop-a specific force carried into body at b
        r = (gb - ba) - v
        # d(phi)/dx = -sum_i Qb^T Q_i dt_i hat_i  (right perturbation at b); dr = -[v]x phi
        idx = np.arange(ia + 1, ib + 1)
        Ti = np.einsum("ij,njk->nik", Qb.T, Q[idx])             # Qb^T Q_i
        J = np.zeros((3, N))
        for ax in range(3):
            # column of Ti for axis ax, scaled by dt and hat weights
            J[:, ax:3 * K:3] = -(Ti[:, :, ax] * dt[idx, None]).T @ Hs[idx]
        Jr = -skew(v) @ J
        Jr[:, 3 * K:3 * K + 3] = -np.eye(3) + Dt   # d r / d ba (r = gb - ba - Dt(ga - ba))
        G = -Jr   # model m(x) = r0 - r(x) linear: rows G, target r0 + G x0
        grow.append(G * (wg[k] / GSIG)); gres.append((r + G @ x) * wg[k] / GSIG)
    if grow:
        rows.append(np.vstack(grow)); rhs.append(np.concatenate(gres))
    if course is not None:
        ia0 = stops[0][0]
        up = Q[ia0] @ (stops[0][1] - x[3 * K:3 * K + 3]); up /= np.linalg.norm(up)
        e1 = np.cross(up, [0, 1, 0] if abs(up[0]) > .9 else [1, 0, 0]); e1 /= np.linalg.norm(e1); e2 = np.cross(up, e1)
        fw = Q[gidx] @ axis
        psi = np.arctan2(fw @ e2, fw @ e1)
        if it == 0:
            x[IC] = np.angle(np.mean(np.exp(1j * (course - psi))))
        rc = np.angle(np.exp(1j * (course - psi - x[IC])))
        # world yaw change from bias at scan i: -(up . Q_i e_ax) dt_i hat_i, cumulative
        Jc = np.zeros((len(gidx), N))
        U = np.einsum("j,njk->nk", up, Q) * dt[:, None]          # n x 3
        for ax in range(3):
            C = np.cumsum(Hs * U[:, ax:ax + 1], axis=0)
            Jc[:, ax:3 * K:3] = -C[gidx]
        Jc[:, IC] = 1        # model: psi + c ; derivative of (psi + c)
        if wc is None: wc = np.ones(len(gidx))
        rows.append(Jc * (wc / CSIG)[:, None]); rhs.append((rc + Jc @ x) * wc / CSIG)
    A = np.vstack(rows); bvec = np.concatenate(rhs)
    xn = np.linalg.lstsq(A, bvec, rcond=None)[0]
    step = np.abs(xn - x).max(); x = xn
    # IRLS weights
    B = x[:3 * K].reshape(K, 3)
    sig = []
    for ax in range(3):
        rr = res[use, ax] - Ascan @ B[:, ax]
        sc = 1.4826 * np.median(np.abs(rr)); z = np.abs(rr) / sc
        sig.append(sc * np.where(z <= 2, 1, z / 2))
        rs = (w[:, ax] - Astop @ B[:, ax]) / STOP_SIGMA
        ws[:, ax] = np.where(np.abs(rs) <= 3, 1, 3 / np.abs(rs))
    Q = cumulative(x)
    gerr = []
    for k, ((ia, ga), (ib, gb)) in enumerate(zip(stops[:-1], stops[1:])):
        ba = x[3 * K:3 * K + 3]
        v = Q[ib].T @ Q[ia] @ (ga - ba)
        gerr.append(np.linalg.norm(gb - ba - v))
    gerr = np.array(gerr) if gerr else np.zeros(0)
    if len(gerr):
        z = gerr / GSIG
        wg = np.where(z <= 3, 1, 3 / z)
    if course is not None:
        ia0 = stops[0][0]
        up = Q[ia0] @ (stops[0][1] - x[3 * K:3 * K + 3]); up /= np.linalg.norm(up)
        e1 = np.cross(up, [0, 1, 0] if abs(up[0]) > .9 else [1, 0, 0]); e1 /= np.linalg.norm(e1); e2 = np.cross(up, e1)
        fw = Q[gidx] @ axis
        rc = np.angle(np.exp(1j * (course - np.arctan2(fw @ e2, fw @ e1) - x[IC])))
        z = np.abs(rc) / CSIG; wc = np.where(z <= 2, 1, 2 / z)
        cres = np.degrees(np.percentile(np.abs(rc), [50, 95]))
    if step < 1e-8:
        break

np.savetxt(out, np.column_stack([knots, x[:3 * K].reshape(K, 3)]), delimiter=",", header="unix_time_utc,bx,by,bz", comments="", fmt="%.6f,%.9e,%.9e,%.9e")
B = x[:3 * K].reshape(K, 3)
print(f"{K} knots, {len(stops)} stops, it {it}; gravity mismatch m/s2 median {np.median(gerr):.4f} max {gerr.max():.4f}; accel bias {np.round(x[3*K:3*K+3],4)} course offset {np.degrees(x[-1]):.2f}")
if course is not None: print(f"course residual median/p95 deg {cres[0]:.2f}/{cres[1]:.2f}")
print("bias mrad/s min/max:", " ".join(f"[{1e3*B[:, k].min():+.3f},{1e3*B[:, k].max():+.3f}]" for k in range(3)))
