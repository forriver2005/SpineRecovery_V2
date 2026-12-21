"""Refresh live code and the expert checkpoint, preserving the legacy model and arguments."""
from pathlib import Path
import sys
import tarfile

from package_v7_runtime import CHECKPOINT, EXPERT_CHECKPOINT, EXPERT_SOURCE, add_bytes, mobile_sources


def update(archive):
    temporary = archive.with_suffix(".integration.tmp")
    try:
        with tarfile.open(archive, "r|gz") as source, tarfile.open(temporary, "w:gz", compresslevel=3) as target:
            roots = []
            for entry in source:
                name = entry.name.removeprefix("./")
                if name.endswith("/" + EXPERT_CHECKPOINT):
                    continue
                if name.endswith("/" + CHECKPOINT):
                    roots.append(name.split("/")[0])
                if name in {"model_pose_runtime.py", "hospital_sync.py"} or \
                        name.partition("/")[2].startswith("runtime/python/production/"):
                    continue
                target.addfile(entry, source.extractfile(entry) if entry.isfile() else None)
            if len(roots) != 1:
                raise ValueError("Expected exactly one V7 2.7M checkpoint")
            target.add(EXPERT_SOURCE, f"{roots[0]}/{EXPERT_CHECKPOINT}")
            for name, data in mobile_sources(roots[0]):
                add_bytes(target, name, data)
        temporary.replace(archive)
    finally:
        temporary.unlink(missing_ok=True)


if __name__ == "__main__":
    update(Path(sys.argv[1]))
