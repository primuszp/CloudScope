"""Compare two LiDAR updates at the same FAST_LIO_PY linearization."""

import csv

import numpy as np
from scipy.spatial.transform import Rotation


GROUPS = ("vertical", "oblique", "horizontal")
PHASES = ("pred", "uniform", "balanced")
FIELDS = ("qx", "qy", "qz", "qw", "bg_x", "bg_y", "bg_z", "x", "y", "z")


def normal_weights(normals, gravity):
    """Tilt bands for unit plane normals and mildly balanced row weights."""
    alignment = np.abs(normals @ (gravity / np.linalg.norm(gravity)))
    band = np.searchsorted((1 / 3, 2 / 3), alignment, side="right")
    counts = np.bincount(band, minlength=len(GROUPS))
    mean_count = counts[counts > 0].mean()
    weights = np.clip(np.sqrt(mean_count / counts[band]), .5, 2.)
    return counts, weights / weights.mean()


def state_row(state):
    return [*Rotation.from_matrix(state.rot).as_quat(), *state.bg, *state.pos]


def compare_normal_updates(fastlio, clock, origin, window, stream):
    writer = csv.writer(stream, lineterminator="\n")
    writer.writerow(["unix_time_utc", "seconds", *GROUPS,
                     *(f"{phase}_{field}" for phase in PHASES for field in FIELDS)])
    process = fastlio.ImuProcess.process
    update = fastlio.update_iterated
    time = None

    def record_time(processor, measurement, state):
        nonlocal time
        time = measurement["lidar_end"] + clock
        return process(processor, measurement, state)

    def record_update(state, propagated, measure, R_scalar, max_iter=4, limit=.001):
        seconds = time - origin
        if window[0] <= seconds <= window[1]:
            jacobian, residual, valid = measure(state, False)
            if valid:
                counts, weights = normal_weights(jacobian[:, :3], propagated.grav)
                scale = np.sqrt(weights)

                def uniform_measure(*_):
                    return jacobian, residual, True

                def balanced_measure(*_):
                    return scale[:, None] * jacobian, scale * residual, True

                # Upstream starts its iteration counter at -1. Both trials
                # run just that first iteration with the same correspondences.
                uniform = update(state, propagated, uniform_measure, R_scalar, max_iter=0, limit=limit)
                balanced = update(state, propagated, balanced_measure, R_scalar, max_iter=0, limit=limit)
                writer.writerow([time, seconds, *counts, *state_row(propagated),
                                 *state_row(uniform), *state_row(balanced)])
        return update(state, propagated, measure, R_scalar, max_iter=max_iter, limit=limit)

    fastlio.ImuProcess.process = record_time
    fastlio.update_iterated = record_update
