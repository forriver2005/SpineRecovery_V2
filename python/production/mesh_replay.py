"""Write a standalone WebGL SMPL surface replay for a Unity JSONL recording."""
from __future__ import annotations

import argparse
import gzip
import json
from pathlib import Path

import numpy as np

from production.input_recording import resolve_recording_path
from production.web_visualizer import _get_smpl_model_gzip


def _recorded_frame_index(row, n_frames):
    """Map a Unity prediction or backend replay output to the input timeline."""
    sample = float(row.get("t", float(row.get("sourceUpdate", 0)) / 60.0))
    return int(np.clip(round(sample * 60), 0, n_frames - 1))


def recorded_unity_quaternions(rows, n_frames, field="unityLocalQuaternions"):
    """Use the exact Unity-local quaternions saved for the requested pose stage.

    The browser mesh is already reflected into Unity's basis. Feeding it the
    SMPL matrices used by offline analysis would apply the basis conversion a
    second time and makes arms/legs appear mirrored or folded.
    """
    predictions = []
    for row in rows:
        values = np.asarray(row.get(field, []), dtype=np.float32)
        if values.size == 24 * 4:
            predictions.append((_recorded_frame_index(row, n_frames), values.reshape(24, 4)))
    if not predictions:
        return None
    out = np.tile(np.array([0, 0, 0, 1], dtype=np.float32), (n_frames, 24, 1))
    filled = np.zeros(n_frames, dtype=bool)
    for index, values in predictions:
        out[index] = values
        filled[index] = True
    for index in range(1, n_frames):
        if not filled[index]:
            out[index] = out[index - 1]
    return out


def recorded_root_translations(rows, n_frames):
    """Forward-fill the recorded Unity-world root translation for the processed pane."""
    roots = np.zeros((n_frames, 3), dtype=np.float32)
    for row in rows:
        values = np.asarray(row.get("rootTranslation", []), dtype=np.float32)
        if values.size == 3:
            roots[_recorded_frame_index(row, n_frames)] = values
    filled = np.zeros(n_frames, dtype=bool)
    for row in rows:
        if np.asarray(row.get("rootTranslation", [])).size == 3:
            filled[_recorded_frame_index(row, n_frames)] = True
    for index in range(1, n_frames):
        if not filled[index]:
            roots[index] = roots[index - 1]
    return roots


def _leg_label(diag):
    legs = (diag or {}).get("deadbugLegs") or {}
    if not legs.get("enabled"):
        return ""
    parts = []
    for side, name in (("left", "左腿"), ("right", "右腿")):
        leg = legs.get(side) or {}
        phi = leg.get("phi")
        parts.append(f"{name} {leg.get('phase', '-')} · 置信 {leg.get('confidence', 0):.2f} · 施加 {leg.get('applied', 0):.2f}"
                     + ("" if phi is None else f" · 大腿 {phi:.0f}°") + f"<br><span>{leg.get('reason', '')}</span>")
    return "<br>".join(parts)


def recorded_labels(rows, n_frames):
    """Per-frame dead-bug leg status from the saved prediction diagnostics (same timeline as the poses)."""
    labels = [""] * n_frames
    for row in rows:
        if row.get("type") == "prediction":
            index = int(min(max(round(float(row.get("t", 0.0)) * 60), 0), n_frames - 1))
            labels[index] = _leg_label(row.get("diagnostics"))
    for i in range(1, n_frames):
        if not labels[i]:
            labels[i] = labels[i - 1]
    return labels


def deadbug_fixed_quaternions(recording, rows, frames, leg_mode="auto", model_id=None,
                              start_pose: str | None = None, start_context_frames: int = 0,
                              start_offset_frames: int = 0, pure_model: bool = False,
                              rebase_start_pose: str | None = None,
                              ignore_recorded_calibration: bool = False,
                              initial_calibration_only: bool = False):
    """Re-run the recording through the current realtime chain (production.deadbug_replay)."""
    from production.deadbug_replay import per_frame_unity_quaternions, replay
    override = None if start_pose is None else ("deadbug", start_pose)
    result = replay(recording, model_id=model_id, leg_mode=leg_mode,
                    start_pose_override=override, start_context_frames=start_context_frames,
                    start_pose_rebase_override=(None if rebase_start_pose is None else
                                                ("deadbug", rebase_start_pose)),
                    start_offset_frames=start_offset_frames, pure_model=pure_model,
                    ignore_recorded_calibration=ignore_recorded_calibration,
                    initial_calibration_only=initial_calibration_only)
    quats = per_frame_unity_quaternions(result)
    labels = [""] * result.n_frames
    for frame, diag in zip(result.represented_frames, result.diagnostics):
        if 0 <= frame < result.n_frames:
            labels[frame] = _leg_label(diag)
    for i in range(1, result.n_frames):
        if not labels[i]:
            labels[i] = labels[i - 1]
    return quats[:frames], labels[:frames]


def write_mesh_replay(recording: Path, output: Path, deadbug_fix: bool = False, baseline: bool = False,
                      pure_model: bool = False,
                      model_id: str | None = None, precomputed=None, title_suffix: str | None = None,
                      start_pose: str | None = None, start_context_frames: int = 0,
                      start_offset_frames: int = 0, rebase_start_pose: str | None = None,
                      ignore_recorded_calibration: bool = False,
                      initial_calibration_only: bool = False) -> Path:
    rows = [json.loads(line) for line in recording.read_text(encoding="utf-8").splitlines() if line.strip()]
    ticks = [r for r in rows if r.get("type") == "tick"]
    frames = sum(int(r.get("ticks", 1)) for r in ticks)
    if not frames:
        # Backend replay recordings contain inferenceFrame / solarxrUpdate rows.
        frames = max((int(r.get("sourceUpdate", 0)) for r in rows
                      if r.get("type") == "inferenceFrame"), default=0)
    if precomputed is not None:
        q, labels = precomputed
    elif deadbug_fix or baseline or pure_model:
        q, labels = deadbug_fixed_quaternions(recording, rows, frames, "off" if baseline else "auto",
                                              model_id, start_pose, start_context_frames,
                                              start_offset_frames, pure_model, rebase_start_pose,
                                              ignore_recorded_calibration, initial_calibration_only)
        frames = len(q)
    else:
        q, labels = recorded_unity_quaternions(rows, frames), recorded_labels(rows, frames)
    if q is None:
        raise ValueError("recording has no unityLocalQuaternions predictions")
    raw = recorded_unity_quaternions(rows, frames, "rawLocalQuaternions")
    roots = recorded_root_translations(rows, frames)
    # Collapse repeated status strings to keep the page small.
    status, table = [], {}
    for text in labels:
        status.append(table.setdefault(text, len(table)))
    model = json.loads(gzip.decompress(_get_smpl_model_gzip()).decode("utf-8"))
    # Keep a manageable page while retaining the original 60 Hz timeline.
    title = recording.name + (" · 离线重放：未约束基线（网络腿部）" if baseline else
                              " · 当前处理链离线重放（死虫腿部运动证据估计）" if deadbug_fix else " · 实时输出")
    if title_suffix:
        title = recording.name + " · " + title_suffix
    data = {"title": title, "fps": 60, "model": model,
             "frames": np.round(q.reshape(len(q), -1), 5).tolist(),
             "rawFrames": np.round(raw.reshape(len(raw), -1), 5).tolist() if raw is not None else None,
             "rootTranslations": np.round(roots[:len(q)], 5).tolist(),
             "status": status, "statusText": list(table)}
    template = Path(__file__).with_name("mesh_replay_template.html").read_text(encoding="utf-8")
    html = (template.replace("__DATA__", json.dumps(data, separators=(",", ":")))
            # Render the SMPL surface as an opaque, double-sided mesh.  Some
            # exported SMPL triangles have the opposite winding after Unity
            # coordinate conversion; culling them makes the body look hollow.
            .replace("g.enable(g.CULL_FACE);", "g.enable(g.DEPTH_TEST);g.disable(g.CULL_FACE);")
            .replace(".35+.65*max(dot(n,normalize(vec3(-.3,.8,.5))),0.)",
                     ".55+.45*abs(dot(n,normalize(vec3(-.3,.8,.5))))")
            .replace("vec3(.36,.66,.86)*L,1.", "vec3(.42,.70,.88)*L,1.0"))
    output.write_text(html, encoding="utf-8")
    return output



if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("recording")
    ap.add_argument("--out", type=Path)
    ap.add_argument("--deadbug-fix", action="store_true",
                    help="re-run through the current realtime chain instead of showing the recorded output")
    ap.add_argument("--baseline", action="store_true",
                    help="re-run with the dead-bug leg estimate off (unconstrained network legs)")
    ap.add_argument("--pure-model", action="store_true",
                    help="disable pose calibration, anchoring and every output prior/constraint")
    ap.add_argument("--ignore-recorded-calibration", action="store_true",
                    help="ignore calibration snapshots stored in the recording, while keeping start-pose handling")
    ap.add_argument("--initial-calibration-only", action="store_true",
                    help="keep the recording's initial wearing calibration, but ignore later action calibration")
    ap.add_argument("--model", default=None,
                    help="with --deadbug-fix/--baseline: model id to re-run with (default: the recorded model)")
    ap.add_argument("--start-pose", choices=("tabletop",), default=None,
                    help="apply an explicit dead-bug start-pose constraint to an older recording")
    ap.add_argument("--rebase-start-pose", choices=("tabletop",), default=None,
                    help="persistently transplant model/IMU motion deltas onto this start pose")
    ap.add_argument("--start-context-frames", type=int, default=0,
                    help="prime a fresh model from the recording's first N action-pose frames")
    ap.add_argument("--start-offset-frames", type=int, default=0,
                    help="start output at this recording frame; context ends immediately before it")
    a = ap.parse_args()
    src = resolve_recording_path(a.recording)
    suffix = ("_pure_model.html" if a.pure_model else "_baseline.html" if a.baseline else
              "_deadbug_fix.html" if a.deadbug_fix else "_smpl.html")
    dst = a.out or src.with_name(src.stem + suffix)
    print(write_mesh_replay(src, dst, deadbug_fix=a.deadbug_fix, baseline=a.baseline,
                            pure_model=a.pure_model,
                            model_id=a.model, start_pose=a.start_pose,
                            start_context_frames=max(0, a.start_context_frames),
                            start_offset_frames=max(0, a.start_offset_frames),
                            rebase_start_pose=a.rebase_start_pose,
                            ignore_recorded_calibration=a.ignore_recorded_calibration,
                            initial_calibration_only=a.initial_calibration_only))
