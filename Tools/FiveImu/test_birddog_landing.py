"""Regression checks for bird-dog touchdown world-point selection."""
import sys
import unittest
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / 'python'))
from production.birddog_floor import BirdDogFloor, ANCHOR_JOINTS, KNEE_CONTACT_M


class LandingTests(unittest.TestCase):
    def setUp(self):
        self.floor = BirdDogFloor.__new__(BirdDogFloor)
        f = self.floor
        f.floor_reference_y = -0.5
        f.root_drop_m = 0.02
        f.registration_offset = np.array([0.15, -0.03, 0.2])
        f.releasing_knees = set()
        f.planted = dict.fromkeys(ANCHOR_JOINTS, False)
        f.anchors = {4: np.array([4., 4., 4.])}  # an unrelated earlier touchdown
        self.positions = np.zeros((24, 3))
        f._positions = lambda _: self.positions.copy()
        self.pose = np.tile(np.eye(3), (24, 1, 1))
        f.previous_world_positions = np.zeros((24, 3))
        f.previous_world_positions[4] = [0.3, -0.48 + KNEE_CONTACT_M, 0.4]

    def test_grounded_landing_keeps_displayed_point_not_refitted_point(self):
        f = self.floor
        expected = f.previous_world_positions[4].copy()
        self.positions[4] = expected - f.registration_offset + [0.04, 0, -0.03]
        f._capture_landings(self.pose, [4], False)
        np.testing.assert_allclose(f.anchors[4], expected)

    def test_airborne_previous_frame_uses_current_world_touchdown(self):
        f = self.floor
        f.previous_world_positions[4, 1] += 0.2
        self.positions[4] = [0.2, -0.39, 0.3]
        f._capture_landings(self.pose, [4], False)
        np.testing.assert_allclose(f.anchors[4], self.positions[4] + f.registration_offset)

    def test_calibration_does_not_reuse_previous_displayed_contact(self):
        f = self.floor
        f._capture_landings(self.pose, [4], True)
        np.testing.assert_allclose(f.anchors[4], self.positions[4] + f.registration_offset)

    def test_return_evidence_cannot_lock_a_hovering_knee(self):
        f = self.floor
        self.positions[4] = [0.2, -0.19, 0.3]
        saved = f.anchors[4].copy()
        f._capture_landings(self.pose, [4], False)
        self.assertFalse(f.planted[4])
        np.testing.assert_array_equal(f.anchors[4], saved)

    def test_rising_knee_cannot_replant_at_high_floor_fit_weight(self):
        f = self.floor
        f.knee_hold_y = np.zeros(2)
        f.previous_knee_y = np.array([0.005, 0])
        f.hands = type('Hands', (), {'arm_up': {'left': False, 'right': False}})()
        positions = np.zeros((24, 3))
        positions[4, 1] = 0.01
        landing = f._update_contacts(dict.fromkeys(ANCHOR_JOINTS, 1.), positions, 1/30, {"left": True, "right": True})
        self.assertNotIn(4, landing)
        self.assertIn(5, landing)

    def test_opposite_knee_landing_does_not_release_stationary_support(self):
        f = self.floor
        f.knee_hold_y = np.array([-0.40, -0.44])
        f.previous_knee_y = np.array([-0.41, -0.44])
        f.planted[5] = True
        f.hands = type('Hands', (), {'arm_up': {'left': False, 'right': False}})()
        positions = np.zeros((24, 3))
        positions[[4, 5], 1] = [-0.42, -0.44]
        f._update_contacts(dict.fromkeys(ANCHOR_JOINTS, 1.), positions, 1/30, {"left": True, "right": True})
        self.assertTrue(f.planted[5])


if __name__ == '__main__':
    unittest.main()
