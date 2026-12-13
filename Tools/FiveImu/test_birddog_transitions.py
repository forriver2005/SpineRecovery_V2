"""Output transitions preserve solver state and only limit discontinuities."""
import sys
import unittest
from pathlib import Path
import numpy as np
from scipy.spatial.transform import Rotation

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / 'python'))
from production.arm_prior import _globals
from production.birddog_floor import BirdDogFloor
from production.birddog_transitions import BirdDogTransitions, MAX_POINT_SPEED


class TransitionTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.body = BirdDogFloor()

    def setUp(self):
        self.body.reset('transition test')
        self.filter = BirdDogTransitions()
        self.pose = np.tile(np.eye(3), (24, 1, 1))
        self.filter.apply(self.body, self.pose, 1/30)

    def test_small_motion_passes_through_exactly(self):
        target = self.pose.copy()
        target[18] = Rotation.from_euler('z', 1, degrees=True).as_matrix()
        result, limited = self.filter.apply(self.body, target, 1/30)
        np.testing.assert_array_equal(result, target)
        self.assertEqual(limited, [])

    def test_large_free_arm_jump_is_bounded_and_reaches_same_endpoint(self):
        target = self.pose.copy()
        target[16] = Rotation.from_euler('z', 80, degrees=True).as_matrix()
        before = self.body._positions(_globals(self.pose))
        saved = target.copy()
        for _ in range(60):
            result, _ = self.filter.apply(self.body, target, 1/30)
            points = self.body._positions(_globals(result))
            self.assertLessEqual(np.max(np.linalg.norm(points[[18, 20, 22]]-before[[18, 20, 22]], axis=1)),
                                 MAX_POINT_SPEED/30 + 1e-6)
            before = points
        np.testing.assert_allclose(result, target, atol=1e-9)
        np.testing.assert_array_equal(target, saved)
        np.testing.assert_array_equal(self.body.registration_offset, np.zeros(3))
        self.assertFalse(any(self.body.planted.values()))

    def test_stable_knee_position_is_not_changed_by_ankle_transition(self):
        self.body.planted[4] = True
        self.filter.apply(self.body, self.pose, 1/30, reset=True)
        target = self.pose.copy()
        target[4] = Rotation.from_euler('x', 80, degrees=True).as_matrix()
        result, limited = self.filter.apply(self.body, target, 1/30)
        np.testing.assert_allclose(self.body._positions(_globals(result))[4],
                                   self.body._positions(_globals(target))[4], atol=1e-10)
        self.assertIn(4, limited)

    def test_support_release_has_no_direct_switch_to_raw_arm(self):
        self.body.planted[20] = True
        self.filter.apply(self.body, self.pose, 1/30, reset=True)
        self.body.planted[20] = False
        target = self.pose.copy()
        target[16] = Rotation.from_euler('z', 80, degrees=True).as_matrix()
        result, limited = self.filter.apply(self.body, target, 1/30)
        self.assertIn(20, limited)
        self.assertFalse(np.allclose(result, target))

    def test_elbow_transition_preserves_a_planted_palm(self):
        old = self.pose.copy()
        old[18] = Rotation.from_euler('z', 70, degrees=True).as_matrix()
        g = np.asarray(_globals(old))
        p = self.body._positions(g)
        axis = p[20] - p[16]
        swing = Rotation.from_rotvec(axis / np.linalg.norm(axis) * np.deg2rad(120)).as_matrix()
        target = old.copy()
        target[16] = g[13].T @ swing @ g[16]
        target[20] = (swing @ g[18]).T @ g[20]
        self.body.planted[20] = True
        self.filter.apply(self.body, old, 1/30, reset=True)
        result, limited = self.filter.apply(self.body, target, 1/30)
        points = self.body._positions(_globals(result))
        np.testing.assert_allclose(points[20], p[20], atol=1e-6)
        self.assertLessEqual(np.linalg.norm(points[18]-p[18]), MAX_POINT_SPEED/30+1e-6)
        self.assertIn(20, limited)

    def test_reset_does_not_blend_from_previous_exercise(self):
        target = self.pose.copy()
        target[16] = Rotation.from_euler('z', 80, degrees=True).as_matrix()
        result, limited = self.filter.apply(self.body, target, 1/30, reset=True)
        np.testing.assert_array_equal(result, target)
        self.assertFalse(limited)


if __name__ == '__main__':
    unittest.main()
