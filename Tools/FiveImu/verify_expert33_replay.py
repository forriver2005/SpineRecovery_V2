"""Compare deployed features and raw rotations with saved independent desktop predictions.

Supply the extracted mobile runtime, test22 output folder and KinectTestSet/sessions.
Replay the same packet timestamps and input Hz here to isolate model parity from live resampling.
"""
from pathlib import Path
import json
import sys
import numpy as np
from scipy.spatial.transform import Rotation
import torch

root, results, sessions = [Path(p).resolve() for p in sys.argv[1:]]
handoff = root / "live_2p7m_python_20261205"
sys.path[:0] = [str(handoff / "runtime/python"), str(handoff / "local_models/model_code")]
from production.expert33 import PROTOCOL, StreamAdapter, SENSORS, POSE_SLOTS, Y_UP_TO_Z_UP
from production.rotmat import batch_smpl_matrix_to_unity_quat_xyzw

torch.set_num_threads(3)
adapter = StreamAdapter(handoff / "local_models/checkpoints/expert33_1m/checkpoint.pt")
data = json.loads((results / "inference.json").read_text(encoding="utf8"))
assert data["hashes"]["new33"] == torch.load(handoff / "local_models/checkpoints/expert33_1m/checkpoint.pt",
                                             weights_only=True, map_location="cpu")["source_sha256"]
errors = []
seen = set()
for row in data["sessions"]:
    action, = [a for a, protocol in PROTOCOL.items() if protocol == row["p"]]
    seen.add(row["p"])
    adapter.set_action(None)
    adapter.set_action(action)
    adapter.rate = row["hz"]
    with np.load(results / "pred" / (row["id"] + ".npz")) as z:
        ids, baseline, stamps = z["imu_id"], z["new33"], z["timestamps"]
    # After the shared 30-sample reference is fixed; include padding and window boundaries.
    indices = np.unique(np.r_[np.arange(29, 66), np.linspace(66, len(ids)-1, 48, dtype=int)])
    check = dict(zip(ids[indices], indices))
    clip = []
    with (sessions / row["name"] / "imu_frames.jsonl").open(encoding="utf8") as stream:
        packets = sorted(map(json.loads, stream), key=lambda x:x["imu_seq"])
    for i, packet in enumerate(packets):
        trackers = {t["body_part"]: t for t in packet["imu"]["trackers"]}
        t = packet.get("imu_source_time_ns") or packet["imu_received_ns"]
        q = np.array([trackers[s]["rotation_calibrated_wxyz"] for s in SENSORS])
        a = np.array([trackers[s]["linear_acceleration_world_mps2"] for s in SENSORS])
        adapter._emit(t, Rotation.from_quat(q[:, [1,2,3,0]]), a)
        if i not in check:
            continue
        j = check[i]
        assert stamps[j] == t
        wire = batch_smpl_matrix_to_unity_quat_xyzw(adapter.infer().numpy())
        # Undo Unity handedness and camera frame to compare all 18 slots, including the pelvis.
        mirror = np.diag([-1., 1., 1.])
        r = mirror @ Rotation.from_quat(wire[POSE_SLOTS]).as_matrix() @ mirror
        r[0] = np.diag([1., -1., -1.]) @ r[0]
        pred = Y_UP_TO_Z_UP @ r @ Y_UP_TO_Z_UP.T
        clip.extend(np.degrees(Rotation.from_matrix(pred @ baseline[j].transpose(0,2,1)).magnitude()))
    assert len(clip) == len(indices) * 18
    errors.extend(clip)
    print(row["id"], len(clip)//18, "windows, max degrees", max(clip), flush=True)
assert seen == set(PROTOCOL.values()) and len(data["sessions"]) == 22
print("All joints", len(errors), "mean degrees", np.mean(errors), "max degrees", max(errors))
assert max(errors) < 0.01
