"""Serve a live-reinferred SMPL-to-VRM comparison with real skinned meshes."""
from __future__ import annotations

import argparse
import gzip
import json
import socket
import struct
import subprocess
import sys
import threading
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import urlparse

import numpy as np

# The diagnostic must run both as a module and as a direct script.
PYTHON_ROOT = Path(__file__).resolve().parents[1]
if str(PYTHON_ROOT) not in sys.path:
    sys.path.insert(0, str(PYTHON_ROOT))

from production.paths import paths
from production.input_recording import list_replayable_recordings, load_input_recording
from production.web_visualizer import _get_smpl_model_gzip

# SMPL index to VRM 1.0 humanoid role. Missing helper joints keep their VRM bind rotation.
SMPL_TO_VRM = {
    0: "hips", 1: "leftUpperLeg", 2: "rightUpperLeg", 3: "spine",
    4: "leftLowerLeg", 5: "rightLowerLeg", 6: "chest",
    7: "leftFoot", 8: "rightFoot", 10: "leftToes", 11: "rightToes",
    13: "leftShoulder", 14: "rightShoulder", 15: "head",
    16: "leftUpperArm", 17: "rightUpperArm",
    18: "leftLowerArm", 19: "rightLowerArm",
    20: "leftHand", 21: "rightHand",
}

# glTF scalar storage and element widths accepted by this local VRM loader.
COMPONENT_DTYPES = {
    5121: np.dtype("<u1"), 5123: np.dtype("<u2"),
    5125: np.dtype("<u4"), 5126: np.dtype("<f4"),
}
TYPE_WIDTHS = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4, "MAT4": 16}


def resolve_recording_path(value: str | None) -> Path:
    """Resolve a recording name inside the runtime recordings directory.

    Args:
        value: Absolute path, recording filename, or filename without suffix.

    Returns:
        Existing JSONL recording path.
    """
    # 1. Normalize the CLI value and apply the known comparison recording default.
    text = (value or "").strip().strip('"')
    path = Path(text) if text else paths.recordings / "lyingcat_20261130_042453_336600.jsonl"
    if not path.is_absolute():
        path = paths.recordings / path
    if not path.suffix:
        path = path.with_suffix(".jsonl")
    # 2. Fail before starting the server when the requested evidence is unavailable.
    if not path.is_file():
        raise FileNotFoundError(f"recording not found: {path}")
    return path


def load_recording(path: Path) -> dict:
    """Load final runtime quaternions and root translations from a JSONL recording.

    Args:
        path: Recording containing prediction rows.

    Returns:
        Browser-ready synchronized pose frames.
    """
    # 1. Retain only frames that contain the final Unity-local SMPL pose contract.
    rows = [json.loads(line) for line in path.read_text(encoding="utf-8").splitlines() if line.strip()]
    frames, roots, times = [], [], []
    for row in rows:
        if row.get("type") != "prediction":
            continue
        values = np.asarray(row.get("unityLocalQuaternions", []), dtype=np.float32)
        if values.size != 96:
            continue
        frames.append(values.reshape(24, 4).round(7).tolist())
        # WHY: diagnostics.rootTranslation is the post-processed floor-aware value;
        # the top-level field in older recordings can remain all zeros.
        root = np.asarray(row.get("diagnostics", {}).get("rootTranslation", [0, 0, 0]), dtype=np.float32)
        roots.append((root if root.size == 3 else np.zeros(3)).round(7).tolist())
        times.append(float(row.get("t", len(times) / 60.0)))
    # 2. Reject recordings that cannot drive the requested final-pose comparison.
    if not frames:
        raise ValueError(f"recording has no final unityLocalQuaternions: {path}")
    # WHY: Recording rows are produced at the actual inference cadence, which
    # can be far below the model's nominal 60 Hz. Preserve the recorded duration.
    duration = times[-1] - times[0]
    playback_fps = (len(frames) - 1) / duration if len(frames) > 1 and duration > 0 else 60.0
    return {"fps": playback_fps, "frames": frames, "roots": roots, "times": times, "title": path.name}


def load_smpl_model(recording: dict) -> dict:
    """Load the reflected SMPL rest mesh used by the runtime browser viewer.

    Args:
        recording: Recording metadata used to locate a generated fallback asset.

    Returns:
        SMPL vertices, normals, weights, joint indices, hierarchy, and rest joints.
    """
    # 1. Prefer rebuilding from the licensed local model in the mobileposer environment.
    try:
        packed = _get_smpl_model_gzip()
    except (ImportError, ModuleNotFoundError):
        packed = None
    if packed is not None:
        return json.loads(gzip.decompress(packed).decode("utf-8"))
    # 2. Reuse the matching generated replay when a lightweight Python lacks torch.
    html_path = paths.recordings / f"{Path(recording['title']).stem}_smpl.html"
    source = html_path.read_text(encoding="utf-8")
    start = source.index("const D=") + len("const D=")
    embedded = json.loads(source[start:source.index(";", start)])
    return embedded["model"]


def read_glb(path: Path) -> tuple[dict, bytes]:
    """Read the JSON and binary chunks from a GLB/VRM file.

    Args:
        path: Binary glTF or VRM file.

    Returns:
        Parsed glTF document and its BIN chunk.
    """
    # 1. Validate the GLB header before trusting chunk offsets.
    raw = path.read_bytes()
    magic, version, total = struct.unpack_from("<4sII", raw, 0)
    if magic != b"glTF" or version != 2 or total != len(raw):
        raise ValueError(f"invalid GLB 2.0 file: {path}")
    # 2. Decode the JSON chunk and retain the binary payload for accessor reads.
    json_size, json_type = struct.unpack_from("<II", raw, 12)
    if json_type != 0x4E4F534A:
        raise ValueError("GLB first chunk is not JSON")
    document = json.loads(raw[20:20 + json_size].decode("utf-8").rstrip(" \x00"))
    offset = 20 + json_size
    bin_size, bin_type = struct.unpack_from("<II", raw, offset)
    if bin_type != 0x004E4942:
        raise ValueError("GLB second chunk is not BIN")
    return document, raw[offset + 8:offset + 8 + bin_size]


def read_accessor(document: dict, binary: bytes, accessor_index: int) -> np.ndarray:
    """Decode one dense glTF accessor while honoring offsets and byte stride.

    Args:
        document: Parsed glTF JSON document.
        binary: GLB BIN chunk.
        accessor_index: Accessor table index.

    Returns:
        Dense NumPy array with one row per accessor element.
    """
    # 1. Resolve the accessor's component type, shape, and absolute byte offset.
    accessor = document["accessors"][accessor_index]
    view = document["bufferViews"][accessor["bufferView"]]
    dtype = COMPONENT_DTYPES[accessor["componentType"]]
    width = TYPE_WIDTHS[accessor["type"]]
    count = accessor["count"]
    offset = view.get("byteOffset", 0) + accessor.get("byteOffset", 0)
    stride = view.get("byteStride", dtype.itemsize * width)
    # 2. Use a zero-copy view for packed data and a strided view otherwise.
    if stride == dtype.itemsize * width:
        return np.frombuffer(binary, dtype=dtype, count=count * width, offset=offset).reshape(count, width).copy()
    return np.ndarray((count, width), dtype=dtype, buffer=binary, offset=offset,
                      strides=(stride, dtype.itemsize)).copy()


def load_vrm_model(path: Path) -> dict:
    """Extract the visible VRM mesh, skin, hierarchy, bind pose, and humanoid map.

    Args:
        path: Local VRM 1.0 asset.

    Returns:
        Browser-ready mesh and retarget metadata.
    """
    # 1. Decode the primary skinned mesh and preserve its native joint indices.
    document, binary = read_glb(path)
    mesh_node = next((index for index, node in enumerate(document["nodes"])
                      if node.get("skin") == 0 and node.get("name") == "SKEL_Skin"), None)
    if mesh_node is None:
        raise ValueError("VRM has no SKEL_Skin node")
    primitive = document["meshes"][document["nodes"][mesh_node]["mesh"]]["primitives"][0]
    attributes = primitive["attributes"]
    positions = read_accessor(document, binary, attributes["POSITION"]).astype(np.float32)
    normals = read_accessor(document, binary, attributes["NORMAL"]).astype(np.float32)
    joint_ids = read_accessor(document, binary, attributes["JOINTS_0"]).astype(np.uint16)
    weights = read_accessor(document, binary, attributes["WEIGHTS_0"]).astype(np.float32)
    indices = read_accessor(document, binary, primitive["indices"]).reshape(-1).astype(np.uint32)
    # 2. Reconstruct the node hierarchy and bind-pose TRS for all skin nodes.
    nodes = document["nodes"]
    parents = [-1] * len(nodes)
    for parent_index, node in enumerate(nodes):
        for child in node.get("children", []):
            parents[child] = parent_index
    skin = document["skins"][0]
    inverse_bind = read_accessor(document, binary, skin["inverseBindMatrices"]).astype(np.float32)
    bind_nodes = []
    for node_index, node in enumerate(nodes):
        bind_nodes.append({
            "name": node.get("name", f"node_{node_index}"),
            "parent": parents[node_index],
            "translation": node.get("translation", [0, 0, 0]),
            "rotation": node.get("rotation", [0, 0, 0, 1]),
        })
    # 3. Resolve standard humanoid roles from VRM metadata rather than node names.
    human_bones = document["extensions"]["VRMC_vrm"]["humanoid"]["humanBones"]
    smpl_to_node = [-1] * 24
    for smpl_index, role in SMPL_TO_VRM.items():
        if role in human_bones:
            smpl_to_node[smpl_index] = human_bones[role]["node"]
    return {
        "vertices": positions.reshape(-1).round(7).tolist(),
        "normals": normals.reshape(-1).round(7).tolist(),
        "boneIds": joint_ids.reshape(-1).tolist(),
        "weights": weights.reshape(-1).round(7).tolist(),
        "faces": indices.tolist(),
        "nodes": bind_nodes,
        "skinJoints": skin["joints"],
        "inverseBind": inverse_bind.reshape(-1).round(8).tolist(),
        "smplToNode": smpl_to_node,
        "meshNode": mesh_node,
    }


def build_skin_transfer_map(smpl: dict, vrm: dict) -> list[int]:
    """Match each VRM skin bone to its strongest corresponding SMPL influence.

    Args:
        smpl: Runtime SMPL mesh with per-vertex skin indices and weights.
        vrm: Corresponding VRM mesh with per-vertex skin indices and weights.

    Returns:
        One SMPL skin-bone index for each VRM skin-bone index.
    """
    # 1. Accumulate all four influences per corresponding mesh vertex.
    vertex_count = len(smpl["vertices"]) // 3
    if len(vrm["vertices"]) // 3 != vertex_count:
        raise ValueError("SMPL and VRM vertex correspondence is unavailable")
    smpl_weights = np.zeros((vertex_count, 24), dtype=np.float64)
    vrm_weights = np.zeros((vertex_count, len(vrm["skinJoints"])), dtype=np.float64)
    for model, result in ((smpl, smpl_weights), (vrm, vrm_weights)):
        joint_ids = np.asarray(model["boneIds"], dtype=np.int64).reshape(vertex_count, 4)
        weights = np.asarray(model["weights"], dtype=np.float64).reshape(vertex_count, 4)
        np.add.at(result, (np.arange(vertex_count)[:, None], joint_ids), weights)
    # 2. Verify vertex identity through topology, allowing opposite face winding.
    # WHY: mesh_edit1 changes rest positions but preserves indexed triangles;
    # nearest-position matching incorrectly assigns ankle influences to knees.
    source_faces = np.sort(np.asarray(smpl["faces"]).reshape(-1, 3), axis=1)
    target_faces = np.sort(np.asarray(vrm["faces"]).reshape(-1, 3), axis=1)
    if not np.array_equal(source_faces, target_faces):
        raise ValueError("SMPL and VRM indexed topology does not match")
    overlap = vrm_weights.T @ smpl_weights
    mapping = np.argmax(overlap, axis=1).astype(int)
    # WHY: The extra SKEL_Root skin slot has no corresponding SMPL joint.
    for index, node in enumerate(vrm["skinJoints"]):
        if vrm["nodes"][node]["name"] == "SKEL_Root":
            mapping[index] = -1
    return mapping.tolist()


def page(recording: dict, vrm_path: Path) -> str:
    """Build a comparison page that receives fresh inference poses over WebSocket.

    Args:
        recording: Source recording metadata used for the replay label and mesh fallback.
        vrm_path: Humanoid mesh used by Unity.

    Returns:
        HTML document with embedded meshes but no saved prediction frames.
    """
    # 1. Embed both licensed local assets so the browser performs no network imports.
    smpl = load_smpl_model(recording)
    vrm = load_vrm_model(vrm_path)
    smpl_vertices = np.asarray(smpl["vertices"], dtype=np.float32).reshape(-1, 3)
    vrm_vertices = np.asarray(vrm["vertices"], dtype=np.float32).reshape(-1, 3)
    if smpl_vertices.shape != vrm_vertices.shape:
        raise ValueError("SMPL and VRM vertex correspondence is unavailable")
    reflected = vrm_vertices * np.array([-1, 1, 1], dtype=np.float32)
    # WHY: The edited avatar is smaller; fit one uniform display scale without
    # changing its proportions or any inference output.
    source_centered = smpl_vertices - smpl_vertices.mean(axis=0)
    target_centered = reflected - reflected.mean(axis=0)
    scale = float(np.sum(source_centered * target_centered) / np.sum(target_centered ** 2))
    alignment = smpl_vertices.mean(axis=0) - scale * reflected.mean(axis=0)
    residual = float(np.sqrt(np.mean((smpl_vertices - scale * reflected - alignment) ** 2)))
    if residual > 0.01:
        raise ValueError(f"SMPL and VRM rest meshes differ too much: RMS {residual:.6f} m")
    # WHY: Matching vertices reveal the exact glTF-to-Unity basis conversion and
    # rest-mesh origin shift; using it keeps the ground plane identical in both panes.
    vrm["smplAlignment"] = alignment.round(7).tolist()
    vrm["smplScale"] = scale
    vrm["alignmentRms"] = residual
    vrm["skinToSmpl"] = build_skin_transfer_map(smpl, vrm)
    # WHY: Saved predictions are historical output. Only raw IMU input is
    # reused; every play request launches the current inference implementation.
    duration = (recording["duration"] if "duration" in recording else
                recording["times"][-1] - recording["times"][0])
    payload = {"recording": {"title": recording["title"], "duration": duration},
               "smpl": smpl, "vrm": vrm}
    data = json.dumps(payload, separators=(",", ":"), ensure_ascii=False)
    # 2. Inject the immutable payload into the local renderer template.
    template = Path(__file__).with_name("humanoid_compare_template.html").read_text(encoding="utf-8")
    return template.replace("__DATA__", data)


class ReplayRuntime:
    """Own the one fresh raw-input inference process used by the comparison page."""

    def __init__(self, recording_path: Path):
        """Remember the raw recording without starting inference until Play."""
        self.recording_path = recording_path
        self.process = None
        self.lock = threading.Lock()

    def start(self, recording_name: str | None = None) -> int:
        """Restart current-code inference for a listed raw recording and return its port."""
        with self.lock:
            # 1. Resolve picker input against validated raw recordings only.
            if recording_name is not None:
                if not isinstance(recording_name, str):
                    raise ValueError("recording name must be a string")
                candidates = {path.name: path for path in list_replayable_recordings(paths.recordings)}
                if recording_name not in candidates:
                    raise ValueError(f"recording is not replayable: {recording_name}")
                self.recording_path = candidates[recording_name]
            # 2. Stop the prior loop so every Play imports the current Python code.
            self._stop_locked()
            # 3. Reserve an unused loopback port for the newly launched pose stream.
            with socket.socket() as candidate:
                candidate.bind(("127.0.0.1", 0))
                port = candidate.getsockname()[1]
            command = [sys.executable, "-m", "production.run", "--replay", str(self.recording_path),
                       "--port", str(port), "--no-auto-compare"]
            self.process = subprocess.Popen(command, cwd=PYTHON_ROOT)
            return port

    def _stop_locked(self) -> None:
        """End the previous inference child while the owner lock is held."""
        if self.process is None:
            return
        if self.process.poll() is None:
            self.process.terminate()
            try:
                self.process.wait(timeout=5)
            except subprocess.TimeoutExpired:
                self.process.kill()
                self.process.wait(timeout=5)
        self.process = None

    def stop(self) -> None:
        """Release the current inference child when playback or HTTP serving stops."""
        with self.lock:
            self._stop_locked()


class Handler(BaseHTTPRequestHandler):
    """Serve comparison assets and start fresh inference for each playback."""

    # Generated HTML shared by request handler instances.
    content = ""

    def do_GET(self):  # noqa: N802
        """Return the comparison page or the raw-input recording picker list."""
        route = urlparse(self.path).path
        if route == "/api/recordings":
            # WHY: The shared recordings folder also contains saved predictions,
            # which cannot be fed back through fresh raw-input inference.
            body = json.dumps({"recordings": [path.name for path in
                           list_replayable_recordings(paths.recordings)]}).encode("utf-8")
            self.send_response(200)
            self.send_header("Content-Type", "application/json; charset=utf-8")
            self.send_header("Content-Length", str(len(body)))
            self.send_header("Cache-Control", "no-store")
            self.end_headers()
            self.wfile.write(body)
            return
        # 1. Reject unrelated routes so stale VRM/CDN requests are visible as errors.
        if route not in ("/", "/index.html"):
            self.send_error(404)
            return
        # 2. Return the current generated page and force a fresh browser load.
        body = self.content.encode("utf-8")
        self.send_response(200)
        self.send_header("Content-Type", "text/html; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "no-store, no-cache, must-revalidate")
        self.send_header("Pragma", "no-cache")
        self.end_headers()
        self.wfile.write(body)

    def do_POST(self):  # noqa: N802
        """Start or stop the current replay requested by the browser controls."""
        route = urlparse(self.path).path
        if route not in ("/api/replay", "/api/replay/stop"):
            self.send_error(404)
            return
        try:
            # 1. Restart from raw input for Play; stop only this server's child.
            if route == "/api/replay":
                length = int(self.headers.get("Content-Length", "0"))
                if length > 4096:
                    self.send_error(413, "replay request is too large")
                    return
                request = json.loads(self.rfile.read(length)) if length else {}
                if not isinstance(request, dict):
                    raise ValueError("replay request must be an object")
                name = request.get("recording")
                port = self.server.replay_runtime.start(name) if name is not None else self.server.replay_runtime.start()
                payload = {"wsPort": port, "recording": name or self.server.replay_runtime.recording_path.name}
            else:
                self.server.replay_runtime.stop()
                payload = {"stopped": True}
            # 2. Report the live stream endpoint without caching a prediction.
            body = json.dumps(payload).encode("utf-8")
            self.send_response(200)
            self.send_header("Content-Type", "application/json; charset=utf-8")
            self.send_header("Content-Length", str(len(body)))
            self.send_header("Cache-Control", "no-store")
            self.end_headers()
            self.wfile.write(body)
        except (ValueError, json.JSONDecodeError) as exc:
            self.send_error(400, f"invalid replay selection: {exc}")
        except (OSError, subprocess.SubprocessError) as exc:
            self.send_error(503, f"replay startup failed: {exc}")

    def log_message(self, *_):
        """Suppress routine HTTP access logging for the local diagnostic."""
        return


def main() -> None:
    """Load local meshes and offer fresh raw-input inference on each Play."""
    # 1. Resolve the requested evidence and the exact Unity humanoid asset.
    parser = argparse.ArgumentParser()
    parser.add_argument("recording", nargs="?", default="lyingcat_20261130_042453_336600.jsonl")
    parser.add_argument("--port", type=int, default=8765)
    args = parser.parse_args()
    recording_path = resolve_recording_path(args.recording)
    # Use the exact UserAnimator asset from the practice scene so this page
    # diagnoses the mesh that the phone actually renders.
    vrm_path = Path(__file__).parents[3] / "MetaSpine5IMUPractice" / "MetaSpine5IMUPractice" / "Assets" / "Models" / "mesh_edit1.vrm"
    # 2. Validate the raw replay contract before serving; old prediction rows
    # are never needed to prepare the displayed comparison.
    raw_recording = load_input_recording(recording_path)
    Handler.content = page({"title": recording_path.name, "duration": raw_recording.duration}, vrm_path)
    # 3. Serve only on loopback for the desktop verification workflow.
    server = ThreadingHTTPServer(("127.0.0.1", args.port), Handler)
    server.replay_runtime = ReplayRuntime(recording_path)
    print(f"http://127.0.0.1:{args.port}/", flush=True)
    try:
        server.serve_forever()
    finally:
        server.replay_runtime.stop()
        server.server_close()


if __name__ == "__main__":
    main()
