"""Check the mobile side-rest reference, first rendered support and one lift on each side."""
import unittest

import numpy as np
from scipy.spatial.transform import Rotation

from production.arm_prior import _globals
from production.frame_chain import LegChain
from production.pose_calibration import PoseCalibrator
from production.start_pose_fit import reset_calibrator


LABELS = ["lw", "rw", "ls", "rs", "waist"]


class SideBridgeSupportTests(unittest.TestCase):
    def test_reset_and_lift(self):
        chain = LegChain(LABELS)
        for side in ("left", "right"):
            with self.subTest(side=side):
                action = "sidebridge_" + side
                cal = PoseCalibrator(LABELS)
                raw = np.tile(np.eye(3), (240, 5, 1, 1))
                self.assertTrue(reset_calibrator(cal, raw, action, "side_rest")[0])
                measured = cal.headings @ raw[-1] @ cal.corrections
                self.assertAlmostEqual(np.degrees(np.arcsin(measured[4, 1, 1])), 24.)
                np.testing.assert_allclose(measured[2:4, 1, 1], 0., atol=1e-7)
                # Start with a shoulder that is too low, even with a corrected waist.
                pose = np.tile(np.eye(3), (24, 1, 1))
                pose[0] = Rotation.from_euler("x", 8., degrees=True).as_matrix() @ measured[4]
                chain.reset("post-hold rebase")
                chain.activate_start_pose(action, "side_rest", [pose])
                rule = chain.sidebridge[side]
                cfg = rule.cfg
                for i in range(20):
                    out, diag = rule.apply(pose, 1 / 30, measured, LABELS)
                    if i == 0:
                        self.assertEqual(diag["weight"], 1.)
                        g = np.asarray(_globals(out))
                        p = rule._positions(g)
                        self.assertGreater(p[cfg["sh"], 1] - p[cfg["elbow"], 1], .20)
                        self.assertLess(abs(rule._lowest(g, p, rule.forearm_region)
                                            - rule._lowest(g, p, rule.floor_region)), .002)
                self.assertAlmostEqual(rule.rest_waist, 24.)
                lifted = measured.copy()
                lifted[4] = Rotation.from_euler("x", 12., degrees=True).as_matrix() @ measured[4]
                lifted[2:4] = Rotation.from_euler("x", -18., degrees=True).as_matrix() @ measured[2:4]
                raised, diag = rule.apply(pose, 1 / 30, lifted, LABELS)
                self.assertTrue(diag["lifted"])
                self.assertAlmostEqual(diag["liftDeg"], 18.)
                floor = chain.hold_floor
                floor.sidebridge_weight = diag["weight"]
                for local in (out, raised):
                    root = floor.grounded_root([1., .04, 2.], local)
                    heights = floor.contact_heights(action, local)
                    self.assertAlmostEqual(root[1] + min(heights["hand"], heights["shank"]), 0., places=5)
                    np.testing.assert_array_equal(root[[0, 2]], [1., 2.])
                for _ in range(18):
                    _, diag = rule.apply(pose, 1 / 30, measured, LABELS)
                self.assertFalse(diag["lifted"])
                self.assertEqual(diag["liftDeg"], 0.)
