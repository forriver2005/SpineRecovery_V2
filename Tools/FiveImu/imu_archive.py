"""Session-scoped phone IMU journal. No disk or network I/O in the model loop."""
import gzip
import json
import queue
import re
import sys
import threading
import time


class TrainingArchive:
    def __init__(self, root, digest):
        self.root, self.digest = root, digest
        self.events = queue.Queue(1024)
        self.current = None
        self.failed = set()
        threading.Thread(target=self._write, name="imu-journal", daemon=True).start()

    def capture(self, received, samples, keys, labels, action, calibration_id):
        """Keep tracker updates before the model clock interpolates or repeats them."""
        current = self.current
        if not current:
            return
        uid, step = current
        if uid in self.failed:
            return
        try:
            rows = [(label, key, samples[key]) for label, key in zip(labels, keys) if key in samples]
            if rows:
                self.events.put_nowait((uid, dict(type="imu", ns=int(received * 1e9), step=step,
                    action=action, calibrationId=calibration_id, sensors=rows)))
        except queue.Full:
            self.failed.add(uid)
            print("IMU journal overflow", file=sys.stderr)

    def _control(self):
        try:
            marker = self.root / "active.json"
            data = json.loads(marker.read_bytes())
            if time.time() - marker.stat().st_mtime > 45:
                data["state"] = "inactive"
            uid = data.pop("uid")
            if re.fullmatch("[a-f0-9-]{36}", uid):
                return uid, data
        except (OSError, ValueError, KeyError):
            return None

    def _write(self):
        uid = stream = None
        poll = 0
        while True:
            try:
                if time.monotonic() >= poll:
                    poll = time.monotonic() + .1
                    control = self._control()
                    new = control[0] if control else None
                    if uid != new:
                        self.current = None
                        if stream:
                            while not self.events.empty():
                                source, event = self.events.get_nowait()
                                if source == uid:
                                    self._line(stream, event)
                            stream.close()
                            stream = None
                            if uid not in self.failed:
                                path.rename(path.with_name("samples.gz"))
                        uid = new
                        if uid and uid not in self.failed:
                            path = self.root / uid / "samples.part"
                            stream = gzip.open(path, "xb", compresslevel=1)
                            self._line(stream, dict(type="header", version=3, checkpoint=self.digest, clock="monotonic_ns"))
                    self.current = control if stream and control[1]["state"] != "inactive" else None
                source, event = self.events.get(timeout=.05)
                if source == uid and stream:
                    self._line(stream, event)
            except queue.Empty:
                continue
            except Exception as exc:
                self.current = None
                self.failed.add(uid)
                print("IMU journal write failed:", repr(exc), file=sys.stderr)
                stream = None
                time.sleep(.25)

    @staticmethod
    def _line(stream, event):
        if event["type"] == "imu":
            event["sensors"] = [
                dict(label=label, key=key, status=sample.status, rawQuat=sample.raw_quat_xyzw,
                     quat=sample.quat_xyzw, linearAcceleration=sample.accel_xyz,
                     rawAcceleration=sample.raw_acceleration_xyz,
                     rawAngularVelocity=sample.raw_angular_velocity_xyz,
                     adjustedAcceleration=sample.reference_adjusted_accel_xyz)
                for label, key, sample in event["sensors"]]
        stream.write((json.dumps(event, default=lambda a: a.tolist(), allow_nan=False,
                                 separators=(",", ":")) + "\n").encode())
