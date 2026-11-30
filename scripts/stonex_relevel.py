"""Re-level a FAST_LIO_PY replay at every verified stop, together with its local map.

Optionally (or only) the stop also measures the gyro bias directly, which is
applied as a Kalman update of the bias state.

At the end of the first verified stationary block of each stop the attitude is
rotated about the world origin of the LiDAR so that the measured accelerometer
up vector matches the world up vector of the first stop. The whole local map
is rotated with the same world rotation about the LiDAR origin. The current
scan, the map and the pose therefore remain mutually consistent, and the next
LiDAR update has no reason to undo the correction. Earlier poses are kept.
"""

import csv

import numpy as np
from scipy.spatial.transform import Rotation

from stonex_stationary_update import (ATTITUDE, BIAS_SIGMA, GYRO_BIAS, TIME_TOLERANCE, apply_measurement,
                                      transport_attitude_covariance, unit, verified_blocks)


def correction_blocks(blocks, after_utc):
    """First block of every stop that starts after the given time."""
    starts = np.r_[0, np.flatnonzero(blocks[1:, 0] - blocks[:-1, 1] > TIME_TOLERANCE) + 1]
    first = blocks[starts]
    return blocks[0], first[first[:, 0] >= after_utc - TIME_TOLERANCE]


def install_relevel(fastlio, clock, origin, imu_log, after, stream, use_filter_gravity=False, tilt=True, bias=False):
    anchor, targets = correction_blocks(verified_blocks(imu_log), origin + after)
    if not len(targets):
        raise ValueError("No verified stop to re-level after the requested time")
    writer = csv.writer(stream, lineterminator="\n")
    writer.writerow(["unix_time_utc", "block_start_utc", "block_end_utc", "tilt_before_deg",
                     "up_x", "up_y", "up_z", "map_points", "bias_change_mrad_s"])
    process, update, add_to_map = fastlio.ImuProcess.process, fastlio.update_iterated, fastlio.map_incremental
    time, world_up = None, None
    pending = None  # (world rotation, LiDAR origin) for the next map insertion
    state_ref = {"next": 0}

    def record_time(processor, measurement, state):
        nonlocal time
        time = measurement["lidar_end"] + clock
        return process(processor, measurement, state)

    def level(state, block, change=""):
        nonlocal pending
        observed = state.rot @ unit(block[2:5])
        correction, _ = Rotation.align_vectors(world_up[None], observed[None])
        matrix = correction.as_matrix()
        tilt = np.degrees(correction.magnitude())
        origin_world = state.pos + state.rot @ state.offset_T
        delta = np.zeros(len(state.P))
        # boxplus right-multiplies: R_c R = R exp(R^T log(R_c) ...).
        delta[ATTITUDE] = Rotation.from_matrix(state.rot.T @ matrix @ state.rot).as_rotvec()
        state.boxplus(delta)
        state.vel = matrix @ state.vel
        updated = transport_attitude_covariance(state.P, delta[ATTITUDE], fastlio.A_matrix)
        state.P = (updated + updated.T) * .5
        # The position of the LiDAR origin does not move with this rotation.
        state.pos = origin_world - state.rot @ state.offset_T
        pending = (matrix, origin_world, block, tilt, change)

    def update_after_lidar(*args, **kwargs):
        nonlocal world_up
        state = update(*args, **kwargs)
        if world_up is None and time >= anchor[1]:
            if time > anchor[1] + .3:
                raise ValueError("No LiDAR update near the anchor stationary block")
            world_up = -unit(state.grav) if use_filter_gravity else state.rot @ unit(anchor[2:5])
        index = state_ref["next"]
        if world_up is not None and index < len(targets) and time >= targets[index, 1]:
            state_ref["next"] = index + 1
            if time <= targets[index, 1] + .3:
                change = ""
                if bias:
                    # Zero angular rate update: the stop measures the gyro bias directly.
                    before = state.bg.copy()
                    h = np.zeros((3, len(state.P)))
                    h[:, GYRO_BIAS] = np.eye(3)
                    apply_measurement(state, GYRO_BIAS, h, targets[index, 5:] - state.bg, BIAS_SIGMA,
                                      fastlio.A_matrix)
                    change = 1000 * np.linalg.norm(state.bg - before)
                if tilt:
                    level(state, targets[index], change)
                else:
                    writer.writerow([time, *targets[index, :2], "", *world_up, "", change])
                    stream.flush()
        return state

    def insert(ikdtree, feats_down_world, nearest_pts, *args, **kwargs):
        nonlocal pending
        if pending is not None:
            matrix, origin_world, block, tilt, change = pending
            pending = None
            # Upstream keeps recent insertions outside the committed tree.
            ikdtree._commit_pending()
            rotated = (ikdtree._pts - origin_world) @ matrix.T + origin_world
            ikdtree.Build(rotated)
            # The downsampling test compares new points with their old neighbours.
            nearest_pts = (nearest_pts - origin_world) @ matrix.T + origin_world
            writer.writerow([time, block[0], block[1], tilt, *world_up, len(rotated), change])
            stream.flush()
        return add_to_map(ikdtree, feats_down_world, nearest_pts, *args, **kwargs)

    fastlio.ImuProcess.process = record_time
    fastlio.update_iterated = update_after_lidar
    fastlio.map_incremental = insert
    return lambda: state_ref["next"]
