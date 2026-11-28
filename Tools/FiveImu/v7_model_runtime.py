"""Start the original V7 handoff with its native pose WebSocket."""
import argparse
import os
from pathlib import Path
import shlex
import sys

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--handoff", type=Path, default=Path(__file__).resolve().parent / "handoff")
    parser.add_argument("--control-port", default="21200")
    parser.add_argument("--torch-threads", default="4")
    args, runtime_args = parser.parse_known_args()
    extra_args = Path(__file__).resolve().with_name("model-runtime-args.txt")
    if extra_args.is_file():
        runtime_args = shlex.split(extra_args.read_text(encoding="utf-8")) + runtime_args
    sys.path[:0] = [str(args.handoff / "runtime/python"), str(args.handoff / "local_models/model_code")]
    os.environ.setdefault("MOTION_RECOVER_HAND_AS_FOREARM", "1")
    from production import run

    sys.argv = [sys.argv[0], "--port", args.control_port, "--torch-threads", args.torch_threads,
                "--no-auto-compare", *runtime_args]
    run.main()


if __name__ == "__main__":
    main()
