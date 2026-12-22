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
    filled = np.zeros(n_frames, dtype=bool)
    for row in rows:
        values = np.asarray(row.get("rootTranslation", []), dtype=np.float32)
        legacy = np.asarray((row.get("diagnostics") or {}).get("rootTranslation", []), dtype=np.float32)
        if legacy.size == 3 and (values.size != 3 or not np.any(values)):
            values = legacy
        if values.size == 3:
            roots[_recorded_frame_index(row, n_frames)] = values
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
            contact = row.get("currentBirdDogContact")
            labels[index] = bird_dog_label(contact) if contact is not None else _leg_label(row.get("diagnostics"))
    for i in range(1, n_frames):
        if not labels[i]:
            labels[i] = labels[i - 1]
    return labels


def bird_dog_label(contact):
    """Show actual anchor state; a floor collision does not mean a locked support."""
    reasons = {
        "missing/stale IMU": "传感器数据不足",
        "knee not bent": "屈膝形态未恢复",
        "support IMU reference missing": "缺少支撑姿态参考",
        "IMU not back at support pose": "小腿尚未回到标定支撑姿态",
        "return not observed": "尚未确认返回动作",
        "IMU moving": "小腿仍在运动",
        "knee still returning": "膝盖仍在回收移动",
        "confirming return": "等待连续稳定",
        "return and stillness confirmed": "等待支撑形态确认",
    }
    parts = []
    for side, joint, name in (("left", 4, "左膝"), ("right", 5, "右膝")):
        locked = contact.get("contactLocked", {})
        is_locked = locked.get(joint, locked.get(str(joint), False))
        evidence = contact.get("kneeSupportEvidence", {}).get(side, {})
        text = "已锁定" if is_locked else "待确认 · " + reasons.get(evidence.get("reason"), "未锁定")
        parts.append(f"{name}：{text}")
    return "<br>".join(parts) + "<br><span>贴地画面不等于支撑确认；待确认时不固定接触点。</span>"


def write_mesh_replay(recording: Path, output: Path, precomputed=None, title_suffix=None) -> Path:
    rows = [json.loads(line) for line in recording.read_text(encoding="utf-8").splitlines() if line.strip()]
    ticks = [r for r in rows if r.get("type") == "tick"]
    frames = sum(int(r.get("ticks", 1)) for r in ticks)
    if not frames:
        # Backend replay recordings contain inferenceFrame / solarxrUpdate rows.
        frames = max((int(r.get("sourceUpdate", 0)) for r in rows
                      if r.get("type") == "inferenceFrame"), default=0)
    if precomputed is not None:
        q, labels = precomputed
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
    title = recording.name + " · 实时输出"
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
    a = ap.parse_args()
    src = resolve_recording_path(a.recording)
    dst = a.out or src.with_name(src.stem + "_smpl.html")
    print(write_mesh_replay(src, dst))
