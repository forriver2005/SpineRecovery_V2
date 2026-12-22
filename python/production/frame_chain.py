"""Prepare raw five-IMU samples and calibrated diagnostic features."""
from __future__ import annotations
import numpy as np
import torch
from production.accel_frame import AccelerationFrameFix
from production.model_backends import apply_input_offsets


class AccelerationCorrection:
    def __init__(self):
        self.fix = AccelerationFrameFix()

    def reset(self, reason):
        self.fix.reset()

    def corrected_server_acceleration(self, samples, keys, fallback) -> np.ndarray:
        """(n,3) SlimeVR linear acceleration with the sensor-frame fix."""
        out = np.asarray(fallback, dtype=np.float32).copy()
        for i, key in enumerate(keys):
            value = self.fix.correct_sample(samples[key])
            if value is not None:
                out[i] = value
        return out


def prepare_frame(session, calibrator, model_id, labels, quats, accel, samples, keys,
                  correction: AccelerationCorrection, model_accel_fix: bool, action_id: str | None = None):
    """Record each raw tick before calculating calibrated sensor diagnostics."""
    corrected = correction.corrected_server_acceleration(samples, keys, accel)
    session.observe_samples(samples, keys)
    model_accel = corrected if model_accel_fix else accel
    feature, calibrated_ori, aligned_accel = session.prepare_feature(quats, model_accel)
    gravity_quats = np.stack([samples[key].raw_quat_xyzw for key in keys])
    gravity_accels = np.stack([
        samples[key].raw_acceleration_xyz if samples[key].raw_acceleration_xyz is not None
        else (np.nan, np.nan, np.nan) for key in keys])
    calibrator.record_bird_dog_gravity(gravity_quats, gravity_accels)
    aligned_accel = calibrator.correct_acceleration(aligned_accel)
    base_ori = calibrator.correct(calibrated_ori)
    bridged = bridge_waist(model_id, labels, base_ori, calibrator, action_id=action_id)
    if bridged is not base_ori:
        # Keep the calibrated supine waist in the diagnostic history.
        calibrator._corrected[-1] = bridged.numpy().copy()
    model_ori = apply_input_offsets(model_id, labels, bridged)
    feature = feature.copy()
    feature[:aligned_accel.numel()] = aligned_accel.reshape(-1).numpy() / 30.0
    feature[-model_ori.numel():] = model_ori.reshape(-1).numpy()   # orientations follow the 15 accel values
    return feature, model_ori, aligned_accel, base_ori


def bridge_waist(model_id, labels, base_ori, calibrator, action_id: str | None = None):
    """Bridge models only: apply the lie-flat waist correction (returns base_ori itself otherwise)."""
    waist = getattr(calibrator, "bridge_waist", None)
    if action_id != "hipthrust" or waist is None or not calibrator.calibration_enabled or "waist" not in labels:
        return base_ori
    out = base_ori.clone()
    i = labels.index("waist")
    out[i] = out[i] @ torch.from_numpy(np.asarray(waist)).to(out)
    return out


def rebuild_feature(feature, model_id, labels, base_ori, calibrator=None):
    """Same frame for another model: re-apply that model's input offsets (model switch)."""
    base = base_ori if isinstance(base_ori, torch.Tensor) else torch.from_numpy(np.asarray(base_ori))
    if calibrator is not None:
        base = bridge_waist(model_id, labels, base, calibrator)
    model_ori = apply_input_offsets(model_id, labels, base)
    feature = np.asarray(feature, dtype=np.float32).copy()
    feature[-model_ori.numel():] = model_ori.reshape(-1).numpy()
    return feature, model_ori


def push_frame(session, feature, model_ori, aligned_accel) -> None:
    if hasattr(session, "push_observation"):
        session.push_observation(feature, model_ori, aligned_accel)
    else:
        session.push_feature(feature)
