"""Conservative knee support evidence, independent of the fitted virtual floor."""
import numpy as np

SIDES = (("left", "ls", 1, 4, 7), ("right", "rs", 2, 5, 8))
STILL_SECONDS = 0.25
MAX_SENSOR_AGE_S = 0.10
MAX_ANGULAR_SPEED_DEG_S = 15.0
MAX_LINEAR_ACCEL_M_S2 = 0.65


def knee_flexion(positions, hip, knee, ankle):
    thigh = positions[knee] - positions[hip]
    shank = positions[ankle] - positions[knee]
    cosine = np.dot(thigh, shank) / max(np.linalg.norm(thigh) * np.linalg.norm(shank), 1e-9)
    return float(np.degrees(np.arccos(np.clip(cosine, -1, 1))))


class KneeSupportEvidence:
    """Require return motion, calibrated bent-knee geometry and fresh still IMUs.

    These are support cues, not proof of pressure/contact. No corrected joint,
    rendered floor height or acceleration integration participates in this decision.
    """

    def __init__(self):
        self.reset()

    def reset(self):
        self.reference = {}
        self.sensors = {side: {"q": None, "speed": 0., "accel": 0.,
                               "still": 0., "age": float('inf'), "moving": False}
                        for side, *_ in SIDES}
        self.flight = {}
        self.trajectory = {side: [] for side, *_ in SIDES}
        self.diagnostics = {}

    def calibrate(self, positions):
        self.flight.clear()
        self.trajectory = {side: [] for side, *_ in SIDES}
        self.reference = {side: float(np.median([knee_flexion(p, hip, knee, ankle)
                                                for p in positions]))
                          for side, _, hip, knee, ankle in SIDES}

    def matches_hold(self, positions):
        """Wait out model-reset transients before seeding the accepted hold."""
        return all(side in self.reference and knee_flexion(positions, hip, knee, ankle)
                   >= max(50., self.reference[side] - 20.)
                   for side, _, hip, knee, ankle in SIDES)

    def observe_samples(self, labels, samples, keys, dt=1/60):
        for side, label, *_ in SIDES:
            sensor = self.sensors[side]
            if label not in labels:
                sensor.update(q=None, still=0., age=float('inf'), moving=False)
                continue
            sample = samples[keys[labels.index(label)]]
            get = sample.get if isinstance(sample, dict) else lambda key: getattr(sample, key, None)
            q = np.asarray(get('raw_quat_xyzw'), dtype=float)
            accel = np.asarray(get('accel_xyz'), dtype=float)
            if (q.shape != (4,) or accel.shape != (3,) or not np.all(np.isfinite(q))
                    or not np.all(np.isfinite(accel)) or np.linalg.norm(q) < 1e-6):
                sensor.update(q=None, still=0., age=float('inf'), moving=False)
                continue
            q = q / np.linalg.norm(q)
            previous = sensor['q']
            speed = (0. if previous is None else float(np.degrees(
                2*np.arccos(np.clip(abs(q @ previous), 0, 1))) / max(dt, 1e-6)))
            alpha = 1 - np.exp(-dt / 0.08)
            sensor['speed'] += alpha * (speed - sensor['speed'])
            sensor['accel'] += alpha * (float(np.linalg.norm(accel)) - sensor['accel'])
            still = (previous is not None and sensor['speed'] < MAX_ANGULAR_SPEED_DEG_S
                     and sensor['accel'] < MAX_LINEAR_ACCEL_M_S2)
            sensor['still'] = sensor['still'] + dt if still else 0.
            sensor['moving'] |= (sensor['speed'] >= MAX_ANGULAR_SPEED_DEG_S
                                 or sensor['accel'] >= MAX_LINEAR_ACCEL_M_S2)
            sensor.update(q=q, age=0.)

    def assess(self, positions, planted, dt, captured=False):
        allowed = {}
        for side, _, hip, knee, ankle in SIDES:
            sensor = self.sensors[side]
            sensor['age'] += dt
            flexion = knee_flexion(positions, hip, knee, ankle)
            y = float(positions[knee, 1])
            # A stationary shank can still translate as the thigh folds back.
            # Check raw knee motion relative to its hip, never the floor-fitted
            # output (which would declare its own clamped trajectory stationary).
            history = self.trajectory[side]
            history.append((dt, (positions[knee] - positions[hip]).copy()))
            while len(history) > 1 and sum(item[0] for item in history[1:]) >= STILL_SECONDS:
                history.pop(0)
            duration = sum(item[0] for item in history)
            points = np.array([item[1] for item in history])
            excursion = float(np.max(np.linalg.norm(points[:, None] - points[None, :], axis=2)))
            settled = duration >= STILL_SECONDS - 1e-6 and excursion <= 0.012
            if planted[knee] or captured:
                self.flight.pop(side, None)
                sensor['moving'] = False
            else:
                flight = self.flight.setdefault(side, {'minFlexion': flexion, 'peakY': y,
                                                        'returned': False, 'confirm': 0.})
                flight['minFlexion'] = min(flight['minFlexion'], flexion)
                flight['peakY'] = max(flight['peakY'], y)
                flight['returned'] |= (sensor['moving'] and
                                       (flexion - flight['minFlexion'] >= 12.
                                        or flight['peakY'] - y >= 0.025))
            reference = self.reference.get(side)
            bent = reference is not None and flexion >= max(50., reference - 20.)
            fresh = sensor['age'] <= MAX_SENSOR_AGE_S and sensor['q'] is not None
            stable = fresh and sensor['still'] >= STILL_SECONDS
            flight = self.flight.get(side)
            returning = bool(flight and flight['returned'])
            candidate = bent and stable and returning and settled
            if flight is not None:
                flight['confirm'] = flight['confirm'] + dt if candidate else 0.
            allowed[side] = bool(captured or (candidate and flight['confirm'] >= STILL_SECONDS))
            reason = ('accepted hold' if captured else 'already planted' if planted[knee]
                      else 'missing/stale IMU' if not fresh else 'knee not bent'
                      if not bent else 'return not observed' if not returning
                      else 'IMU moving' if not stable else 'knee still returning' if not settled else 'confirming return'
                      if not allowed[side] else 'return and stillness confirmed')
            self.diagnostics[side] = {'allowed': allowed[side], 'reason': reason,
                                     'flexionDeg': round(flexion, 1),
                                     'angularSpeedDegS': round(sensor['speed'], 1),
                                     'linearAccelMSS': round(sensor['accel'], 3),
                                     'rawKneeExcursionM': round(excursion, 4),
                                     'rawKneeSettled': settled,
                                     'stillS': round(sensor['still'], 3)}
        return allowed
