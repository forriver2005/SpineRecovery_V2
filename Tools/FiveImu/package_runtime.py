"""Assemble the Android Expert runtime from the ARM64 base, model and live Python sources."""
import argparse
import gzip
import hashlib
import json
from io import BytesIO
from pathlib import Path
import tarfile


TOOLS = Path(__file__).resolve().parent
PRODUCTION = TOOLS.parents[1] / "python/production"
ROOT = "expert"
EXPERT_CHECKPOINT = "Models/expert_1m/checkpoint.pt"
PROJECT = TOOLS.parents[1]
EXPERT_SOURCE = PROJECT / EXPERT_CHECKPOINT
MODULES = """
    __init__ accel_frame bridge_calibration calibration exercise_calibration exercise_countdown
    expert frame_chain imudino_backbone input_recording layout layouts model_backends paths
    pose_calibration pose_context reach_heading recording rotmat run solarxr_client start_pose_fit
    stream_out torch_blocks web_visualizer
""".split()


def verify_release():
    release = json.loads(EXPERT_SOURCE.with_name("release.json").read_text(encoding="utf-8"))
    if release["model"] != EXPERT_SOURCE.parent.name or release["version"] != "v2":
        raise ValueError("Unexpected model release")
    for name in ("checkpoint.pt", "expert.py", "imudino_backbone.py", "torch_blocks.py"):
        data = (EXPERT_SOURCE.read_bytes() if name == "checkpoint.pt" else
                (PRODUCTION / name).read_text(encoding="utf-8").encode("utf-8"))
        if hashlib.sha256(data).hexdigest() != release["files"][name]:
            raise ValueError(f"Release mismatch: {name}")


def mobile_sources():
    verify_release()
    yield "model_pose_runtime.py", (TOOLS / "model_runtime.py").read_bytes()
    yield "hospital_sync.py", (TOOLS / "hospital_sync.py").read_bytes()
    yield "imu_archive.py", (TOOLS / "imu_archive.py").read_bytes()
    yield "model-sha256.txt", hashlib.sha256(EXPERT_SOURCE.read_bytes()).hexdigest().encode()
    yield "model-runtime-args.txt", b"--handoff expert --host 127.0.0.1 --feed-interval-ms 16 --infer-every 2\n"
    for module in MODULES:
        data = (PRODUCTION / f"{module}.py").read_text(encoding="utf-8")
        compile(data, module, "exec")
        yield f"{ROOT}/python/production/{module}.py", data.encode("utf-8")
    for dependency in ("mobileposer", "solarxr_protocol", "runtime_contract.py"):
        src = PROJECT / "python" / dependency
        if not src.exists():
            raise FileNotFoundError(src)
        for path in sorted(src.rglob("*")) if src.is_dir() else [src]:
            if path.is_file() and path.suffix in {".pkl", ".py"}:
                yield f"{ROOT}/{path.relative_to(PROJECT).as_posix()}", path.read_bytes()
    yield f"{ROOT}/{EXPERT_CHECKPOINT}", EXPERT_SOURCE.read_bytes()


def add_bytes(target, name, data):
    entry = tarfile.TarInfo(name)
    entry.size = len(data)
    if name.endswith(".py"):
        # Android unpacks over the last runtime. CPython checks mtime and size,
        # so a zero tar timestamp reuses stale bytecode for equal-length edits.
        stamp = int.from_bytes(hashlib.sha256(data).digest()[:4], "big")
        entry.mtime = (stamp & 0x7fffffff) or 1
    target.addfile(entry, BytesIO(data))


def package(base, output):
    if not EXPERT_SOURCE.is_file() or EXPERT_SOURCE.stat().st_size < 38_000_000:
        raise FileNotFoundError(f"Missing expert weights: {EXPERT_SOURCE}")
    temporary = output.with_suffix(".tmp")
    try:
        with tarfile.open(base, "r|gz") as source, temporary.open("wb") as stream, \
                gzip.GzipFile(filename="", fileobj=stream, mode="wb", compresslevel=3, mtime=0) as zipped, \
                tarfile.open(fileobj=zipped, mode="w|") as target:
            for item in source:
                if item.name.removeprefix("./").split("/")[0] not in {"python", "site", "lib", "usr"}:
                    raise ValueError(f"Unexpected model or application in ARM base: {item.name}")
                target.addfile(item, source.extractfile(item) if item.isfile() else None)
            for name, data in mobile_sources():
                add_bytes(target, name, data)
        temporary.replace(output)
    finally:
        temporary.unlink(missing_ok=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("base", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    package(args.base, args.output)
