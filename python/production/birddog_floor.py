"""Derive a fixed bird-dog floor from the accepted four-point hold."""
from __future__ import annotations

import numpy as np

from production.arm_prior import PARENTS, _globals
from production.birddog_contact import (ARMS, ARM_SUPPORT_RAMP, ARM_WEIGHT_RATE_PER_S,
                                        TRUNK_GATE_RAMP, BirdDogContact, DOWN, _elevation)
from production.arm_prior import _rotation_between
from production.bridge_contact import _ramp
from production.paths import paths

# WHY: These are joint-to-rendered-surface clearances from the local SMPL
# mesh, including a small buffer for blended skin around fingers and toes.
HAND_CONTACT_M = 0.055
KNEE_CONTACT_M = 0.06
ANKLE_CLEARANCE_M = 0.04
FOOT_CLEARANCE_M = 0.095
HAND_CLEARANCE_M = 0.08
THIGH_BEARING_RAMP_M = (0.06, 0.18)
THIGH_BEARING_RATE_DEG_PER_S = 240.0
# A raised knee is identified from the network's left/right knee separation,
# not a shank-angle or acceleration lift/landing classifier.
KNEE_RELEASE_RAMP_M = (0.05, 0.12)
# Bound the one-time root-height calibration if the model predicts an implausible shoulder.
MAX_ROOT_DROP_M = 0.20
SUPPORTS = (("leftPalm", 20, HAND_CONTACT_M),
            ("rightPalm", 21, HAND_CONTACT_M),
            ("leftKnee", 4, KNEE_CONTACT_M),
            ("rightKnee", 5, KNEE_CONTACT_M))
MESH_CONTACT_BONES = (4, 5, 7, 8, 10, 11, 20, 21, 22, 23)


def grounded_root_translation(root_translation, floor_diagnostics):
    """Place the hold-derived support plane at world zero without later descent."""
    # WHY: Both the support plane and the arm-reach allowance are measured
    # during the accepted hold; later frames must not move the body toward it.
    root = (np.zeros(3, dtype=np.float32) if root_translation is None
            else np.asarray(root_translation, dtype=np.float32).reshape(3).copy())
    floor_y = floor_diagnostics.get("floorReferenceYM")
    if floor_y is not None:
        root[1] = -float(floor_y) - float(floor_diagnostics.get("rootDropM", 0.0))
    return root


class BirdDogFloor:
    """Fit held supports and keep distal limbs above the accepted floor."""

    def __init__(self) -> None:
        """Load the same SMPL joints and skin used by the rendered pose."""
        from mobileposer.articulate.model import ParametricModel

        body = ParametricModel(str(paths.smpl_file))
        joints, vertices = body.get_zero_pose_joint_and_vertex()
        joints = joints.cpu().numpy().astype(np.float64)
        vertices = vertices.cpu().numpy().astype(np.float64)
        self.offsets = np.zeros_like(joints)
        for joint in range(1, 24):
            self.offsets[joint] = joints[joint] - joints[PARENTS[joint]]
        # WHY: The viewer skins this neutral SMPL mesh. Retaining only its
        # hand and leg vertices makes exact per-frame floor checks affordable.
        weights = body._skinning_weights.cpu().numpy().astype(np.float64)
        dominant = weights.argmax(axis=1)
        selected = np.flatnonzero(np.isin(dominant, MESH_CONTACT_BONES))
        self.mesh_weights = weights[selected]
        self.mesh_offsets = vertices[selected, None, :] - joints[None, :, :]
        self.mesh_region = dominant[selected]
        self.hands = BirdDogContact()
        self.reset("init")

    def reset(self, reason: str) -> None:
        """Clear the accepted-start-pose marker after an action reset."""
        self.quadruped_start_pending = False
        self.quadruped_start_calibrated = False
        self.floor_reference_y = None
        self.knee_hold_y = None
        self.root_drop_m = 0.0
        self.thigh_horizontal = {}
        self.hands.reset(reason)
        self.reason = reason

    def calibrate_quadruped_start_pose(self, hold_outputs=None) -> None:
        """Fit the floor and forearm reference from the accepted stationary hold."""
        # WHY: A single post-hold frame cannot establish a stable floor or arm
        # direction; use the model outputs gathered across the entire hold.
        self.quadruped_start_pending = True
        self.quadruped_start_calibrated = True
        self.hands.calibrate_quadruped_start_pose()
        if hold_outputs is None:
            return
        poses = np.asarray(list(hold_outputs), dtype=np.float64)
        if poses.size == 0:
            return
        globals_by_frame = [_globals(pose) for pose in poses]
        for thigh, shank in ((1, 4), (2, 5)):
            # WHY: A nearly vertical model thigh has an unstable horizontal
            # bearing; the accepted hold supplies its initial direction.
            vector = np.mean([globals_[thigh] @ self.offsets[shank]
                              for globals_ in globals_by_frame], axis=0)
            vector[1] = 0.0
            length = float(np.linalg.norm(vector))
            if length > 1e-6:
                self.thigh_horizontal[thigh] = vector / length
        for side, _upper, forearm, wrist in ARMS:
            vectors = np.asarray([globals_[forearm] @ self.offsets[wrist]
                                  for globals_ in globals_by_frame])
            direction = vectors.mean(axis=0)
            self.hands.forearm_calibration_rotation[side] = _rotation_between(direction, DOWN)
            self.hands.arm_base[side] = float(np.median([_elevation(vector)
                                                          for vector in vectors]))
            self.hands.arm_weights[side] = 1.0
        floor_samples = []
        corrected_holds = []
        for held in poses:
            corrected = held.copy()
            self.hands._apply_calibrated_forearms(corrected)
            self.hands._straighten_arms(corrected)
            self.hands._flatten_hands(corrected)
            corrected_holds.append(corrected)
            positions = self._positions(_globals(corrected))
            # WHY: The stationary quadruped hold says all four supports touch
            # one floor, although the five-IMU model can predict non-coplanar
            # contacts. The robust centre of all four heights defines that floor.
            floor_samples.append(float(np.median([
                positions[20, 1] - HAND_CONTACT_M,
                positions[21, 1] - HAND_CONTACT_M,
                positions[4, 1] - KNEE_CONTACT_M,
                positions[5, 1] - KNEE_CONTACT_M,
            ])))
        self.floor_reference_y = float(np.median(floor_samples))
        reach_deficits = []
        for corrected in corrected_holds:
            globals_ = _globals(corrected)
            positions = self._positions(globals_)
            for _side, upper, forearm, wrist in ARMS:
                upper_length = float(np.linalg.norm(self.offsets[forearm]))
                forearm_y = float((globals_[forearm] @ self.offsets[wrist])[1])
                lowest_surface = float(positions[upper, 1] - upper_length
                                       + forearm_y - HAND_CONTACT_M)
                reach_deficits.append(lowest_surface - self.floor_reference_y)
        # WHY: Fix the allowance once from held shoulders. Frame-by-frame
        # accumulation made the body visibly sink after calibration.
        self.root_drop_m = min(MAX_ROOT_DROP_M, max(0.0, float(np.percentile(
            reach_deficits, 95))))
        self.knee_hold_y = np.median(
            np.asarray([self._positions(globals_)[[4, 5], 1]
                        for globals_ in globals_by_frame]), axis=0)

    def _positions(self, globals_):
        """Compute SMPL joint positions from unmodified local rotations."""
        positions = np.zeros((24, 3), dtype=np.float64)
        for joint in range(1, 24):
            parent = PARENTS[joint]
            positions[joint] = positions[parent] + globals_[parent] @ self.offsets[joint]
        return positions

    def _mesh_surface_heights(self, pose):
        """Find the rendered hand and leg skin minima in model-local metres."""
        globals_ = np.asarray(_globals(pose))
        positions = self._positions(globals_)
        # WHY: The shipped SMPL viewer uses linear blend skinning without a
        # pose blendshape, so these weighted transforms match its mesh exactly.
        local_y = np.einsum("bj,vbj->vb", globals_[:, 1, :], self.mesh_offsets)
        heights = np.sum(self.mesh_weights * (local_y + positions[None, :, 1]), axis=1)
        return {joint: float(np.min(heights[self.mesh_region == joint]))
                for joint in MESH_CONTACT_BONES}

    def _aim_bone_height(self, pose, joint, child, target_y, trailing_y=0.0,
                         horizontal_hint=None):
        """Aim an unsensed bone at a target joint height, retaining the child's global rotation."""
        # 1. Find the current support geometry and the reachable vertical interval.
        globals_ = _globals(pose)
        positions = self._positions(globals_)
        bone = globals_[joint] @ self.offsets[child]
        length = float(np.linalg.norm(bone))
        if length < 1e-6:
            return
        wanted_y = float(np.clip(target_y - positions[joint, 1] - trailing_y,
                                 -length, length))
        horizontal = (bone.copy() if horizontal_hint is None else
                      np.asarray(horizontal_hint, dtype=np.float64).copy())
        horizontal[1] = 0.0
        if np.linalg.norm(horizontal) < 1e-6:
            horizontal = globals_[joint] @ np.array([1.0, 0.0, 0.0])
            horizontal[1] = 0.0
        horizontal /= max(float(np.linalg.norm(horizontal)), 1e-9)
        wanted = horizontal * np.sqrt(max(0.0, length * length - wanted_y * wanted_y))
        wanted[1] = wanted_y

        # 2. Rotate only the unobserved upper arm or thigh; preserve the sensed
        # forearm or shank's world orientation across the parent swing.
        child_global = globals_[child].copy()
        next_global = _rotation_between(bone, wanted) @ globals_[joint]
        pose[joint] = globals_[PARENTS[joint]].T @ next_global
        pose[child] = next_global.T @ child_global

    def _stable_thigh_horizontal(self, pose, thigh, shank, dt):
        """Follow reliable thigh bearing without amplifying near-vertical noise."""
        bone = _globals(pose)[thigh] @ self.offsets[shank]
        horizontal = bone.copy()
        horizontal[1] = 0.0
        length = float(np.linalg.norm(horizontal))
        previous = self.thigh_horizontal.get(thigh)
        if previous is None:
            if length < 1e-6:
                return None
            previous = horizontal / length
        if length < 1e-6:
            return previous
        current = horizontal / length
        # WHY: When the thigh is close to vertical, a small network error can
        # reverse its bearing. Use the held direction until the horizontal
        # component becomes reliable, then follow at a bounded angular rate.
        confidence = _ramp(length, *THIGH_BEARING_RAMP_M)
        angle = np.arctan2(previous[0] * current[2] - previous[2] * current[0],
                           previous[0] * current[0] + previous[2] * current[2])
        max_step = np.deg2rad(THIGH_BEARING_RATE_DEG_PER_S * max(dt, 0.0))
        step = float(np.clip(confidence * angle, -max_step, max_step))
        cosine, sine = np.cos(step), np.sin(step)
        result = np.array([cosine * previous[0] - sine * previous[2], 0.0,
                           sine * previous[0] + cosine * previous[2]])
        self.thigh_horizontal[thigh] = result
        return result

    def _fit_supports(self, pose, raw_positions, dt):
        """Fit support limbs to the hold-derived floor without moving the root."""
        if self.floor_reference_y is None or self.knee_hold_y is None:
            return {"left": 0.0, "right": 0.0}
        floor = self.floor_reference_y + self.root_drop_m

        # 1. Fit planted hands to the accepted plane, with collision-only
        # correction for a lifted hand that the network places below it.
        for side, upper, forearm, wrist in ARMS:
            globals_ = _globals(pose)
            positions = self._positions(globals_)
            surface = float(positions[wrist, 1] - HAND_CONTACT_M)
            weight = self.hands.arm_weights[side]
            target_surface = floor if surface < floor else surface + weight * (floor - surface)
            if abs(target_surface - surface) < 1e-6:
                continue
            trailing_y = float((globals_[forearm] @ self.offsets[wrist])[1])
            self._aim_bone_height(pose, upper, forearm,
                                  target_surface + HAND_CONTACT_M, trailing_y)

        # 2. Distinguish the lifted knee by its model-predicted height above
        # the other knee relative to the four-second hold. A common body shift
        # cancels out, and no shank-angle/acceleration event is inferred.
        changes = raw_positions[[4, 5], 1] - self.knee_hold_y
        relative_rise = changes - min(changes)
        weights = {side: 1.0 - _ramp(float(relative_rise[index]), *KNEE_RELEASE_RAMP_M)
                   for index, side in enumerate(("left", "right"))}
        for index, (side, thigh, shank) in enumerate((("left", 1, 4), ("right", 2, 5))):
            horizontal = self._stable_thigh_horizontal(pose, thigh, shank, dt)
            globals_ = _globals(pose)
            positions = self._positions(globals_)
            surface = float(positions[shank, 1] - KNEE_CONTACT_M)
            target_surface = (floor if surface < floor else
                              surface + weights[side] * (floor - surface))
            if abs(target_surface - surface) >= 1e-6:
                self._aim_bone_height(pose, thigh, shank,
                                      target_surface + KNEE_CONTACT_M,
                                      horizontal_hint=horizontal)
        return weights

    def _prevent_distal_penetration(self, pose):
        """Keep hands, ankles and foot ends above the accepted support plane."""
        if self.floor_reference_y is None:
            return
        floor = self.floor_reference_y + self.root_drop_m
        # WHY: A knee on the floor does not imply its shank or foot is above
        # it. These rotations happen only for penetration, not for contact.
        for knee, ankle, foot in ((4, 7, 10), (5, 8, 11)):
            positions = self._positions(_globals(pose))
            if positions[ankle, 1] < floor + ANKLE_CLEARANCE_M:
                self._aim_bone_height(pose, knee, ankle,
                                      floor + ANKLE_CLEARANCE_M)
            positions = self._positions(_globals(pose))
            if positions[foot, 1] < floor + FOOT_CLEARANCE_M:
                self._aim_bone_height(pose, ankle, foot,
                                      floor + FOOT_CLEARANCE_M)
        for wrist, hand in ((20, 22), (21, 23)):
            positions = self._positions(_globals(pose))
            if positions[hand, 1] < floor + HAND_CLEARANCE_M:
                self._aim_bone_height(pose, wrist, hand,
                                      floor + HAND_CLEARANCE_M)

    def _prevent_mesh_penetration(self, pose):
        """Resolve remaining skin penetration without changing the fixed floor."""
        if self.floor_reference_y is None:
            return {}
        floor = self.floor_reference_y + self.root_drop_m
        # WHY: Joint clearances alone miss blended ankle and finger skin. A
        # small number of local passes closes the residual on the actual mesh.
        for _ in range(4):
            surface = self._mesh_surface_heights(pose)
            if min(surface.values()) >= floor - 1e-5:
                break
            for thigh, knee in ((1, 4), (2, 5)):
                deficit = floor - surface[knee]
                if deficit > 1e-5:
                    positions = self._positions(_globals(pose))
                    self._aim_bone_height(
                        pose, thigh, knee, positions[knee, 1] + deficit,
                        horizontal_hint=self.thigh_horizontal.get(thigh))
            for upper, forearm, wrist in ((16, 18, 20), (17, 19, 21)):
                deficit = floor - surface[wrist]
                if deficit > 1e-5:
                    globals_ = _globals(pose)
                    positions = self._positions(globals_)
                    trailing_y = float((globals_[forearm] @ self.offsets[wrist])[1])
                    self._aim_bone_height(pose, upper, forearm,
                                          positions[wrist, 1] + deficit, trailing_y)
            for knee, ankle in ((4, 7), (5, 8)):
                deficit = floor - surface[ankle]
                if deficit > 1e-5:
                    positions = self._positions(_globals(pose))
                    self._aim_bone_height(pose, knee, ankle,
                                          positions[ankle, 1] + deficit)
            for ankle, foot in ((7, 10), (8, 11)):
                deficit = floor - surface[foot]
                if deficit > 1e-5:
                    positions = self._positions(_globals(pose))
                    self._aim_bone_height(pose, ankle, foot,
                                          positions[foot, 1] + deficit)
            for wrist, hand in ((20, 22), (21, 23)):
                deficit = floor - surface[hand]
                if deficit > 1e-5:
                    positions = self._positions(_globals(pose))
                    self._aim_bone_height(pose, wrist, hand,
                                          positions[hand, 1] + deficit)
        return self._mesh_surface_heights(pose)

    def apply(self, local, dt):
        """Correct planted hands, fit support heights, and report fixed-floor errors."""
        pose = np.asarray(local, dtype=np.float64).copy()
        globals_ = _globals(pose)
        raw_positions = self._positions(globals_)
        trunk = _elevation(globals_[3] @ self.offsets[6])
        gate = 1.0 - _ramp(abs(trunk), *TRUNK_GATE_RAMP)
        captured = self.quadruped_start_pending
        if captured:
            # WHY: The accepted four-point hold defines the planted forearm
            # orientation even when an absolute angle gate would reject it.
            for side, _upper, forearm, wrist in ARMS:
                elevation = _elevation(globals_[forearm] @ self.offsets[wrist])
                if self.hands.arm_base[side] is None:
                    self.hands.arm_base[side] = elevation
                self.hands.arm_up[side] = False
                self.hands.arm_peak[side] = elevation
                self.hands.arm_steep_s[side] = 0.0
                self.hands.arm_weights[side] = 1.0
        else:
            for side, _upper, forearm, wrist in ARMS:
                elevation = _elevation(globals_[forearm] @ self.offsets[wrist])
                planted = self.hands._arm_planted(side, elevation, dt)
                angle_gate = (1.0 if self.quadruped_start_calibrated
                              else _ramp(-elevation, *ARM_SUPPORT_RAMP))
                target = gate * angle_gate * planted
                previous = self.hands.arm_weights[side]
                step = ARM_WEIGHT_RATE_PER_S * dt
                self.hands.arm_weights[side] = previous + float(
                    np.clip(target - previous, -step, step))
        # WHY: These legacy arm operations correct support forearms and upper
        # arms while preserving the thigh, pelvis, spine and measured forearm
        # globals except for the hold-derived forearm bias.
        self.hands._apply_calibrated_forearms(pose)
        self.hands._straighten_arms(pose)
        self.hands._flatten_hands(pose)
        knee_weights = self._fit_supports(pose, raw_positions, dt)
        self._prevent_distal_penetration(pose)
        mesh_surface = self._prevent_mesh_penetration(pose)
        positions = self._positions(_globals(pose))
        supports = {name: float(positions[joint, 1] - depth)
                    for name, joint, depth in SUPPORTS}
        clearance = {name: float(positions[joint, 1] - depth)
                     for name, joint, depth in (
                         ("leftAnkle", 7, ANKLE_CLEARANCE_M),
                         ("rightAnkle", 8, ANKLE_CLEARANCE_M),
                         ("leftFoot", 10, FOOT_CLEARANCE_M),
                         ("rightFoot", 11, FOOT_CLEARANCE_M),
                         ("leftHand", 22, HAND_CLEARANCE_M),
                         ("rightHand", 23, HAND_CLEARANCE_M))}
        self.quadruped_start_pending = False
        # WHY: Contact fitting may rotate a shank only to stop distal skin
        # penetration; it never moves the accepted world-floor reference.
        diagnostics = {"enabled": True, "mode": "calibrated-palm-knee-floor",
                       "floorYM": (min(supports.values()) if self.floor_reference_y is None
                                   else self.floor_reference_y + self.root_drop_m),
                       "floorReferenceYM": self.floor_reference_y,
                       "rootDropM": round(self.root_drop_m, 5),
                       "contactTargetYM": (None if self.floor_reference_y is None else
                                           self.floor_reference_y + self.root_drop_m),
                       "supportSurfaceYM": supports,
                       "clearanceSurfaceYM": clearance,
                       "meshSurfaceYM": {str(joint): round(y, 5)
                                         for joint, y in mesh_surface.items()},
                       "handWeights": {side: round(weight, 3)
                                       for side, weight in self.hands.arm_weights.items()},
                       "kneeWeights": {side: round(weight, 3)
                                       for side, weight in knee_weights.items()},
                       "quadrupedStartPoseCalibrated": self.quadruped_start_calibrated,
                       "quadrupedStartPoseCaptured": captured}
        return pose, diagnostics
