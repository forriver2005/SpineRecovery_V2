"""Bundle the original V7 runtime and checkpoints with the ARM64 Python distribution."""
import argparse
from io import BytesIO
from pathlib import Path
import tarfile
from update_packaged_runtime import update

p = argparse.ArgumentParser(description=__doc__)
p.add_argument("base", type=Path)
p.add_argument("handoff", type=Path)
p.add_argument("output", type=Path)
p.add_argument("--model", choices=("6m", "2.7m"), default="6m")
a = p.parse_args()

# These are artifacts from the old base or the experimental model injection.
replaced = {"handoff", "live_2p7m_python", "models", "sensor-replay", "model_pose_runtime.py",
            "model-runtime-args.txt", "v7-model.onnx", "v7_2p7m_stream.py"}
temporary = a.output.with_suffix(".tmp")
try:
    with tarfile.open(a.base, "r|gz") as source, tarfile.open(temporary, "w:gz", compresslevel=3) as target:
        for item in source:
            name = item.name.removeprefix("./")
            if name.split("/")[0] not in replaced:
                target.addfile(item, source.extractfile(item) if item.isfile() else None)
        if (a.handoff / "START.txt").is_file() and a.model == "2.7m":
            # A separate directory keeps previous APKs' extracted files out of this service.
            target.add(a.handoff, a.handoff.name)
            flags = f"--handoff {a.handoff.name} --v7-2p7m --host 127.0.0.1 --feed-interval-ms 16 --infer-every 2\n".encode()
        else:
            for relative in ("runtime/python", "local_models"):
                target.add(a.handoff / relative, "handoff/" + relative,
                           filter=lambda entry: None if {"__pycache__", "recordings"}.intersection(
                               Path(entry.name).parts) else entry)
            flags = b"--v7-2p7m\n" if a.model == "2.7m" else b"--v7-small\n"
        target.add(Path(__file__).with_name("v7_model_runtime.py"), "model_pose_runtime.py")
        entry = tarfile.TarInfo("model-runtime-args.txt")
        entry.size = len(flags)
        target.addfile(entry, BytesIO(flags))
    temporary.replace(a.output)
    update(a.output)
finally:
    temporary.unlink(missing_ok=True)
