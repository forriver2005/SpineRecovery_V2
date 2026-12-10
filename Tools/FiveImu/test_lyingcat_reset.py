"""Regression checks for lying-cat model rebasing and world placement."""
import unittest
from unittest.mock import Mock

import numpy as np
import torch

from production.frame_chain import LegChain, postprocess_output
from production.lyingcat_contact import LyingCatContact
from production.mesh_replay import recorded_root_translations


class LyingCatResetTests(unittest.TestCase):
    def test_placeholder_does_not_reach_sensor_anchor_or_seed_state(self):
        legs = LegChain(["lw", "rw", "ls", "rs", "waist"])
        preview = np.tile(np.eye(3), (24, 1, 1))
        preview[0] = [[1, 0, 0], [0, 0, -1], [0, 1, 0]]
        legs.lyingcat.last_pose = preview.copy()
        calibrator = Mock()
        pose, _, diag = postprocess_output(
            torch.eye(3).repeat(24, 1, 1), calibrator, 0, legs.labels,
            False, "unused", legs, action_id="lyingcat")
        np.testing.assert_allclose(pose.numpy(), preview)
        calibrator.anchor.assert_not_called()
        self.assertTrue(diag["lyingcat"]["waitingForModelPose"])
        self.assertIsNone(legs.lyingcat.pelvis_slow_deg)
        self.assertEqual(legs.lyingcat.stable_s, 0)
        self.assertEqual(legs.lyingcat.neutral_samples, [])

    def test_rebased_floor_ignores_previous_translation_origin(self):
        rule = LyingCatContact()
        floor = Mock()
        floor.contact_heights.return_value = dict(a=-.48, b=-.48, c=-.46, d=-.46)
        pose = np.tile(np.eye(3), (24, 1, 1))
        for incoming in ([0, .93, -.24], [8, -2, 4]):
            root = rule.stabilize_root_translation(incoming, pose, floor)
            np.testing.assert_allclose(root, [0, .47, 0], atol=1e-6)
        rule.hand_anchor, rule.knee_anchor = {}, {}
        captured = rule.stabilize_root_translation([0, .93, -.24], pose, floor)
        floor.contact_heights.return_value = dict(a=-.8)
        np.testing.assert_array_equal(
            rule.stabilize_root_translation([7, 8, 9], pose, floor), captured)
        rule.reset("new action")
        self.assertIsNone(rule.world_root)
        self.assertIsNone(rule.last_pose)

    def test_legacy_recording_uses_actual_diagnostic_root(self):
        rows = [{"t": 0, "rootTranslation": [0, 0, 0],
                 "diagnostics": {"rootTranslation": [0, .93, -.24]}},
                {"t": 2 / 60, "rootTranslation": [0, .47, 0],
                 "diagnostics": {"rootTranslation": [0, .93, -.24]}}]
        roots = recorded_root_translations(rows, 4)
        np.testing.assert_allclose(roots[:2], [[0, .93, -.24]] * 2)
        np.testing.assert_allclose(roots[2:], [[0, .47, 0]] * 2)


if __name__ == "__main__":
    unittest.main()
