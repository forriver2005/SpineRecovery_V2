"""Assemble the Android V7 runtime from the ARM64 base, model and live Python sources."""
import argparse
import gzip
from io import BytesIO
from pathlib import Path
import tarfile

from hospital_sync import instrument_run

TOOLS = Path(__file__).resolve().parent
PRODUCTION = TOOLS.parents[1] / "python/production"
CHECKPOINT = "local_models/checkpoints/v7_imuformer2p7m_joint7_20261128/checkpoint.pt"
EXPERT_CHECKPOINT = "local_models/checkpoints/expert33_1m/checkpoint.pt"
EXPERT_SOURCE = TOOLS.parents[1] / "Models/expert33_1m/checkpoint.pt"
# Only live modules belong in the phone service. Keep browser exports and analysis tools out.
MODULES = """
    __init__ accel_frame arm_prior birddog_contact birddog_floor birddog_support
    birddog_transitions bridge_contact calibration curlup_contact deadbug_floor deadbug_legs
    exercise_calibration exercise_countdown expert33 frame_chain hold_floor input_recording layout layouts
    lyingcat_contact model_backends paths pose_calibration pose_context reach_heading recording
    rotmat run sidebridge_contact solarxr_client start_pose_constraint start_pose_fit stream_out
    web_visualizer
""".split()


def mobile_sources(root):
    yield "model_pose_runtime.py", (TOOLS / "v7_model_runtime.py").read_bytes()
    yield "hospital_sync.py", (TOOLS / "hospital_sync.py").read_bytes()
    for module in MODULES:
        data = (PRODUCTION / f"{module}.py").read_text(encoding="utf-8")
        if module == "run":
            data = instrument_run(data)
        compile(data.encode("utf-8"), module, "exec")
        yield f"{root}/runtime/python/production/{module}.py", data.encode("utf-8")


def add_bytes(target, name, data):
    entry = tarfile.TarInfo(name)
    entry.size = len(data)
    target.addfile(entry, BytesIO(data))


def package(base, handoff, output):
    if not EXPERT_SOURCE.is_file() or EXPERT_SOURCE.stat().st_size < 38_000_000:
        raise FileNotFoundError(f"Missing expert33 weights: {EXPERT_SOURCE}")
    if not (handoff / CHECKPOINT).is_file():
        raise FileNotFoundError(handoff / CHECKPOINT)
    root = handoff.name
    flags = f"--handoff {root} --v7-2p7m --host 127.0.0.1 --feed-interval-ms 16 --infer-every 2\n"
    temporary = output.with_suffix(".tmp")
    try:
        with tarfile.open(base, "r|gz") as source, \
                gzip.GzipFile(temporary, "wb", compresslevel=3, mtime=0) as zipped, \
                tarfile.open(fileobj=zipped, mode="w|") as target:
            # The base also contains an older handoff and an experimental ONNX model.
            for item in source:
                if item.name.removeprefix("./").split("/")[0] in {"python", "site", "lib", "usr"}:
                    target.addfile(item, source.extractfile(item) if item.isfile() else None)
            for relative in ("local_models/model_code/small_imudino_2p7m", CHECKPOINT,
                             "runtime/python/mobileposer", "runtime/python/solarxr_protocol",
                             "runtime/python/runtime_contract.py", "START.txt"):
                target.add(handoff / relative, f"{root}/{relative}",
                           filter=lambda entry: None if "__pycache__" in Path(entry.name).parts else entry)
            target.add(EXPERT_SOURCE, f"{root}/{EXPERT_CHECKPOINT}")
            add_bytes(target, "model-runtime-args.txt", flags.encode())
            for name, data in mobile_sources(root):
                add_bytes(target, name, data)
        temporary.replace(output)
    finally:
        temporary.unlink(missing_ok=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("base", type=Path)
    parser.add_argument("handoff", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--model", choices=("2.7m",), default="2.7m")
    args = parser.parse_args()
    package(args.base, args.handoff, args.output)
