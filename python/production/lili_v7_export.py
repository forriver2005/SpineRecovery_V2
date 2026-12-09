"""Offline export of the V7 small model + runtime rules for Lili capture sessions (docs/23).

For one Lili recording (imu_capture_sessions/<session>/imu_frames.jsonl) this runs the
production chain offline -- the same shared functions run.py calls per 60 Hz tick
(frame_chain.prepare_frame -> session.infer -> frame_chain.postprocess_output), like
live_replay.py -- and saves both rotation outputs plus the support displacement:

    raw   = the network output (SMPL 24 local rotations, root from the calibrated waist)
    rules = raw after the runtime rules of the action (model_backends.rules_model_id)
    support_translation_smpl_y_up = whole-avatar displacement computed from raw

The Viser 8135 replay (imu_supermimic/imu_kinect_capture_v6_dyh.py) shows either one.

Lili input differs from the runtime's live SolarXR in two ways, handled here:
  * packets are irregular (~93 Hz): resampled onto the runtime's uniform 60 Hz clock
    (slerp / lerp, as run.py._interpolate_snapshot does for live updates);
  * stock SlimeVR has no reference-adjusted linear acceleration: rebuilt per tracker as
    Yaw @ linearAcceleration, Yaw from calibration.fit_heading over the whole session
    (adjusted(t) = Yaw @ raw(t) @ mounting).
The forearm trackers (bound as HAND on Lili) feed the lw/rw slots.

Start pose: every Lili recording starts in the action's start pose, so the start-pose
calibration of run.py is simulated on the first CALIBRATION_SECONDS (exercise_calibration
capture; bird dog: start_pose_fit) and, when it passes, the model context is rebased.

    python -m production.lili_v7_export <session_dir> [--out exports/<session>.npz]
    python -m production.lili_v7_export --all <imu_capture_sessions> --out-dir exports
"""
from __future__ import annotations

import argparse
import json
import re
from pathlib import Path

import numpy as np
from scipy.spatial.transform import Rotation, Slerp

from production.calibration import fit_heading, identity_heading
from production.exercise_calibration import EXERCISES, ExerciseCalibration
from production.frame_chain import LegChain, postprocess_output, prepare_frame, push_frame
from production.layout import ResolvedLayout
from production.model_backends import (DEFAULT_MODEL, V7SMALL_MODELS, make_waist_session,
                                       resolve_waist_model, rules_model_id)
from production.pose_calibration import PoseCalibrator
from production.solarxr_client import TrackerSample
from production.start_pose_fit import fit_calibrator as fit_start_pose
from solarxr_protocol.datatypes.BodyPart import BodyPart
from solarxr_protocol.datatypes.TrackerStatus import TrackerStatus

LABELS = ["lw", "rw", "ls", "rs", "waist"]
LILI_PART = {"lw": "LEFT_HAND", "rw": "RIGHT_HAND", "ls": "LEFT_LOWER_LEG", "rs": "RIGHT_LOWER_LEG", "waist": "WAIST"}
BODY = {"lw": BodyPart.LEFT_LOWER_ARM, "rw": BodyPart.RIGHT_LOWER_ARM, "ls": BodyPart.LEFT_LOWER_LEG,
        "rs": BodyPart.RIGHT_LOWER_LEG, "waist": BodyPart.WAIST}
# Lili session action (directory prefix) -> runtime action id.
ACTIONS = {"birddog": "birddog", "deadbug": "deadbug", "bridge": "hipthrust", "supine_cat": "lyingcat",
           "crunch": "crunch", "side_plank_left": "sidebridge_left", "side_plank_right": "sidebridge_right"}
FPS = 60
INFER_EVERY = 2
CALIBRATION_SECONDS = 2.5        # start-pose hold assumed at the beginning of every Lili recording
START_POSE_SEARCH_FRAMES = 8 * 60  # = run.py


def _quat_wxyz_to_xyzw(q):
    return np.asarray([q[1], q[2], q[3], q[0]], np.float64)


def load_session(session: Path):
    """-> (tick_times_ns [N], samples [N] of {label: TrackerSample}, yaw diagnostics)."""
    rows = [json.loads(line) for line in (session / "imu_frames.jsonl").read_text().splitlines() if line.strip()]
    rows.sort(key=lambda r: int(r["imu_seq"]))
    stream = {label: {"t": [], "q": [], "raw": [], "acc": []} for label in LABELS}
    for row in rows:
        t = int(row.get("imu_source_time_ns") or row["imu_received_ns"])
        by = {item.get("body_part"): item for item in (row.get("imu") or {}).get("trackers", [])}
        for label in LABELS:
            item = by.get(LILI_PART[label])
            if item is None or item.get("rotation_calibrated_wxyz") is None or item.get("rotation_raw_wxyz") is None \
                    or item.get("linear_acceleration_world_mps2") is None:
                continue
            s = stream[label]
            if s["t"] and t <= s["t"][-1]:
                continue
            s["t"].append(t)
            s["q"].append(_quat_wxyz_to_xyzw(item["rotation_calibrated_wxyz"]))
            s["raw"].append(_quat_wxyz_to_xyzw(item["rotation_raw_wxyz"]))
            s["acc"].append(item["linear_acceleration_world_mps2"])
    start = max(stream[label]["t"][0] for label in LABELS)
    stop = min(stream[label]["t"][-1] for label in LABELS)
    grid = np.arange(start, stop, 1e9 / FPS)
    resampled, yaws = {}, {}
    for label in LABELS:
        s = stream[label]
        t = np.asarray(s["t"], np.float64)
        q, raw, acc = Rotation.from_quat(s["q"]), Rotation.from_quat(s["raw"]), np.asarray(s["acc"], np.float64)
        heading = fit_heading(raw.as_quat(), q.as_quat())     # adjusted = Yaw @ raw @ mounting
        yaws[label] = heading["diagnostic"]
        acc_ref = acc @ heading["heading"].T
        resampled[label] = (Slerp(t, q)(grid).as_quat(), Slerp(t, raw)(grid).as_quat(),
                            np.stack([np.interp(grid, t, acc[:, k]) for k in range(3)], -1),
                            np.stack([np.interp(grid, t, acc_ref[:, k]) for k in range(3)], -1))
    samples = []
    for i in range(len(grid)):
        frame = {}
        for n, label in enumerate(LABELS):
            q, raw, acc, acc_ref = (resampled[label][k][i] for k in range(4))
            frame[label] = TrackerSample(
                tracker_key=label, device_id=n, tracker_num=0, body_part=BODY[label], status=TrackerStatus.OK,
                raw_quat_xyzw=tuple(raw), quat_xyzw=tuple(q), accel_xyz=tuple(acc),
                reference_adjusted_accel_xyz=tuple(acc_ref))
        samples.append(frame)
    return grid.astype(np.int64), samples, yaws


def export(session: Path, out: Path, model_id: str = DEFAULT_MODEL):
    lili_action = re.match(r"(.+?)_2026\d{4}_", session.name).group(1)
    action = ACTIONS[lili_action]
    times, samples, yaws = load_session(session)
    resolved = ResolvedLayout("wrists_shanks_waist", list(LABELS), {label: label for label in LABELS})
    heading = identity_heading(LABELS)
    loaded = resolve_waist_model(model_id)
    session_model = make_waist_session(model_id, resolved, heading, loaded=loaded)
    calibrator = PoseCalibrator(LABELS)
    legs = LegChain(LABELS, "auto")
    arm_prior = not action.startswith("sidebridge")
    chain = lambda: rules_model_id(model_id, action)                 # noqa: E731
    start_pose = "quadruped" if action == "birddog" else EXERCISES[action]["default_start_pose"]
    sequence = None
    if action != "birddog":
        sequence = ExerciseCalibration(calibrator, simple_start_only=True)
        sequence.start(action, start_pose)
    calibration_tick = int(CALIBRATION_SECONDS * FPS)
    calibration = {"action": action, "startPose": start_pose, "passed": False, "message": "not attempted"}
    out_t, out_raw, out_rules, out_support = [], [], [], []
    for tick, frame in enumerate(samples):
        quats = np.asarray([frame[label].quat_xyzw for label in LABELS], np.float32)
        accel = np.asarray([frame[label].reference_adjusted_accel_xyz for label in LABELS], np.float32)
        feature, model_ori, aligned_accel, _ = prepare_frame(
            session_model, calibrator, chain(), LABELS, quats, accel, frame, LABELS, legs, False,
            action_id=lili_action)
        push_frame(session_model, feature, model_ori, aligned_accel)
        calibrator.advance(1)
        if tick == calibration_tick:
            if action == "birddog":
                passed, message = fit_start_pose(calibrator, np.asarray(calibrator._history)[-START_POSE_SEARCH_FRAMES:],
                                                 action, start_pose)
            else:
                pose = EXERCISES[action]["start_poses"][start_pose]["pose"]
                passed, message = sequence.capture(pose, CALIBRATION_SECONDS - 0.5)
                if passed and action == "lyingcat" and pose == "cat_neutral" and "start pose fit" not in message:
                    passed, message = fit_start_pose(calibrator, np.asarray(calibrator._history)[-START_POSE_SEARCH_FRAMES:],
                                                     action, start_pose)
            calibration.update(passed=bool(passed), message=message)
            if passed:          # run.py rebase: fresh model context from the start pose, rules activated
                calibrator.refresh_corrected_history()
                session_model = make_waist_session(model_id, resolved, heading, loaded=loaded)
                legs.reset("start pose")
                legs.activate_start_pose(action, start_pose)
        if (tick + 1) % INFER_EVERY:
            continue
        session_model.set_action(action)
        raw = session_model.infer()
        # Keep this on the raw network pose, matching run.py and Lili's 17:11
        # Viser integration.  It is a whole-avatar displacement, not another
        # joint-rotation rule; consumers apply it after rendering/FK.
        support = session_model.support_translation(raw.detach())
        final, _arm, _diag = postprocess_output(raw, calibrator, 0, LABELS, arm_prior, chain(), legs,
                                                dt=INFER_EVERY / FPS, action_id=action)
        out_t.append(times[tick])
        out_raw.append(raw.detach().numpy())
        out_rules.append(final.detach().numpy())
        out_support.append(support)
    out.parent.mkdir(parents=True, exist_ok=True)
    np.savez_compressed(out, timestamps_ns=np.asarray(out_t, np.int64),
                        local_raw=np.asarray(out_raw, np.float32), local_rules=np.asarray(out_rules, np.float32),
                        support_translation_smpl_y_up=np.asarray(out_support, np.float32),
                        action=action, lili_action=lili_action, model=model_id, rules_model=chain(),
                        calibration=json.dumps(calibration, ensure_ascii=False),
                        heading_fit=json.dumps(yaws, ensure_ascii=False))
    return {"session": session.name, "action": action, "outputs": len(out_t), "calibration": calibration}


if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("session", nargs="?", type=Path)
    ap.add_argument("--all", type=Path, default=None, help="export every labelled-or-not session in this directory")
    ap.add_argument("--out", type=Path, default=None)
    ap.add_argument("--out-dir", type=Path, default=Path("exports"))
    ap.add_argument("--model", choices=sorted(V7SMALL_MODELS), default=DEFAULT_MODEL,
                    help="small-model checkpoint to export (default: 2.7M)")
    a = ap.parse_args()
    sessions = sorted(p for p in a.all.iterdir() if (p / "imu_frames.jsonl").is_file()) if a.all else [a.session]
    for s in sessions:
        try:
            if re.match(r"(.+?)_2026\d{4}_", s.name).group(1) not in ACTIONS:
                print(json.dumps({"session": s.name, "skipped": "unknown action"}), flush=True)
                continue
            target = a.out if (a.out and not a.all) else a.out_dir / f"{s.name}.npz"
            print(json.dumps(export(s, target, a.model), ensure_ascii=False), flush=True)
        except Exception as exc:                  # keep going over a batch; report the failure
            print(json.dumps({"session": s.name, "error": repr(exc)}, ensure_ascii=False), flush=True)
