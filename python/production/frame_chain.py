"""Share input preparation and action-specific pose correction across live and replay.

Input frames prepare calibrated orientations and optional acceleration-frame repair.
Most actions receive enabled anchoring and priors; bird dog keeps the network
trunk, fits held supports to its fixed floor and prevents distal penetration.
"""
from __future__ import annotations

import numpy as np
import torch

from production.accel_frame import AccelerationFrameFix
from production.arm_prior import straighten_reaching_arms
from production.birddog_floor import BirdDogFloor
from production.bridge_contact import BridgeContact, apply_trunk_bias
from production.curlup_contact import CurlUpContact
from production.deadbug_floor import DeadBugFloorContact
from production.hold_floor import GROUND_START_POSES, HoldFloor
from production.deadbug_legs import DeadBugLegEstimator
from production.lyingcat_contact import LyingCatContact
from production.sidebridge_contact import SideBridgeContact
from production.start_pose_constraint import StartPoseConstraint
from production.model_backends import apply_input_offsets
# Actions whose output gets the side-bridge support rule (sidebridge_contact.py); no other action.
SIDEBRIDGE_ACTIONS = {"sidebridge_left": "left", "sidebridge_right": "right"}
# Actions whose output gets bird-dog hand flattening and fixed-floor contact.
BIRDDOG_ACTIONS = frozenset({"birddog"})
class LegChain:
    """Acceleration-frame fix + dead-bug leg estimator, with explicit enable/reset."""

    def __init__(self, labels, mode: str = "auto") -> None:
        if mode not in ("auto", "on", "off"):
            raise ValueError(f"dead-bug leg mode must be auto/on/off, got {mode!r}")
        self.labels = list(labels)
        self.mode = mode
        self.fix = AccelerationFrameFix()
        self.estimator = DeadBugLegEstimator(self.labels)
        self.bridge = BridgeContact()
        self.curlup = CurlUpContact()
        self.lyingcat = LyingCatContact()
        self.birddog = BirdDogFloor()
        self.deadbug_floor = DeadBugFloorContact()
        self.hold_floor = HoldFloor()
        self.sidebridge = {side: SideBridgeContact(side) for side in ("left", "right")}
        self.start_pose = StartPoseConstraint(self.labels)
        self._reported = {}
        self.last_valid_output = None

    def enabled_for(self, model_id: str, action_id: str | None = None) -> bool:
        """Return whether leg evidence should correct the selected exercise.

        Args:
            model_id: Active supported model ID, retained for the shared call contract.
            action_id: Selected exercise, if any.

        Returns:
            ``True`` for explicit ``on`` mode or automatic dead-bug mode.
        """
        del model_id
        return self.mode == "on" or (self.mode == "auto" and action_id == "deadbug")

    def reset(self, reason: str) -> None:
        self.fix.reset()
        self.estimator.reset(reason)
        self.bridge.reset(reason)
        self.curlup.reset(reason)
        self.lyingcat.reset(reason)
        self.birddog.reset(reason)
        self.deadbug_floor.reset(reason)
        self.hold_floor.reset(reason)
        for rule in self.sidebridge.values():
            rule.reset(reason)
        self.start_pose.clear()
        self._reported = {}
        self.last_valid_output = None

    def activate_start_pose(self, action: str, start_pose: str, hold_outputs=None,
                            hold_roots=None) -> None:
        """Activate action start constraints and seed any matching contact calibration."""
        # 1. Enable the shared constraint for the accepted action and pose.
        self.start_pose.activate(action, start_pose)
        if hold_outputs is not None and len(hold_outputs):
            self.last_valid_output = np.asarray(hold_outputs[-1], dtype=np.float64).copy()
            if action in SIDEBRIDGE_ACTIONS and start_pose == "side_rest":
                # The first prediction defines world floor height. Keep the planted forearm
                # from the accepted hold instead of fading contact in again over that frame.
                self.sidebridge[SIDEBRIDGE_ACTIONS[action]].resume_from_hold(self.last_valid_output)
        if action == "lyingcat" and hold_outputs is not None and len(hold_outputs):
            self.lyingcat.last_pose = np.asarray(hold_outputs[-1], dtype=np.float64).copy()
        # 2. Seed the action-specific contact reference when its hold was accepted.
        if action == "birddog" and start_pose == "quadruped":
            # WHY: the accepted hold, not a later movement frame, establishes all four supports.
            self.birddog.calibrate_quadruped_start_pose(hold_outputs)
        elif start_pose in GROUND_START_POSES.get(action, ()):
            # WHY: The accepted stationary pose fixes one world floor; when replaying
            # without buffered hold outputs, arm grounding from the first post-rebase frame.
            if hold_outputs is not None:
                self.hold_floor.calibrate(action, hold_outputs, hold_roots)
                if action == "hipthrust":
                    # WHY: Seed contacts from the accepted hold before a noisy
                    # first movement frame can define a false ankle anchor.
                    self.curlup.seed_bridge_ankles(hold_outputs, self.hold_floor)
            else:
                self.hold_floor.arm_first_frame(action)
        if action == "deadbug" and start_pose == "tabletop":
            # WHY: The held tabletop pose identifies the thigh angle that a
            # five-sensor layout cannot infer from a horizontal shank alone.
            self.estimator.seed_tabletop()

    def share_floor_reference(self, action: str, floor_y: float | None,
                              world_floor_y: float | None = None) -> None:
        """Use the calibrated physical ground in a comparison model too."""
        self.hold_floor.use_reference(action, floor_y, world_floor_y)

    def corrected_server_acceleration(self, samples, keys, fallback) -> np.ndarray:
        """(n,3) SlimeVR linear acceleration with the sensor-frame fix."""
        out = np.asarray(fallback, dtype=np.float32).copy()
        for i, key in enumerate(keys):
            value = self.fix.correct_sample(samples[key])
            if value is not None:
                out[i] = value
        return out

    def observe_acceleration(self, labels, samples, keys, fallback) -> np.ndarray:
        """Return corrected per-tracker linear acceleration for model input and leg estimation."""
        # Independent sensor motion gates knee support; it never integrates position.
        self.birddog.knee_evidence.observe_samples(labels, samples, keys)
        corrected = self.corrected_server_acceleration(samples, keys, fallback)
        return corrected

    def new_events(self):
        """Estimator events not yet reported (for diagnostics)."""
        fresh = {}
        for side, events in self.estimator.recent_events().items():
            seen = self._reported.get(side, -1)
            items = [e for e in events if e["frame"] > seen]
            if items:
                fresh[side] = items
                self._reported[side] = items[-1]["frame"]
        return fresh


def prepare_frame(session, calibrator, model_id, labels, quats, accel, samples, keys,
                  legs: LegChain, model_accel_fix: bool, action_id: str | None = None):
    """One 60 Hz frame -> (feature, model orientation, aligned acceleration, calibrated orientation).

    The leg estimator observes only while enabled for ``model_id``; the acceleration fix keeps its
    per-tracker state either way."""
    corrected = legs.observe_acceleration(labels, samples, keys, accel)
    if hasattr(session, "observe_samples"):
        # V7 small model: raw SolarXR fields of this tick, before any runtime calibration.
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
        # Anchoring / arm prior read the corrected history: give them the lie-flat waist too.
        calibrator._corrected[-1] = bridged.numpy().copy()
    model_ori = apply_input_offsets(model_id, labels, bridged)
    feature = feature.copy()
    feature[:aligned_accel.numel()] = aligned_accel.reshape(-1).numpy() / 30.0
    feature[-model_ori.numel():] = model_ori.reshape(-1).numpy()   # orientations follow the 15 accel values
    if legs.enabled_for(model_id, action_id):
        leg_accel = calibrator.correct_acceleration(session.heading.apply(corrected))
        legs.estimator.observe(base_ori.numpy(), leg_accel.numpy())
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


def postprocess_output(output, calibrator, lag, labels, arm_prior_enabled, model_id, legs: LegChain | None,
                       dt: float = 2 / 60, action_id: str | None = None):
    """Apply action-specific postprocessing to an anchored network pose.

    Dead bug keeps model-predicted limb angles and adds only the back-floor prior.
    Returns (output, armWeights, legDiag); bridge diagnostics are in legDiag["bridge"]."""
    if action_id is None:
        # A stream without an action, including --v7-raw, broadcasts the model output unchanged.
        return output, [0.0, 0.0], {"enabled": False, "v7small": "runtime rules bypassed"}
    if (legs is not None and action_id != "lyingcat"
            and np.allclose(output.detach().numpy(), np.eye(3)[None], atol=1e-5)):
        preview = legs.last_valid_output
        return (output if preview is None else torch.from_numpy(preview.copy()).to(output)), [0.0, 0.0], {
            "enabled": False, "waitingForModelPose": True}
    if action_id in BIRDDOG_ACTIONS:
        # WHY: Anchoring, arm priors and the old trunk contact solver caused
        # visible jumps; fit only unsensed support limbs to the fixed floor.
        if legs is None:
            return output, [0.0, 0.0], {"enabled": False, "birddog": {"enabled": False}}
        local, floor = legs.birddog.apply(output.detach().cpu().numpy(), dt)
        legs.last_valid_output = local.copy()
        return torch.from_numpy(local).to(output), [0.0, 0.0], {"enabled": True, "birddog": floor}
    if (action_id == "lyingcat" and legs is not None
            and np.allclose(output.detach().numpy(), np.eye(3)[None], atol=1e-5)):
        local, contact = legs.lyingcat.apply(output.detach().numpy(), dt)
        return torch.from_numpy(local).to(output), [0.0, 0.0], {"lyingcat": contact}
    output = calibrator.anchor(output, lag)
    measured = calibrator.measured_frame(lag)
    arm_weights = [0.0, 0.0]
    if arm_prior_enabled and action_id not in ("crunch", "lyingcat", "deadbug"):
        forearms = None
        if measured is not None and "lw" in labels and "rw" in labels:
            forearms = (measured[labels.index("lw")], measured[labels.index("rw")])
        output, arm_weights = straighten_reaching_arms(
            output, forearms, return_weights=True,
            include_chest_reach=action_id == "deadbug")
    leg_diag = {"enabled": False}
    # WHY: The dead-bug network pose is more trustworthy than heuristic limb
    # angles; only the separate back-to-floor prior is allowed for this action.
    if legs is not None and action_id != "deadbug" and legs.enabled_for(model_id, action_id):
        waist = None if measured is None or "waist" not in labels else measured[labels.index("waist")]
        output, leg_diag = legs.estimator.apply(output, lag, waist_rotation=waist)
        leg_diag["enabled"] = True
        events = legs.new_events()
        if events:
            leg_diag["events"] = events
    if legs is not None and action_id != "deadbug":
        output, start_pose_diag = legs.start_pose.apply(
            output, measured, dt_seconds=dt)
        leg_diag["startPoseConstraint"] = start_pose_diag
    elif action_id == "deadbug":
        leg_diag["startPoseConstraint"] = {
            "enabled": False, "reason": "deadbug limb angle priors disabled"}
    if action_id == "deadbug" and legs is not None:
        local, floor_diag = legs.deadbug_floor.apply(output.detach().numpy().astype(np.float64), dt)
        output = torch.from_numpy(local).to(output)
        leg_diag["deadbugFloor"] = floor_diag
    if action_id == "hipthrust":
        trunk = calibrator.bridge_trunk if calibrator.calibration_enabled else None
        local = apply_trunk_bias(output.detach().numpy().astype(np.float64), trunk)
        bridge_diag = {"trunkBias": trunk is not None,
                       "waistFlat": calibrator.bridge_waist is not None and calibrator.calibration_enabled}
        if legs is not None:
            local, contact = legs.bridge.apply(local, dt)
            bridge_diag.update(contact)
            local = legs.hold_floor.fit_bridge_back(local)
            local = legs.hold_floor.fit_bridge_shoulders(local)
            local = legs.hold_floor.fit_bridge_head(local)
            # WHY: Bridge feet stay planted like crunch feet, while the shoulder contact
            # (rather than the crunch buttocks contact) fixes the world floor.
            shoulder_root_y = -legs.hold_floor.bridge_shoulder_height(local)
            from production.arm_prior import _globals

            ankle_positions = legs.curlup._positions(_globals(local))
            sole_heights = legs.hold_floor.contact_heights("hipthrust", local)
            ankle_world_y = {
                "left": ankle_positions[7, 1] - sole_heights["leftFoot"],
                "right": ankle_positions[8, 1] - sole_heights["rightFoot"],
            }
            bridge_diag["ankleAnchorErrorM"] = legs.curlup._anchor_ankles(
                local, 1.0, root_y=shoulder_root_y, ankle_world_y=ankle_world_y)
        output = torch.from_numpy(local).to(output)
        leg_diag["bridge"] = bridge_diag
    if action_id == "crunch" and legs is not None:
        waist = None if measured is None or "waist" not in labels else measured[labels.index("waist")]
        forearms = (None if measured is None or "lw" not in labels or "rw" not in labels
                    else (measured[labels.index("lw")], measured[labels.index("rw")]))
        local, contact = legs.curlup.apply(output.detach().numpy().astype(np.float64), dt, waist=waist,
                                           forearms=forearms)
        output = torch.from_numpy(local).to(output)
        leg_diag["curlup"] = contact
    if action_id in SIDEBRIDGE_ACTIONS and legs is not None:
        # Side bridge only: bent knees and support forearm on the floor.
        local, contact = legs.sidebridge[SIDEBRIDGE_ACTIONS[action_id]].apply(
            output.detach().numpy().astype(np.float64), dt, measured=measured, labels=labels)
        # The lifted pelvis is pitched by the solver. Use its original side-lying gate.
        legs.hold_floor.sidebridge_weight = contact["weight"] if measured is not None else 0.0
        output = torch.from_numpy(local).to(output)
        leg_diag["sidebridge"] = contact
    if action_id == "lyingcat" and legs is not None:
        local, contact = legs.lyingcat.apply(output.detach().numpy().astype(np.float64), dt,
                                             measured=measured, labels=labels)
        output = torch.from_numpy(local).to(output)
        leg_diag["lyingcat"] = contact
        leg_diag["enabled"] = True
    if legs is not None:
        leg_diag["holdFloor"] = legs.hold_floor.diagnostics()
        legs.last_valid_output = output.detach().numpy().copy()
    return output, arm_weights, leg_diag

