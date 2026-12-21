"""Synthetic transition matrix: same target must not depend on the prior action."""
import unittest
from unittest.mock import Mock

import numpy as np
import torch

from production.frame_chain import LegChain, postprocess_output
from production.pose_calibration import PoseCalibrator
from production.model_backends import SmallImudinoSession
from production.hold_floor import HoldFloor
from production.exercise_calibration import EXERCISES
from production.start_pose_fit import EXPERT_START_BASE, reset_calibrator, TEMPLATES, WAIST_TEMPLATES

LABELS = ["lw", "rw", "ls", "rs", "waist"]
ACTIONS = ("birddog", "lyingcat", "deadbug", "hipthrust", "crunch",
           "sidebridge_left", "sidebridge_right")


def pose_for(action):
    pose = np.tile(np.eye(3), (24, 1, 1))
    if action == "sidebridge_left":
        pose[0] = [[0, -1, 0], [1, 0, 0], [0, 0, 1]]
    elif action == "sidebridge_right":
        pose[0] = [[0, 1, 0], [-1, 0, 0], [0, 0, 1]]
    else:
        sign = -1 if action in ("birddog", "lyingcat") else 1
        pose[0] = [[1, 0, 0], [0, 0, -sign], [0, sign, 0]]
    return pose


def process(chain, action, pose):
    calibrator = PoseCalibrator(LABELS)
    calibrator.anchor_enabled = False
    return postprocess_output(torch.from_numpy(pose.copy()), calibrator, 0, LABELS,
                              False, "synthetic", chain, action_id=action)[0].numpy()


class ActionTransitionTests(unittest.TestCase):
    def test_calibration_matrix_replaces_previous_action_reference(self):
        self.assertEqual(EXPERT_START_BASE, {
            "deadbug_legs_only": "deadbug",
            "birddog_arms_only": "birddog",
            "birddog_legs_only": "birddog",
            "spine_relax": "hipthrust",
        })
        # All protocols calibrate, but only the original seven run the legacy postprocessor.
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

    def test_all_49_ordered_transitions_match_clean_target(self):
        chain = LegChain(LABELS)
        clean = LegChain(LABELS)
        for source in ACTIONS:
            for target in ACTIONS:
                with self.subTest(source=source, target=target):
                    chain.reset("source start")
                    process(chain, source, pose_for(source))
                    chain.hold_floor.use_reference(source, -.4, 1.7)
                    chain.lyingcat.world_root = np.array([3., 4., 5.])
                    chain.reset("action switch")
                    clean.reset("clean target")
                    self.assertIsNone(chain.hold_floor.world_reference_y)
                    self.assertIsNone(chain.lyingcat.world_root)
                    self.assertIsNone(chain.last_valid_output)
                    self.assertIsNone(chain.start_pose.action)
                    # Empty-context outputs must not initialize any solver state.
                    process(chain, target, np.tile(np.eye(3), (24, 1, 1)))
                    for _ in range(2):
                        actual = process(chain, target, pose_for(target))
                        expected = process(clean, target, pose_for(target))
                        np.testing.assert_allclose(actual, expected, atol=1e-8)
                        self.assertTrue(np.isfinite(actual).all())

    def test_placeholder_cannot_define_model_support_origin(self):
        for action in ACTIONS:
            with self.subTest(action=action):
                session = SmallImudinoSession.__new__(SmallImudinoSession)
                session._action, session._support_start, session._body = action, None, None
                np.testing.assert_array_equal(
                    session.support_translation(torch.eye(3).repeat(24, 1, 1)), np.zeros(3))
                self.assertIsNone(session._support_start)
                self.assertIsNone(session._body)

    def test_rebased_ground_once_for_each_shared_floor_action(self):
        for action in ("hipthrust", "crunch", "sidebridge_left", "sidebridge_right", "lyingcat"):
            with self.subTest(action=action):
                floor = HoldFloor()
                floor.use_reference(action, -.4, 1.7)
                floor.contact_heights = Mock(return_value={"support": -.25})
                floor.grounded_root([0, 9, 0], np.tile(np.eye(3), (24, 1, 1)))
                self.assertTrue(floor.rebase_pending)
                np.testing.assert_allclose(floor.grounded_root([1, .6, 2], pose_for(action)), [1, .25, 2])
                # Preserve subsequent root motion; do not make the ground chase the body.
                floor.contact_heights.return_value = {"support": -.8}
                np.testing.assert_allclose(floor.grounded_root([1, .8, 2], pose_for(action)), [1, .45, 2])
                self.assertEqual(floor.contact_heights.call_count, 1)


if __name__ == "__main__":
    unittest.main()
