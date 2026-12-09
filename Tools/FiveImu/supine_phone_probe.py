"""Drive five UDP trackers and compare the tested APK's SolarXR feed to the JVM controls.

Send requires NumPy and SciPy. Read also requires the V7 handoff's runtime/python
on PYTHONPATH, flatbuffers and websockets. Execute from the Unity repo root.
"""
import argparse
import asyncio
from contextlib import aclosing
import csv
import json
import math
from pathlib import Path
import socket
import struct
import time

import numpy as np
from scipy.spatial.transform import Rotation

ROLES = ("LEFT_HAND", "RIGHT_HAND", "LEFT_LOWER_LEG", "RIGHT_LOWER_LEG", "WAIST")
POSITION_IDS = (17, 18, 9, 10, 5)  # SlimeVR TrackerPosition.id in UDP packet 15
BODY_PARTS = (18, 19, 8, 9, 4)  # SolarXR BodyPart
EVIDENCE = Path(".codex/supine-acceptance")


def rot(axis, degrees):
    return Rotation.from_euler(axis, degrees, degrees=True)


MAT = rot("x", 90)
# Independent three-axis attachments, including a tilted waist sensor on first use.
MOUNTS = [rot("y", y) * rot("x", x) * rot("z", z) for x, y, z in
          [(19, -38, 11), (-24, 61, 13), (17, 112, -23), (-14, -77, 26), (28, 44, -18)]]
DRIFT = [rot("y", angle) for angle in (30, -20, 45, -35, 15)]
ACCEL = np.array([.43, -1.72, 2.54])


def targets(mode, frame, recorded):
    """Return physical raw, expected corrected and tracker-local linear acceleration for each sender."""
    body = [Rotation.identity() for _ in ROLES]
    if mode in ("B", "badB"):
        body = [rot("x", angle) for angle in (90, 90, -53, -49, 0 if mode == "B" else 1)]
    elif mode == "C":
        # Patient's right shoulder (+X) moves toward the mat. Arms are down.
        body = [rot("y", -45) * rot("x", angle) for angle in (0, 0, -53, -49, 0)]
    elif mode == "left":
        body[0] = rot("z", 11) * rot("x", 66)
    elif mode == "rightleg":
        body[3] = rot("x", -51)
    elif mode == "three":
        body = [rot("y", 37 - 13*i) * rot("x", 23 + 6*i) * rot("z", 19 - 11*i) for i in range(5)]
    elif mode != "A":
        action = mode.removesuffix("-motion")
        data = recorded[action]
        values = data["recorded"][frame % len(data["recorded"])] if mode.endswith("-motion") else data["rest"]
        result = []
        for i, (quaternion, world_accel) in enumerate(values):
            corrected = Rotation.from_quat(quaternion)
            # The recorded samples are already in the adjusted physical world.
            raw = DRIFT[i] * corrected * MOUNTS[i]
            result.append((raw, corrected, raw.inv().apply(world_accel)))
        return result
    return [(DRIFT[i] * MAT * pose * MOUNTS[i], MAT * pose, ACCEL) for i, pose in enumerate(body)]


def send(args):
    dest = (args.host, args.port)
    sockets = [socket.socket(socket.AF_INET, socket.SOCK_DGRAM) for _ in ROLES]
    firmware = b"supine-probe\0"
    fixtures = json.loads(args.fixtures.read_text()) if args.fixtures else {}
    mode, frame, seq = None, 0, 0
    registered_at = [0.] * 5
    for sock in sockets:
        sock.bind(("", 0))
        sock.setblocking(False)
    next_frame = time.monotonic()
    while True:
        now = time.monotonic()
        requested = args.mode_file.read_text(encoding="utf-8-sig").strip() if args.mode_file.exists() else "A"
        if requested == "stop":
            break
        if requested and requested != mode:
            mode, frame = requested, 0
            print(f"{time.time():.3f} UDP mode {mode} --> {dest}", flush=True)
        for i, (raw, _, local_accel) in enumerate(targets(mode or "A", frame, fixtures)):
            sock = sockets[i]
            def packet(kind, payload):
                nonlocal seq
                seq += 1
                sock.sendto(struct.pack(">IQ", kind, seq) + payload, dest)
            while True:
                try:
                    answer, sender = sock.recvfrom(2048)
                except (BlockingIOError, ConnectionResetError):
                    break
                if sender != dest:
                    continue
                if answer.startswith(b"\x03Hey OVR"):
                    print(f"{time.time():.3f} {ROLES[i]} handshake acknowledged by {sender}", flush=True)
                    registered_at[i] = now
                    packet(15, struct.pack(">BBB H BBB", 0, 1, 8, 0, 1, POSITION_IDS[i], 0))
                elif len(answer) >= 16 and answer[:4] == struct.pack(">I", 10):
                    registered_at[i] = now
                    packet(10, answer[12:16])
                elif len(answer) >= 4:
                    registered_at[i] = now
            # Resend until registered and whenever the service disappears then restarts.
            if frame % 60 == 0 and now - registered_at[i] > 2:
                mac = bytes([2, 0x53, 0x55, 0x50, 0, i+1])
                packet(3, struct.pack(">7IB", 0, 8, 0, 0, 0, 0, 22, len(firmware)) + firmware + mac)
                packet(15, struct.pack(">BBBHBBB", 0, 1, 8, 0, 1, POSITION_IDS[i], 0))
            # Firmware sends quaternion xyzw. SlimeVR left-multiplies Rx(-90) on receipt.
            wire = (MAT * raw).as_quat()
            packet(17, struct.pack(">BB4fB", 0, 1, *wire, 3))
            packet(4, struct.pack(">3fB", *local_accel, 0))
        frame += 1
        next_frame = max(next_frame + 1/60, time.monotonic())
        time.sleep(max(0, next_frame - time.monotonic()))


def angle(first, second):
    return math.degrees((first.inv() * second).magnitude())


async def read(args):
    from production.solarxr_client import stream_trackers
    fixtures = json.loads(args.fixtures.read_text()) if args.fixtures else {}
    expected = targets(args.mode, 0, fixtures)
    jvm_frames = {"A": 0, "left": 16, "rightleg": 115, "three": 148}
    if args.standing_csv and args.mode in jvm_frames:
        with args.standing_csv.open() as f:
            for row in csv.DictReader(f):
                if int(row["frame"]) == jvm_frames[args.mode]:
                    i = ROLES.index(row["role"])
                    raw, _, acc = expected[i]
                    standing = Rotation.from_quat([float(row[c]) for c in "xyzw"])
                    expected[i] = raw, MAT * standing, acc
    rows = []
    counts = [0] * 5
    args.output.parent.mkdir(parents=True, exist_ok=True)
    with args.output.open("w", encoding="utf-8") as output:
        stream = stream_trackers(args.endpoint, minimum_time_since_last_ms=33)
        async with asyncio.timeout(args.timeout), aclosing(stream):
            async for samples in stream:
                for sample in samples.values():
                    if sample.body_part not in BODY_PARTS or not sample.online:
                        continue
                    i = BODY_PARTS.index(sample.body_part)
                    if counts[i] >= args.samples:
                        continue
                    raw, adjusted, acc = expected[i]
                    actual_raw = Rotation.from_quat(sample.raw_quat_xyzw)
                    actual_adjusted = Rotation.from_quat(sample.quat_xyzw)
                    row = dict(time=time.time(), mode=args.mode, role=ROLES[i], device=sample.tracker_key,
                               raw_xyzw=sample.raw_quat_xyzw, adjusted_xyzw=sample.quat_xyzw,
                               linear_accel=sample.accel_xyz, expected_raw_xyzw=raw.as_quat().tolist(),
                               expected_adjusted_xyzw=adjusted.as_quat().tolist(),
                               expected_linear_accel=raw.apply(acc).tolist(), raw_deg=angle(raw, actual_raw),
                               adjusted_deg=angle(adjusted, actual_adjusted),
                               accel_error_m_s2=float(np.linalg.norm(raw.apply(acc)-sample.accel_xyz)))
                    rows.append(row)
                    output.write(json.dumps(row) + "\n")
                    counts[i] += 1
                if min(counts) >= args.samples:
                    break
    if min(counts) < args.samples:
        raise RuntimeError(f"Incomplete physical-role feed: {counts}")
    max_errors = {role: [max(r[field] for r in rows if r["role"] == role)
                         for field in ("raw_deg", "adjusted_deg", "accel_error_m_s2")] for role in ROLES}
    print(json.dumps(dict(mode=args.mode, samples=counts, fields=["raw_deg","adjusted_deg","accel_error_m_s2"],
                          maxima=max_errors), indent=2))
    if any(raw > 1 or (not args.before and corrected > 1) or accel > .01 for raw, corrected, accel in max_errors.values()):
        raise SystemExit(2)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    sender = commands.add_parser("send")
    sender.add_argument("--host", required=True)
    sender.add_argument("--port", type=int, default=6969)
    sender.add_argument("--mode-file", type=Path, default=EVIDENCE / "pose.txt")
    sender.add_argument("--fixtures", type=Path, help="Optional recorded 5IMU rest/recorded JSON for model preparation")
    reader = commands.add_parser("read")
    reader.add_argument("--endpoint", default="ws://127.0.0.1:22110")
    reader.add_argument("--mode", choices=("A","B","C","badB","left","rightleg","three","hipthrust","sidebridge_right"), required=True)
    reader.add_argument("--fixtures", type=Path, help="Recorded rest poses, for verifying the subsequent model input")
    reader.add_argument("--output", type=Path, required=True)
    reader.add_argument("--standing-csv", type=Path, help="Original JVM standing-control.csv for measured A and dynamics")
    reader.add_argument("--samples", type=int, default=20)
    reader.add_argument("--before", action="store_true", help="Measure initial angular error before applying calibration")
    reader.add_argument("--timeout", type=float, default=15)
    args = parser.parse_args()
    if args.command == "send":
        send(args)
    else:
        asyncio.run(read(args))

