"""Streaming adapter of the IMUFormer-2.7M joint7-recipe model for the production runtime.

The runtime advances on a uniform 60 Hz clock (live: interpolated SolarXR updates;
replay: recorded ticks).  The model was trained on SolarXR packets at ~93 Hz, so each
60 Hz tick is upsampled here onto a uniform grid at the training rate (slerp/lerp)
before the Lili feature arithmetic (runtime_model.StreamFeatures).  Inputs are the raw
SolarXR fields: rotationReferenceAdjusted (``quat_xyzw``) and linearAcceleration
(``accel_xyz``) -- never the runtime calibration, the acceleration frame fix or the
reference-adjusted acceleration.

Output: SMPL (24,3,3) local rotations, Y-up, root global in the runtime world frame.
The model's ROOT is not used: its training labels are FastSAM SMPL-X roots in the Kinect
camera frame (tilted, not gravity-aligned; prepare.py only swaps Y/Z), so the predicted
pelvis orientation is camera-relative.  The global frame therefore comes from the
runtime's calibrated waist orientation (``set_root``), applied to the SMPL segment named by
ROOT_ANCHOR; all joints keep the model's local rotations, which do not depend on the global
frame.  ROOT_ANCHOR = spine1: the FastSAM labels carry a ~30 deg pelvis-to-chest bend that a
flat lying body does not have (template chest-vs-pelvis 26-36 deg), so either the pelvis or
the chest is off by 20-30 deg whichever segment is anchored; spine1 (where the waist tracker
sits) balances the two -- six-action replay check in docs/23.  SMPL-X body joints 0..21 map
one-to-one; joints the model does not predict (feet, neck, head, hands) are identity.
"""
from __future__ import annotations

from collections import deque
from pathlib import Path

import numpy as np
import torch
from scipy.spatial.transform import Rotation

from .runtime_model import ACTIONS, POSE_SLOTS, WINDOW, Y_UP_TO_Z_UP, RotationFilter, StreamFeatures, load_model

LAG = 0
ROOT_ANCHOR_CHAIN = (3,)      # SMPL joints from the pelvis to the segment the waist orientation is taken as (spine1)
SENSOR_LABELS = ("lw", "rw", "ls", "rs", "waist")   # = LEFT_HAND, RIGHT_HAND, LEFT/RIGHT_LOWER_LEG, WAIST
# Runtime (Unity) action ids -> model actions.
ACTION_MAP = {
    "birddog": "birddog", "deadbug": "deadbug", "hipthrust": "bridge", "bridge": "bridge",
    "lyingcat": "supine_cat", "supine_cat": "supine_cat", "crunch": "crunch",
    "sidebridge_left": "side_plank_left", "sidebridge_right": "side_plank_right",
    "side_plank_left": "side_plank_left", "side_plank_right": "side_plank_right",
}
TICK_NS = 1_000_000_000 // 60
_C = Y_UP_TO_Z_UP.astype(np.float64)


def _z_to_y(matrix):
    return _C.T @ matrix @ _C


class StreamAdapter:
    def __init__(self, checkpoint: Path):
        self.model, info = load_model(checkpoint)
        self.rate = info["training_hz"]
        self.taus = info["filter_tau_s"]
        self.templates = self.model.templates.numpy().astype(np.float64)
        self.action = None
        self.root = None                 # runtime-calibrated waist orientation (Y-up world), newest tick
        self.reset()

    # ---- state ---------------------------------------------------------------------------
    def reset(self):
        self.features = StreamFeatures()
        self.window = deque(maxlen=WINDOW)
        self.yaws = deque(maxlen=WINDOW)
        self.tick = 0
        self.previous = None            # (tick_ns, rotations[5], accels[5,3]) of the last 60 Hz tick
        self.next_grid_ns = None
        self.filter = None
        self.last_output_ns = None

    def set_root(self, rotation):
        self.root = np.asarray(rotation, np.float64)

    def set_action(self, runtime_action):
        action = ACTION_MAP.get(runtime_action or "")
        if action != self.action:
            self.action = action
            self.reset()                # the model's relative-rotation reference is per action start

    # ---- input ---------------------------------------------------------------------------
    def observe(self, quats_xyzw, accels):
        """One 60 Hz tick: quats_xyzw [5,4] (rotationReferenceAdjusted), accels [5,3] (linearAcceleration)."""
        now = self.tick * TICK_NS
        self.tick += 1
        rotations = Rotation.from_quat(np.asarray(quats_xyzw, np.float64))
        accels = np.asarray(accels, np.float64)
        if self.previous is None:
            self.previous = (now, rotations, accels)
            self.next_grid_ns = now
            self._emit(now, rotations, accels)
            self.next_grid_ns += 1e9 / self.rate
            return
        t0, r0, a0 = self.previous
        if self.next_grid_ns <= now:
            # Per-sensor scipy Slerp([0, 1], [r0, r1])(u) = r0 * exp(u * log(r0^-1 r1)); the relative
            # rotation is fixed within one tick, so it is computed once for all five sensors.
            delta = (r0.inv() * rotations).as_rotvec()
        while self.next_grid_ns <= now:
            u = (self.next_grid_ns - t0) / (now - t0)
            rot = r0 * Rotation.from_rotvec(u * delta)
            self._emit(int(round(self.next_grid_ns)), rot, a0 + (accels - a0) * u)
            self.next_grid_ns += 1e9 / self.rate
        self.previous = (now, rotations, accels)

    def _emit(self, stamp_ns, rotations, accels):
        # WHY: SciPy has already interpolated these rotations; features can consume their
        # matrices directly without a quaternion round trip for every resampled tick.
        sample = self.features.step_matrices(rotations.as_matrix(), accels, stamp_ns)
        yaw = self.features.last_yaw
        if not self.window:
            # WHY: Viser fills a fresh 64-frame window with its first post-reset sample;
            # the real samples then replace that padding without changing the reference.
            self.window.extend([sample] * (WINDOW - 1))
            self.yaws.extend([yaw] * (WINDOW - 1))
        self.window.append(sample)
        self.yaws.append(yaw)
        self.last_sample_ns = stamp_ns

    # ---- output --------------------------------------------------------------------------
    def infer(self):
        """-> torch (24,3,3) SMPL local rotations (Y-up), root global."""
        if self.action is None or not self.window:
            return torch.eye(3).repeat(24, 1, 1)
        index = ACTIONS.index(self.action)
        if len(self.window) < WINDOW:
            pose = self.templates[index]
        else:
            windows = torch.from_numpy(np.stack(self.window)[None])
            with torch.no_grad():
                pose = self.model(windows, torch.tensor([self.rate], dtype=torch.float32),
                                  torch.tensor([index])).numpy()[0].astype(np.float64)
            if self.filter is None:
                self.filter = RotationFilter(self.taus[self.action])
            pose = self.filter.step(pose.astype(np.float32), self.last_sample_ns).astype(np.float64)
        local = np.repeat(np.eye(3)[None], 24, axis=0)
        if self.root is not None:
            chain = np.eye(3)
            for joint in ROOT_ANCHOR_CHAIN:
                chain = chain @ _z_to_y(pose[POSE_SLOTS.index(joint)])
            local[0] = self.root @ chain.T      # pelvis such that the anchored segment = waist orientation
        else:                            # no runtime orientation (unit tests): model root with waist heading
            yaw = self.yaws[-1]
            heading = np.array([[np.cos(yaw), -np.sin(yaw), 0.], [np.sin(yaw), np.cos(yaw), 0.], [0., 0., 1.]])
            local[0] = _z_to_y(heading @ pose[0])
        for i, joint in enumerate(POSE_SLOTS[1:], start=1):
            local[joint] = _z_to_y(pose[i])
        return torch.from_numpy(local.astype(np.float32))
