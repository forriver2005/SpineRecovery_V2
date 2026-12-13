"""False-contact regressions: geometry alone must not authorize a knee anchor."""
import sys
import unittest
from pathlib import Path
import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / 'python'))
from production.birddog_support import KneeSupportEvidence


def pose(flexion):
    p = np.zeros((24, 3))
    for hip, knee, ankle in ((1, 4, 7), (2, 5, 8)):
        p[hip] = [0, 0.4, 0]
        p[ankle] = [0.4*np.sin(np.deg2rad(flexion)), -0.4*np.cos(np.deg2rad(flexion)), 0]
    return p


class SupportEvidenceTests(unittest.TestCase):
    def setUp(self):
        self.e = KneeSupportEvidence()
        self.e.calibrate([pose(90)])
        self.planted = {4: False, 5: False}
        for _ in range(6):
            self.step()
        self.e.assess(pose(90), self.planted, 1/30, captured=True)

    def step(self, flexion=90, angle=0, accel=0, valid=True):
        q = [np.sin(np.deg2rad(angle)/2), 0, 0, np.cos(np.deg2rad(angle)/2)]
        samples = {label: {'raw_quat_xyzw': q if valid else None, 'accel_xyz': [accel, 0, 0]}
                   for label in ('ls', 'rs')}
        self.e.observe_samples(['ls', 'rs'], samples, ['ls', 'rs'], 1/30)
        return self.e.assess(pose(flexion), self.planted, 1/30)

    def return_motion(self):
        for i in range(20):
            self.step(20, i*3)
        for i in range(20):
            self.step(20 + i*70/19, 57-i*3)

    def test_floor_level_bent_knee_and_still_imu_alone_are_not_support(self):
        for _ in range(90):
            result = self.step()
        self.assertFalse(any(result.values()))
        self.assertEqual(self.e.diagnostics['left']['reason'], 'return not observed')

    def test_extended_leg_stopped_in_air_is_not_support(self):
        self.return_motion()
        for _ in range(90):
            result = self.step(flexion=10)
        self.assertFalse(any(result.values()))

    def test_still_shank_with_horizontal_knee_motion_is_not_support(self):
        self.return_motion()
        for i in range(60):
            self.step()
            p = pose(90)
            p[[4, 5, 7, 8], 2] += 0.06 * np.sin(i * 0.2)
            result = self.e.assess(p, self.planted, 1/30)
            self.assertFalse(any(result.values()))
        for _ in range(60):
            result = self.step()
        self.assertTrue(all(result.values()))

    def test_returning_bent_leg_is_not_locked_while_sensor_moves(self):
        self.return_motion()
        for i in range(30):
            result = self.step(angle=i*4, accel=1.)
            self.assertFalse(any(result.values()))

    def test_return_and_sustained_stillness_authorize_support(self):
        self.return_motion()
        for _ in range(60):
            result = self.step()
        self.assertTrue(all(result.values()))

    def test_missing_sensor_cannot_fall_back_to_geometric_contact(self):
        self.return_motion()
        for _ in range(60):
            result = self.step(valid=False)
        self.assertFalse(any(result.values()))

    def test_stale_sensor_cannot_confirm_support(self):
        self.return_motion()
        for _ in range(60):
            self.step()
        for _ in range(6):
            result = self.e.assess(pose(90), self.planted, 1/30)
        self.assertFalse(any(result.values()))

    def test_explicit_accepted_hold_can_seed_without_landing_event(self):
        self.assertTrue(all(self.e.assess(pose(90), self.planted, 1/30, captured=True).values()))

    def test_reset_transient_is_not_the_accepted_kneeling_hold(self):
        self.assertFalse(self.e.matches_hold(pose(10)))
        self.assertTrue(self.e.matches_hold(pose(90)))


if __name__ == '__main__':
    unittest.main()
