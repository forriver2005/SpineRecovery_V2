"""Output-only, bounded transitions for bird-dog limb discontinuities."""
import numpy as np
from scipy.spatial.transform import Rotation

from production.arm_prior import PARENTS, _globals

CHAINS = ((20, (16, 18, 20, 22)), (21, (17, 19, 21, 23)),
          (4, (1, 4, 7, 10)), (5, (2, 5, 8, 11)))
MAX_ANGULAR_SPEED = np.deg2rad(540.)
MAX_POINT_SPEED = 2.5


class BirdDogTransitions:
    """Keep detector/anchor history separate from the displayed short transition."""

    def __init__(self):
        self.previous = None
        self.locked = {}
        self.settling = set()

    def apply(self, body, target, dt, reset=False):
        if reset or self.previous is None or not 0. < dt <= 0.2:
            self.previous = target.copy()
            self.locked = body.planted.copy()
            self.settling.clear()
            return target, []
        pose = target.copy()
        old_g = np.asarray(_globals(self.previous))
        target_g = np.asarray(_globals(target))
        old_p = body._positions(old_g)
        target_p = body._positions(target_g)
        limited = []
        for contact, chain in CHAINS:
            planted = body.planted[contact]
            if not planted:
                # Never rate-limit lifted/reaching limbs so they track the model with zero lag.
                self.settling.discard(contact)
                continue
            stable = planted and self.locked.get(contact, False) and contact not in self.settling
            # A planted knee's thigh determines the support position. Keep it
            # exactly as solved; smoothing its distal joints cannot move the knee.
            joints = chain[1:] if stable and contact in (4, 5) else chain
            delta = Rotation.from_matrix(target_g[list(joints)] @
                                         old_g[list(joints)].transpose(0, 2, 1)).as_rotvec()
            angle = float(np.max(np.linalg.norm(delta, axis=1)))
            alpha = min(1., MAX_ANGULAR_SPEED * dt / max(angle, 1e-12))

            def candidate(amount):
                current = pose.copy()
                blended = Rotation.from_rotvec(delta * amount).as_matrix() @ old_g[list(joints)]
                for index, joint in enumerate(joints):
                    g = _globals(current)
                    current[joint] = g[PARENTS[joint]].T @ blended[index]
                if stable and contact in (20, 21):
                    # Reproject only the arm, never the root: keep the existing
                    # wrist position and use the interpolated elbow bend plane.
                    body._two_bone_reach(current, contact-4, contact-2, contact, target_p[contact])
                return current

            current = candidate(alpha) if alpha < 1. else pose.copy()
            points = body._positions(_globals(current))
            step = MAX_POINT_SPEED * dt
            measured = list(chain[1:])
            if np.max(np.linalg.norm(points[measured] - old_p[measured], axis=1)) > step:
                low, high = 0., alpha
                # Parent motion and existing support constraints take priority;
                # choose the largest interpolation step within the limb budget.
                for _ in range(10):
                    middle = (low + high) / 2
                    trial = candidate(middle)
                    p = body._positions(_globals(trial))
                    if np.max(np.linalg.norm(p[measured] - old_p[measured], axis=1)) <= step:
                        low = middle
                    else:
                        high = middle
                alpha = low
                current = candidate(alpha)
            pose = current
            if alpha < 1. - 1e-6:
                limited.append(contact)
                if planted and not stable:
                    self.settling.add(contact)
            else:
                self.settling.discard(contact)
            if not planted:
                self.settling.discard(contact)
        if limited:
            # Rotation interpolation can dip toes below the support plane even
            # when both endpoint poses were corrected. Reapply only distal
            # clearance: this cannot translate the pelvis or planted wrists/knees.
            body._prevent_distal_penetration(pose)
            if body.floor_reference_y is not None:
                floor = body.floor_reference_y + body.root_drop_m - body.registration_offset[1]
                target_skin = body._mesh_surface_heights(target)
                # Joint clearances alone miss blended ankle skin. Keep the
                # transition's distal mesh no lower than the existing output
                # (or the floor when that output already has positive clearance).
                for _ in range(4):
                    skin = body._mesh_surface_heights(pose)
                    changed = False
                    for parent, child in ((4, 7), (5, 8), (7, 10), (8, 11), (20, 22), (21, 23)):
                        deficit = min(floor, target_skin[child]) - skin[child]
                        if deficit > 1e-4:
                            points = body._positions(_globals(pose))
                            body._aim_bone_height(pose, parent, child, points[child, 1] + deficit)
                            changed = True
                    if not changed:
                        break
        self.previous = pose.copy()
        self.locked = body.planted.copy()
        return pose, limited
