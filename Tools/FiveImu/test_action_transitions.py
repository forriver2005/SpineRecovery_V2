"""Synthetic transition matrix: same target must not depend on the prior action."""
import unittest

import numpy as np

from production.pose_calibration import PoseCalibrator
from production.exercise_calibration import EXERCISES
from production.start_pose_fit import EXPERT_START_BASE, reset_calibrator, TEMPLATES, WAIST_TEMPLATES

LABELS = ["lw", "rw", "ls", "rs", "waist"]
ACTIONS = ("birddog", "lyingcat", "deadbug", "hipthrust", "crunch",
           "sidebridge_left", "sidebridge_right", "side_bridge_straight_left",
           "side_bridge_straight_right", "side_leg_lift_left", "side_leg_lift_right",
           "curl_up_overhead")


class ActionTransitionTests(unittest.TestCase):
    def test_calibration_matrix_replaces_previous_action_reference(self):
        self.assertEqual(EXPERT_START_BASE, {
            "deadbug_legs_only": "deadbug",
            "birddog_arms_only": "birddog",
            "birddog_legs_only": "birddog",
            "spine_relax": "hipthrust",
            "curl_up_flat": "hipthrust",
            "dead_bug_legs_easy": "hipthrust",
        })
        calibration_actions = ACTIONS + tuple(EXPERT_START_BASE)
        self.assertEqual(set(calibration_actions), set(EXERCISES))
        cal = PoseCalibrator(LABELS)
        fresh = PoseCalibrator(LABELS)
        for source in calibration_actions:
            for target in calibration_actions:
                with self.subTest(source=source, target=target):
                    for action in (source, target):
                        start = EXERCISES[action]["default_start_pose"]
                        key = (EXPERT_START_BASE.get(action, action), start)
                        template = dict(TEMPLATES[key], waist=WAIST_TEMPLATES[key])
                        sample = np.stack([template[label] for label in LABELS])
                        samples = np.repeat(sample[None], 30, axis=0)
                        cal.clear_history()
                        passed, _ = reset_calibrator(cal, samples, action, start)
                        self.assertTrue(passed)
                    passed, _ = reset_calibrator(fresh, samples, target, start)
                    self.assertTrue(passed)
                    np.testing.assert_allclose(cal.headings, fresh.headings, atol=1e-8)
                    np.testing.assert_allclose(cal.corrections, fresh.corrections, atol=1e-8)


if __name__ == "__main__":
    unittest.main()
