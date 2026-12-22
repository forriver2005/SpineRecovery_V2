"""Supine calibration measurements used by the sensor setup and recording format."""
import math
import numpy as np

TRUNK_JOINTS = (3, 6, 9)                  # spine1-3.  Not neck/head: removing their lying bias put the back of
                                          # the head 3-9 cm below the shoulder blades (2026-11-16, 034331).
TRUNK_BIAS_MAX_SPREAD_DEG = 12.0          # outputs must be steady during the hold
WAIST_FLAT_MAX_DEG = 35.0

def _unit(v):
    n = np.linalg.norm(v)
    return v / n if n > 1e-9 else v


def mean_rotation(rotations: np.ndarray) -> np.ndarray:
    u, _, vt = np.linalg.svd(np.asarray(rotations, dtype=np.float64).mean(0))
    if np.linalg.det(u @ vt) < 0:
        u[:, -1] *= -1
    return u @ vt


def angle_deg(rotation: np.ndarray) -> float:
    return math.degrees(math.acos(float(np.clip((np.trace(rotation) - 1) / 2, -1.0, 1.0))))


def waist_flat_fit(waist: np.ndarray):
    """Right-multiplied waist correction C so that (waist @ C) lies flat on the back: local y (toward the
    head) horizontal with the same heading, local z (chest normal) straight up.  Returns (C, tilt_deg)."""
    waist = np.asarray(waist, dtype=np.float64)
    head = waist[:, 1].copy()
    head[1] = 0.0
    if np.linalg.norm(head) < 0.3:
        return None, float("nan")
    head = _unit(head)
    up = np.array([0.0, 1.0, 0.0])
    target = np.stack([np.cross(head, up), head, up], 1)
    correction = waist.T @ target
    return correction, angle_deg(correction)


def trunk_bias(outputs: np.ndarray):
    """Per trunk joint mean local rotation of (N, 24, 3, 3) outputs and the worst spread (deg)."""
    outputs = np.asarray(outputs, dtype=np.float64)
    bias, spread = {}, 0.0
    for joint in TRUNK_JOINTS:
        mean = mean_rotation(outputs[:, joint])
        bias[joint] = mean
        deviations = [angle_deg(mean.T @ r) for r in outputs[:, joint]]
        spread = max(spread, float(np.percentile(deviations, 90)))
    return bias, spread


def bridge_calibration_state(calibrator) -> dict:
    """Recording/replay form of the lie-flat calibration (calibration snapshot fields)."""
    waist, trunk = getattr(calibrator, "bridge_waist", None), getattr(calibrator, "bridge_trunk", None)
    return {"bridgeWaist": None if waist is None else np.asarray(waist).tolist(),
            "bridgeTrunk": None if trunk is None else {str(k): np.asarray(v).tolist() for k, v in trunk.items()}}


def load_bridge_calibration(calibrator, state: dict) -> None:
    """Inverse of bridge_calibration_state; recordings without the fields leave the calibrator unchanged."""
    if "bridgeWaist" in state:
        calibrator.bridge_waist = None if state["bridgeWaist"] is None else np.asarray(state["bridgeWaist"], dtype=np.float64)
    if "bridgeTrunk" in state:
        trunk = state["bridgeTrunk"]
        calibrator.bridge_trunk = None if trunk is None else {int(k): np.asarray(v, dtype=np.float64) for k, v in trunk.items()}
