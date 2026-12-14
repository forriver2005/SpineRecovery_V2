"""Derive a fixed bird-dog floor from the accepted four-point hold."""
from __future__ import annotations

import numpy as np

from production.arm_prior import PARENTS, _globals
from production.birddog_contact import (ARMS, ARM_SUPPORT_RAMP, ARM_WEIGHT_RATE_PER_S,
                                        TRUNK_GATE_RAMP, BirdDogContact, DOWN, _elevation)
from production.arm_prior import _rotation_between
from production.bridge_contact import _ramp
from production.paths import paths
from production.birddog_support import KneeSupportEvidence
from production.birddog_transitions import BirdDogTransitions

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
KNEE_RELEASE_RAMP_M = (0.03, 0.08)
TRUNK_JOINTS = (0, 3, 6, 9)
TRUNK_HOLD_PULL = 0.25
TRUNK_SMOOTH_TAU_S = 0.12
PLANTED_SHANK_HOLD = 0.85
PIN_ENGAGE_RATE_PER_S = 6.0
PIN_RELEASE_RATE_PER_S = 8.0
# Bound the one-time root-height calibration if the model predicts an implausible shoulder.
MAX_ROOT_DROP_M = 0.20
SUPPORTS = (("leftPalm", 20, HAND_CONTACT_M),
            ("rightPalm", 21, HAND_CONTACT_M),
            ("leftKnee", 4, KNEE_CONTACT_M),
            ("rightKnee", 5, KNEE_CONTACT_M))
MESH_CONTACT_BONES = (4, 5, 7, 8, 10, 11, 20, 21, 22, 23)
# Confidence hysteresis gates each independent support interval. Landing captures
# a new world point; the accepted hold only supplies the initial contacts.
ANCHOR_WEIGHT_RAMP = (0.5, 1.0)
ANCHOR_JOINTS = (20, 21, 4, 5)       # left palm, right palm, left knee, right knee


def grounded_root_translation(root_translation, floor_diagnostics):
    """Place the hold-derived support plane at world zero without later descent."""
    # WHY: Both the support plane and the arm-reach allowance are measured
    # during the accepted hold; later frames must not move the body toward it.
    root = (np.zeros(3, dtype=np.float32) if root_translation is None
            else np.asarray(root_translation, dtype=np.float32).reshape(3).copy())
    if floor_diagnostics.get("pelvisPositionLocked"):
        # Once accepted, model root predictions must not add translation on
        # top of the fixed bird-dog registration (including the realtime path).
        root[:] = 0.
    floor_y = floor_diagnostics.get("floorReferenceYM")
    if floor_y is not None:
        root[1] = -float(floor_y) - float(floor_diagnostics.get("rootDropM", 0.0))
    offset = floor_diagnostics.get("rootOffsetM")
    if offset is not None:
        # WHY: The support registration shifts the body so planted palms and
        # knees stay on their world anchors. It is solved in SMPL axes; the
        # transmitted root uses Unity axes (x mirrored).
        root[0] -= float(offset[0])
        root[1] += float(offset[1])
        root[2] += float(offset[2])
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
        self.anchors = None
        self.planted = {joint: False for joint in ANCHOR_JOINTS}
        self.pin_weights = {joint: 0.0 for joint in ANCHOR_JOINTS}
        self.previous_world_positions = None
        self.previous_output_globals = None
        self.previous_knee_y = None
        self.releasing_knees = set()
        self.registration_yaw = 0.0
        self.registration_offset = np.zeros(3, dtype=np.float64)
        self.registration_reference = np.zeros(3, dtype=np.float64)
        self.root_position_locked = False
        self.trunk_reference = None
        self.trunk_smoothed = None
        self.planted_shank_globals = {}
        self.knee_evidence = KneeSupportEvidence()
        self.output_transitions = BirdDogTransitions()
        self.hands.reset(reason)
        self.reason = reason

    def calibrate_quadruped_start_pose(self, hold_outputs=None) -> None:
        """Fit the floor and forearm reference from the accepted stationary hold."""
        # WHY: A single post-hold frame cannot establish a stable floor or arm
        # direction; use the model outputs gathered across the entire hold.
        self.quadruped_start_pending = True
        self.output_transitions = BirdDogTransitions()
        self.root_position_locked = False
        self.previous_output_globals = None
        self.registration_reference = np.zeros(3, dtype=np.float64)
        self.quadruped_start_calibrated = True
        # WHY: A new accepted hold defines new world contact points; they are
        # captured from the first corrected output after this hold.
        self.anchors = None
        self.planted = {joint: False for joint in ANCHOR_JOINTS}
        self.pin_weights = {joint: 0.0 for joint in ANCHOR_JOINTS}
        self.previous_world_positions = None
        self.previous_knee_y = None
        self.releasing_knees = set()
        self.registration_yaw = 0.0
        self.registration_offset = np.zeros(3, dtype=np.float64)
        self.trunk_reference = None
        self.trunk_smoothed = None
        self.planted_shank_globals = {}
        self.hands.calibrate_quadruped_start_pose()
        if hold_outputs is None:
            return
        poses = np.asarray(list(hold_outputs), dtype=np.float64)
        if poses.size == 0:
            return
        globals_by_frame = [_globals(pose) for pose in poses]
        self.knee_evidence.calibrate([self._positions(g) for g in globals_by_frame])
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
            # Use the lowest support surface of the accepted hold as the ground plane
            # so the body rests on y=0 without forcing knees and palms onto an artificial
            # common height that bends elbows or tilts thighs.
            floor_samples.append(float(min(
                positions[20, 1] - HAND_CONTACT_M,
                positions[21, 1] - HAND_CONTACT_M,
                positions[4, 1] - KNEE_CONTACT_M,
                positions[5, 1] - KNEE_CONTACT_M,
            )))
        self.floor_reference_y = float(np.median(floor_samples))
        self.root_drop_m = 0.0
        self.knee_hold_y = np.median(
            np.asarray([self._positions(globals_)[[4, 5], 1]
                        for globals_ in globals_by_frame]), axis=0)
        from scipy.spatial.transform import Rotation
        self.trunk_reference = {
            joint: Rotation.from_matrix(poses[:, joint]).mean().as_matrix()
            for joint in TRUNK_JOINTS
        }
        self.trunk_smoothed = {joint: rot.copy() for joint, rot in self.trunk_reference.items()}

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

    def _knee_weights(self, raw_positions):
        """Knee support weights from the network's left/right knee separation."""
        if self.floor_reference_y is None or self.knee_hold_y is None:
            return {"left": 0.0, "right": 0.0}
        # WHY: Distinguish the lifted knee by its model-predicted height above
        # the other knee relative to the four-second hold. A common body shift
        # cancels out, and no shank-angle/acceleration event is inferred.
        changes = raw_positions[[4, 5], 1] - self.knee_hold_y
        relative_rise = changes - min(changes)
        return {side: 1.0 - _ramp(float(relative_rise[index]), *KNEE_RELEASE_RAMP_M)
                for index, side in enumerate(("left", "right"))}

    def _anchor_strengths(self, knee_weights, gate):
        """Per-joint anchoring strength: zero for lifted limbs or off the four-point posture."""
        weights = {20: self.hands.arm_weights["left"], 21: self.hands.arm_weights["right"],
                   4: knee_weights["left"], 5: knee_weights["right"]}
        return {joint: gate * _ramp(float(weight), *ANCHOR_WEIGHT_RAMP)
                for joint, weight in weights.items()}

    def _fit_supports(self, pose, knee_weights, dt):
        """Fit support limbs to the hold-derived floor without moving the root."""
        if self.floor_reference_y is None or self.knee_hold_y is None:
            return knee_weights
        floor = self.floor_reference_y + self.root_drop_m - self.registration_offset[1]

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

        # 2. Fit knees by the separation-derived support weight.
        for side, thigh, shank in (("left", 1, 4), ("right", 2, 5)):
            if not self.planted[shank]:
                continue
            horizontal = self._stable_thigh_horizontal(pose, thigh, shank, dt)
            globals_ = _globals(pose)
            positions = self._positions(globals_)
            surface = float(positions[shank, 1] - KNEE_CONTACT_M)
            target_surface = (floor if surface < floor else
                              surface + knee_weights[side] * (floor - surface))
            if abs(target_surface - surface) >= 1e-6:
                self._aim_bone_height(pose, thigh, shank,
                                      target_surface + KNEE_CONTACT_M,
                                      horizontal_hint=horizontal)
        return knee_weights

    def _two_bone_reach(self, pose, upper, forearm, wrist, target):
        """Bend shoulder and elbow so the wrist reaches ``target``; the hand keeps its global.

        WHY: A planted palm is held by the mat, so its forearm may deviate from
        the network; a near-vertical upper arm alone cannot move the palm."""
        globals_ = _globals(pose)
        positions = self._positions(globals_)
        shoulder, elbow = positions[upper], positions[forearm]
        a = float(np.linalg.norm(self.offsets[forearm]))
        b = float(np.linalg.norm(self.offsets[wrist]))
        reach = target - shoulder
        distance = float(np.linalg.norm(reach))
        if distance < 1e-6:
            return
        axis = reach / distance
        distance = float(np.clip(distance, abs(a - b) + 1e-6, a + b - 1e-6))
        hip = 1 if upper == 16 else 2
        anatomical = positions[hip] - shoulder
        anatomical = anatomical - float(anatomical @ axis) * axis
        anat_norm = float(np.linalg.norm(anatomical))
        if anat_norm > 1e-6:
            anatomical /= anat_norm
        else:
            basis = np.eye(3)[np.argmin(np.abs(axis))]
            anatomical = basis - (basis @ axis) * axis
            anatomical /= max(float(np.linalg.norm(anatomical)), 1e-9)
        bend = elbow - shoulder
        pole = bend - float(bend @ axis) * axis
        pole_norm = float(np.linalg.norm(pole))
        # When the arm is nearly straight, bend-plane noise flips 180 deg;
        # smoothly anchor the pole to the anatomical backward (toward-hip) direction.
        blend = float(np.clip((pole_norm - 0.03) / 0.07, 0.0, 1.0))
        if pole_norm > 1e-6:
            pole_dir = pole / pole_norm
            if float(pole_dir @ anatomical) < -0.2:
                pole_dir = anatomical
            pole = blend * pole_dir + (1.0 - blend) * anatomical
        else:
            pole = anatomical
        pole /= max(float(np.linalg.norm(pole)), 1e-9)
        cosine = float(np.clip((a * a + distance * distance - b * b) / (2 * a * distance), -1.0, 1.0))
        new_elbow = shoulder + a * (cosine * axis + np.sqrt(1 - cosine * cosine) * pole)
        new_wrist = shoulder + distance * axis
        hand_global = globals_[wrist].copy()
        new_upper = _rotation_between(globals_[upper] @ self.offsets[forearm],
                                      new_elbow - shoulder) @ globals_[upper]
        pose[upper] = globals_[PARENTS[upper]].T @ new_upper
        globals_ = _globals(pose)
        new_forearm = _rotation_between(globals_[forearm] @ self.offsets[wrist],
                                        new_wrist - new_elbow) @ globals_[forearm]
        pose[forearm] = globals_[upper].T @ new_forearm
        pose[wrist] = new_forearm.T @ hand_global

    def _update_contacts(self, strengths, raw_positions, dt, knee_allowed=None, captured=False):
        """Release rising limbs and identify landings without recapturing planted points."""
        if self.anchors is None:
            self.anchors = {}
        changes = raw_positions[[4, 5], 1] - self.knee_hold_y
        rise = changes - min(changes)
        knee_y = raw_positions[[4, 5], 1]
        velocity = (np.zeros(2) if self.previous_knee_y is None else
                    (knee_y - self.previous_knee_y) / max(dt, 1e-3))
        self.previous_knee_y = knee_y.copy()
        # Relative height distinguishes the raised side, but its derivative
        # also rises when the OTHER knee descends. Release needs this knee's
        # own upward motion, otherwise an unchanged support snaps free.
        landing = []
        for joint in ANCHOR_JOINTS:
            if captured and joint in (4, 5):
                landing.append(joint)
                continue
            lifting = (joint in (4, 5) and rise[joint - 4] > 0.012
                       and velocity[joint - 4] > 0.025)
            if joint in (20, 21):
                lifting = self.hands.arm_up['left' if joint == 20 else 'right']
            if strengths[joint] < 0.5 or lifting:
                if self.planted[joint] and joint in (4, 5):
                    self.releasing_knees.add(joint)
                self.planted[joint] = False
            elif not self.planted[joint] and strengths[joint] > 0.95:
                # The broad floor-fit weight is already high during descent. It
                # must not replant a knee still rising through that same band.
                settled = (joint not in (4, 5) or
                           (rise[joint - 4] <= 0.012 and velocity[joint - 4] <= 0.015))
                if joint in (4, 5):
                    side = 'left' if joint == 4 else 'right'
                    settled = settled and bool((knee_allowed or {}).get(side, False))
                if settled:
                    landing.append(joint)
        return landing

    def _capture_landings(self, pose, landing, captured):
        """Continue the displayed touchdown, after resolving existing supports' root shift.

        Floor fitting can swing a nearly vertical thigh several centimetres between
        frames. If the last displayed knee was already on the floor, that is its
        touchdown point, not the newly refitted knee. Never use a previous airborne
        position, or an anchor saved from an earlier support interval.
        """
        positions = self._positions(_globals(pose)) + self.registration_offset
        floor = self.floor_reference_y + self.root_drop_m
        for joint in landing:
            depth = KNEE_CONTACT_M if joint in (4, 5) else HAND_CONTACT_M
            target = positions[joint].copy()
            if joint in (4, 5) and not captured and abs(target[1] - depth - floor) > 0.02:
                # Return/stillness evidence is necessary but a hovering knee
                # must not acquire an anchor in mid-air (or below the floor).
                continue
            previous = self.previous_world_positions
            if (not captured and previous is not None
                    and abs(previous[joint, 1] - depth - floor) <= 0.02):
                target = previous[joint].copy()
            self.anchors[joint] = target
            self.planted[joint] = True
            if joint in (4, 5):
                if not hasattr(self, "planted_shank_globals"):
                    self.planted_shank_globals = {}
                self.planted_shank_globals[joint] = _globals(pose)[joint].copy()
            self.releasing_knees.discard(joint)

    def _capture_initial_supports(self, pose):
        """Anchor each support at its natural calibrated 3-D position without distorting the start pose."""
        positions = self._positions(_globals(pose))
        self.anchors = {}
        g0 = _globals(pose)
        for _name, joint, _depth in SUPPORTS:
            self.anchors[joint] = positions[joint].copy()
            self.planted[joint] = True
            self.pin_weights[joint] = 1.0
            if joint in (4, 5):
                self.planted_shank_globals[joint] = g0[joint].copy()
        self.registration_offset = np.zeros(3, dtype=np.float64)
        self.registration_reference = self.registration_offset.copy()
        self.root_position_locked = True

    def _pin_to_anchors(self, pose, strengths, temporary_joints=()):
        """Solve root reachability, then smoothly enforce 3-D contact constraints."""
        from scipy.optimize import least_squares
        from scipy.spatial.transform import Rotation

        active = [j for j in ANCHOR_JOINTS if strengths[j] > 1e-3]
        if not active:
            return
        positions = self._positions(_globals(pose))
        previous = self.registration_offset.copy()
        def residual(shift):
            errors = []
            for joint in active:
                parent = {4: 1, 5: 2, 20: 16, 21: 17}[joint]
                distance = np.linalg.norm(self.anchors[joint] - positions[parent] - shift)
                if joint in (4, 5):
                    error = distance - np.linalg.norm(self.offsets[joint])
                else:
                    a = np.linalg.norm(self.offsets[parent + 2])
                    b = np.linalg.norm(self.offsets[joint])
                    error = max(0.0, distance - (a + b - 1e-5), abs(a-b) + 1e-5 - distance)
                # Moving collision/transition targets must yield to planted
                # contacts when all constraints cannot be reached together.
                errors.append(error * (1000. if temporary_joints and joint not in temporary_joints else 1.))
            # Keep unconstrained body translation near the accepted hold.
            # A previous-frame-only prior integrates solver ambiguity into
            # walking drift as supports release and replant in successive cycles.
            return np.r_[errors, (shift - self.registration_reference) * 1e-3,
                         (shift - previous) * 1e-5]
        # Knee-distance constraints also admit a mirrored body below the floor.
        # Keep the pelvis above a planted knee by a positive anatomical clearance;
        # an exact contact residual must never win by turning the body inside out.
        minimum_root_y = self.floor_reference_y + self.root_drop_m + KNEE_CONTACT_M + 0.10
        lower = np.array([-np.inf, minimum_root_y, -np.inf])
        start = np.maximum(previous, lower)
        if not self.root_position_locked:
            self.registration_offset = least_squares(residual, start, bounds=(lower, np.inf),
                                                    max_nfev=60, ftol=1e-10,
                                                    xtol=1e-10, gtol=1e-10).x
        for joint in active:
            weight = float(np.clip(strengths[joint], 0.0, 1.0))
            target = self.anchors[joint] - self.registration_offset
            if joint in (20, 21):
                solved = pose.copy()
                self._two_bone_reach(solved, joint - 4, joint - 2, joint, target)
                if weight >= 0.999:
                    pose[joint - 4] = solved[joint - 4]
                    pose[joint - 2] = solved[joint - 2]
                    pose[joint] = solved[joint]
                else:
                    for j in (joint - 4, joint - 2, joint):
                        delta = Rotation.from_matrix(pose[j].T @ solved[j]).as_rotvec()
                        pose[j] = pose[j] @ Rotation.from_rotvec(delta * weight).as_matrix()
            else:
                thigh = joint - 3
                g = _globals(pose)
                positions = self._positions(g)
                keep = g[joint].copy()
                full_swing = _rotation_between(g[thigh] @ self.offsets[joint],
                                               target - positions[thigh])
                if weight < 0.999:
                    rotvec = Rotation.from_matrix(full_swing).as_rotvec()
                    full_swing = Rotation.from_rotvec(rotvec * weight).as_matrix()
                new = full_swing @ g[thigh]
                pose[thigh] = g[PARENTS[thigh]].T @ new
                pose[joint] = new.T @ keep
        if temporary_joints and not self.root_position_locked:
            world = self._positions(_globals(pose)) + self.registration_offset
            fixed = [j for j in active if j not in temporary_joints]
            if any(np.linalg.norm(world[j] - self.anchors[j]) > 1e-5 for j in fixed):
                self._pin_to_anchors(pose, {j: float(j in fixed) for j in ANCHOR_JOINTS})

    def _ease_released_knees(self, pose, strengths, dt):
        """Hand a released knee back to the model without a one-frame positional snap.

        This is a moving transition target, not a planted anchor. Existing planted
        supports remain hard constraints while the released knee follows the model.
        """
        if not self.releasing_knees or self.previous_world_positions is None:
            return
        positions = self._positions(_globals(pose)) + self.registration_offset
        transition = strengths.copy()
        saved = {}
        for joint in tuple(self.releasing_knees):
            previous = self.previous_world_positions[joint]
            delta = positions[joint] - previous
            distance = float(np.linalg.norm(delta))
            step = 0.6 * max(dt, 0.0)
            if distance <= step:
                self.releasing_knees.remove(joint)
                continue
            saved[joint] = self.anchors[joint]
            self.anchors[joint] = previous + delta * (step / distance)
            transition[joint] = 1.0
        if saved:
            # Start with the well-conditioned reachability solve. Most release
            # transitions are jointly feasible; extreme residual weighting can
            # stop early and miss an otherwise reachable short motion.
            self._pin_to_anchors(pose, transition)
            world = self._positions(_globals(pose)) + self.registration_offset
            fixed = [j for j in ANCHOR_JOINTS if strengths[j] > 0.5]
            if any(np.linalg.norm(world[j] - self.anchors[j]) > 1e-5 for j in fixed):
                self._pin_to_anchors(pose, transition, temporary_joints=saved)
            self.anchors.update(saved)

    def _resolve_free_knee_penetration(self, pose, strengths, landing=(), dt=0.):
        """Bound local collision correction without feeding free limbs into root IK.

        A free knee is not a world anchor. Recreating its target using last
        frame's root offset and solving the root again forms a feedback loop
        that walks the entire body across the floor. Only planted contacts may
        register the body. Small residual penetration is preferable to moving
        the body or making a large artificial thigh swing.
        """
        from scipy.spatial.transform import Rotation
        floor = self.floor_reference_y + self.root_drop_m - self.registration_offset[1]
        for thigh, knee in ((1, 4), (2, 5)):
            if self.planted[knee]:
                continue
            g = _globals(pose)
            points = self._positions(g)
            if points[knee, 1] >= floor + KNEE_CONTACT_M:
                continue
            original = g[thigh].copy()
            shank = g[knee].copy()
            self._aim_bone_height(
                pose, thigh, knee, floor + KNEE_CONTACT_M,
                horizontal_hint=self.thigh_horizontal.get(thigh))
            corrected = _globals(pose)[thigh]
            swing = Rotation.from_matrix(corrected @ original.T).as_rotvec()
            angle = np.linalg.norm(swing)
            limit = np.deg2rad(10.)
            if angle > limit:
                corrected = Rotation.from_rotvec(swing * (limit / angle)).as_matrix() @ original
            pose[thigh] = g[PARENTS[thigh]].T @ corrected
            pose[knee] = corrected.T @ shank

    def _prevent_distal_penetration(self, pose):
        """Keep hands, ankles and foot ends above the accepted support plane."""
        if self.floor_reference_y is None:
            return
        floor = self.floor_reference_y + self.root_drop_m - self.registration_offset[1]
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
        floor = self.floor_reference_y + self.root_drop_m - self.registration_offset[1]
        # WHY: Joint clearances alone miss blended ankle and finger skin. A
        # small number of local passes closes the residual on the actual mesh.
        for _ in range(4):
            surface = self._mesh_surface_heights(pose)
            if min(surface.values()) >= floor - 1e-5:
                break
            for thigh, knee in ((1, 4), (2, 5)):
                if not self.planted[knee]:
                    continue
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

    def _stabilize_trunk(self, pose, gate, dt):
        """Dampen involuntary torso wobble while preserving world orientation of limbs."""
        if self.trunk_reference is None or gate < 0.5:
            return
        from scipy.spatial.transform import Rotation
        raw_g = _globals(pose)
        pull = TRUNK_HOLD_PULL * gate
        alpha = 1.0 if dt <= 0.0 or TRUNK_SMOOTH_TAU_S <= 0.0 else 1.0 - np.exp(-dt / TRUNK_SMOOTH_TAU_S)
        if self.trunk_smoothed is None:
            self.trunk_smoothed = {joint: pose[joint].copy() for joint in TRUNK_JOINTS}
        for joint in TRUNK_JOINTS:
            ref = self.trunk_reference[joint]
            delta = Rotation.from_matrix(ref.T @ pose[joint]).as_rotvec()
            steadied = ref @ Rotation.from_rotvec(delta * (1.0 - pull)).as_matrix()
            prev = self.trunk_smoothed[joint]
            step = Rotation.from_matrix(prev.T @ steadied).as_rotvec()
            smoothed = prev @ Rotation.from_rotvec(step * alpha).as_matrix()
            self.trunk_smoothed[joint] = smoothed
            pose[joint] = smoothed
        # Preserve each limb's world orientation so trunk stabilization never pulls
        # lifted arms or legs downward.
        new_g = _globals(pose)
        for limb_root in (1, 2, 16, 17):
            pose[limb_root] = new_g[PARENTS[limb_root]].T @ raw_g[limb_root]

    def _lock_planted_shanks(self, pose):
        """Keep planted support shanks steady on the mat instead of wobbling."""
        from scipy.spatial.transform import Rotation
        saved = getattr(self, "planted_shank_globals", None)
        if not saved:
            return
        for knee in (4, 5):
            weight = float(self.pin_weights.get(knee, 0.0)) * PLANTED_SHANK_HOLD
            if weight <= 1e-3:
                continue
            target_g = saved.get(knee)
            if target_g is None:
                continue
            g = _globals(pose)
            delta = Rotation.from_matrix(g[knee].T @ target_g).as_rotvec()
            new_g = g[knee] @ Rotation.from_rotvec(delta * weight).as_matrix()
            pose[knee] = g[PARENTS[knee]].T @ new_g

    def apply(self, local, dt):
        """Correct planted hands, fit support heights, and report fixed-floor errors."""
        pose = np.asarray(local, dtype=np.float64).copy()
        globals_ = _globals(pose)
        raw_positions = self._positions(globals_)
        trunk = _elevation(globals_[3] @ self.offsets[6])
        gate = 1.0 - _ramp(abs(trunk), *TRUNK_GATE_RAMP)
        captured = (self.quadruped_start_pending and gate > 0.9
                    and self.knee_evidence.matches_hold(raw_positions))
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
        # Once the hold is accepted, positional IK starts from the raw arms.
        # Forcing the held forearms vertical first changes the elbow bend and
        # manufactures a different footprint before contact is even captured.
        if not self.quadruped_start_calibrated:
            self.hands._apply_calibrated_forearms(pose)
            self.hands._straighten_arms(pose)
        self.hands._flatten_hands(pose)
        # Stabilize torso wobble before solving support anchors so planted
        # hands and knees stay pinned cleanly to the mat.
        self._stabilize_trunk(pose, gate, dt)
        knee_weights = self._knee_weights(raw_positions)
        strengths = self._anchor_strengths(knee_weights, gate)
        landing = []
        if self.floor_reference_y is not None:
            allowed = self.knee_evidence.assess(raw_positions, self.planted, dt, captured)
            landing = self._update_contacts(strengths, raw_positions, dt, allowed, captured)
            if captured:
                self._capture_initial_supports(pose)
                landing = []
            # A model knee near/below the virtual plane is collision evidence only.
            # Do not pull an unconfirmed returning limb down to manufacture support.
            knee_weights = {side: weight if self.planted[joint] or joint in landing else 0.
                            for side, joint, weight in (('left', 4, knee_weights['left']),
                                                       ('right', 5, knee_weights['right']))}
        if not self.root_position_locked:
            knee_weights = self._fit_supports(pose, knee_weights, dt)
        self._prevent_distal_penetration(pose)
        mesh_surface = self._prevent_mesh_penetration(pose)
        if self.floor_reference_y is not None:
            if landing:
                self._capture_landings(pose, landing, captured)
            # Smoothly ramp per-limb pin weights so engage/release never snaps in one frame.
            for joint in ANCHOR_JOINTS:
                target_w = 1.0 if (self.planted[joint] and self.anchors is not None and joint in self.anchors) else 0.0
                prev_w = self.pin_weights.get(joint, 0.0)
                rate = PIN_ENGAGE_RATE_PER_S if target_w > prev_w else PIN_RELEASE_RATE_PER_S
                step = rate * max(dt, 0.0)
                self.pin_weights[joint] = prev_w + float(np.clip(target_w - prev_w, -step, step))
            strengths = {joint: self.pin_weights[joint] for joint in ANCHOR_JOINTS}
            self._pin_to_anchors(pose, strengths)
            self._resolve_free_knee_penetration(pose, strengths, landing, dt)
            self._lock_planted_shanks(pose)
            # Only distal collision corrections may follow the positional solve.
            self._prevent_distal_penetration(pose)
        positions = self._positions(_globals(pose))
        self.previous_world_positions = positions + self.registration_offset
        self.previous_output_globals = _globals(pose)
        anchor_error = {}
        if self.anchors is not None:
            for name, joint in (("leftPalm", 20), ("rightPalm", 21),
                                ("leftKnee", 4), ("rightKnee", 5)):
                if strengths[joint] > 0.5:
                    error = positions[joint] + self.registration_offset - self.anchors[joint]
                    anchor_error[name] = round(float(np.linalg.norm(error)), 3)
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
        self.quadruped_start_pending = self.quadruped_start_pending and not captured
        # WHY: Contact fitting may rotate a shank only to stop distal skin
        # penetration; it never moves the accepted world-floor reference.
        diagnostics = {"enabled": True, "mode": "calibrated-palm-knee-floor",
                       "floorYM": (min(supports.values()) if self.floor_reference_y is None
                                   else self.floor_reference_y + self.root_drop_m),
                       "floorReferenceYM": self.floor_reference_y,
                       "rootDropM": round(self.root_drop_m, 5),
                       "contactTargetYM": (None if self.floor_reference_y is None else
                                           self.floor_reference_y + self.root_drop_m - self.registration_offset[1]),
                       "supportSurfaceYM": supports,
                       "clearanceSurfaceYM": clearance,
                       "meshSurfaceYM": {str(joint): round(y, 5)
                                         for joint, y in mesh_surface.items()},
                       "handWeights": {side: round(weight, 3)
                                       for side, weight in self.hands.arm_weights.items()},
                       "kneeWeights": {side: round(weight, 3)
                                       for side, weight in knee_weights.items()},
                       "quadrupedStartPoseCalibrated": self.quadruped_start_calibrated,
                       "quadrupedStartPoseCaptured": captured,
                       # SMPL-axis body shift that keeps planted supports on their anchors.
                       "rootOffsetM": [round(float(v), 5) for v in self.registration_offset],
                       "pelvisPositionLocked": self.root_position_locked,
                       "registrationYawDeg": round(float(np.degrees(self.registration_yaw)), 2),
                       "contactLocked": dict(self.planted),
                       "kneeSupportEvidence": {side: dict(value) for side, value in self.knee_evidence.diagnostics.items()},
                       "anchorErrorM": anchor_error}
        # Display transitions must not feed back into contact detection, landing
        # capture, or the fixed-pelvis solve. All of that state is saved above.
        if self.root_position_locked:
            pose, limited = self.output_transitions.apply(self, pose, dt, reset=captured)
            diagnostics['transitionLimitedContacts'] = limited
        return pose, diagnostics
