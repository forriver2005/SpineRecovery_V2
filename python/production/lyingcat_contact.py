"""Four-point kneeling support constraint for the lying-cat exercise.

Measured: forearms, shanks, waist.  Unobserved: upper arms, thighs, upper spine,
hands and feet.  Before capture, palms and knees are brought to one support plane;
after capture, their full three-dimensional positions are rigid anchors:

* A limb only counts as a support when its own sensor says so (forearm pointing
  down, shank about horizontal).  A lifted limb is released smoothly and keeps
  its network / measured pose.
* Forearms and shanks keep the calibrated measurement (passed in as
  ``measured``); they are never forced vertical.
* Supporting thighs are aimed straight down (knee under hip) and supporting
  upper arms continue the measured forearm (straight elbow).  Shanks are levelled and the
  palm / foot dorsum laid flat.
* The pelvis keeps its calibrated heading and roll while sharing a bounded
  portion of the waist sensor's cat/cow pitch.  The fixed knees absorb the hip
  displacement, so lumbar bend is distributed across pelvis and spine1.
* The remaining height difference between hands and knees is absorbed by pitching the
  upper spine (joints 6 and 9, above the waist sensor) -- the cat/cow degree of
  freedom -- instead of slanting the limbs.  Only a residual beyond the spine
  limit is closed by tilting the upper arms / thighs.

2026-11-19 rewrite: the previous version forced both forearms vertical and
reached the plane by slanting thighs ~45 deg and upper arms ~40 deg on the real
recording unity_20261116_195301 (see recordings/action_eval_20261119).

2026-11-21 (baseline = git 420afe8, the rule behind the 2026-11-20 live
recordings; legs, pelvis and spine solving are unchanged from it):

* Support weights are seeded from their targets on the first frame after a
  reset.  run.py resets the rule on every start-pose rebase; ramping from 0
  then showed ~5 frames of the raw network legs (knees 20 cm off the mat live).
* Arm twist is distributed instead of piling up at the elbow: the upper arm is
  rolled about its own bone axis so the elbow's local twist stays within
  ELBOW_TWIST_MAX_DEG (no joint position moves; forearm global = sensor).
* Palm flattening keeps the wrist swing (dorsiflexion, needed for a flat palm)
  but caps the wrist's twist about the forearm axis at WRIST_TWIST_MAX_DEG and
  skips near-180 deg requests (ill-conditioned; they flipped the hand).
* No knee/shank latch and no positional contact anchors (the intermediate
  2026-11-20 version, analysis/lyingcat_variants/v6_knee_latch_20261121.py,
  lifted knees by up to 19 cm and bent elbows ~45 deg).

2026-11-21 (b): pelvis/hips move, palms held by the trunk (snapshot of the
step before: analysis/lyingcat_variants/v7_twist_only_20261121.py):

* The pelvis follows the full network/waist pitch (PELVIS_FOLLOW 0.3 -> 1.0).
  At 0.3 the pelvis moved 9-10 deg while the waist sensor moved 31 deg: the
  hips and thighs looked frozen and all of cat/cow sat in one waist kink.
* Knees: once four-point support has been stable for STABLE_S, each knee is
  latched directly under its hip.  Every frame the thigh is aimed so the knee
  keeps that spot horizontally (Unity/the renderer ground the body vertically,
  so the knee height follows the hip); the shank keeps its level global, so
  the knee angle follows the thigh.  No XYZ lock, no shank lock.
* Palms: latched at the same moment.  With the palm fixed, the measured
  forearm tilt says where the shoulder must be
  (shoulder = palm - arm_length * forearm_direction).  spine2/spine3 pitch and
  a small spine3 roll are solved for that shoulder target (fore-aft + each
  shoulder's height) instead of the old height-only 1-DOF pitch, which moved
  the shoulders fore-aft and slid the straight-arm hands 9-19 cm.  A bounded
  (<= ARM_BEND_MAX_DEG) upper-arm swing closes the rest; the elbow twist cap
  then removes any roll it introduced.
* Spine1 global stays the waist sensor; the pelvis-spine1 bend is unchanged.
"""
from __future__ import annotations

import math

import numpy as np

from production.arm_prior import PARENTS, _globals, _rotation_between, _scaled
from production.bridge_contact import _ramp, _rest_offsets, _unit

WEIGHT_RATE_PER_S = 4.0
SPINE_TIME_CONSTANT_S = 0.03         # solve is warm-started; 0.10 s lagged cat/cow by ~2 cm at the palms
MAX_SPINE_DEG = 55.0              # each upper-back segment may share the cat/cow bend
MAX_TOTAL_SPINE_PITCH_DEG = 85.0  # let the full back participate before arm compensation
LUMBAR_MOTION_GAIN = 1.4
LUMBAR_SMALL_ANGLE_GAIN = 1.5     # boosts small waist swings when worn higher near the arch apex
LUMBAR_SOFT_KNEE_DEG = 32.0       # smoothly tapers extra boost to 1:1 so genuine deep arches are never capped
MAX_HAND_ANCHOR_ERROR_M = 0.15
# Shape the network's sagittal pelvis pitch with a high ceiling so genuine deep arches are not clipped.
PELVIS_SLOW_TIME_CONSTANT_S = 6.0
PELVIS_FOLLOW = 0.9
MAX_PELVIS_BEND_DEG = 35.0
# Forearm elevation (deg, negative = pointing down) -> support weight target.
ARM_SUPPORT_RAMP = (30.0, 50.0)      # -elevation 30 deg: lifted, 50 deg and steeper: on the mat
# |shank elevation| -> support weight target (knee and foot on the mat when the shank is level).
LEG_RELEASE_RAMP = (25.0, 40.0)
MIN_RESIDUAL_SINE = -1.0
MAX_RESIDUAL_SINE = -0.5             # residual closing never tilts a support segment above 30 deg from horizontal
SENSED = {"lw": 18, "rw": 19, "ls": 4, "rs": 5}
ARMS = (("left", 16, 18, 20, 22), ("right", 17, 19, 21, 23))       # side, upper arm, forearm, wrist, hand
LEGS = (("left", 1, 4, 7, 10), ("right", 2, 5, 8, 11))             # side, thigh, shank, ankle, foot
DOWN = np.array([0.0, -1.0, 0.0])
UP = np.array([0.0, 1.0, 0.0])
# Local twist limits along the arm (deg).  The forearm sensor's roll relative to
# the straight-aimed upper arm is ~25 deg on the real recordings; humeral rotation
# (shoulder) absorbs it so the elbow hinge carries almost no twist.
ELBOW_TWIST_MAX_DEG = 8.0
WRIST_TWIST_MAX_DEG = 12.0
MAX_FLATTEN_DEG = 150.0              # larger palm-flattening requests are ill-conditioned: skip them
# Contact latching (knees under hips, palms) once four-point support is stable.
STABLE_S = 0.5
KNEE_LEAK_S = 20.0
HAND_LEAK_S = 60.0
SPINE_SMOOTH_DEG = 0.15        # regulariser: penalise spine2 vs spine3 disagreement (per deg, in m)
MAX_ROLL_DEG = 15.0
ROLL_REG = 0.05
HEIGHT_WEIGHT = 4.0                  # shoulder-height residual weight vs fore-aft (palms on the mat); 2 -> 4 2026-11-23: 044417 cat lifted the left palm 3-4 cm
# Waist neutral (2026-11-23): the waist sensor's absolute pitch in the neutral hold depends on where on
# the curved back it sits (13 deg on 230158, 7 deg on 004720), so cat/cow is taken RELATIVE to the
# first NEUTRAL_CAPTURE_S of stable four-point support after a reset (run.py resets at the start-pose
# rebase, right after the cat_neutral hold): that reading is mapped to a straight back (spine1 bone
# along spine1-joint -> shoulders), the change from it is applied 1:1.
NEUTRAL_CAPTURE_S = 1.0
NEUTRAL_TIME_CONSTANT_S = 0.15


def _twist_angle(rotation, axis):
    """Twist (deg) of ``rotation`` about unit ``axis`` (child frame), swing-twist split."""
    w = 0.5 * math.sqrt(max(0.0, 1.0 + float(np.trace(rotation))))
    v = np.array([rotation[2, 1] - rotation[1, 2], rotation[0, 2] - rotation[2, 0],
                  rotation[1, 0] - rotation[0, 1]])
    if w > 1e-6:
        v = v / (4.0 * w)
    else:                                    # 180 deg rotation: axis from the symmetric part
        sym = 0.5 * (rotation + np.eye(3))
        v = sym[int(np.argmax(np.diag(sym)))]
        v = v / max(np.linalg.norm(v), 1e-12)
    angle = 2.0 * math.degrees(math.atan2(float(v @ axis), w))
    return (angle + 180.0) % 360.0 - 180.0


def _axis_rotation(axis, degrees):
    axis = _unit(np.asarray(axis, dtype=np.float64))
    a = math.radians(degrees)
    k = np.array([[0, -axis[2], axis[1]], [axis[2], 0, -axis[0]], [-axis[1], axis[0], 0]])
    return np.eye(3) + math.sin(a) * k + (1 - math.cos(a)) * k @ k


def _shaped_motion_deg(raw_delta_deg: float, small_angle_gain: float, max_output_deg: float) -> float:
    """Soft-knee mapping from raw pitch delta to applied delta (boosts small swings, caps large ones)."""
    if max_output_deg <= 1e-6 or small_angle_gain <= 0.0:
        return 0.0
    return float(max_output_deg * math.tanh(small_angle_gain * raw_delta_deg / max_output_deg))


def _elevation(direction):
    return math.degrees(math.asin(float(np.clip(_unit(direction)[1], -1.0, 1.0))))


def _parent_global(local: np.ndarray, joint: int) -> np.ndarray:
    """Return the current global rotation of ``joint``'s parent without traversing other limbs.

    Args:
        local: Current 24-joint local rotation matrices, including earlier contact corrections.
        joint: Child joint whose parent transform is needed.

    Returns:
        The parent's global rotation, or identity for the root joint.
    """
    # WHY: Contact restoration changes joints in sequence; a full 24-joint FK for each edit
    # recomputes unrelated limbs while the ancestor chain alone gives the same parent rotation.
    ancestors = []
    parent = PARENTS[joint]
    while parent >= 0:
        ancestors.append(parent)
        parent = PARENTS[parent]
    if not ancestors:
        return np.eye(3)
    rotation = local[ancestors.pop()]
    while ancestors:
        rotation = rotation @ local[ancestors.pop()]
    return rotation


class LyingCatContact:
    def __init__(self) -> None:
        self.offsets = _rest_offsets()
        self.reset("init")

    def reset(self, reason: str) -> None:
        self.weights = {"leftArm": 0.0, "rightArm": 0.0, "leftLeg": 0.0, "rightLeg": 0.0}
        self.spine_ab = np.zeros(3)           # spine2 pitch, spine3 pitch, spine3 roll (deg)
        self.pelvis_slow_deg = None
        self.pelvis_reference = None           # calibrated global pelvis orientation for cat/cow
        self.stable_s = 0.0
        self.hand_anchors_disabled = False
        self.knee_anchor = None
        self.hand_anchor = None
        self.world_root = None             # Unity-world origin while all four contacts are planted
        self.last_pose = None
        self.seeded = False
        self.reason = reason
        self.neutral_offset_deg = 0.0       # applied spine1 pitch offset (deg, + = headward up)
        self.neutral_samples = []           # wanted offsets during the capture window
        self.neutral_target_deg = None      # frozen once the capture window is over
        self.neutral_s = 0.0
        self.roll_target_deg = None
        self.neutral_applied_deg = 0.0
        self.neutral_pitch = []             # spine1 (waist) bone pitch during the capture window
        self.roll_samples = []              # wanted spine1 roll offsets during the capture window
        self.roll_offset_deg = 0.0
        self.roll_applied_deg = 0.0
        self.sensor_delta_deg = 0.0
        self.lumbar_gain_extra_deg = 0.0

    # ------------------------------------------------------------------ helpers
    def _positions(self, g) -> np.ndarray:
        p = np.zeros((24, 3), dtype=np.float64)
        for joint in range(1, 24):
            p[joint] = p[PARENTS[joint]] + g[PARENTS[joint]] @ self.offsets[joint]
        return p

    def stabilize_root_translation(self, root_translation, local=None, floor=None):
        """Keep planted contact points at their captured world origin.

        Args:
            root_translation: Floor-corrected Unity root position, or None before tracking.
            local: Final SMPL pose in the rebased model frame, when available.
            floor: Skin contact sampler used to place the rebased support plane.

        Returns:
            A separate root vector fixed in XYZ after four-point capture.
        """
        # Legacy callers without a final pose retain their supplied origin.
        root = (np.zeros(3, dtype=np.float32) if root_translation is None
                else np.asarray(root_translation, dtype=np.float32).reshape(3).copy())
        # A model rebase changes its translation origin. Place the final contact
        # skin on world zero once, instead of adding the pre-rebase floor offset.
        if self.world_root is None and local is not None and floor is not None:
            heights = floor.contact_heights("lyingcat", np.asarray(local))
            root[[0, 2]] = 0.0
            root[1] = -float(np.median(list(heights.values())))
        if self.hand_anchor is None or self.knee_anchor is None:
            return root
        # 2. Fix the origin once the four-point contact rule has captured its targets.
        # WHY: Those anchors are root-relative; a later support-centroid shift
        # would otherwise move every planted point in world space.
        if self.world_root is None:
            self.world_root = root.copy()
        root[:] = self.world_root
        return root

    @staticmethod
    def _set_global(local, g, joint, new_global, keep_child):
        """Give ``joint`` a new global rotation; ``keep_child`` keeps its global rotation."""
        local[joint] = g[PARENTS[joint]].T @ new_global
        local[keep_child] = new_global.T @ g[keep_child]

    def _aim(self, local, g, joint, child, wanted, weight):
        """Swing ``joint`` so its bone (towards ``child``) points along ``wanted``, by ``weight``."""
        if weight <= 0.0:
            return
        direction = g[joint] @ self.offsets[child]
        swing = _scaled(_rotation_between(direction, wanted), weight)
        self._set_global(local, g, joint, swing @ g[joint], child)

    @staticmethod
    def _anchor(local, measured, labels):
        if measured is None or labels is None:
            return local
        overrides = {SENSED[label]: np.asarray(measured[index], dtype=np.float64)
                     for index, label in enumerate(labels) if label in SENSED}
        result = local.copy()
        for joint in sorted(overrides):
            result[joint] = _parent_global(result, joint).T @ overrides[joint]
        return result

    def _headward(self, g, p):
        headward = p[12] - p[0]
        headward[1] = 0.0
        if np.linalg.norm(headward) < 0.2:
            headward = g[0] @ UP
            headward[1] = 0.0
        if np.linalg.norm(headward) < 1e-6:
            headward = np.array([0.0, 0.0, 1.0])
        return _unit(headward)

    def _stabilise_pelvis(self, local, support, dt):
        """Bound pelvis pitch around its reference while preserving sensed child globals."""
        g = _globals(local)
        head = g[0] @ UP
        current = _elevation(head)
        if self.pelvis_reference is None and self.stable_s >= STABLE_S and min(self.weights.values()) > 0.95:
            # Capture the neutral quadruped root once.  The model's root orientation
            # drifted by large angles during cat/cow, making the whole skeleton look
            # like it translated even though rootTranslation stayed zero.
            self.pelvis_reference = g[0].copy()
        if self.pelvis_reference is not None:
            # Keep reference heading/roll, but let the pelvic shell share a
            # bounded sagittal bend instead of forcing all motion into spine1.
            reference_head = self.pelvis_reference @ UP
            reference_pitch = _elevation(reference_head)
            raw_delta = current - reference_pitch
            bend = _shaped_motion_deg(raw_delta, PELVIS_FOLLOW, MAX_PELVIS_BEND_DEG) * support
            horizontal = reference_head.copy()
            horizontal[1] = 0.0
            if np.linalg.norm(horizontal) < 1e-6:
                horizontal = g[0] @ UP
                horizontal[1] = 0.0
            horizontal = _unit(horizontal)
            applied = reference_pitch + bend
            angle = math.radians(applied)
            wanted = math.cos(angle) * horizontal + math.sin(angle) * UP
            keep = {joint: g[joint].copy() for joint in (3, 4, 5, 18, 19)}
            # WHY: Starting from the calibrated root rejects yaw/roll drift;
            # only the measured cat/cow pitch is allowed to move the pelvis.
            local[0] = _rotation_between(reference_head, wanted) @ self.pelvis_reference
            self._restore(local, keep)
            return current, applied
        alpha = 1.0 - math.exp(-dt / PELVIS_SLOW_TIME_CONSTANT_S)
        if self.pelvis_slow_deg is None:
            self.pelvis_slow_deg = current
        self.pelvis_slow_deg += alpha * (current - self.pelvis_slow_deg)
        desired = self.pelvis_slow_deg + PELVIS_FOLLOW * (current - self.pelvis_slow_deg)
        delta = support * (desired - current)
        horizontal = head.copy()
        horizontal[1] = 0.0
        if support <= 0.0 or abs(delta) < 1e-6 or np.linalg.norm(horizontal) < 1e-6:
            return current, current
        horizontal = _unit(horizontal)
        angle = math.radians(current + delta)
        wanted = math.cos(angle) * horizontal + math.sin(angle) * UP
        keep = {joint: g[joint].copy() for joint in (3, 4, 5)}
        local[0] = _rotation_between(head, wanted) @ local[0]
        self._restore(local, keep)
        return current, current + delta

    def _spine1_pitch(self, g):
        """Elevation (deg) of the spine1 bone (spine1 joint -> spine2 joint)."""
        return _elevation(g[3] @ self.offsets[6])

    @staticmethod
    def _spine1_roll(g):
        """Elevation (deg) of spine1's lateral (SMPL x) axis: 0 = trunk level side to side."""
        return _elevation(g[3][:, 0])

    @staticmethod
    def _follow(current, samples, frozen, dt):
        target = frozen if frozen is not None else float(np.mean(samples))
        if len(samples) == 1 and frozen is None:
            return target                                   # first estimate: start there, no ramp from 0
        return current + (1.0 - math.exp(-dt / NEUTRAL_TIME_CONSTANT_S)) * (target - current)

    def _apply_neutral(self, local, support, dt):
        """Pitch spine1 (= the waist sensor) by the neutral offset; forearms keep their measured globals.

        Spine2/3 ride on spine1 and are re-solved afterwards for the palms, so the change of the waist
        reading from the neutral hold shows up 1:1 as lumbar bend, independent of where on the back
        the sensor sits."""
        if self.neutral_samples:
            self.neutral_offset_deg = self._follow(self.neutral_offset_deg, self.neutral_samples,
                                                   self.neutral_target_deg, dt)
            self.roll_offset_deg = self._follow(self.roll_offset_deg, self.roll_samples,
                                                self.roll_target_deg, dt)
        # Once the four-point neutral hold is captured, keep the waist's cat/cow
        # signal active even if a limb's contact detector briefly releases.
        # Before capture, retain support weighting so a non-neutral transition
        # cannot be mistaken for the neutral reference.
        neutral_weight = 1.0 if self.neutral_target_deg is not None else support
        self.neutral_applied_deg = neutral_weight * self.neutral_offset_deg
        self.roll_applied_deg = neutral_weight * self.roll_offset_deg
        g = _globals(local)
        if self.neutral_pitch:
            self.sensor_delta_deg = self._spine1_pitch(g) - float(np.mean(self.neutral_pitch))
        else:
            self.sensor_delta_deg = 0.0
        shaped_delta = _shaped_motion_deg(
            self.sensor_delta_deg, LUMBAR_SMALL_ANGLE_GAIN, LUMBAR_SOFT_KNEE_DEG
        )
        # Never attenuate below the genuine sensor reading when the user arches high.
        if abs(shaped_delta) < abs(self.sensor_delta_deg):
            shaped_delta = self.sensor_delta_deg
        self.lumbar_gain_extra_deg = neutral_weight * (shaped_delta - self.sensor_delta_deg)
        # Positive effective_offset pitches spine1 headward UP (-angle about UP x head).
        effective_offset = self.neutral_applied_deg + self.lumbar_gain_extra_deg
        if abs(effective_offset) < 1e-6 and abs(self.roll_applied_deg) < 1e-6:
            return
        head = self._headward(g, self._positions(g))
        axis = np.cross(UP, head)                       # +angle about it pitches headward DOWN
        keep = {joint: g[joint].copy() for joint in (18, 19)}
        new3 = _axis_rotation(axis, -effective_offset) @ g[3]
        # roll about the head direction; its sign sets which way the lateral axis rises
        side = 1.0 if float(np.cross(head, new3[:, 0])[1]) >= 0.0 else -1.0
        new3 = _axis_rotation(head, side * self.roll_applied_deg) @ new3
        local[3] = g[0].T @ new3
        self._restore(local, keep)

    def _capture_neutral(self, local, dt):
        """Record the neutral waist pitch and roll right after reset without adding a fake hump.

        The start-pose reset already aligns the waist to the flat quadruped template, where SMPL's
        rest spine1->spine2 bone naturally dips ~11 deg below the shoulder chord; forcing it onto
        the chord pitched spine1 up and spine2/3 down, pre-arching the back by ~17 deg at reset.
        """
        if self.neutral_target_deg is not None or self.stable_s <= 0.0:
            return
        g = _globals(local)
        unshifted = self._spine1_pitch(g) - self.neutral_applied_deg - self.lumbar_gain_extra_deg
        self.neutral_samples.append(0.0)
        self.neutral_pitch.append(unshifted)
        # a level trunk in the neutral hold: the waist sensor's side tilt then is mounting (2026-11-23:
        # worn at the front 044239/044417 read 9-14 deg, spine3 roll then sat on its 15 deg cap)
        self.roll_samples.append(-(self._spine1_roll(g) - self.roll_applied_deg))
        self.neutral_s += dt
        if self.neutral_s >= NEUTRAL_CAPTURE_S:
            self.neutral_target_deg = float(np.mean(self.neutral_samples))
            self.roll_target_deg = float(np.mean(self.roll_samples))

    @staticmethod
    def _restore(local, globals_by_joint):
        for joint in sorted(globals_by_joint):
            local[joint] = _parent_global(local, joint).T @ globals_by_joint[joint]

    # ------------------------------------------------------------------ steps
    def _update_weights(self, g, dt):
        step = WEIGHT_RATE_PER_S * dt
        targets, elevations = {}, {}
        for side, _upper, forearm, wrist, _hand in ARMS:
            elevation = _elevation(g[forearm] @ self.offsets[wrist])
            elevations[f"{side}Forearm"] = round(elevation, 1)
            targets[f"{side}Arm"] = _ramp(-elevation, *ARM_SUPPORT_RAMP)
        for side, _thigh, shank, ankle, _foot in LEGS:
            elevation = _elevation(g[shank] @ self.offsets[ankle])
            elevations[f"{side}Shank"] = round(elevation, 1)
            targets[f"{side}Leg"] = 1.0 - _ramp(abs(elevation), *LEG_RELEASE_RAMP)
        for key, target in targets.items():
            if not self.seeded:
                # First frame after a reset: the previous output (same action) was
                # already constrained, so start at the sensed support state instead of 0.
                self.weights[key] = target
            else:
                self.weights[key] += float(np.clip(target - self.weights[key], -step, step))
        self.seeded = True
        return elevations

    def _update_stability(self, dt):
        """Track initial support stability without releasing captured contacts."""
        if min(self.weights.values()) > 0.95:
            self.stable_s += dt
        else:
            # A sensor-derived contact weight can drop as the arm angle changes
            # during cat/cow.  Preserve the already captured palm and knee points.
            self.stable_s = 0.0

    def _level_legs(self, local):
        """Level each supported shank using the unchanged global thigh and shank poses."""
        g = _globals(local)
        for side, thigh, shank, ankle, foot in LEGS:
            weight = self.weights[f"{side}Leg"]
            if weight <= 0.0:
                continue
            direction = _unit(g[shank] @ self.offsets[ankle])
            level = direction.copy()
            level[1] = 0.0
            if np.linalg.norm(level) < 0.2:
                continue
            level = _unit(level)
            new_shank = _scaled(_rotation_between(direction, level), weight) @ g[shank]
            local[shank] = g[thigh].T @ new_shank
            # The ankle is unobserved: lay the foot back along the shank (dorsum on the mat).
            ankle_global = new_shank @ local[ankle]
            foot_vector = ankle_global @ self.offsets[foot]
            new_ankle = _scaled(_rotation_between(foot_vector, level), weight) @ ankle_global
            local[ankle] = new_shank.T @ new_ankle
            local[foot] = local[foot] @ _scaled(local[foot].T, weight)
            # WHY: Each leg is a separate branch, so this edit cannot change the other leg's globals.

    def _vertical_supports(self, local, kinds):
        """Thighs straight down (knee under hip); upper arms continue the measured
        forearm (straight elbow, shoulder over the hand)."""
        for kind in kinds:
            limbs = ARMS if kind == "Arm" else LEGS
            for side, segment, child, grandchild, _b in limbs:
                g = _globals(local)
                wanted = DOWN if kind == "Leg" else _unit(g[child] @ self.offsets[grandchild])
                self._aim(local, g, segment, child, wanted, self.weights[f"{side}{kind}"])

    def _support_heights(self, local):
        p = self._positions(_globals(local))
        arm_w = np.array([self.weights["leftArm"], self.weights["rightArm"]])
        leg_w = np.array([self.weights["leftLeg"], self.weights["rightLeg"]])
        hands = np.array([p[20, 1], p[21, 1]])
        knees = np.array([p[4, 1], p[5, 1]])
        hand = float(arm_w @ hands / arm_w.sum()) if arm_w.sum() > 1e-6 else None
        knee = float(leg_w @ knees / leg_w.sum()) if leg_w.sum() > 1e-6 else None
        return hand, knee

    def _spine_target(self, local, axis):
        """Spine pitch (deg) that puts the straight-arm hands on the knee plane.

        Closed form per candidate: pitching spine2 (joint 6) and spine3 (joint 9)
        by half the angle each moves a shoulder s to
        p6 + R(p9 - p6) + R R (s - p9).  With a straight elbow along the kept
        forearm, the wrist sits (upper + forearm length) * forearm sine below it.
        """
        g = _globals(local)
        p = self._positions(g)
        _, knee = self._support_heights(local)
        arm_w = np.array([self.weights["leftArm"], self.weights["rightArm"]])
        arm_w = arm_w / max(arm_w.sum(), 1e-9)
        drops = []
        for _side, upper, forearm, wrist, _hand in ARMS:
            along = g[forearm] @ self.offsets[wrist]
            drops.append(float(np.linalg.norm(self.offsets[forearm])) * float(_unit(along)[1]) + float(along[1]))
        drops = np.asarray(drops)

        def gap(degrees):
            half = _axis_rotation(axis, degrees / 2.0)
            full = half @ half
            base = p[6] + half @ (p[9] - p[6])
            shoulders = np.array([(base + full @ (p[joint] - p[9]))[1] for joint in (16, 17)])
            return float(arm_w @ (shoulders + drops)) - knee

        lo, hi = -MAX_SPINE_DEG, MAX_SPINE_DEG
        f_lo, f_hi = gap(lo), gap(hi)
        if f_lo * f_hi > 0.0:
            return lo if abs(f_lo) < abs(f_hi) else hi
        for _ in range(18):
            mid = 0.5 * (lo + hi)
            f_mid = gap(mid)
            if f_mid * f_lo <= 0.0:
                hi = mid
            else:
                lo, f_lo = mid, f_mid
        return 0.5 * (lo + hi)

    def _close_residual(self, local, floor):
        """Tilt support segments only as much as needed to put palms/knees on ``floor``."""
        specs = [("Arm", side, upper, forearm, wrist) for side, upper, forearm, wrist, _ in ARMS]
        specs += [("Leg", side, thigh, shank, shank) for side, thigh, shank, _a, _f in LEGS]
        for kind, side, segment, child, contact in specs:
            weight = self.weights[f"{side}{kind}"]
            if weight <= 0.0:
                continue
            g = _globals(local)
            p = self._positions(g)
            vector = g[segment] @ self.offsets[child]
            length = float(np.linalg.norm(vector))
            below = p[contact, 1] - p[child, 1]          # forearm drop below the elbow (0 for the knee)
            sine = (floor - below - p[segment, 1]) / max(length, 1e-9)
            sine = float(np.clip(sine, MIN_RESIDUAL_SINE, MAX_RESIDUAL_SINE))
            heading = vector.copy()
            heading[1] = 0.0
            if np.linalg.norm(heading) < 1e-6:
                heading = self._headward(g, p) * (1.0 if kind == "Arm" else -1.0)
            heading = _unit(heading)
            wanted = math.sqrt(max(0.0, 1.0 - sine * sine)) * heading + sine * UP
            self._aim(local, g, segment, child, wanted, weight)

    def _flatten_hands(self, local):
        # In SMPL's zero pose the wrist->hand axis follows the fingers and local
        # -Y is the palm-facing direction.  On the mat the fingers point toward
        # the head while the palm faces down.
        g = _globals(local)
        p = self._positions(g)
        target = self._basis(self._headward(g, p), DOWN)
        for side, _upper, forearm, wrist, hand in ARMS:
            weight = self.weights[f"{side}Arm"]
            if weight <= 0.0:
                continue
            source = self._basis(_unit(self.offsets[hand]), DOWN)
            wanted_local = g[forearm].T @ (target @ source.T)
            # Keep the swing (wrist dorsiflexion lays the palm flat) but cap the
            # wrist's roll about the forearm axis: a large wrist twist is what
            # makes the SMPL forearm skin look wrung.
            axis = _unit(self.offsets[hand])
            twist = _twist_angle(wanted_local, axis)
            capped = float(np.clip(twist, -WRIST_TWIST_MAX_DEG, WRIST_TWIST_MAX_DEG))
            wanted_local = wanted_local @ _axis_rotation(axis, capped - twist)
            change = local[wrist].T @ wanted_local
            angle = math.degrees(math.acos(float(np.clip((np.trace(change) - 1.0) / 2.0, -1.0, 1.0))))
            if angle > MAX_FLATTEN_DEG:
                continue
            local[wrist] = local[wrist] @ _scaled(change, weight)
            local[hand] = local[hand] @ _scaled(local[hand].T, weight)

    def _limit_elbow_twist(self, local):
        """Move the elbow's excess local twist into a roll of the upper arm about its own bone.

        The upper arm is unobserved; rolling it about its own axis moves no joint
        position (elbow and, with the forearm global kept, the wrist stay put), so
        hand contact, forearm direction and spine are untouched.  Only the
        elbow's local roll and the shoulder's (humeral rotation) change.
        """
        for side, upper, forearm, wrist, _hand in ARMS:
            weight = self.weights[f"{side}Arm"]
            if weight <= 0.0:
                continue
            g = _globals(local)
            fore_global = g[forearm].copy()
            bone = _unit(self.offsets[forearm])          # upper-arm bone, upper-arm frame
            axis = _unit(self.offsets[wrist])            # forearm bone, forearm frame

            def elbow_twist(phi):
                return _twist_angle(_axis_rotation(bone, phi).T @ local[forearm], axis)

            twist = elbow_twist(0.0)
            wanted = float(np.clip(twist, -ELBOW_TWIST_MAX_DEG, ELBOW_TWIST_MAX_DEG))
            goal = twist + weight * (wanted - twist)
            if abs(goal - twist) < 1e-3:
                continue
            # twist(phi) ~= twist(0) - phi for a near-straight elbow; refine by secant.
            phi0, f0 = 0.0, twist - goal
            phi1 = f0
            f1 = elbow_twist(phi1) - goal
            for _ in range(6):
                if abs(f1) < 0.05 or abs(f1 - f0) < 1e-9:
                    break
                phi0, phi1, f0 = phi1, phi1 - f1 * (phi1 - phi0) / (f1 - f0), f1
                f1 = elbow_twist(phi1) - goal
            if abs(f1) > abs(f0) and abs(phi1) > 90.0:
                continue
            local[upper] = local[upper] @ _axis_rotation(bone, phi1)
            local[forearm] = (g[PARENTS[upper]] @ local[upper]).T @ fore_global

    # --------------------------------------------------------------- legs
    def _legs(self, local, dt):
        """Aim each thigh at its fixed knee point; the measured shank keeps its global."""
        for side, thigh, shank, _ankle, _foot in LEGS:
            weight = 1.0 if self.knee_anchor is not None else self.weights[f"{side}Leg"]
            g = _globals(local)
            p = self._positions(g)
            length = float(np.linalg.norm(self.offsets[shank]))
            under_hip = p[thigh] + length * DOWN
            if self.knee_anchor is None:
                wanted = DOWN
            else:
                # Use the full captured 3D point.  The old horizontal-only target
                # let knee height follow the hip, and the leak slowly walked the
                # supposedly planted knees toward the moving pelvis.
                delta = self.knee_anchor[shank] - p[thigh]
                dist = float(np.linalg.norm(delta))
                if dist > length:
                    delta *= length / dist
                wanted = delta
            self._aim(local, g, thigh, shank, _unit(wanted), weight)

    # --------------------------------------------------------------- spine
    def _arm_lengths(self):
        return [float(np.linalg.norm(self.offsets[f]) + np.linalg.norm(self.offsets[w]))
                for _s, _u, f, w, _h in ARMS]

    def _rot9(self, axis, head, a, b, c):
        """Global rotation added at spine3: pitch a+b about ``axis`` after roll c about ``head``."""
        return _axis_rotation(axis, a + b) @ _axis_rotation(head, c)

    def _shoulders(self, p, axis, a, b, c=0.0, head=None):
        ra = _axis_rotation(axis, a)
        r9 = _axis_rotation(axis, a + b) if head is None else self._rot9(axis, head, a, b, c)
        p9 = p[6] + ra @ (p[9] - p[6])
        return np.array([p9 + r9 @ (p[j] - p[9]) for j in (16, 17)])

    def _solve_spine(self, local, axis, head):
        """(spine2, spine3) pitch putting the straight-arm shoulders over the latched palms."""
        g = _globals(local)
        p = self._positions(g)
        arm_w = np.array([self.weights["leftArm"], self.weights["rightArm"]])
        arm_w = arm_w / max(arm_w.sum(), 1e-9)
        lengths = self._arm_lengths()
        fdirs = [_unit(g[f] @ self.offsets[w]) for _s, _u, f, w, _h in ARMS]
        targets = np.array([self.hand_anchor[w] - L * fd
                            for (_s, _u, _f, w, _h), L, fd in zip(ARMS, lengths, fdirs)])

        def residual(x):
            s = self._shoulders(p, axis, x[0], x[1], x[2], head)
            diff = s - targets
            e = arm_w @ diff
            return np.array([e @ head, arm_w[0] * diff[0, 1] * HEIGHT_WEIGHT, arm_w[1] * diff[1, 1] * HEIGHT_WEIGHT,
                             SPINE_SMOOTH_DEG * 0.01 * (x[0] - x[1]), ROLL_REG * 0.01 * x[2]])

        x = self.spine_ab.copy()
        lim = np.array([MAX_SPINE_DEG, MAX_SPINE_DEG, MAX_ROLL_DEG])
        for _ in range(8):
            r = residual(x)
            jac = np.zeros((5, 3))
            for k in range(3):
                dx = np.zeros(3)
                dx[k] = 0.5
                jac[:, k] = (residual(x + dx) - r) / 0.5
            step = np.linalg.solve(jac.T @ jac + 1e-6 * np.eye(3), -jac.T @ r)
            x = self._limit_spine_pitch_pair(np.clip(x + step, -lim, lim))
            if np.abs(step).max() < 0.02:
                break
        return x

    @staticmethod
    def _limit_spine_pitch_pair(solution):
        """Project spine2 and spine3 pitch onto the combined bend limit."""
        result = np.asarray(solution, dtype=np.float64).copy()
        total = float(result[0] + result[1])
        if abs(total) > MAX_TOTAL_SPINE_PITCH_DEG:
            correction = 0.5 * (abs(total) - MAX_TOTAL_SPINE_PITCH_DEG)
            result[:2] -= math.copysign(correction, total)
        return result

    def _max_hand_anchor_error(self, local, axis, head, solution):
        """Return maximum palm-to-target error for the proposed bounded spine pose."""
        g = _globals(local)
        p = self._positions(g)
        lengths = self._arm_lengths()
        fdirs = [_unit(g[f] @ self.offsets[w]) for _s, _u, f, w, _h in ARMS]
        targets = [self.hand_anchor[w] - length * direction
                   for (_s, _u, _f, w, _h), length, direction in zip(ARMS, lengths, fdirs)]
        shoulders = self._shoulders(p, axis, solution[0], solution[1], solution[2], head)
        return max(float(np.linalg.norm(shoulder - target))
                   for shoulder, target in zip(shoulders, targets))

    def _apply_spine(self, local, axis, head, a, b, c):
        g = _globals(local)
        new6 = _axis_rotation(axis, a) @ g[6]
        new9 = self._rot9(axis, head, a, b, c) @ g[9]
        local[6] = g[3].T @ new6
        local[9] = new6.T @ new9

    # --------------------------------------------------------------- arms
    @staticmethod
    def _arm_frame(bone_dir: np.ndarray, dorsum_hint: np.ndarray, sign_x: float) -> np.ndarray:
        """Build a right-handed SMPL arm frame whose +/-X bone follows ``bone_dir`` and +Y faces ``dorsum_hint``."""
        x_axis = _unit(sign_x * bone_dir)
        y_proj = dorsum_hint - float(np.dot(dorsum_hint, x_axis)) * x_axis
        if np.linalg.norm(y_proj) < 1e-6:
            fallback = np.array([0.0, 0.0, 1.0]) if abs(x_axis[2]) < 0.9 else np.array([1.0, 0.0, 0.0])
            y_proj = fallback - float(np.dot(fallback, x_axis)) * x_axis
        y_axis = _unit(y_proj)
        z_axis = _unit(np.cross(x_axis, y_axis))
        y_axis = _unit(np.cross(z_axis, x_axis))
        return np.column_stack((x_axis, y_axis, z_axis))

    def _hold_palms(self, local):
        """Solve each supporting arm with anatomical 2-bone IK to the latched palm.

        Keeping the forearm IMU fixed while aiming only the upper arm forced the
        elbow into anatomically impossible sideways bends and hyperextension,
        which visibly twisted the SMPL arm mesh.  Solving both segments in one
        twist-free anatomical plane keeps palms planted without elbow kinking,
        and respects support weight so a lifted arm releases cleanly.
        """
        g = _globals(local)
        p = self._positions(g)
        head = self._headward(g, p)
        right = _unit(np.cross(head, UP))
        for side, upper, forearm, wrist, _h in ARMS:
            weight = self.weights[f"{side}Arm"]
            if weight <= 0.0:
                continue
            g = _globals(local)
            p = self._positions(g)
            p_sh = p[upper]
            p_wr = self.hand_anchor[wrist]
            upper_len = float(np.linalg.norm(self.offsets[forearm]))
            fore_len = float(np.linalg.norm(self.offsets[wrist]))
            delta = p_wr - p_sh
            dist = float(np.linalg.norm(delta))
            if dist < 1e-6:
                continue
            arm_dir = delta / dist
            sign_x = 1.0 if side == "left" else -1.0
            # Anatomical flexion pole aligned with SMPL's pure 1-DOF elbow hinge
            # (outward in pronated quadruped = -Z in arm frame, so flexion has zero sideways bend).
            outward = -right if side == "left" else right
            pole = outward - float(np.dot(outward, arm_dir)) * arm_dir
            if np.linalg.norm(pole) < 1e-6:
                pole = -head - float(np.dot(-head, arm_dir)) * arm_dir
            pole = _unit(pole)
            if dist >= upper_len + fore_len - 1e-4:
                u_dir = arm_dir
                f_dir = arm_dir
            else:
                dist_eff = max(dist, abs(upper_len - fore_len) + 1e-4)
                cos_a = float(np.clip(
                    (upper_len * upper_len + dist_eff * dist_eff - fore_len * fore_len)
                    / (2.0 * upper_len * dist_eff),
                    -1.0, 1.0,
                ))
                sin_a = math.sqrt(max(0.0, 1.0 - cos_a * cos_a))
                p_el = p_sh + upper_len * (cos_a * arm_dir + sin_a * pole)
                u_dir = _unit(p_el - p_sh)
                f_dir = _unit(p_wr - p_el)
            # Align upper-arm and forearm rest bones to (u_dir, f_dir) with +Y (dorsum)
            # facing headward so the elbow carries zero sideways/twist distortion and
            # the wrist only needs clean dorsiflexion to lay the palm flat.
            u_rest = _unit(self.offsets[forearm])
            f_rest = _unit(self.offsets[wrist])
            u_rest_frame = self._arm_frame(u_rest, UP, sign_x)
            f_rest_frame = self._arm_frame(f_rest, UP, sign_x)
            wanted_upper = self._arm_frame(u_dir, head, sign_x) @ u_rest_frame.T
            wanted_fore = self._arm_frame(f_dir, head, sign_x) @ f_rest_frame.T
            new_upper = _scaled(wanted_upper @ g[upper].T, weight) @ g[upper]
            new_fore = _scaled(wanted_fore @ g[forearm].T, weight) @ g[forearm]
            local[upper] = g[PARENTS[upper]].T @ new_upper
            local[forearm] = new_upper.T @ new_fore

    @staticmethod
    def _basis(primary, secondary):
        primary = _unit(primary)
        secondary = secondary - float(np.dot(secondary, primary)) * primary
        secondary = _unit(secondary)
        return np.column_stack((primary, secondary, np.cross(primary, secondary)))

    # ------------------------------------------------------------------ entry
    def apply(self, local, dt, measured=None, labels=None):
        local = np.asarray(local, dtype=np.float64).copy()
        # The recurrent model emits an identity placeholder immediately after
        # reset. It is not a measured neutral pose and must not seed any state.
        if np.allclose(local, np.eye(3)[None], atol=1e-5):
            return (local if self.last_pose is None else self.last_pose.copy()), {
                "enabled": True, "waitingForModelPose": True}
        local = self._anchor(local, measured, labels)
        g = _globals(local)
        elevations = self._update_weights(g, dt)
        support = min(0.5 * (self.weights["leftArm"] + self.weights["rightArm"]),
                      0.5 * (self.weights["leftLeg"] + self.weights["rightLeg"]))
        if self.hand_anchor is not None and self.knee_anchor is not None:
            # Captured four-point anchors persist for the whole cat/cow sequence,
            # even when changing sensor angles make the contact classifier dip.
            support = 1.0
        self._update_stability(dt)
        pelvis_before, pelvis_after = self._stabilise_pelvis(local, support, dt)
        self._apply_neutral(local, support, dt)

        self._level_legs(local)
        self._legs(local, dt)
        g = _globals(local)
        # WHY: Spine contact solving is an additive correction around the model
        # pose.  Straightening joints 6 and 9 here erased the predicted cat/cow
        # curvature before the fixed-palm solver could preserve it.
        sensed = {joint: g[joint].copy() for joint in (18, 19)}
        g = _globals(local)
        p = self._positions(g)
        head = self._headward(g, p)
        axis = np.cross(UP, head)
        alpha = 1.0 - math.exp(-dt / SPINE_TIME_CONSTANT_S)
        if support <= 0.05:
            goal = np.zeros(3)
        elif self.hand_anchor is None:
            t = self._spine_target(local, axis)
            goal = np.array([t / 2.0, t / 2.0, 0.0])
        else:
            # Palms remain at their calibrated support-plane position. The trunk
            # solver may change shoulder position, while the arm solver adapts to
            # keep the wrist at this fixed target.
            goal = self._solve_spine(local, axis, head)
        self.spine_ab += alpha * (goal - self.spine_ab)
        self._apply_spine(local, axis, head, *(self.spine_ab * support))
        self._restore(local, sensed)
        self._vertical_supports(local, ("Arm",))

        _, floor = self._support_heights(local)
        if self.hand_anchor is not None:
            self._hold_palms(local)
        elif floor is not None:
            self._close_residual(local, floor)
        self._limit_elbow_twist(local)
        self._flatten_hands(local)

        if self.stable_s >= STABLE_S and self.hand_anchor is None:
            p = self._positions(_globals(local))
            self.hand_anchor = {w: p[w].copy() for w in (20, 21)}
            # knees latch directly under the hips (the pre-latch residual closing may
            # have slanted a thigh; latching that would bake the slant in)
            self.knee_anchor = {k: p[k].copy() for _h, k in ((1, 4), (2, 5))}

        self._capture_neutral(local, dt)
        g = _globals(local)
        p = self._positions(g)
        diag = {"enabled": True, "weights": {k: round(v, 3) for k, v in self.weights.items()},
                "handAnchorsDisabled": self.hand_anchors_disabled,
                "pelvisRootLocked": self.pelvis_reference is not None,
                "spineDeg": [round(float(v), 1) for v in self.spine_ab * support],
                "pelvisPitchDeg": {"network": round(pelvis_before, 1), "applied": round(pelvis_after, 1)},
                "sensorElevationDeg": elevations, "anchorsActive": self.hand_anchor is not None,
                "waistNeutral": {"offsetDeg": round(self.neutral_applied_deg, 1),
                                 "rollOffsetDeg": round(self.roll_applied_deg, 1),
                                 "captured": self.neutral_target_deg is not None,
                                 # waist pitch change from the neutral hold (+ = toward cat); a wear check:
                                 # 230158 (cat/cow visible) swings ~+7/-13 deg, 004720 only ~+1/-4
                                 "waistDeltaDeg": (round(self._spine1_pitch(g) - self.neutral_applied_deg
                                                         - float(np.mean(self.neutral_pitch)), 1)
                                                   if self.neutral_pitch else None),
                                 "sensorDeltaDeg": round(self.sensor_delta_deg, 1),
                                 "motionGainExtraDeg": round(self.lumbar_gain_extra_deg, 1)},
                "thighElevationDeg": {side: round(_elevation(g[thigh] @ self.offsets[shank]), 1)
                                      for side, thigh, shank, _a, _f in LEGS},
                "elbowTwistDeg": {side: round(_twist_angle(local[forearm], _unit(self.offsets[wrist])), 1)
                                  for side, _u, forearm, wrist, _h in ARMS},
                "wristTwistDeg": {side: round(_twist_angle(local[wrist], _unit(self.offsets[hand])), 1)
                                  for side, _u, _f, wrist, hand in ARMS}}
        if floor is not None:
            diag["supportPlaneM"] = round(floor, 3)
            diag["afterErrorCm"] = {name: round(100.0 * float(p[joint, 1] - floor), 1)
                                    for name, joint, key in (("leftWrist", 20, "leftArm"), ("rightWrist", 21, "rightArm"),
                                                             ("leftKnee", 4, "leftLeg"), ("rightKnee", 5, "rightLeg"))
                                    if self.weights[key] > 0.5}
        if self.hand_anchor is not None:
            diag["anchorErrorCm"] = {
                name: round(100.0 * float(np.linalg.norm(p[j] - anchors[j])), 1)
                for name, j, anchors in (("leftWrist", 20, self.hand_anchor), ("rightWrist", 21, self.hand_anchor),
                                         ("leftKnee", 4, self.knee_anchor), ("rightKnee", 5, self.knee_anchor))}
        self.last_pose = local.copy()
        return local, diag
