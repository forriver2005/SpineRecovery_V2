"""Rebuild the embedded runtime from the local ARM dependencies and Expert36 model."""
from pathlib import Path
import sys

from package_runtime import PROJECT, package


def update(archive):
    package(PROJECT / "Tools/MobileInference/fiveimu-runtime-base.tgz", archive)


if __name__ == "__main__":
    update(Path(sys.argv[1]))
