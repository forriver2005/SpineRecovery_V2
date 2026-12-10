"""Keep the supine back close to the floor without altering limb angles.

Posterior surface patches on the pelvis and spine1-3 jointly choose a small
sagittal trunk correction. The lowest posterior point then defines the root
translation that grounds the back in world space. Hand and leg joint angles
remain exactly as predicted by the pose model.
"""
from __future__ import annotations

import math

import numpy as np

from production.arm_prior import PARENTS, _globals

GATE_SPINE_DEG = (20.0, 35.0)       # |pelvis->neck elevation| below 20 deg: lying, above 35: not
GATE_CHEST_UP = (0.45, 0.70)        # chest normal's up component
WEIGHT_RATE_PER_S = 4.0
TIME_CONSTANT_S = 0.08
MAX_RATE_DEG_PER_S = 240.0
MAX_BACK_PITCH_DEG = 8.0
BACK_PITCH_STEP_DEG = 0.5
BACK_PITCH_PENALTY_M = 0.0005
BACK_PATCH_PERCENTILE = 20.0
SUBSAMPLE = 3
REGIONS = {"back": (0, 3, 6, 9)}
UP = np.array([0.0, 1.0, 0.0])


def grounded_root_translation(root_translation, floor_diagnostics):
    """Place a supine back on world y=0 using the postprocessed back surface.

    Args:
        root_translation: Existing Unity-world root translation, if available.
        floor_diagnostics: Contact result containing its supine weight and back height.

    Returns:
        Root translation with the back gradually anchored to the world floor.
    """
    # WHY: Limb contact alone uses a back-relative floor. The broadcast root
    # otherwise stays at zero and puts the back about 15 cm below world y=0.
    root = (np.zeros(3, dtype=np.float32) if root_translation is None
            else np.asarray(root_translation, dtype=np.float32).reshape(3).copy())
    weight = float(np.clip(floor_diagnostics.get("weight", 0.0), 0.0, 1.0))
    back_y = floor_diagnostics.get("backFloorYM")
    if back_y is not None and weight > 0.0:
        root[1] += weight * (-float(back_y) - float(root[1]))
    return root


def _ramp(x, lo, hi):
    return float(np.clip((x - lo) / (hi - lo), 0.0, 1.0))


def _axis_rotation(axis, degrees):
    axis = axis / max(np.linalg.norm(axis), 1e-12)
    a = math.radians(degrees)
    k = np.array([[0, -axis[2], axis[1]], [axis[2], 0, -axis[0]], [-axis[1], axis[0], 0]])
    return np.eye(3) + math.sin(a) * k + (1 - math.cos(a)) * k @ k


def _template():
    from mobileposer.articulate.model import ParametricModel
    from production.paths import paths
    body = ParametricModel(str(paths.smpl_file))
    joints, vertices = body.get_zero_pose_joint_and_vertex()
    joints = joints.cpu().numpy().astype(np.float64)
    vertices = vertices.cpu().numpy().astype(np.float64)
    dominant = body._skinning_weights.cpu().numpy().argmax(1)
    return joints, vertices, dominant


class DeadBugFloorContact:
    def __init__(self) -> None:
        joints, vertices, dominant = _template()
        self.offsets = np.zeros_like(joints)
        for j in range(1, 24):
            self.offsets[j] = joints[j] - joints[PARENTS[j]]
        self.regions = {}
        for name, bones in REGIONS.items():
            index = np.flatnonzero(np.isin(dominant, bones))[::SUBSAMPLE]
            self.regions[name] = (dominant[index], vertices[index] - joints[dominant[index]])
        self.back_patches = {}
        for bone in REGIONS["back"]:
            index = np.flatnonzero(dominant == bone)
            # SMPL's negative template-z side is the posterior surface in the
            # zero pose.  A percentile patch is robust to one extreme vertex.
            cutoff = np.percentile(vertices[index, 2], BACK_PATCH_PERCENTILE)
            index = index[vertices[index, 2] <= cutoff][::SUBSAMPLE]
            self.back_patches[bone] = (dominant[index], vertices[index] - joints[dominant[index]])
        self.reset("init")

    def reset(self, reason: str) -> None:
        self.weight = 0.0
        self.back_pitch = 0.0
        self.reason = reason

    def _positions(self, g):
        p = np.zeros((24, 3))
        for j in range(1, 24):
            p[j] = p[PARENTS[j]] + g[PARENTS[j]] @ self.offsets[j]
        return p

    def _points(self, name, g, p):
        bones, local = self.regions[name]
        return np.einsum("nab,nb->na", g[bones], local) + p[bones]

    @staticmethod
    def _region_points(region, g, p):
        """Transform one rigidly skinned template region into pose space."""
        bones, local = region
        return np.einsum("nab,nb->na", g[bones], local) + p[bones]

    def _posterior_points(self, g, p):
        """Return posterior mesh points grouped by pelvis/spine bone."""
        return {bone: self._region_points(region, g, p)
                for bone, region in self.back_patches.items()}

    @staticmethod
    def _pitch_score(points_by_bone, pivot, axis, degrees):
        """Score how evenly the four posterior patches meet one plane."""
        rotation = _axis_rotation(axis, degrees)
        heights = []
        for points in points_by_bone.values():
            moved = pivot + (rotation @ (points - pivot).T).T
            heights.append(float(np.median(moved[:, 1])))
        # WHY: Penalizing large rotations avoids flattening noisy geometry by
        # visibly tilting the entire person when a small correction suffices.
        return float(np.ptp(heights) + BACK_PITCH_PENALTY_M * degrees * degrees)

    def _target_back_pitch(self, g, p, axis):
        """Find the bounded sagittal pitch that best aligns all back patches."""
        points = self._posterior_points(g, p)
        candidates = np.arange(-MAX_BACK_PITCH_DEG, MAX_BACK_PITCH_DEG + 0.25,
                               BACK_PITCH_STEP_DEG)
        return float(min(candidates, key=lambda value:
                         self._pitch_score(points, p[0], axis, float(value))))

    def apply(self, local: np.ndarray, dt: float):
        local = np.asarray(local, dtype=np.float64).copy()
        g = np.asarray(_globals(local))
        p = self._positions(g)
        spine = p[12] - p[0]
        spine_elev = math.degrees(math.asin(float(np.clip(spine[1] / max(np.linalg.norm(spine), 1e-9), -1, 1))))
        chest_up = float((g[9] @ np.array([0.0, 0.0, 1.0]))[1])
        goal = (1.0 - _ramp(abs(spine_elev), *GATE_SPINE_DEG)) * _ramp(chest_up, *GATE_CHEST_UP)
        step = WEIGHT_RATE_PER_S * dt
        self.weight += float(np.clip(goal - self.weight, -step, step))

        floor = float(self._points("back", g, p)[:, 1].min())
        axis = g[0] @ np.array([1.0, 0.0, 0.0])
        axis[1] = 0.0
        alpha = 1.0 - math.exp(-dt / TIME_CONSTANT_S)
        max_step = MAX_RATE_DEG_PER_S * dt
        target_pitch = 0.0
        if self.weight > 0.0 and np.linalg.norm(axis) > 1e-6:
            target_pitch = self._target_back_pitch(g, p, axis)
        pitch_change = alpha * (target_pitch * self.weight - self.back_pitch)
        self.back_pitch += float(np.clip(pitch_change, -max_step, max_step))
        if abs(self.back_pitch) > 1e-4:
            # Root pitch is sagittal only: it cannot introduce twist, and the
            # strict eight-degree cap prevents implausible body distortion.
            local[0] = _axis_rotation(axis, self.back_pitch) @ local[0]
            g = np.asarray(_globals(local))
            p = self._positions(g)

        posterior = self._posterior_points(g, p)
        patch_heights = {str(bone): float(np.median(points[:, 1]))
                         for bone, points in posterior.items()}
        lowest_patch = min(patch_heights.values())
        contact_gaps = {bone: round(100.0 * (height - lowest_patch), 2)
                        for bone, height in patch_heights.items()}
        # The translation anchor uses the actual lowest posterior point, not a
        # median, so no back vertex is pushed below the world floor.
        floor = float(self._points("back", g, p)[:, 1].min())
        diag = {"enabled": True, "weight": round(self.weight, 3), "spineElevationDeg": round(spine_elev, 1),
                "chestUp": round(chest_up, 2), "backFloorYM": floor,
                "backPitchDeg": round(self.back_pitch, 2), "backContactGapCm": contact_gaps}
        # WHY: Dead-bug floor correction must not invent limb or head angles.
        # Keep the measured hands and legs untouched; only the trunk pitch and
        # root translation establish the supine back contact prior.
        for name in ("leftLeg", "rightLeg", "head"):
            diag[name] = {"belowFloorCm": 0.0, "targetDeg": 0.0, "appliedDeg": 0.0,
                          "enabled": False}
        return local, diag
