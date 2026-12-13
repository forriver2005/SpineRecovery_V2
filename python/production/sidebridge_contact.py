"""Side-bridge (forearm side plank) support rule.  Production: frame_chain.postprocess_output
applies it only for the actions sidebridge_left / sidebridge_right.

Correct exercise (user + doctor, 2026-11-25, replacing the legs-straight version of 2026-11-22): lying
on the support side, the support elbow under the shoulder with the forearm flat on the mat pointing
forward, thighs in line with the trunk, both knees bent ~90 deg with the shanks folded BACKWARD and
stacked, the top arm along the body with the hand on the thigh.  The hips lift off the mat until head,
trunk and thighs form one line (pivoting about the support knee), then lower again.  Supports: the
support forearm and the support knee/shank (at rest also hip and thigh).

Knee-bent generalisation (2026-11-25, recording unity_20261125_230931): the knee is a hinge held at
the flexion of the start hold, so thigh = measured shank turned back by that flexion.  With the shank
pointing backward it lies along the lift axis: the lift shows up as the shank ROLLING about its own
long axis (~20 deg per repetition there), while its pitch barely changes (6 -> 10 deg).  The knee
flexion is captured in the start hold (shank vs the trunk's feet direction).

Lift from the WAIST, not the shank (2026-11-26, live sidebridge_left_20261126_000305, 11 repetitions):
the shank lying on its side does not roll back when the hips come down -- roll 0 (start hold) -> 24-29
(up) -> 13-15 deg (down again), so the live rule saw one lift that never landed and the hips hovered.
The waist (spine1) elevation is gravity-referenced and returns: head.up 0.40 -> 0.18-0.22 -> 0.36-0.37,
i.e. 11-12 deg per lift with a 2 deg residual -- the same lift the shank shows relative to its own
landings (12-14 deg).  The landing snap runs on that waist lift.
Amplitude (user, 2026-11-26: "up, the thigh is clearly off the mat"): at every peak the shank roll is
24-29 deg vs the waist's 11-13 deg (the trunk bends; ratio 1.9-2.4), so the waist alone left the thigh
on the mat.  The thigh rise is a shank roll clipped to [0, WAIST_BOUND_GAIN x waist lift]: the shank
gives the amplitude when up, the waist bound pulls the thigh down on landing.  Which shank (2026-11-26,
live 011322): the TOP one -- the support shank also creeps between landings (see apply()).  The thigh is the
measured shank on the knee hinge, turned about the lift axis to that rise.

History of the legs-straight version (2026-11-22):

What the network gets wrong on the real recording sidebridge_left_20261122_033550:
* the support forearm hovers 8-32 cm above the floor, elbow bent only 40-75 deg;
* knees bent ~30 deg, top hip flexed 30-40 deg, top leg lifted away (start pose is legs straight);
* the hip lift is invisible although both shank sensors rise 11-20 deg in every repetition.

Rule (measured = calibrated sensor orientations of the output's frame, as postprocess_output gets):
1. legs: each thigh = its measured shank turned back by the start-hold knee flexion (0 deg: knee
   straight); the hip-over-knee rise of that thigh then lifts the pelvis;
2. top arm: OFF by default since 2026-11-29 -- the network's own top arm is kept.  The rule (upper arm
   toward the top hip, forearm = the top-wrist measurement) left the elbow with whatever the two
   disagreed by: live sidebridge_right_20261129_025458_847600 bent the top elbow BACKWARD in 91% of
   347 outputs (down to -124 deg, sideways twist up to 100 deg), while the network's top elbow stayed
   at a natural 7-39 deg flexion.  Clamping the elbow to its hinge did not help (the measurement then
   pinned it straight or snapped it to full flexion), so the rule stays available only as top_arm=True;
3. support arm: forearm = measurement; the upper arm is turned so the forearm's lowest surface
   point lies on the floor, the floor being the lowest surface point of the support leg and hip.
   The elbow bend follows from the geometry.
4. spine: the chest has no sensor.  Bend spine1-3 to keep the shoulder above the planted elbow
   when the network drops the chest at rest or carries the shoulder too high during a lift.
5. head: not of interest (user) -- neck and head continue the spine in one line.
Start template (as dead bug / bird dog use their start pose): in the start hold the hip, the support
leg and the forearm all lie on the mat.  A straight leg then slopes down from the hip to the foot
(the hip is ~10 cm thicker than the ankle), but the shank sensors read ~0 deg.  For the first
REST_CAPTURE_OUTPUTS gated outputs after a reset the rule solves the leg pitch that puts the support
hip and foot on the same floor and keeps that offset; afterwards the lift is the measured shank rise
relative to the start hold.
Landing snap (user, 2026-11-22: the hips were fully down between repetitions): after the first lift
the sensors keep a common ~4 deg offset (the support forearm, flat on the mat, reads +4 deg as well),
so the hips hovered 5-8 cm.  A small state machine on the lift signal (now the waist, see above): "up" once it exceeds
the floor baseline by UP_DEG (a held lift is never absorbed); "down" again when it has fallen back by
LANDED_FRACTION of that lift and is still -- the baseline then snaps to the reading (time constant
SNAP_TIME_CONSTANT_S).  While down it only follows drift within CREEP_DEG.  The lift is therefore
measured from the latest landing.
Everything fades in/out with a side-lying gate (pelvis lateral axis near vertical, rate limited).
"""
from __future__ import annotations

import math

import numpy as np

from production.arm_prior import PARENTS, _globals

REST_CAPTURE_OUTPUTS = 15      # start hold right after the rebase: ~0.5 s of outputs
MAX_KNEE_FLEX_DEG = 150.0
MAX_LEG_PITCH_DEG = 25.0
WAIST_BOUND_GAIN = 3.0          # thigh rise <= this x waist drop (only gates the stuck shank when down)
FALLBACK_GAIN = 2.2             # thigh rise per deg of waist drop when the support shank is missing
UP_DEG = 5.0                    # waist lift above the floor baseline: hips lifted (no snapping)
LANDED_FRACTION = 0.6           # fallen back by this fraction of the lift, and still: landed -> snap
CREEP_DEG = 3.0                 # while down, follow slow drift within this band
SNAP_STILL_DEG = 1.5            # rise range within SNAP_WINDOW_S that counts as still
SNAP_WINDOW_S = 0.5
SNAP_TIME_CONSTANT_S = 0.4
MAX_DRIFT_DEG = 10.0
MIN_SUPPORT_UPPER_ARM_DEG = 70.0  # keep the elbow within 20 degrees of vertical under the shoulder
SUPPORT_UPPER_ARM_DEG = 80.0      # leave reach for the forearm to stay planted during a lift
MAX_SPINE_BEND_DEG = 50.0
SPINE = (3, 6, 9)
TOP_ARM_ABOVE_HIP_M = 0.08      # the top arm lies on the side of the hip, not through it
GATE_ROLL = (0.55, 0.75)        # |pelvis left axis . up|: side lying above 0.75
WEIGHT_RATE_PER_S = 4.0
UP = np.array([0.0, 1.0, 0.0])
SIDES = {   # support side -> joints / labels
    "left": dict(sign=+1.0, hip=1, knee=4, top_hip=2, top_foot=(5, 8, 11), support_leg_regions=(0, 1, 4, 7, 10),
                 sh=16, elbow=18, collar=13, arm_label="lw",
                 top_sh=17, top_elbow=19, top_collar=14, top_label="rw"),
    "right": dict(sign=-1.0, hip=2, knee=5, top_hip=1, top_foot=(4, 7, 10), support_leg_regions=(0, 2, 5, 8, 11),
                  sh=17, elbow=19, collar=14, arm_label="rw",
                  top_sh=16, top_elbow=18, top_collar=13, top_label="lw"),
}


def _ramp(x, lo, hi):
    return float(np.clip((x - lo) / (hi - lo), 0.0, 1.0))


def ground_sidebridge(root, local, action, floor, weight):
    """Keep the rendered forearm and shank on the calibrated mat when the thigh lifts."""
    if weight > 0.0:
        heights = floor.contact_heights(action, local)
        # The network's translation tracks the uncorrected elbow and knee. Only replace Y.
        support = min(heights["hand"], heights["shank"])
        root[1] += weight * (-support - root[1])
    return root


def _rotation_between(a, b):
    a = a / max(np.linalg.norm(a), 1e-12)
    b = b / max(np.linalg.norm(b), 1e-12)
    v = np.cross(a, b)
    s, c = np.linalg.norm(v), float(np.clip(a @ b, -1.0, 1.0))
    if s < 1e-9:
        if c > 0:
            return np.eye(3)
        axis = np.cross(a, [1.0, 0, 0] if abs(a[0]) < 0.9 else [0, 1.0, 0])
        axis /= np.linalg.norm(axis)
        return 2 * np.outer(axis, axis) - np.eye(3)
    k = np.array([[0, -v[2], v[1]], [v[2], 0, -v[0]], [-v[1], v[0], 0]]) / s
    angle = math.atan2(s, c)
    return np.eye(3) + math.sin(angle) * k + (1 - math.cos(angle)) * k @ k


def _scaled(rotation, weight):
    from scipy.spatial.transform import Rotation
    return Rotation.from_rotvec(Rotation.from_matrix(rotation).as_rotvec() * weight).as_matrix()


def _root(f, lo, hi, tol=1e-3, iterations=8):
    """Root of a monotone f on [lo, hi] (Illinois regula falsi); None if f does not change sign."""
    flo, fhi = f(lo), f(hi)
    if flo * fhi > 0:
        return None
    side = 0
    for _ in range(iterations):
        x = hi - fhi * (hi - lo) / (fhi - flo) if fhi != flo else 0.5 * (lo + hi)
        fx = f(x)
        if abs(fx) < tol:
            return x
        if fx * fhi > 0:
            hi, fhi = x, fx
            if side == -1:
                flo *= 0.5
            side = -1
        else:
            lo, flo = x, fx
            if side == 1:
                fhi *= 0.5
            side = 1
    return hi - fhi * (hi - lo) / (fhi - flo) if fhi != flo else 0.5 * (lo + hi)


def _rx(degrees):
    """SMPL knee hinge: + flexes (the shank folds backward)."""
    a = math.radians(degrees)
    c, s = math.cos(a), math.sin(a)
    return np.array([[1.0, 0.0, 0.0], [0.0, c, -s], [0.0, s, c]])


def _thigh_direction(shank, flex):
    """hip -> knee direction of a thigh hinged at `flex` deg on the measured shank (global)."""
    a = math.radians(flex)
    return shank @ np.array([0.0, -math.cos(a), math.sin(a)])


def _knee_flex(shank, feet):
    """Flexion at which the thigh points along `feet` (the trunk's feet direction, horizontal)."""
    flex = math.degrees(math.atan2(float(feet @ shank[:, 2]), -float(feet @ shank[:, 1])))
    return float(np.clip(flex, 0.0, MAX_KNEE_FLEX_DEG))


def _template():
    from production.deadbug_floor import _template as floor_template
    return floor_template()


class SideBridgeContact:
    def __init__(self, side: str = "left", legs: bool = True, arm: bool = True, top_arm: bool = False,
                 head: bool = True) -> None:
        self.side, self.cfg = side, SIDES[side]
        self.legs, self.arm, self.top_arm, self.head = legs, arm, top_arm, head
        joints, vertices, dominant = _template()
        self.offsets = np.zeros_like(joints)
        for j in range(1, 24):
            self.offsets[j] = joints[j] - joints[PARENTS[j]]
        def region(bones, step=4):
            index = np.flatnonzero(np.isin(dominant, bones))[::step]
            return dominant[index], vertices[index] - joints[dominant[index]]
        self.floor_region = region(self.cfg["support_leg_regions"])
        self.hip_region = region(self.cfg["support_leg_regions"][:2])
        self.foot_region = region(self.cfg["support_leg_regions"][2:])
        self.top_foot_region = region(self.cfg["top_foot"])
        self.forearm_region = region((self.cfg["elbow"],), 1)
        self.reset("init")

    def reset(self, reason: str) -> None:
        self.weight = 0.0
        self.reason = reason
        self.rest_pitch = None         # (both legs, top leg) pitch offsets (deg) of the start hold
        self.knee_flex = None          # {"ls": deg, "rs": deg} knee flexion of the start hold
        self._pitch_samples = []
        self.rest_rise = None          # {"ls"/"rs": thigh rise (deg) the shank implies} of the start hold
        self.rest_waist = None         # waist (spine1) elevation (deg) of the start hold
        self.rest_pelvis = None        # pelvis head-axis elevation (deg) of the start hold
        self.drift = 0.0               # floor-baseline change since the start hold (landing snap)
        self._rises = []
        self.lifted = False
        self.peak = 0.0

    def resume_from_hold(self, pose):
        """Keep established side support across the model reset without reusing sensor baselines."""
        self.weight = _ramp(-self.cfg["sign"] * float(pose[0, 1, 0]), *GATE_ROLL)

    def _positions(self, g):
        p = np.zeros((24, 3))
        for j in range(1, 24):
            p[j] = p[PARENTS[j]] + g[PARENTS[j]] @ self.offsets[j]
        return p

    def _lowest(self, g, p, region):
        bones, local = region
        return float((p[bones] + np.einsum("nij,nj->ni", g[bones], local))[:, 1].min())

    def _leg_rotation(self, g, degrees):
        """Pitch the legs about the horizontal axis normal to the support thigh (+: knee up relative to
        the hip).  Straight legs: the feet go up; knees bent backward: the axis runs along the shank."""
        leg = g[self.cfg["hip"]] @ np.array([0.0, -1.0, 0.0])
        axis = np.cross(leg, UP)
        axis /= max(np.linalg.norm(axis), 1e-9)
        a = math.radians(degrees)
        k = np.array([[0, -axis[2], axis[1]], [axis[2], 0, -axis[0]], [-axis[1], axis[0], 0]])
        return np.eye(3) + math.sin(a) * k + (1 - math.cos(a)) * k @ k

    def _with_leg_pitch(self, pose, degrees, hips=(1, 2)):
        g = np.asarray(_globals(pose))
        turn = self._leg_rotation(g, degrees)
        out = pose.copy()
        for hip in hips:
            out[hip] = g[0].T @ turn @ g[hip]
        return out

    def _solve_top_pitch(self, pose):
        """Top-leg pitch at which the top foot rests on the support foot (stacked legs)."""
        top = (self.cfg["top_hip"],)
        def gap(degrees):
            g = np.asarray(_globals(self._with_leg_pitch(pose, degrees, top)))
            p = self._positions(g)
            bones, local = self.foot_region
            support_top = float((p[bones] + np.einsum("nij,nj->ni", g[bones], local))[:, 1].max())
            return self._lowest(g, p, self.top_foot_region) - support_top
        root = _root(gap, -MAX_LEG_PITCH_DEG, MAX_LEG_PITCH_DEG)
        return 0.0 if root is None else root

    def _solve_rest_pitch(self, pose):
        """Leg pitch at which the support hip/thigh and the support foot touch the same floor."""
        def gap(degrees):
            g = np.asarray(_globals(self._with_leg_pitch(pose, degrees)))
            p = self._positions(g)
            return self._lowest(g, p, self.hip_region) - self._lowest(g, p, self.foot_region)
        root = _root(gap, -MAX_LEG_PITCH_DEG, MAX_LEG_PITCH_DEG)
        return 0.0 if root is None else root

    def _with_spine_bend(self, pose, degrees):
        """Bend spine1-3 (equal thirds) about the horizontal axis normal to the spine."""
        g = np.asarray(_globals(pose))
        spine = g[3] @ np.array([0.0, 1.0, 0.0])
        axis = np.cross(spine, UP)
        axis /= max(np.linalg.norm(axis), 1e-9)
        out = pose.copy()
        previous = g[0]
        for n, joint in enumerate(SPINE, 1):
            a = math.radians(degrees * n / len(SPINE))
            k = np.array([[0, -axis[2], axis[1]], [axis[2], 0, -axis[0]], [-axis[1], axis[0], 0]])
            turned = (np.eye(3) + math.sin(a) * k + (1 - math.cos(a)) * k @ k) @ g[joint]
            out[joint] = previous.T @ turned
            previous = turned
        return out

    def apply(self, local, dt, measured=None, labels=None):
        """local (24,3,3) SMPL local rotations -> (corrected local, diagnostics)."""
        cfg = self.cfg
        out = np.asarray(local, dtype=np.float64).copy()
        g = np.asarray(_globals(out))
        roll = float(g[0][1, 0])                      # pelvis left axis . up (<0: left side down)
        target = _ramp(-cfg["sign"] * roll, *GATE_ROLL)
        step = WEIGHT_RATE_PER_S * dt
        self.weight += float(np.clip(target - self.weight, -step, step))
        w = self.weight
        diag = {"side": self.side, "weight": round(w, 3), "roll": round(roll, 3)}
        if w <= 1e-6 or measured is None or labels is None:
            return out, diag
        meas = {label: np.asarray(measured[labels.index(label)], np.float64) for label in labels}
        new = out.copy()

        if self.legs:
            flex = self.knee_flex
            if flex is None:           # start hold: the thigh points along the trunk toward the feet
                feet = -(meas["waist"] if "waist" in meas else g[3]) @ np.array([0.0, 1.0, 0.0])
                feet[1] = 0.0
                feet /= max(np.linalg.norm(feet), 1e-9)
                flex = {label: _knee_flex(meas[label], feet) for label in ("ls", "rs") if label in meas}
            def rise_of(label):        # hip-over-knee rise (deg) of the thigh the shank implies
                return math.degrees(math.asin(float(np.clip(
                    -_thigh_direction(meas[label], flex.get(label, 0.0))[1], -1, 1))))
            rises = {label: rise_of(label) for label in ("ls", "rs") if label in meas}
            waist = meas["waist"] if "waist" in meas else g[3]
            elevation = math.degrees(math.asin(float(np.clip((waist @ UP)[1], -1, 1))))
            support_label = "ls" if self.side == "left" else "rs"
            top_label = "rs" if self.side == "left" else "ls"
            pelvis_elevation = math.degrees(math.asin(float(np.clip((g[0] @ UP)[1], -1, 1))))
            target = None
            if self.rest_pitch is not None:
                lift = self.rest_waist - elevation                     # waist drop below the start hold
                self._rises.append(lift)
                del self._rises[:-max(2, int(round(SNAP_WINDOW_S / max(dt, 1e-3))))]
                still = max(self._rises) - min(self._rises) <= SNAP_STILL_DEG
                if self.lifted:
                    self.peak = max(self.peak, lift)
                    if still and self.peak - lift >= LANDED_FRACTION * (self.peak - self.drift):
                        self.lifted = False
                elif lift - self.drift > UP_DEG:
                    self.lifted, self.peak = True, lift
                landing = not self.lifted and still and (
                    abs(lift - self.drift) < CREEP_DEG or self.peak > self.drift + UP_DEG)
                if landing:
                    self.drift += float(np.clip(lift, -MAX_DRIFT_DEG, MAX_DRIFT_DEG) - self.drift) * min(
                        1.0, dt / SNAP_TIME_CONSTANT_S)
                    if abs(lift - self.drift) < 0.5:
                        self.peak = self.drift      # this landing is done
                # Thigh rise over the start hold: the TOP shank's roll (stacked on the support leg, it
                # rises with the thighs and carries no weight), bounded by the waist.  The support shank
                # under the body weight is unreliable: 000305 stuck at 12-15 deg when down, 011322 crept
                # 5 -> 19.5 deg between landings (peaks 20 -> 35 for equal 14 deg waist lifts).  Top shank:
                # down 0-3 deg, peaks 17-18 (000305) and 13.5-18.5 (011322).  The waist alone gives too
                # little (11-15 deg; the trunk bends) and only bounds it to pull the thigh down on landing.
                waist_lift = max(0.0, lift - self.drift)
                shank_lifts = [rises[label] - self.rest_rise[label]
                               for label in (top_label, support_label)
                               if label in rises and label in self.rest_rise]
                amplitude = top_label if top_label in rises else (support_label if support_label in rises else None)
                best_shank = max(shank_lifts, default=0.0)
                # Use waist_lift as a guaranteed floor so a rolled/shifted top shank
                # never cancels a real hip lift, while WAIST_BOUND_GAIN * waist_lift
                # still pulls the hips cleanly back to 0 on landing.
                raw_lift = max(best_shank, FALLBACK_GAIN * waist_lift)
                target = float(np.clip(raw_lift, 0.0, WAIST_BOUND_GAIN * waist_lift))
                # Pelvis (no sensor; the network leaves it tilted 5-10 deg after each landing, which kept
                # the hip 6-7 cm off the mat on 000305): it turns with the thighs about the knee, so its
                # head-axis elevation is the start hold's plus the thigh rise.  Spine1 keeps its global
                # orientation (it carries the waist measurement).
                head = g[0] @ UP
                horizontal = np.array([head[0], 0.0, head[2]])
                horizontal /= max(np.linalg.norm(horizontal), 1e-9)
                e = math.radians(self.rest_pelvis + target)
                pelvis = _rotation_between(head, horizontal * math.cos(e) + UP * math.sin(e)) @ g[0]
                new[0] = pelvis
                new[3] = pelvis.T @ g[3]
                g = np.asarray(_globals(new))
                diag["pelvisTiltFixDeg"] = round(math.degrees(e) - pelvis_elevation, 1)
            for hip, knee, label in ((1, 4, "ls"), (2, 5, "rs")):
                if label in meas:      # knee hinge held at the start-hold flexion, thigh on the shank
                    hinge = _rx(flex.get(label, 0.0))
                    new[hip] = g[0].T @ meas[label] @ hinge.T
                    new[knee] = hinge
            # Ankles/feet have no sensor: the network turned the support foot 20 deg down after each
            # landing (000305), its toes became the lowest point and held the hip 6 cm off the mat.  Lying
            # on the shank's side, the foot rests in line with it: neutral ankle.
            for joint in (7, 8, 10, 11):
                new[joint] = np.eye(3)
            if self.rest_pitch is None:
                pitch = self._solve_rest_pitch(new)
                top = self._solve_top_pitch(self._with_leg_pitch(new, pitch))
                support_pitch, top_pitch = pitch, pitch + top
                if w >= 0.99:
                    self._pitch_samples.append((pitch, top, elevation,
                                                flex.get("ls", np.nan), flex.get("rs", np.nan),
                                                rises.get("ls", np.nan), rises.get("rs", np.nan),
                                                pelvis_elevation))
                    if len(self._pitch_samples) >= REST_CAPTURE_OUTPUTS:
                        values = np.asarray(self._pitch_samples)
                        median = lambda column: float(np.median(values[:, column]))
                        self.rest_pitch = (median(0), median(1))
                        self.rest_waist = median(2)
                        self.rest_pelvis = median(7)
                        self.knee_flex = {label: median(column) for label, column in (("ls", 3), ("rs", 4))
                                          if not np.isnan(values[:, column]).any()}
                        self.rest_rise = {label: median(column) for label, column in (("ls", 5), ("rs", 6))
                                          if not np.isnan(values[:, column]).any()}
            else:
                pitch, top = self.rest_pitch
                # Each thigh is turned (+: hip down) from where its shank puts it to the target rise.
                def turn(label):
                    if label not in rises or label not in self.rest_rise:
                        return -target
                    return rises[label] - self.rest_rise[label] - target
                support_pitch = pitch + turn(support_label)
                top_pitch = pitch + top + turn(top_label)
                diag.update(lifted=self.lifted, liftDeg=round(target, 1), floorDriftDeg=round(self.drift, 2),
                            liftShank=amplitude)
            new = self._with_leg_pitch(new, support_pitch, (cfg["hip"],))
            new = self._with_leg_pitch(new, top_pitch, (cfg["top_hip"],))
            diag["kneeFlexDeg"] = {label: round(value, 1) for label, value in flex.items()}
            diag["legPitchDeg"] = round(support_pitch, 1)
            diag["topLegPitchDeg"] = round(top_pitch, 1)
        if self.arm and cfg["arm_label"] in meas:
            forearm = meas[cfg["arm_label"]]
            _b, verts = self.forearm_region
            drop = float((verts @ forearm.T)[:, 1].min())
            length = float(np.linalg.norm(self.offsets[cfg["elbow"]]))
            g0 = np.asarray(_globals(new))
            p0 = self._positions(g0)
            elbow_y = self._lowest(g0, p0, self.floor_region) - drop
            shoulder_y = p0[cfg["sh"], 1]
            # Use the actual upper-arm length. Leave valid support alone between the two limits.
            target = float(np.clip(shoulder_y,
                                   elbow_y + length * math.sin(math.radians(MIN_SUPPORT_UPPER_ARM_DEG)),
                                   elbow_y + length * math.sin(math.radians(SUPPORT_UPPER_ARM_DEG))))
            def excess(pose):
                return self._positions(np.asarray(_globals(pose)))[cfg["sh"], 1] - target
            bend = 0.0
            start = shoulder_y - target
            if abs(start) > 1e-6:
                change = excess(self._with_spine_bend(new, 5.0)) - start
                sign = 1.0 if start * change < 0 else -1.0
                root = _root(lambda d: excess(self._with_spine_bend(new, sign * d)), 0.0, MAX_SPINE_BEND_DEG)
                bend = sign * (MAX_SPINE_BEND_DEG if root is None else root)
                new = self._with_spine_bend(new, bend)
            diag["spineBendDeg"] = round(abs(bend), 1)
        if self.head:
            new[12] = np.eye(3)
            new[15] = np.eye(3)
        if self.top_arm and cfg["top_label"] in meas:
            # Upper arm along the side of the trunk toward the top hip (the hand rests on the thigh);
            # the forearm keeps its measurement.
            forearm = meas[cfg["top_label"]]
            gn = np.asarray(_globals(new))
            p = self._positions(gn)
            bone = self.offsets[cfg["top_elbow"]] / np.linalg.norm(self.offsets[cfg["top_elbow"]])
            toward = p[cfg["top_hip"]] + UP * TOP_ARM_ABOVE_HIP_M - p[cfg["top_sh"]]
            upper = _rotation_between(gn[cfg["top_sh"]] @ bone, toward) @ gn[cfg["top_sh"]]
            new[cfg["top_sh"]] = gn[cfg["top_collar"]].T @ upper
            new[cfg["top_elbow"]] = upper.T @ forearm
        if self.arm and cfg["arm_label"] in meas:
            gn = np.asarray(_globals(new))
            p = self._positions(gn)
            floor = self._lowest(gn, p, self.floor_region)
            forearm = meas[cfg["arm_label"]]
            _b, verts = self.forearm_region
            drop = float((verts @ forearm.T)[:, 1].min())      # forearm's lowest point below the elbow joint
            shoulder = p[cfg["sh"]]
            length = float(np.linalg.norm(self.offsets[cfg["elbow"]]))
            u_y = float(np.clip((floor - drop - shoulder[1]) / length, -1.0, 1.0))
            head = p[12] - p[0]
            head[1] = 0.0
            head /= max(np.linalg.norm(head), 1e-9)
            direction = head * math.sqrt(max(0.0, 1.0 - u_y * u_y)) + UP * u_y
            bone = self.offsets[cfg["elbow"]] / length
            upper = _rotation_between(gn[cfg["sh"]] @ bone, direction) @ gn[cfg["sh"]]
            new[cfg["sh"]] = gn[cfg["collar"]].T @ upper
            new[cfg["elbow"]] = upper.T @ forearm
            diag.update(floorGapCm=round(100 * (shoulder[1] - length - (floor - drop)), 1) if u_y <= -1.0 else 0.0,
                        upperArmElevationDeg=round(math.degrees(math.asin(u_y)), 1))
        if w < 1.0 - 1e-9:             # fade by the side-lying gate
            for j in np.flatnonzero(np.abs(new - out).reshape(24, -1).max(1) > 1e-9):
                out[j] = out[j] @ _scaled(out[j].T @ new[j], w)
        else:
            out = new
        return out, diag
