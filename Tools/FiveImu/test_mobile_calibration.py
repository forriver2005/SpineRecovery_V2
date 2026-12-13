"""Regression tests for the two sample windows used by Unity exerciseCalibrationStart."""
import unittest

import numpy as np

from production.calibration import bone_orientation
from production.exercise_calibration import EXERCISES, ExerciseCalibration, PREPARE_SECONDS, START_HOLD_SECONDS
from production.pose_calibration import PoseCalibrator
from production.run import _preparation_samples
from production.start_pose_fit import reset_calibrator


LABELS = ["lw", "rw", "ls", "rs", "waist"]


class MobileCalibrationTests(unittest.TestCase):
    def test_preparation_includes_last_batch_before_history_clear(self):
        cal = PoseCalibrator(LABELS)
        for i in range(40):
            cal._history.append(np.full((5, 3, 3), i))
        quats = np.tile([0., 0., 0., 1.], (5, 1))
        window = _preparation_samples(cal._history, [(quats,)] * 3, LABELS)
        cal.clear_history()
        self.assertEqual(window.shape, (30, 5, 3, 3))
        np.testing.assert_array_equal(window[:27, 0, 0, 0], np.arange(13, 40))
        np.testing.assert_allclose(window[-1], bone_orientation(quats, LABELS).numpy())

    def test_final_reference_only_uses_hold_and_cancel_restores_backup(self):
        for action, exercise in EXERCISES.items():
            with self.subTest(action=action):
                cal = PoseCalibrator(LABELS)
                pose = exercise["default_start_pose"]
                original = cal.corrections.copy()
                prep = np.tile(np.eye(3), (30, 5, 1, 1))
                hold = np.tile(np.diag([1., -1., -1.]), (240, 5, 1, 1))
                live = ExerciseCalibration(cal, simple_start_only=True)
                live.start(action, pose)
                self.assertTrue(reset_calibrator(cal, prep, action, pose)[0])
                live.cancel()
                np.testing.assert_array_equal(cal.corrections, original)

                live.start(action, pose)
                reset_calibrator(cal, prep, action, pose)
                live.elapsed = PREPARE_SECONDS * 60
                cal._history.extend(hold)
                self.assertIsNone(live.advance(START_HOLD_SECONDS * 60 - 1))
                self.assertIn("240帧", live.advance(1)["message"])
                self.assertEqual(live.outcome, "complete")
                fresh = PoseCalibrator(LABELS)
                reset_calibrator(fresh, hold, action, pose)
                np.testing.assert_allclose(cal.headings, fresh.headings)
                np.testing.assert_allclose(cal.corrections, fresh.corrections)


if __name__ == "__main__":
    unittest.main()
