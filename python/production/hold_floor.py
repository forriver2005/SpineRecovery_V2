"""Lock each exercise's world floor to its accepted stationary start hold."""
from __future__ import annotations

import numpy as np

from production.arm_prior import PARENTS, _globals
from production.paths import paths


# WHY: These are the surfaces known to touch the mat during each start pose.
# The contact solver for each exercise still decides how its limbs move later.
CONTACT_REGIONS = {
    "hipthrust": {"buttocks": ((0,), True), "back": ((3, 6, 9), True),
                  "head": ((15,), True), "leftFoot": ((10,), False), "rightFoot": ((11,), False)},
    "crunch": {"buttocks": ((0,), True), "back": ((3, 6, 9), True),
               "leftFoot": ((10,), False), "rightFoot": ((11,), False)},
    "deadbug": {"buttocks": ((0,), True), "back": ((3, 6, 9), True)},
    "sidebridge_left": {"thigh": ((1,), False), "shank": ((4, 7), False),
                        "hand": ((18, 20, 22), False)},
    "sidebridge_right": {"thigh": ((2,), False), "shank": ((5, 8), False),
                         "hand": ((19, 21, 23), False)},
    "lyingcat": {"leftPalm": ((20, 22), False), "rightPalm": ((21, 23), False),
                 "leftKnee": ((4, 7), False), "rightKnee": ((5, 8), False)},
}

# WHY: Raised bridge/crunch/side-bridge starts do not satisfy the listed floor
# contact prior, so only their resting starts can establish this fixed plane.
GROUND_START_POSES = {"hipthrust": ("supine",), "crunch": ("supine",),
                      "deadbug": ("tabletop", "supine"),
                      "sidebridge_left": ("side_rest",),
                      "sidebridge_right": ("side_rest",),
                      "lyingcat": ("quadruped",)}


class HoldFloor:
    """Estimate one model-local plane from the hold and never update it during motion."""

    def __init__(self) -> None:
        """Defer mesh loading until a held exercise actually needs a floor."""
        # WHY: Most model chains start before action calibration; loading an
        # extra SMPL body there delays the first live pose and browser tests.
        self.regions = None
        self.reset("init")

    def _load_skin(self) -> None:
        """Cache the same skin weights and neutral vertices as the live viewer."""
        if self.regions is not None:
            return
        from mobileposer.articulate.model import ParametricModel

        body = ParametricModel(str(paths.smpl_file))
        joints, vertices = body.get_zero_pose_joint_and_vertex()
        joints = joints.cpu().numpy().astype(np.float64)
        vertices = vertices.cpu().numpy().astype(np.float64)
        weights = body._skinning_weights.cpu().numpy().astype(np.float64)
        dominant = weights.argmax(axis=1)
        selected = np.flatnonzero(np.isin(dominant, tuple({bone for regions in CONTACT_REGIONS.values()
                                                            for bones, _ in regions.values() for bone in bones})))
        self.selected_vertices = selected
        self.weights = weights[selected]
        self.vertex_offsets = vertices[selected, None, :] - joints[None, :, :]
        self.dominant = dominant[selected]
        local_z = vertices[selected, 2] - joints[self.dominant, 2]
        self.regions = {}
        for action, contacts in CONTACT_REGIONS.items():
            self.regions[action] = {}
            for name, (bones, posterior) in contacts.items():
                mask = np.isin(self.dominant, bones)
                if posterior:
                    # WHY: Supine back contact is the posterior skin, not the
                    # anterior chest or abdomen of the same SMPL bone.
                    for bone in bones:
                        bone_mask = self.dominant == bone
                        mask &= (~bone_mask | (local_z <= np.percentile(local_z[bone_mask], 20)))
                if not np.any(mask):
                    raise ValueError(f"no skin vertices for {action}/{name}")
                self.regions[action][name] = mask
        self.offsets = np.zeros_like(joints)
        for joint in range(1, 24):
            self.offsets[joint] = joints[joint] - joints[PARENTS[joint]]

    def reset(self, reason: str) -> None:
        """Discard the fixed plane when a new exercise or calibration begins."""
        self.action = None
        self.reference_y = None
        self.world_reference_y = None
        self.contact_reference_y = {}
        self.bridge_root_xz = None
        self.bridge_shoulder_targets = None
        self.reason = reason
        self.rebase_pending = False
        self.sidebridge_weight = 0.0

    def _vertex_heights(self, local: np.ndarray, selected=None) -> np.ndarray:
        """Skin selected contact vertices and return their model-local heights."""
        globals_ = np.asarray(_globals(local), dtype=np.float64)
        positions = np.zeros((24, 3), dtype=np.float64)
        for joint in range(1, 24):
            positions[joint] = (positions[PARENTS[joint]]
                                + globals_[PARENTS[joint]] @ self.offsets[joint])
        # WHY: The shipped SMPL renderer uses linear blend skinning without a
        # pose blendshape, so this is the contact skin actually drawn on screen.
        offsets = self.vertex_offsets if selected is None else self.vertex_offsets[selected]
        weights = self.weights if selected is None else self.weights[selected]
        local_y = np.einsum("bj,vbj->vb", globals_[:, 1, :], offsets)
        return np.sum(weights * (local_y + positions[None, :, 1]), axis=1)

    def joint_positions(self, local: np.ndarray) -> np.ndarray:
        """Calculate SMPL joint positions relative to the moving pelvis origin."""
        self._load_skin()
        globals_ = _globals(np.asarray(local, dtype=np.float64))
        positions = np.zeros((24, 3), dtype=np.float64)
        for joint in range(1, 24):
            parent = PARENTS[joint]
            positions[joint] = positions[parent] + globals_[parent] @ self.offsets[joint]
        return positions

    def contact_heights(self, action: str, local: np.ndarray) -> dict[str, float]:
        """Measure the prescribed contact patches in one model output."""
        self._load_skin()
        heights = self._vertex_heights(np.asarray(local, dtype=np.float64))
        return {name: float(np.min(heights[mask]))
                for name, mask in self.regions[action].items()}

    def calibrate(self, action: str, hold_outputs, hold_roots=None) -> None:
        """Lock a robust contact plane from accepted four-second hold outputs."""
        self.reset("new hold")
        if action not in CONTACT_REGIONS or hold_outputs is None:
            return
        poses = np.asarray(list(hold_outputs), dtype=np.float64)
        if poses.size == 0:
            return
        if poses.ndim != 4 or poses.shape[1:] != (24, 3, 3):
            raise ValueError("hold outputs must have shape (frames, 24, 3, 3)")
        # WHY: The accepted hold may contain hundreds of nearly identical
        # predictions; bounded uniform sampling keeps phone calibration quick.
        indices = np.unique(np.linspace(0, len(poses) - 1, min(len(poses), 80), dtype=int))
        samples = [self.contact_heights(action, poses[index]) for index in indices]
        roots = (np.zeros(len(poses), dtype=np.float64) if hold_roots is None
                 else np.asarray(list(hold_roots), dtype=np.float64).reshape(-1, 3)[:, 1])
        if len(roots) != len(poses):
            raise ValueError("hold roots and poses must have the same frame count")
        self.contact_reference_y = {name: float(np.median([sample[name] for sample in samples]))
                                    for name in CONTACT_REGIONS[action]}
        self.reference_y = float(np.median([np.median(list(sample.values())) for sample in samples]))
        # WHY: Model roots may move while the user holds still. Capture the
        # contact plane in the same world coordinates sent to the viewer.
        self.world_reference_y = float(np.median([
            np.median(list(sample.values())) + roots[index]
            for sample, index in zip(samples, indices)]))
        if action == "hipthrust" and hold_roots is not None:
            # WHY: The held support origin is stable; the first movement prediction is not.
            self.bridge_root_xz = np.median(np.asarray(list(hold_roots), dtype=np.float64)
                                            [indices][:, [0, 2]], axis=0).astype(np.float32)
        if action == "hipthrust":
            # WHY: Pin the shoulder joints themselves; fixing one posterior
            # vertex still lets the shoulder girdle lift several centimetres.
            self.bridge_shoulder_targets = np.median([
                self.joint_positions(poses[index])[[16, 17], 1]
                - self.bridge_shoulder_height(poses[index]) for index in indices], axis=0)
        self.action = action
        self.rebase_pending = True

    def arm_first_frame(self, action: str) -> None:
        """Arm floor grounding from the first valid post-rebase frame (e.g. replay without hold_outputs)."""
        self.reset("armed first frame")
        if action in CONTACT_REGIONS:
            self.action = action
            self.rebase_pending = True

    def use_reference(self, action: str, reference_y: float | None,
                      world_reference_y: float | None = None) -> None:
        """Share the primary model's physical floor with a comparison model."""
        self.reset("shared hold")
        if action in CONTACT_REGIONS and reference_y is not None:
            self.action = action
            self.reference_y = float(reference_y)
            self.world_reference_y = (float(world_reference_y) if world_reference_y is not None
                                      else float(reference_y))
            self.rebase_pending = True

    def grounded_root(self, root_translation, local=None) -> np.ndarray:
        """Apply the fixed hold-to-world offset without changing later motion."""
        root = (np.zeros(3, dtype=np.float32) if root_translation is None
                else np.asarray(root_translation, dtype=np.float32).reshape(3).copy())
        # Rebuilding the model resets its support origin. Establish the offset
        # in that new frame once, then retain all subsequent action motion.
        if (self.rebase_pending and local is not None and self.action in CONTACT_REGIONS
                and not np.allclose(local, np.eye(3)[None], atol=1e-5)):
            heights = self.contact_heights(self.action, np.asarray(local))
            plane = min(heights.values()) if self.action == "crunch" else float(np.median(list(heights.values())))
            self.world_reference_y = float(plane) + float(root[1])
            self.rebase_pending = False
        if self.world_reference_y is not None:
            root[1] -= self.world_reference_y
        if (self.action in ("sidebridge_left", "sidebridge_right") and local is not None
                and self.contact_reference_y):
            from production.sidebridge_contact import ground_sidebridge
            return ground_sidebridge(root, local, self.action, self, self.sidebridge_weight)
        return root

    def bridge_shoulder_height(self, local: np.ndarray) -> float:
        """Measure the posterior shoulder-blade skin in a rendered bridge pose."""
        # WHY: The lower back and buttocks rise during a bridge; neither is a fixed ground contact.
        self._load_skin()
        shoulders = self.regions["hipthrust"]["back"] & (self.dominant == 9)
        return float(np.min(self._vertex_heights(np.asarray(local, dtype=np.float64), shoulders)))

    def fit_bridge_back(self, local: np.ndarray) -> np.ndarray:
        """Keep a resting pelvis from sinking below the planted shoulder blades."""
        self._load_skin()
        corrected = np.asarray(local, dtype=np.float64).copy()
        buttocks = self.regions["hipthrust"]["buttocks"]
        shoulders = self.regions["hipthrust"]["back"] & (self.dominant == 9)
        selected = buttocks | shoulders

        def gap(angle: float) -> float:
            """Measure buttocks minus shoulder height after rotating the unsensed lumbar spine."""
            c, s = np.cos(angle), np.sin(angle)
            trial = corrected.copy()
            trial[3] = corrected[3] @ np.array([[1.0, 0.0, 0.0],
                                                [0.0, c, -s], [0.0, s, c]])
            heights = self._vertex_heights(trial, selected)
            return float(np.min(heights[buttocks[selected]])
                         - np.min(heights[shoulders[selected]]))

        # WHY: A raised pelvis is the exercise; only a pelvis below the mat
        # contradicts the supine hold and needs its unsensed trunk corrected.
        initial = gap(0.0)
        if initial >= -0.005:
            return corrected
        slope = (gap(0.12) - initial) / 0.12
        if abs(slope) < 0.02:
            return corrected
        angle = float(np.clip(-initial / slope, -0.45, 0.45))
        c, s = np.cos(angle), np.sin(angle)
        corrected[3] = corrected[3] @ np.array([[1.0, 0.0, 0.0],
                                                [0.0, c, -s], [0.0, s, c]])
        return corrected

    def fit_bridge_shoulders(self, local: np.ndarray) -> np.ndarray:
        """Hold both shoulder joints at their accepted supine world heights."""
        corrected = np.asarray(local, dtype=np.float64).copy()
        if self.bridge_shoulder_targets is None:
            return corrected
        root_y = -self.bridge_shoulder_height(corrected)
        up = np.array([0.0, 1.0, 0.0])
        for target_y, collar, shoulder in zip(self.bridge_shoulder_targets, (13, 14), (16, 17)):
            # WHY: The collar is not sensed; counter-rotate its child to retain
            # the existing upper-arm orientation while moving its shoulder joint.
            globals_ = _globals(corrected)
            current_y = self.joint_positions(corrected)[shoulder, 1] + root_y
            offset = self.offsets[shoulder]
            local_up = globals_[collar].T @ up
            axis = np.cross(offset, local_up)
            length = float(np.linalg.norm(axis))
            if length < 1e-6:
                continue
            axis /= length
            along = float(offset @ local_up)
            desired = float(np.clip(along + target_y - current_y,
                                    -np.linalg.norm(offset), np.linalg.norm(offset)))
            angle = float(np.clip(np.arcsin(desired / np.linalg.norm(offset))
                                  - np.arctan2(along, length), -0.85, 0.85))
            c, s = np.cos(angle), np.sin(angle)
            turn = c * np.eye(3) + s * np.array([[0.0, -axis[2], axis[1]],
                                                 [axis[2], 0.0, -axis[0]],
                                                 [-axis[1], axis[0], 0.0]]) + (1.0 - c) * np.outer(axis, axis)
            corrected[collar] = corrected[collar] @ turn
            corrected[shoulder] = turn.T @ corrected[shoulder]
        return corrected

    def fit_bridge_head(self, local: np.ndarray) -> np.ndarray:
        """Place the unsensed back of the head on the same plane as the shoulder blades."""
        # WHY: Root translation cannot correct head contact independently of the planted shoulders.
        corrected = np.asarray(local, dtype=np.float64).copy()
        shoulder_y = self.bridge_shoulder_height(corrected)
        head_vertices = self.regions["hipthrust"]["head"]

        def error(angle: float) -> float:
            """Measure posterior head contact after a neck hinge with head orientation preserved."""
            c, s = np.cos(angle), np.sin(angle)
            turn = np.array([[1.0, 0.0, 0.0], [0.0, c, -s], [0.0, s, c]])
            trial = corrected.copy()
            trial[12] = corrected[12] @ turn
            trial[15] = turn.T @ corrected[15]
            # WHY: Only head skin moves in this neck solve; recomputing the entire
            # body several times per frame consumes the mobile inference budget.
            return float(np.min(self._vertex_heights(trial, head_vertices))) - shoulder_y

        # WHY: A short local slope estimate avoids depending on network neck bias or a new head sensor.
        current = error(0.0)
        slope = (error(0.15) - error(-0.15)) / 0.30
        if abs(slope) < 0.01:
            return corrected
        angle = float(np.clip(-current / slope, -0.70, 0.70))
        for _ in range(2):
            residual = error(angle)
            if abs(residual) <= 0.003:
                break
            angle = float(np.clip(angle - residual / slope, -0.70, 0.70))
        c, s = np.cos(angle), np.sin(angle)
        turn = np.array([[1.0, 0.0, 0.0], [0.0, c, -s], [0.0, s, c]])
        corrected[12] = corrected[12] @ turn
        corrected[15] = turn.T @ corrected[15]
        return corrected

    def grounded_bridge_root(self, root_translation, local: np.ndarray) -> np.ndarray:
        """Keep shoulder skin and planted feet fixed in the bridge world frame."""
        # WHY: Translating the mean of moving ankles and shoulders bounces the entire model.
        root = (np.zeros(3, dtype=np.float32) if root_translation is None
                else np.asarray(root_translation, dtype=np.float32).reshape(3).copy())
        if self.bridge_root_xz is None:
            self.bridge_root_xz = root[[0, 2]].copy()
        root[[0, 2]] = self.bridge_root_xz
        root[1] = -self.bridge_shoulder_height(local)
        return root

    def diagnostics(self) -> dict:
        """Expose whether a real hold has fixed the current world plane."""
        return {"action": self.action, "floorReferenceYM": self.reference_y,
                "worldFloorReferenceYM": self.world_reference_y,
                "holdContactsYM": self.contact_reference_y.copy()}
