"""Bird-dog quadruped contact correction applied only to the selected bird-dog action.

The accepted four-point hold seeds both hands and knees. During motion, knee support
fades continuously with shank angle relative to that hold; there is no separate
lift/landing state machine or acceleration-integrated displacement estimate. Planted
limbs and the trunk receive bounded contact corrections, while released limbs retain
the network's pose. A horizontal extended shank can still resemble a kneeling shank.
"""
from __future__ import annotations

import math
import numpy as np

from production.arm_prior import PARENTS, _globals, _rotation_between, _scaled
from production.bridge_contact import _ramp, _rest_offsets, _unit
from production.lyingcat_contact import _twist_angle

LIFT_RAMP = (6.0, 14.0)              # continuous support fade as shank rises above the held angle
FALLBACK_RAMP = (25.0, 40.0)         # absolute shank elevation, before the baseline is captured
CAPTURE_OUTPUTS = 15                 # ~0.5 s of gated outputs after a reset
MAX_BASELINE_DEG = 25.0              # only a near-level shank can be a floor baseline
CREEP_DEG = 4.0                      # small resting-angle drift eligible for baseline adjustment
BASELINE_TIME_CONSTANT_S = 5.0
SHANK_HANG_RAMP = (-50.0, -35.0)     # shank pointing down steeper than -50 deg: not kneeling
TRUNK_GATE_RAMP = (35.0, 50.0)       # |spine1 axis elevation|: four-point below 35 deg, off above 50
WEIGHT_RATE_PER_S = 2.0              # slower support transitions reduce visible foot jitter
ARM_SUPPORT_RAMP = (40.0, 55.0)      # forearm -elevation: <=40 deg reaching, >=55 deg on the mat
ARM_PLANT_DEG = 60.0                 # forearm at least this steep: planted, (re)capture its baseline
ARM_RISE_RAMP = (5.0, 12.0)          # forearm rise above its planted elevation: >=12 deg reaching
ARM_CREEP_DEG = 3.0
ARM_BASELINE_TIME_CONSTANT_S = 2.0
ARM_WEIGHT_RATE_PER_S = 2.0          # avoid torso snaps as support confidence changes
ARM_REPLANT_S = 1.0                  # lifted arm steep again this long: planted (fallback)
MAX_ROLL_DEG = 8.0                   # modest leveling; preserve the network trunk pose
MAX_SPINE_DEG = 12.0                 # contact fit must not overpower a good prediction
SPINE_TIME_CONSTANT_S = 0.25         # ease contact correction to reduce whole-body wobble
SUPPORT_CORRECTION = 0.35            # retain most of the network prediction for planted joints
HAND_CONTACT_M = 0.03                # palm surface below the wrist joint (hand flat on the mat)
KNEE_CONTACT_M = 0.045               # front of the knee below the knee joint (mesh, 021217: 4.1-4.5 cm)
WRIST_TWIST_MAX_DEG = 12.0           # as lyingcat_contact
MAX_FLATTEN_DEG = 150.0
DOWN = np.array([0.0, -1.0, 0.0])
UP = np.array([0.0, 1.0, 0.0])
LEGS = (("left", 1, 4, 7), ("right", 2, 5, 8))     # side, thigh, shank, ankle
FEET = {"left": 10, "right": 11}
ARMS = (("left", 16, 18, 20), ("right", 17, 19, 21))   # side, upper arm, forearm, wrist
HANDS = {"left": 22, "right": 23}


def _elevation(direction):
    return math.degrees(math.asin(float(np.clip(_unit(direction)[1], -1.0, 1.0))))


def _bisect(f, limit):
    """Root of f in [-limit, limit]; the end with the smaller |f| when there is no sign change."""
    lo, hi = -limit, limit
    f_lo, f_hi = f(lo), f(hi)
    if f_lo * f_hi > 0.0:
        return lo if abs(f_lo) < abs(f_hi) else hi
    for _ in range(20):
        mid = 0.5 * (lo + hi)
        f_mid = f(mid)
        if f_mid * f_lo <= 0.0:
            hi = mid
        else:
            lo, f_lo = mid, f_mid
    return 0.5 * (lo + hi)


def _basis(primary, secondary):
    primary = _unit(primary)
    secondary = _unit(secondary - float(np.dot(secondary, primary)) * primary)
    return np.column_stack((primary, secondary, np.cross(primary, secondary)))


def _axis_rotation(axis, degrees):
    axis = _unit(np.asarray(axis, dtype=np.float64))
    a = math.radians(degrees)
    k = np.array([[0, -axis[2], axis[1]], [axis[2], 0, -axis[0]], [-axis[1], axis[0], 0]])
    return np.eye(3) + math.sin(a) * k + (1 - math.cos(a)) * k @ k


class BirdDogContact:
    """Apply bounded four-point contact corrections to bird-dog model output."""

    def __init__(self) -> None:
        self.offsets = _rest_offsets()
        self.reset("init")

    def reset(self, reason: str) -> None:
        """Forget contact baselines when the selected action or pose is reset."""
        self.weights = {"left": 0.0, "right": 0.0}
        self.arm_weights = {"left": 0.0, "right": 0.0}
        self.spine_deg = 0.0
        self.roll_deg = 0.0
        self.arm_base = {"left": None, "right": None}
        self.forearm_calibration_rotation = {"left": None, "right": None}
        self.arm_up = {"left": False, "right": False}
        self.arm_peak = {"left": 0.0, "right": 0.0}
        self.arm_steep_s = {"left": 0.0, "right": 0.0}
        self.baseline = {"left": None, "right": None}
        self.capture = {"left": [], "right": []}
        self.seeded = False
        self.quadruped_start_pending = False
        self.quadruped_start_calibrated = False
        self.reason = reason

    def calibrate_quadruped_start_pose(self) -> None:
        """Use the accepted quadruped hold to seed all four contacts on the next output.

        WHY: the start pose is explicit calibration evidence; absolute forearm/shank
        angle gates can otherwise reject valid planted limbs in that calibrated pose.
        """
        self.quadruped_start_pending = True
        self.quadruped_start_calibrated = True

    # ------------------------------------------------------------- per output
    def _target(self, side, shank, gate, dt):
        """Return continuous support weight and shank rise relative to the held pose."""
        # 1. Estimate support from the current shank pose until a baseline is available.
        hang = _ramp(shank, *SHANK_HANG_RAMP)
        if self.baseline[side] is None:
            if gate > 0.9 and abs(shank) <= MAX_BASELINE_DEG:
                self.capture[side].append(shank)
                if len(self.capture[side]) >= CAPTURE_OUTPUTS:
                    self.baseline[side] = float(np.mean(self.capture[side]))
            return gate * hang * (1.0 - _ramp(shank, *FALLBACK_RAMP)), None
        rise = shank - self.baseline[side]
        # 2. Allow only small resting-angle drift to adjust the reference.
        if abs(rise) < CREEP_DEG and gate > 0.9:
            # WHY: slow sensor drift may move the held angle without a new calibration.
            self.baseline[side] += (1.0 - math.exp(-dt / BASELINE_TIME_CONSTANT_S)) * rise
        hang_weight = 1.0 if self.quadruped_start_calibrated else hang
        # 3. Fade knee support continuously without a remembered lift or landing state.
        lift_weight = 1.0 - _ramp(rise, *LIFT_RAMP)
        return gate * hang_weight * lift_weight, rise

    # ------------------------------------------------------------- contacts
    def _positions(self, g):
        p = np.zeros((24, 3), dtype=np.float64)
        for joint in range(1, 24):
            p[joint] = p[PARENTS[joint]] + g[PARENTS[joint]] @ self.offsets[joint]
        return p

    def _lay_feet(self, local):
        """Support legs: foot laid back along the shank, dorsum on the mat (as lyingcat_contact)."""
        for side, _thigh, shank, ankle in LEGS:
            weight = self.weights[side]
            if weight <= 0.0:
                continue
            g = _globals(local)
            back = g[shank] @ self.offsets[ankle]
            back[1] = 0.0
            if np.linalg.norm(back) < 0.05:
                continue
            foot = FEET[side]
            vector = g[ankle] @ self.offsets[foot]
            new_ankle = _scaled(_rotation_between(vector, _unit(back)),
                                weight * SUPPORT_CORRECTION) @ g[ankle]
            local[ankle] = g[shank].T @ new_ankle
            local[foot] = local[foot] @ _scaled(local[foot].T, weight * SUPPORT_CORRECTION)

    def _straighten_arms(self, local):
        """Support arms: upper arm along the measured forearm; the forearm keeps its global."""
        for side, upper, forearm, wrist in ARMS:
            weight = self.arm_weights[side]
            if weight <= 0.0:
                continue
            g = _globals(local)
            keep = g[forearm].copy()
            swing = _scaled(_rotation_between(g[upper] @ self.offsets[forearm], keep @ self.offsets[wrist]),
                            weight * SUPPORT_CORRECTION)
            new_upper = swing @ g[upper]
            local[upper] = g[PARENTS[upper]].T @ new_upper
            local[forearm] = new_upper.T @ keep

    def _apply_calibrated_forearms(self, local):
        """Apply the quadruped hold's model-to-vertical bias to planted forearms."""
        for side, _upper, forearm, _wrist in ARMS:
            bias = self.forearm_calibration_rotation[side]
            weight = self.arm_weights[side]
            if bias is None or weight <= 0.0:
                continue
            # WHY: the accepted quadruped hold says a supporting forearm points down;
            # V7's residual mount error must not leave its palm above the floor.
            g = _globals(local)
            new_forearm = _scaled(bias, weight) @ g[forearm]
            local[forearm] = g[PARENTS[forearm]].T @ new_forearm

    def _align_calibrated_contacts(self, local):
        """Place planted wrists and knees on one plane after the quadruped hold."""
        if not self.quadruped_start_calibrated:
            return
        g = _globals(local)
        p = self._positions(g)
        planted_arms = [arm for arm in ARMS if self.arm_weights[arm[0]] > 0.95]
        if not planted_arms:
            return
        planted_legs = [leg for leg in LEGS if self.weights[leg[0]] > 0.95]
        if planted_legs:
            # WHY: in 040554 the shoulder-to-wrist chain still had downward
            # reach, while the network's nearly vertical support thigh was
            # swung backwards by 54 degrees to raise the knee to the wrist.
            # Start from the knee plane and use the unobserved upper-arm reach.
            floor = max(float(p[shank, 1] - KNEE_CONTACT_M)
                        for _side, _thigh, shank, _ankle in planted_legs)
            for _side, upper, forearm, wrist in planted_arms:
                upper_length = float(np.linalg.norm(g[upper] @ self.offsets[forearm]))
                forearm_y = float((g[forearm] @ self.offsets[wrist])[1])
                wrist_floor_limit = float(p[upper, 1] - upper_length
                                          + forearm_y - HAND_CONTACT_M)
                floor = max(floor, wrist_floor_limit)
        else:
            # With no planted knee, the highest planted wrist defines the plane.
            floor = max(float(p[wrist, 1] - HAND_CONTACT_M)
                        for _side, _upper, _forearm, wrist in planted_arms)
        for side, upper, forearm, wrist in planted_arms:
            g = _globals(local)
            p = self._positions(g)
            elbow = g[upper] @ self.offsets[forearm]
            forearm_bone = g[forearm] @ self.offsets[wrist]
            length = float(np.linalg.norm(elbow))
            horizontal = elbow.copy()
            horizontal[1] = 0.0
            horizontal_norm = float(np.linalg.norm(horizontal))
            if length <= 1e-6 or horizontal_norm <= 1e-6:
                continue
            wanted_y = float(np.clip(floor + HAND_CONTACT_M - p[upper, 1]
                                     - forearm_bone[1], -length, length))
            wanted = horizontal * (math.sqrt(max(0.0, length * length - wanted_y * wanted_y))
                                   / horizontal_norm)
            wanted[1] = wanted_y
            keep_forearm = g[forearm].copy()
            new_upper = _rotation_between(elbow, wanted) @ g[upper]
            local[upper] = g[PARENTS[upper]].T @ new_upper
            local[forearm] = new_upper.T @ keep_forearm
        g = _globals(local)
        p = self._positions(g)
        floor = max(float(p[wrist, 1] - HAND_CONTACT_M)
                    for _side, _upper, _forearm, wrist in planted_arms)
        for side, thigh, shank, _ankle in LEGS:
            if self.weights[side] <= 0.95:
                continue
            g = _globals(local)
            p = self._positions(g)
            hip_to_knee = g[thigh] @ self.offsets[shank]
            length = float(np.linalg.norm(hip_to_knee))
            horizontal = hip_to_knee.copy()
            horizontal[1] = 0.0
            horizontal_norm = float(np.linalg.norm(horizontal))
            if length <= 1e-6 or horizontal_norm <= 1e-6:
                continue
            # WHY: the accepted hold establishes that each planted knee is
            # on the same floor as the palms, even when V7 predicts it lower.
            wanted_y = float(np.clip(floor + KNEE_CONTACT_M - p[thigh, 1],
                                     -length, length))
            wanted = horizontal * (math.sqrt(max(0.0, length * length - wanted_y * wanted_y))
                                   / horizontal_norm)
            wanted[1] = wanted_y
            keep_shank = g[shank].copy()
            new_thigh = _rotation_between(hip_to_knee, wanted) @ g[thigh]
            local[thigh] = g[PARENTS[thigh]].T @ new_thigh
            local[shank] = new_thigh.T @ keep_shank

    def pin_world_contacts(self, local, anchors, root_translation, support_state=None):
        """Aim planted limbs toward their calibrated world points without moving lifted limbs."""
        local = np.asarray(local, dtype=np.float64).copy()
        anchors = np.asarray(anchors, dtype=np.float64)
        root_translation = np.asarray(root_translation, dtype=np.float64)
        if not self.quadruped_start_calibrated:
            return local
        for index, (side, upper, forearm, wrist) in enumerate(ARMS):
            if self.arm_weights[side] <= 0.95:
                continue
            g = _globals(local)
            p = self._positions(g)
            target = anchors[index] - root_translation
            target[1] = p[wrist, 1]
            forearm_bone = g[forearm] @ self.offsets[wrist]
            wanted = target - p[upper] - forearm_bone
            if np.linalg.norm(wanted) <= 1e-6:
                continue
            # WHY: the saved world point is the palm's positional prior; the
            # unobserved upper arm follows it while the forearm global stays sensed.
            keep_forearm = g[forearm].copy()
            new_upper = _rotation_between(g[upper] @ self.offsets[forearm], wanted) @ g[upper]
            local[upper] = g[PARENTS[upper]].T @ new_upper
            local[forearm] = new_upper.T @ keep_forearm
        for index, (side, thigh, shank, _ankle) in enumerate(LEGS, start=2):
            if self.weights[side] <= 0.95:
                continue
            g = _globals(local)
            p = self._positions(g)
            target = anchors[index] - root_translation
            target[1] = p[shank, 1]
            wanted = target - p[thigh]
            if np.linalg.norm(wanted) <= 1e-6:
                continue
            # WHY: support-knee position is anchored by the start hold, while
            # the shank global continues to follow its IMU-informed prediction.
            keep_shank = g[shank].copy()
            new_thigh = _rotation_between(g[thigh] @ self.offsets[shank], wanted) @ g[thigh]
            local[thigh] = g[PARENTS[thigh]].T @ new_thigh
            local[shank] = new_thigh.T @ keep_shank
        self._align_calibrated_contacts(local)
        if support_state is not None:
            g = _globals(local)
            p = self._positions(g)
            support_state["supportPlaneErrorM"] = {
                side: round(float((p[wrist, 1] - HAND_CONTACT_M)
                                  - (p[shank, 1] - KNEE_CONTACT_M)), 3)
                for (side, _upper, _forearm, wrist), (_leg_side, _thigh, shank, _ankle)
                in zip(ARMS, LEGS)
                if self.arm_weights[side] > 0.5 and self.weights[side] > 0.5
            }
            for side, thigh, shank, _ankle in LEGS:
                support_state["thighElevationDeg"][side]["applied"] = round(
                    _elevation(g[thigh] @ self.offsets[shank]), 1)
        return local

    def _flatten_hands(self, local):
        """Support hands flat on the mat, fingers toward the head (as lyingcat_contact: in SMPL's zero
        pose the wrist->hand axis follows the fingers and local -Y faces the palm); the wrist roll about
        the forearm is capped so the forearm skin is not wrung."""
        g = _globals(local)
        p = self._positions(g)
        head = p[12] - p[0]
        head[1] = 0.0
        if np.linalg.norm(head) < 0.1:
            return
        target = _basis(_unit(head), DOWN)
        for side, _upper, forearm, wrist in ARMS:
            weight = self.arm_weights[side]
            if weight <= 0.0:
                continue
            hand = HANDS[side]
            source = _basis(_unit(self.offsets[hand]), DOWN)
            wanted_local = g[forearm].T @ (target @ source.T)
            axis = _unit(self.offsets[hand])
            twist = _twist_angle(wanted_local, axis)
            capped = float(np.clip(twist, -WRIST_TWIST_MAX_DEG, WRIST_TWIST_MAX_DEG))
            wanted_local = wanted_local @ _axis_rotation(axis, capped - twist)
            change = local[wrist].T @ wanted_local
            angle = math.degrees(math.acos(float(np.clip((np.trace(change) - 1.0) / 2.0, -1.0, 1.0))))
            if angle > MAX_FLATTEN_DEG:
                continue
            local[wrist] = local[wrist] @ _scaled(change, weight * SUPPORT_CORRECTION)
            local[hand] = local[hand] @ _scaled(local[hand].T, weight * SUPPORT_CORRECTION)

    def _cross_axis(self, p):
        head = p[12] - p[0]
        head[1] = 0.0
        if np.linalg.norm(head) < 0.1:
            return None
        return _unit(np.cross(UP, _unit(head)))

    def _arm_planted(self, side, elevation, dt):
        """1 while the forearm stays at its planted elevation; released as soon as it starts to rise
        (an absolute threshold kept a lifting hand 'on the mat' until -55 deg: the trunk pitched ~10 cm
        after it and snapped back -- the jumps the user saw)."""
        base = self.arm_base[side]
        if self.arm_up[side]:
            # WHY: calibration measured the planted angle for this arm. A fixed
            # absolute angle can leave a returned hand released for the next rep.
            self.arm_peak[side] = max(self.arm_peak[side], elevation)
            near_calibrated_pose = base is not None and elevation - base <= ARM_RISE_RAMP[1]
            self.arm_steep_s[side] = self.arm_steep_s[side] + dt if near_calibrated_pose else 0.0
            if near_calibrated_pose and (self.arm_peak[side] - elevation >= ARM_RISE_RAMP[1]
                                         or self.arm_steep_s[side] >= ARM_REPLANT_S):
                self.arm_base[side], self.arm_up[side] = elevation, False
                return 1.0
            return 0.0
        if base is None:
            if -elevation >= ARM_PLANT_DEG:                         # first planted reading
                self.arm_base[side] = elevation
                return 1.0
            return 0.0
        rise = elevation - base
        if rise >= ARM_RISE_RAMP[1]:
            self.arm_up[side], self.arm_peak[side], self.arm_steep_s[side] = True, elevation, 0.0
            return 0.0
        if rise < ARM_CREEP_DEG:
            self.arm_base[side] += (1.0 - math.exp(-dt / ARM_BASELINE_TIME_CONSTANT_S)) * rise
        return 1.0 - _ramp(rise, *ARM_RISE_RAMP)

    def _level_knees(self, local):
        """Both legs kneeling: roll the pelvis (spine1, thighs, shanks keep their globals) so both
        hips -- and the knees straight below them -- are at one height."""
        weight = min(self.weights["left"], self.weights["right"])
        if weight <= 0.0:
            return 0.0
        g = _globals(local)
        p = self._positions(g)
        head = self._head(p)
        if head is None:
            return 0.0
        legs = [(p[k, 1] - p[h, 1]) for h, k in ((1, 4), (2, 5))]          # knee below hip (kept)

        def diff(degrees):
            r = _axis_rotation(head, degrees)
            return ((p[0] + r @ (p[1] - p[0]))[1] + legs[0]) - ((p[0] + r @ (p[2] - p[0]))[1] + legs[1])

        degrees = weight * _bisect(diff, MAX_ROLL_DEG)
        if abs(degrees) < 1e-6:
            return 0.0
        keep = {joint: g[joint].copy() for joint in (1, 2, 3, 4, 5)}
        local[0] = _axis_rotation(head, degrees) @ local[0]
        for joint in sorted(keep):
            g = _globals(local)
            local[joint] = g[PARENTS[joint]].T @ keep[joint]
        return degrees

    def _head(self, p):
        head = p[12] - p[0]
        head[1] = 0.0
        return None if np.linalg.norm(head) < 0.1 else _unit(head)

    def _roll_target(self, local):
        """Spine3 roll (deg, about the head axis) that puts both supporting palms at one height."""
        weight = min(self.arm_weights["left"], self.arm_weights["right"])
        if weight <= 1e-3:
            return 0.0
        g = _globals(local)
        p = self._positions(g)
        head = self._head(p)
        if head is None:
            return 0.0
        drops = [(float(np.linalg.norm(self.offsets[forearm])) + float(np.linalg.norm(self.offsets[wrist])))
                 * float(_unit(g[forearm] @ self.offsets[wrist])[1]) for _s, _u, forearm, wrist in ARMS]

        def diff(degrees):
            r = _axis_rotation(head, degrees)
            s = [(p[9] + r @ (p[joint] - p[9]))[1] for joint in (16, 17)]
            return (s[0] + drops[0]) - (s[1] + drops[1])

        return weight * _bisect(diff, MAX_ROLL_DEG)

    def _apply_roll(self, local, degrees):
        if abs(degrees) < 1e-6:
            return
        g = _globals(local)
        head = self._head(self._positions(g))
        if head is None:
            return
        keep = {joint: g[joint].copy() for joint in (18, 19)}
        local[9] = g[6].T @ _axis_rotation(head, degrees) @ g[9]
        for joint in sorted(keep):
            g = _globals(local)
            local[joint] = g[PARENTS[joint]].T @ keep[joint]

    def _spine_target(self, local):
        """Spine2/3 pitch (deg) putting the supporting palms on the supporting knees' plane (straight
        arms along the measured forearms: wrist = shoulder + arm length * forearm direction)."""
        arm_w = np.array([self.arm_weights["left"], self.arm_weights["right"]])
        leg_w = np.array([self.weights["left"], self.weights["right"]])
        strength = min(1.0, arm_w.sum()) * min(1.0, leg_w.sum())
        if strength < 1e-3:
            return 0.0
        g = _globals(local)
        p = self._positions(g)
        axis = self._cross_axis(p)
        if axis is None:
            return 0.0
        knee = float(leg_w @ np.array([p[4, 1], p[5, 1]]) / leg_w.sum()) - KNEE_CONTACT_M
        arm_w = arm_w / arm_w.sum()
        drops = np.array([(float(np.linalg.norm(self.offsets[forearm])) + float(np.linalg.norm(self.offsets[wrist])))
                          * float(_unit(g[forearm] @ self.offsets[wrist])[1])
                          for _s, _u, forearm, wrist in ARMS]) - HAND_CONTACT_M

        def gap(degrees):
            half = _axis_rotation(axis, degrees / 2.0)
            full = half @ half
            base = p[6] + half @ (p[9] - p[6])
            shoulders = np.array([(base + full @ (p[joint] - p[9]))[1] for joint in (16, 17)])
            return float(arm_w @ (shoulders + drops)) - knee

        lo, hi = -MAX_SPINE_DEG, MAX_SPINE_DEG
        f_lo, f_hi = gap(lo), gap(hi)
        if f_lo * f_hi > 0.0:
            target = lo if abs(f_lo) < abs(f_hi) else hi
        else:
            for _ in range(20):
                mid = 0.5 * (lo + hi)
                f_mid = gap(mid)
                if f_mid * f_lo <= 0.0:
                    hi = mid
                else:
                    lo, f_lo = mid, f_mid
            target = 0.5 * (lo + hi)
        return strength * target

    def _apply_spine(self, local, degrees):
        if abs(degrees) < 1e-6:
            return
        g = _globals(local)
        axis = self._cross_axis(self._positions(g))
        if axis is None:
            return
        keep = {joint: g[joint].copy() for joint in (18, 19)}         # measured forearms
        half = _axis_rotation(axis, degrees / 2.0)
        for joint in (6, 9):
            g = _globals(local)
            local[joint] = g[PARENTS[joint]].T @ half @ g[joint]
        for joint in sorted(keep):
            g = _globals(local)
            local[joint] = g[PARENTS[joint]].T @ keep[joint]

    def apply(self, local, dt):
        """Correct current quadruped supports and return the pose with contact diagnostics."""
        local = np.asarray(local, dtype=np.float64).copy()
        g = _globals(local)
        trunk = _elevation(g[3] @ self.offsets[6])
        gate = 1.0 - _ramp(abs(trunk), *TRUNK_GATE_RAMP)
        calibrated_start = self.quadruped_start_pending and gate > 0.9
        if calibrated_start:
            # WHY: calibration ends in the four-point hold, so its final model pose
            # supplies relative lift baselines even when limb axes are not vertical.
            for side, _upper, forearm, wrist in ARMS:
                elevation = _elevation(g[forearm] @ self.offsets[wrist])
                self.forearm_calibration_rotation[side] = _rotation_between(
                    g[forearm] @ self.offsets[wrist], DOWN)
                self.arm_base[side] = elevation
                self.arm_up[side] = False
                self.arm_peak[side] = elevation
                self.arm_steep_s[side] = 0.0
                self.arm_weights[side] = 1.0
            for side, _thigh, shank, ankle in LEGS:
                elevation = _elevation(g[shank] @ self.offsets[ankle])
                self.baseline[side] = elevation
                self.capture[side].clear()
                self.weights[side] = 1.0
            self.seeded = True
            self.quadruped_start_pending = False
        step = WEIGHT_RATE_PER_S * dt
        sensors = {"trunkDeg": round(trunk, 1)}
        leg_targets = {}
        for side, _thigh, shank, ankle in LEGS:
            elevation = _elevation(g[shank] @ self.offsets[ankle])
            target, rise = self._target(side, elevation, gate, dt)
            leg_targets[side] = target
            sensors[f"{side}ShankDeg"] = round(elevation, 1)
            sensors[f"{side}RiseDeg"] = None if rise is None else round(rise, 1)
        for side, _thigh, shank, ankle in LEGS:
            target = leg_targets[side]
            if self.seeded:
                self.weights[side] += float(np.clip(target - self.weights[side], -step, step))
            else:
                self.weights[side] = target
        arm_step = ARM_WEIGHT_RATE_PER_S * dt
        for side, _upper, forearm, wrist in ARMS:
            elevation = _elevation(g[forearm] @ self.offsets[wrist])
            sensors[f"{side}ForearmDeg"] = round(elevation, 1)
            planted = self._arm_planted(side, elevation, dt)
            angle_gate = 1.0 if self.quadruped_start_calibrated else _ramp(-elevation, *ARM_SUPPORT_RAMP)
            target = gate * angle_gate * planted
            if self.seeded:
                self.arm_weights[side] += float(np.clip(target - self.arm_weights[side], -arm_step, arm_step))
            else:
                self.arm_weights[side] = target
        first = not self.seeded
        self.seeded = True

        before = {}
        for side, thigh, shank, _ankle in LEGS:
            before[side] = _elevation(g[thigh] @ self.offsets[shank])
            weight = self.weights[side]
            if weight <= 0.0:
                continue
            # WHY: a supported knee gets only a gentle correction. When lifted, its support
            # weight is zero and the network's lift trajectory passes through untouched.
            swing = _scaled(_rotation_between(g[thigh] @ self.offsets[shank], DOWN),
                            weight * SUPPORT_CORRECTION)
            new_thigh = swing @ g[thigh]
            local[thigh] = g[PARENTS[thigh]].T @ new_thigh
            local[shank] = new_thigh.T @ g[shank]          # shank keeps its (sensed) global
            g = _globals(local)
        self._lay_feet(local)
        self._apply_calibrated_forearms(local)
        pelvis_roll = self._level_knees(local)
        self._flatten_hands(local)
        alpha = 1.0 if first else 1.0 - math.exp(-dt / SPINE_TIME_CONSTANT_S)
        self.spine_deg += alpha * (self._spine_target(local) - self.spine_deg)
        self._apply_spine(local, self.spine_deg)
        self.roll_deg += alpha * (self._roll_target(local) - self.roll_deg)
        self._apply_roll(local, self.roll_deg)
        # WHY: align once against the final shoulder position. Reapplying a 35% swing
        # before and after each trunk solve compounded the correction and amplified arm jitter.
        self._straighten_arms(local)
        self._align_calibrated_contacts(local)
        g = _globals(local)
        p = self._positions(g)
        support_errors = {}
        for side, _thigh, _shank, _ankle in LEGS:
            if self.weights[side] <= 0.5:
                continue
            arm_side = next((arm for arm in ARMS if arm[0] == side), None)
            if arm_side is None or self.arm_weights[side] <= 0.5:
                continue
            _name, _upper, _forearm, wrist = arm_side
            # WHY: the calibrated solve uses the actual FK wrist; a straight-arm
            # approximation can report a gap when both surfaces already coincide.
            palm_y = float(p[wrist, 1]) - HAND_CONTACT_M
            knee_index = 4 if side == "left" else 5
            knee_y = float(p[knee_index, 1]) - KNEE_CONTACT_M
            support_errors[side] = round(float(palm_y - knee_y), 3)
        diag = {"enabled": True, "gate": round(gate, 3),
                "quadrupedStartPoseCalibrated": self.quadruped_start_calibrated,
                "quadrupedStartPoseCaptured": calibrated_start,
                "armWeights": {k: round(v, 3) for k, v in self.arm_weights.items()},
                "spineDeg": round(self.spine_deg, 1), "spineRollDeg": round(self.roll_deg, 1),
                "pelvisRollDeg": round(pelvis_roll, 1),
                "weights": {k: round(v, 3) for k, v in self.weights.items()},
                "baselineDeg": {k: None if v is None else round(v, 1) for k, v in self.baseline.items()},
                "sensorElevationDeg": sensors,
                "supportPlaneErrorM": support_errors,
                "thighElevationDeg": {side: {"network": round(before[side], 1),
                                             "applied": round(_elevation(g[thigh] @ self.offsets[shank]), 1)}
                                      for side, thigh, shank, _a in LEGS}}
        return local, diag
