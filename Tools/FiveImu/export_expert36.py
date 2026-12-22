"""Create the phone checkpoint without recordings, file names or training metadata."""
import argparse
import hashlib
from pathlib import Path
import statistics
import torch

SOURCE_SHA = "79e09d73d33e74213fa3f097d31804c360fdd780865921171238df10be2aca43"
OUTPUT = Path(__file__).resolve().parents[2] / "Models/expert36_1m/checkpoint.pt"


def export(source):
    if hashlib.sha256(source.read_bytes()).hexdigest() != SOURCE_SHA:
        raise ValueError("Expected the verified 36-session 1M checkpoint")
    ck = torch.load(source, map_location="cpu", weights_only=True)
    m = ck["manifest"]
    assert len(m["sessions"]) == 36 and ck["epoch"] == 80 and ck["expert_size"] == "1m"
    model = {k: ck[k] for k in ("architecture", "actions", "window", "pose_slots", "templates",
                                 "encoder_config", "encoder", "decoder", "expert_config")}
    model.update(source_sha256=SOURCE_SHA, sensors=m["sensors"], mean=m["mean"], std=m["std"],
                 training_hz=statistics.median(r["input_hz"] for r in m["sessions"]),
                 routes=[(p["protocol_id"], p["expert_id"], p["expert_action_index"]) for p in ck["protocols"]])
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    tmp = OUTPUT.with_suffix(".tmp")
    torch.save(model, tmp)
    saved = torch.load(tmp, map_location="cpu", weights_only=True)
    for key in ("encoder", "decoder"):
        assert all(torch.equal(v, saved[key][k]) for k, v in ck[key].items())
    tmp.replace(OUTPUT)
    print(OUTPUT, model["training_hz"], model["routes"])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    export(parser.parse_args().source)
