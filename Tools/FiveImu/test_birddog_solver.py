"""A contact fit must not choose the mirrored pelvis-below-floor solution."""
import sys
import json
import unittest
from pathlib import Path
import numpy as np
sys.path.insert(0, str(Path(__file__).resolve().parents[2] / 'python'))
from production.birddog_floor import BirdDogFloor, KNEE_CONTACT_M, ANCHOR_JOINTS, grounded_root_translation
from production.arm_prior import _globals


class ContactSolverTests(unittest.TestCase):
    def test_locked_pelvis_ignores_model_translation_in_realtime(self):
        diagnostic = {'pelvisPositionLocked': True, 'floorReferenceYM': -0.45,
                      'rootDropM': 0.02, 'rootOffsetM': [0.03, 0.04, 0.08]}
        expected = grounded_root_translation(None, diagnostic)
        np.testing.assert_array_equal(grounded_root_translation([2., -1., 3.], diagnostic), expected)

    @classmethod
    def setUpClass(cls):
        cls.body = BirdDogFloor()

    def setUp(self):
        b = self.body
        b.reset('solver test')
        self.pose = np.tile(np.eye(3), (24, 1, 1))
        self.points = b._positions(_globals(self.pose))
        b.floor_reference_y = float(np.mean(self.points[[4, 5], 1]) - KNEE_CONTACT_M)
        b.anchors = {j: self.points[j].copy() for j in (4, 5)}
        self.strengths = {j: float(j in (4, 5)) for j in ANCHOR_JOINTS}

    def test_below_floor_start_cannot_select_mirrored_leg_solution(self):
        b = self.body
        b.registration_offset = np.array([0., -.8, 0.])
        b._pin_to_anchors(self.pose, self.strengths)
        world = b._positions(_globals(self.pose)) + b.registration_offset
        self.assertGreaterEqual(float(world[0, 1] - b.floor_reference_y), 0.159)
        np.testing.assert_allclose(world[[4, 5]], self.points[[4, 5]], atol=1e-4)
        for thigh in (1, 2):
            angle = np.degrees(np.arccos(np.clip((np.trace(self.pose[thigh])-1)/2, -1, 1)))
            self.assertLess(angle, 30.)

    def test_feasible_supports_stay_at_their_world_points(self):
        b = self.body
        b.registration_offset = np.zeros(3)
        b._pin_to_anchors(self.pose, self.strengths)
        world = b._positions(_globals(self.pose)) + b.registration_offset
        np.testing.assert_allclose(world[[4, 5]], self.points[[4, 5]], atol=1e-5)

    def test_free_knee_collision_cannot_accumulate_body_translation(self):
        b = self.body
        b.floor_reference_y += 0.08
        b.anchors = {}
        before = b.registration_offset.copy()
        raw = self.pose.copy()
        for _ in range(120):
            current = raw.copy()
            b._resolve_free_knee_penetration(current, dict.fromkeys(ANCHOR_JOINTS, 0.))
            np.testing.assert_array_equal(b.registration_offset, before)
            for thigh in (1, 2):
                angle = np.degrees(np.arccos(np.clip((np.trace(current[thigh])-1)/2, -1, 1)))
                self.assertLessEqual(angle, 10.001)
        self.assertEqual(b.anchors, {})
        self.assertFalse(any(b.planted.values()))

    def test_unreachable_temporary_target_yields_to_planted_contact(self):
        b = self.body
        b.anchors[5] += [3., 0., 0.]
        b._pin_to_anchors(self.pose, self.strengths, temporary_joints=[5])
        world = b._positions(_globals(self.pose)) + b.registration_offset
        np.testing.assert_allclose(world[4], self.points[4], atol=1e-4)

    def test_underdetermined_root_does_not_keep_previous_horizontal_drift(self):
        b = self.body
        b.registration_offset = np.array([0.1, 0., 0.1])
        b._pin_to_anchors(self.pose, self.strengths)
        self.assertLess(np.linalg.norm(b.registration_offset[[0, 2]]), 0.005)
        world = b._positions(_globals(self.pose)) + b.registration_offset
        np.testing.assert_allclose(world[[4, 5]], self.points[[4, 5]], atol=1e-4)

    def test_locked_pelvis_cannot_be_moved_by_unreachable_contact(self):
        b = self.body
        b.root_position_locked = True
        b.anchors[5] += [0.2, 0., 0.1]
        before = b.registration_offset.copy()
        b._pin_to_anchors(self.pose, self.strengths)
        np.testing.assert_array_equal(b.registration_offset, before)
        points = b._positions(_globals(self.pose))
        for hip, knee in ((1, 4), (2, 5)):
            self.assertAlmostEqual(np.linalg.norm(points[knee]-points[hip]),
                                   np.linalg.norm(b.offsets[knee]), places=7)

    def test_recorded_initial_hold_preserves_raw_footprint(self):
        from production.mesh_replay import current_birddog_rows
        from production.live_replay import _unity_quats_to_smpl
        recording = Path(__file__).resolve().parents[2] / 'python/recordings/birddog_20261210_210028_058100.jsonl'
        if not recording.exists():
            self.skipTest('Local bird-dog regression recording is not installed')
        rows = [json.loads(line) for line in recording.read_text(encoding='utf8').splitlines()]
        rows = current_birddog_rows([r for r in rows if r.get('t', 0) < 8.3])
        first = next(r for r in rows if r.get('currentBirdDogContact', {}).get('quadrupedStartPoseCaptured'))
        b = self.body
        raw = b._positions(_globals(_unity_quats_to_smpl(first['rawLocalQuaternions'])))
        for row in rows:
            if row.get('t', 0) < first['t'] or 'currentBirdDogContact' not in row:
                continue
            points = b._positions(_globals(_unity_quats_to_smpl(row['unityLocalQuaternions'])))
            points += np.asarray(row['rootTranslation']) * [-1, 1, 1]
            # The initial footprint must not be widened by floor fitting, even
            # though the fixed floor requires a different pelvis height.
            if row is first:
                np.testing.assert_allclose(points[[4, 5, 20, 21]][:, [0, 2]],
                                           raw[[4, 5, 20, 21]][:, [0, 2]], atol=0.002)
            self.assertLess(np.linalg.norm(points[4, [0, 2]]-points[5, [0, 2]]), 0.35)
            np.testing.assert_array_equal(row['rootTranslation'], first['rootTranslation'])
            self.assertGreater(points[0, 1], 0.16)


if __name__ == '__main__':
    unittest.main()
