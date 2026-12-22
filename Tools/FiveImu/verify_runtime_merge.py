"""Check that the bundled ARM dependencies, code and single checkpoint match this checkout."""
from hashlib import sha256
import sys
import tarfile

from package_runtime import EXPERT_CHECKPOINT, ROOT, mobile_sources


def files(path):
    result = {}
    with tarfile.open(path, "r|gz") as archive:
        for item in archive:
            name = item.name.removeprefix("./")
            if item.isdir():
                continue
            if name in result:
                raise ValueError(f"Duplicate archive path: {name}")
            digest = sha256()
            if item.isfile():
                with archive.extractfile(item) as stream:
                    while chunk := stream.read(1024 * 1024):
                        digest.update(chunk)
            else:
                digest.update(item.linkname.encode())
            result[name] = digest.hexdigest()
    return result


def verify(base, runtime):
    if not all(name.split("/")[0] in {"lib", "usr", "site", "python"} for name in base):
        raise ValueError("Only ARM dependencies may be stored in the base")
    expected = {name: sha256(data).hexdigest() for name, data in mobile_sources()}
    checkpoints = [n for n in runtime if n.endswith((".pt", ".onnx", ".pth.tar"))]
    if checkpoints != [f"{ROOT}/{EXPERT_CHECKPOINT}"]:
        raise ValueError(f"Unexpected model files: {checkpoints}")
    if "python/bin/python3.11" not in base or runtime != {**base, **expected}:
        raise ValueError("Bundled runtime differs from ARM base or project files")
    print(f"Verified {len(base)} ARM dependencies and {len(expected)} runtime files including {checkpoints[0]}")


if __name__ == "__main__":
    verify(files(sys.argv[1]), files(sys.argv[2]))
