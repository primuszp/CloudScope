"""Inject one verified stationary measurement into a FAST_LIO_PY replay."""

import csv

import numpy as np
from scipy.spatial.transform import Rotation


ATTITUDE = slice(3, 6)
GYRO_BIAS = slice(15, 18)
TILT_SIGMA = np.deg2rad(.3)
BIAS_SIGMA = .00012  # rad/s
TIME_TOLERANCE = 1e-4
STATIONARY_COLUMNS = (
    "start_unix_time_utc", "end_unix_time_utc", "body_ax_m_s2", "body_ay_m_s2", "body_az_m_s2",
    "body_wx_rad_s", "body_wy_rad_s", "body_wz_rad_s",
)


def verified_blocks(path):
    rows = np.genfromtxt(path, names=True, delimiter=",", encoding="utf-8-sig", ndmin=1)
    if not set(STATIONARY_COLUMNS).issubset(rows.dtype.names or ()):
        raise ValueError("Expected stationary acceleration and angular rates")
    blocks = np.column_stack([rows[name] for name in STATIONARY_COLUMNS])
    start, end = blocks[:, :2].T
    if (len(blocks) < 3 or not np.isfinite(blocks).all() or np.any(end <= start) or
            np.any(start[1:] < end[:-1] - TIME_TOLERANCE) or np.any(np.linalg.norm(blocks[:, 2:5], axis=1) == 0)):
        raise ValueError("Expected ordered, complete stationary IMU blocks")
    return blocks


def select_blocks(blocks, after_utc):
    """Pick the first complete block followed by an independently logged block."""
    eligible = np.flatnonzero((blocks[1:-1, 0] >= after_utc - TIME_TOLERANCE) &
                              (np.abs(blocks[2:, 0] - blocks[1:-1, 1]) <= TIME_TOLERANCE))
    if not len(eligible):
        raise ValueError("No later stationary block with a contiguous verification block")
    index = eligible[0] + 1
    return blocks[0], blocks[index], blocks[index + 1]


def unit(vector):
    return vector / np.linalg.norm(vector)


def transport_attitude_covariance(covariance, delta, a_matrix):
    # boxplus composes on the right. Upstream A_matrix uses the positive
    # skew term, so its transpose resets the local attitude error.
    reset = np.eye(len(covariance))
    reset[ATTITUDE, ATTITUDE] = a_matrix(delta).T
    return reset @ covariance @ reset.T


def apply_measurement(state, error_index, jacobian, residual, sigma, a_matrix, projection=None):
    """Update just the selected state component and transport its covariance."""
    covariance = state.P
    noise = np.eye(len(residual)) * sigma**2
    cross = covariance @ jacobian.T
    full_gain = np.linalg.solve(jacobian @ cross + noise, cross.T).T
    gain = np.zeros_like(full_gain)
    gain[error_index] = full_gain[error_index] if projection is None else projection @ full_gain[error_index]
    delta = gain @ residual
    state.boxplus(delta)

    # Joseph form also holds for a gain restricted to selected state entries.
    identity = np.eye(len(covariance))
    left = identity - gain @ jacobian
    updated = left @ covariance @ left.T + gain @ noise @ gain.T
    if projection is not None:
        updated = transport_attitude_covariance(updated, delta[ATTITUDE], a_matrix)
    state.P = (updated + updated.T) * .5


def update_from_stop(state, mode, world_up, block, fastlio):
    dimension = len(state.P)
    h = np.zeros((3, dimension))
    if mode == "bias":
        h[:, GYRO_BIAS] = np.eye(3)
        apply_measurement(state, GYRO_BIAS, h, block[5:] - state.bg, BIAS_SIGMA, fastlio.A_matrix)
    else:
        predicted, observed = state.rot.T @ world_up, unit(block[2:5])
        if mode == "gravity-align":
            # Positive control with a full tilt correction. Keep the original
            # uncertainty, expressed at the new attitude.
            delta = np.zeros(dimension)
            alignment, _ = Rotation.align_vectors(predicted[None], observed[None])
            delta[ATTITUDE] = alignment.as_rotvec()
            state.boxplus(delta)
            updated = transport_attitude_covariance(state.P, delta[ATTITUDE], fastlio.A_matrix)
            state.P = (updated + updated.T) * .5
            return
        h[:, ATTITUDE] = fastlio.hat(predicted)
        tangent = np.eye(3) - np.outer(predicted, predicted)
        apply_measurement(state, ATTITUDE, h, observed - predicted, TILT_SIGMA, fastlio.A_matrix, tangent)


def overlap_points(ikdtree, old_rotation, state, radius):
    """Move the previous scan neighbourhood with the restart pose."""
    # Upstream FAST_LIO_PY keeps recent map insertions outside the committed tree.
    ikdtree._commit_pending()
    old_origin = state.pos + old_rotation @ state.offset_T
    relative = ikdtree._pts - old_origin
    near = relative[np.einsum("ij,ij->i", relative, relative) <= radius**2]
    if not len(near):
        raise ValueError("No previous map points inside the requested overlap radius")
    new_origin = state.pos + state.rot @ state.offset_T
    return near @ (state.rot @ old_rotation.T).T + new_origin


def install_stationary_update(fastlio, clock, origin, mode, imu_log, after, stream, overlap_radius=0):
    initial, target, held_out = select_blocks(verified_blocks(imu_log), origin + after)
    writer = csv.writer(stream, lineterminator="\n")
    writer.writerow(["mode", "phase", "unix_time_utc", "anchor_start_utc", "anchor_end_utc", "block_start_utc",
                     "block_end_utc", "holdout_start_utc", "holdout_end_utc", "up_x", "up_y", "up_z",
                     "qx", "qy", "qz", "qw", "bg_x", "bg_y", "bg_z", "old_map_points", "seed_points",
                     "overlap_radius_m", "transferred_points"])
    process, update = fastlio.ImuProcess.process, fastlio.update_iterated
    rebuild_map = mode in ("submap", "submap-gravity")
    seed_state = None
    old_rotation = None
    time, world_up, applied = None, None, False

    def record(phase, state, old_points="", seed_points="", transferred=""):
        writer.writerow([mode, phase, time, *initial[:2], *target[:2], *held_out[:2], *world_up,
                         *Rotation.from_matrix(state.rot).as_quat(), *state.bg, old_points, seed_points,
                         overlap_radius, transferred])

    def record_time(processor, measurement, state):
        nonlocal time
        time = measurement["lidar_end"] + clock
        return process(processor, measurement, state)

    def update_after_lidar(*args, **kwargs):
        nonlocal world_up, applied, seed_state, old_rotation
        state = update(*args, **kwargs)
        if applied:
            return state
        if world_up is None and time >= initial[1]:
            if time > initial[1] + .3:
                raise ValueError("No LiDAR update near the initial stationary reference block")
            world_up = state.rot @ unit(initial[2:5])
        if time >= target[1]:
            if time > target[1] + .3:
                raise ValueError("No LiDAR update near the selected stationary block")

            record("before", state)
            if overlap_radius:
                old_rotation = state.rot.copy()
            if mode != "submap":
                observation = "gravity-align" if mode == "submap-gravity" else mode
                update_from_stop(state, observation, world_up, target, fastlio)
            if rebuild_map:
                seed_state = state
            else:
                record("after", state)
                applied = True
        return state

    if rebuild_map:
        add_to_map = fastlio.map_incremental

        def seed_submap(ikdtree, feats_down_world, *args, **kwargs):
            nonlocal seed_state, applied
            if seed_state is None:
                return add_to_map(ikdtree, feats_down_world, *args, **kwargs)
            if len(feats_down_world) < fastlio.NUM_MATCH_POINTS:
                raise ValueError("Too few seed points to restart the local map")
            old_points = ikdtree.validnum()
            # The scan is already transformed with the new output pose. Build
            # clears the committed tree and pending buffer in the upstream map.
            seed = feats_down_world
            transferred = 0
            if overlap_radius:
                nearby = overlap_points(ikdtree, old_rotation, seed_state, overlap_radius)
                transferred = len(nearby)
                seed = np.vstack((nearby, feats_down_world))
            ikdtree.Build(seed)
            record("after", seed_state, old_points, ikdtree.validnum(), transferred)
            seed_state = None
            applied = True

        fastlio.map_incremental = seed_submap

    fastlio.ImuProcess.process = record_time
    fastlio.update_iterated = update_after_lidar
    return lambda: applied
