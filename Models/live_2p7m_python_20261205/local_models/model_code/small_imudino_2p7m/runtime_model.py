"""Local inference for the IMUFormer-2.7M joint7-recipe model.

Self-contained: no timm, no smplx.  Pieces copied verbatim from the A100 sources
(v7_smplx_joint7_all_20261126/joint_model.py, v7/v7_imudino_model.py and Lili
imu_supermimic/v7_stream_client.py::features_extended); the encoder uses the
local portable IMUFormer backbone (timm-free eval blocks).

Model contract
  input  : per frame, 5 sensors in order LEFT_HAND, RIGHT_HAND, LEFT_LOWER_LEG,
           RIGHT_LOWER_LEG, WAIST; each SlimeVR rotationReferenceAdjusted
           quaternion and SolarXR linearAcceleration (raw field, no frame fix).
  window : 64 causal samples, freqs = sample rate in Hz (training ~92.5).
  output : [18,3,3] SMPL-X local rotations, Z-up, root yaw removed, slots
           POSE_SLOTS = [0..9, 13, 14, 16..21]; pose = templates[action] @ delta.
"""
from __future__ import annotations

from pathlib import Path

import numpy as np
import torch
from scipy.spatial.transform import Rotation
from torch import nn
from torch.nn import functional as F

from .imudino_backbone import IMUFormer

ARCHITECTURE = "imuformer2p7m_scratch_joint_action_template_smplx_v1"
ACTIONS = ("birddog", "deadbug", "bridge", "supine_cat", "crunch", "side_plank_left", "side_plank_right")
SENSORS = ("LEFT_HAND", "RIGHT_HAND", "LEFT_LOWER_LEG", "RIGHT_LOWER_LEG", "WAIST")
POSE_SLOTS = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 13, 14, 16, 17, 18, 19, 20, 21]
WINDOW = 64
Y_UP_TO_Z_UP = np.asarray([[1., 0., 0.], [0., 0., 1.], [0., -1., 0.]], np.float32)


# ---- v7/v7_imudino_model.py -------------------------------------------------------------
def rot6d_to_matrix(x):
    a1 = F.normalize(x[..., :3], dim=-1)
    a2 = x[..., 3:6]
    b2 = F.normalize(a2 - (a1 * a2).sum(-1, keepdim=True) * a1, dim=-1)
    b3 = torch.cross(a1, b2, dim=-1)
    return torch.stack((a1, b2, b3), dim=-1)


# ---- v7_smplx_joint7_all_20261126/joint_model.py ----------------------------------------
def summarize(windows):
    latest = windows[:, -1].flatten(1)
    pooled = windows.reshape(len(windows), 8, 8, 5, 18).mean(2).flatten(1)
    return torch.cat((latest, pooled), dim=-1)


class JointDecoder(nn.Module):
    def __init__(self, encoder_dim):
        super().__init__()
        self.action = nn.Embedding(len(ACTIONS), 64)
        self.encoded = nn.Sequential(nn.LayerNorm(15 * encoder_dim), nn.Linear(15 * encoder_dim, 384), nn.GELU())
        self.signal = nn.Sequential(nn.Linear(810, 256), nn.LayerNorm(256), nn.GELU())
        self.merge = nn.Sequential(nn.Linear(704, 512), nn.LayerNorm(512), nn.GELU())
        self.refine = nn.Sequential(nn.Linear(512, 512), nn.GELU(), nn.Linear(512, 512))
        self.head = nn.Sequential(nn.LayerNorm(512), nn.Linear(512, 6 * len(POSE_SLOTS)))

    def forward(self, tokens, signal, action):
        merged = self.merge(torch.cat((self.encoded(tokens), self.signal(signal), self.action(action)), dim=1))
        return self.head(merged + self.refine(merged)).reshape(len(tokens), len(POSE_SLOTS), 6)


# ---- dyh_small_imudino_2p7m_final_20261128/train_small.py::SmallJointModel ----------------
class SmallJointModel(nn.Module):
    def __init__(self, encoder_config, templates, mean, std):
        super().__init__()
        self.encoder = IMUFormer(**encoder_config)
        self.decoder = JointDecoder(self.encoder.dim)
        self.register_buffer("templates", templates)
        self.register_buffer("mean", mean)
        self.register_buffer("std", std)

    @torch.no_grad()
    def forward(self, windows, hz, action):
        """windows [B,64,5,18] unnormalised, hz [B], action [B] long -> pose [B,18,3,3] (Z-up)."""
        batch, width, sensors, _ = windows.shape
        absolute = windows[..., :6].transpose(1, 2).reshape(batch * sensors, width, 6)
        encoded = self.encoder({"imu_data": absolute, "freqs": hz.repeat_interleave(sensors)})["patch_tokens"]
        tokens = encoded.reshape(batch, sensors, -1, self.encoder.dim).transpose(1, 2).flatten(2)
        tokens = torch.cat((tokens[:, -1], tokens[:, -2], tokens.mean(1)), dim=-1)
        signal = summarize(((windows - self.mean) / self.std).clamp(-15, 15))
        return self.templates[action] @ rot6d_to_matrix(self.decoder(tokens, signal, action).float())


def load_model(path, device="cpu"):
    ck = torch.load(path, map_location="cpu", weights_only=True)
    if ck["architecture"] != ARCHITECTURE or tuple(ck["actions"]) != ACTIONS or list(ck["pose_slots"]) != POSE_SLOTS:
        raise ValueError(f"unexpected checkpoint {path}")
    manifest = ck["manifest"]
    model = SmallJointModel(ck["encoder_config"], ck["templates"].float(),
                            torch.tensor(manifest["mean"], dtype=torch.float32),
                            torch.tensor(manifest["std"], dtype=torch.float32))
    model.encoder.load_state_dict(ck["encoder"], strict=True)
    model.decoder.load_state_dict(ck["decoder"], strict=True)
    hz = float(np.median([row["input_hz"] for row in manifest["sessions"]]))
    return model.to(device).eval(), dict(training_hz=hz, filter_tau_s=ck["filter_tau_s"], window=int(ck["window"]))


# ---- Lili imu_supermimic/v7_stream_client.py::features_extended (streaming) ----------------
class StreamFeatures:
    """Per-sample 5x18 features; arithmetic of the Lili live client.

    ``dt_floor`` defaults to 1e-4 s, the value of the training-feature code
    (v7_imudino_smplx_frames.load_features); the Lili live client uses 1e-3 s, which
    changes the gyro channel on the sub-millisecond packet gaps present in training data.
    """

    def __init__(self, dt_floor=1e-4):
        self.dt_floor = dt_floor
        self.reset()

    def reset(self):
        self.prev, self.prev_t, self.gyro_state, self.reference_samples = {}, {}, {}, {}
        self.references = {}           # sensor -> reference rotation once its 30 samples are collected
        self.last_yaw = 0.0

    def step(self, quats_wxyz, accels, timestamp_ns):
        """quats_wxyz / accels: dicts SENSOR -> sequence (or None).  Returns float32 [5,18]."""
        rotations = {}
        for name in SENSORS:
            q = quats_wxyz.get(name)
            if q is not None:
                src = Rotation.from_quat([q[1], q[2], q[3], q[0]]).as_matrix().astype(np.float32)
                rotations[name] = np.einsum("ij,jk,kl->il", Y_UP_TO_Z_UP, src, Y_UP_TO_Z_UP.T)
        return self._step_rotations(rotations, accels, timestamp_ns)

    def step_matrices(self, matrices, accelerations, timestamp_ns):
        """Build identical features from the stream resampler's five rotation matrices.

        Args:
            matrices: Rotation matrices in SENSOR order with shape ``(5, 3, 3)``.
            accelerations: Linear accelerations in SENSOR order with shape ``(5, 3)``.
            timestamp_ns: Resampled sensor timestamp in nanoseconds.

        Returns:
            The same ``(5, 18)`` float32 features as :meth:`step`.
        """
        # WHY: The resampler already holds Rotation objects; converting through quaternions
        # and reconstructing five SciPy rotations does not add information.
        rotations = {
            name: np.einsum("ij,jk,kl->il", Y_UP_TO_Z_UP,
                            matrices[index].astype(np.float32), Y_UP_TO_Z_UP.T)
            for index, name in enumerate(SENSORS)
        }
        if all(name in self.references and name in self.prev for name in SENSORS):
            return self._step_matrices_ready(rotations, accelerations, timestamp_ns)
        accels = {name: accelerations[index] for index, name in enumerate(SENSORS)}
        return self._step_rotations(rotations, accels, timestamp_ns)

    def _step_matrices_ready(self, rotations, accelerations, timestamp_ns):
        """Update five steady-state sensors with one batched SciPy gyro conversion."""
        # WHY: After reference capture, every streamed tick contains all five sensors;
        # the five independent rotation-log calls can be evaluated as one batch.
        matrices = np.stack([rotations[name] for name in SENSORS])
        waist = rotations["WAIST"]
        yaw = float(np.arctan2(waist[1, 0], waist[0, 0]))
        canonical = np.asarray([[np.cos(yaw), np.sin(yaw), 0.],
                                [-np.sin(yaw), np.cos(yaw), 0.], [0., 0., 1.]], np.float32)
        self.last_yaw = yaw
        rc = canonical @ matrices
        refs = np.stack([self.references[name] for name in SENSORS])
        rr = refs.transpose(0, 2, 1) @ rc
        previous = np.stack([self.prev[name] for name in SENSORS])
        raw = previous.transpose(0, 2, 1) @ rc
        rotvec = Rotation.from_matrix(raw).as_rotvec()
        gyro = np.empty((5, 3), np.float32)
        for index, name in enumerate(SENSORS):
            dt = max((timestamp_ns - self.prev_t[name]) / 1e9, self.dt_floor)
            gyro[index] = (.25 * (rotvec[index] / dt)
                           + .75 * self.gyro_state.get(name, np.zeros(3)))
            self.prev[name] = rc[index]
            self.prev_t[name] = timestamp_ns
            self.gyro_state[name] = gyro[index]
        aw = (Y_UP_TO_Z_UP @ np.asarray(accelerations, np.float32).T).T
        acc = (rc.transpose(0, 2, 1) @ aw[:, :, None])[:, :, 0]
        out = np.empty((5, 18), np.float32)
        out[:, 0:3], out[:, 3:6] = rc[:, :, 0], rc[:, :, 1]
        out[:, 6:9], out[:, 9:12] = rr[:, :, 0], rr[:, :, 1]
        out[:, 12:15] = np.clip(acc, -50, 50)
        out[:, 15:18] = np.clip(gyro, -8, 8)
        return out

    def _step_rotations(self, rotations, accels, timestamp_ns):
        """Update reference and gyro state from Z-up matrices and return model features."""
        out = np.zeros((5, 18), np.float32)
        waist = rotations.get("WAIST", np.eye(3, dtype=np.float32))
        yaw = float(np.arctan2(waist[1, 0], waist[0, 0]))
        canonical = np.asarray([[np.cos(yaw), np.sin(yaw), 0.], [-np.sin(yaw), np.cos(yaw), 0.], [0., 0., 1.]], np.float32)
        self.last_yaw = yaw            # Z-up waist yaw removed from this sample (re-applied to the root on output)
        for i, name in enumerate(SENSORS):
            a, r = accels.get(name), rotations.get(name)
            if a is None or r is None:
                continue
            rc = canonical @ r
            samples = self.reference_samples.setdefault(name, [])
            reference = self.references.get(name)
            if reference is None:
                if len(samples) < 30:
                    samples.append(rc.copy())
                reference = Rotation.from_matrix(np.stack(samples)).mean().as_matrix().astype(np.float32)
                if len(samples) == 30:   # the mean of a fixed sample set: computed once, not every step
                    self.references[name] = reference
            rr = reference.T @ rc
            gyro = np.zeros(3, np.float32)
            if name in self.prev:
                dt = max((timestamp_ns - self.prev_t[name]) / 1e9, self.dt_floor)
                raw = self.prev[name].T @ rc
                gyro = .25 * (Rotation.from_matrix(raw).as_rotvec() / dt) + .75 * self.gyro_state.get(name, np.zeros(3))
            aw = Y_UP_TO_Z_UP @ np.asarray(a, np.float32)
            acc = rc.T @ aw
            self.prev[name], self.prev_t[name], self.gyro_state[name] = rc, timestamp_ns, gyro
            out[i] = np.concatenate([np.concatenate([rc[:, 0], rc[:, 1]]), np.concatenate([rr[:, 0], rr[:, 1]]),
                                     np.clip(acc, -50, 50), np.clip(gyro, -8, 8)]).astype(np.float32)
        return out


# ---- v7_smplx_joint7_all_20261126/runtime.py::RotationFilter -----------------------------
class RotationFilter:
    def __init__(self, tau):
        self.tau, self.previous, self.timestamp = tau, None, None

    def step(self, pose, now_ns):
        if self.timestamp is None or not 0 < now_ns - self.timestamp <= 250_000_000:
            self.previous = pose.copy()
        else:
            alpha = -np.expm1(-(now_ns - self.timestamp) / 1e9 / self.tau)
            delta = Rotation.from_matrix(self.previous.transpose(0, 2, 1) @ pose).as_rotvec()
            self.previous = (self.previous @ Rotation.from_rotvec(alpha * delta).as_matrix()).astype(np.float32)
        self.timestamp = now_ns
        return self.previous
