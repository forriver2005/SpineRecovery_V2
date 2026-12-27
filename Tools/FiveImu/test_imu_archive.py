import gzip
import json
from pathlib import Path
import tempfile
import time
from types import SimpleNamespace
import unittest
import uuid

from imu_archive import TrainingArchive


class BackupTest(unittest.TestCase):
    def test_uninterpolated_partial_updates_are_preserved_in_arrival_order(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            uid = str(uuid.uuid4())
            (root / uid).mkdir()
            marker = root / "active.json"
            marker.write_text(json.dumps(dict(uid=uid, state="training", itemIndex=2, stepIndex=3)))
            archive = TrainingArchive(root, "model")
            for _ in range(100):
                if archive.current:
                    break
                time.sleep(.02)
            self.assertIsNotNone(archive.current)
            keys = [str(i) for i in range(5)]
            sample = SimpleNamespace(status=1, raw_quat_xyzw=(0, 0, 0, 1), quat_xyzw=(1, 0, 0, 0),
                                     raw_angular_velocity_xyz=None, raw_acceleration_xyz=(1, 2, 3),
                                     accel_xyz=(4, 5, 6), reference_adjusted_accel_xyz=None)
            for ns, selected in [(1.00, keys), (1.01, ["3"]), (1.06, ["0", "4"])]:
                archive.capture(ns, dict.fromkeys(selected, sample), keys, keys, "deadbug", 9)
            for attempt in range(20):
                try:
                    marker.unlink()
                    break
                except PermissionError:
                    if attempt == 19:
                        raise
                    time.sleep(.01)
            target = root / uid / "samples.gz"
            for _ in range(100):
                if target.exists():
                    break
                time.sleep(.02)
            with gzip.open(target, "rt") as stream:
                header, *events = [json.loads(line) for line in stream]
            self.assertEqual(header["version"], 3)
            self.assertEqual([e["ns"] for e in events], [1000000000, 1010000000, 1060000000])
            self.assertEqual([len(e["sensors"]) for e in events], [5, 1, 2])
            self.assertEqual(events[1]["sensors"][0]["key"], "3")
            self.assertEqual(events[2]["sensors"][0]["rawAcceleration"], [1, 2, 3])
            self.assertEqual(events[0]["step"]["stepIndex"], 3)


if __name__ == "__main__":
    unittest.main()
