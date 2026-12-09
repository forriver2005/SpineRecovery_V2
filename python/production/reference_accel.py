"""Rebuild SlimeVR's reference-adjusted linear acceleration from the official SolarXR fields (docs/25).

Our self-built SlimeVR adds ``reference_adjusted_linear_acceleration`` = W(t) @ linearAcceleration,
W(t) being the world-side part of the reset chain.  Official SlimeVR (v21.x) gives only

    rotation (raw)                R_raw(t)
    rotationReferenceAdjusted     R_adj(t) = W(t) @ R_raw(t) @ R_right
    linearAcceleration            R_raw(t) @ a_local

where R_right (mounting orientation, attachmentFix, mountRotFix, tposeDownFix) only changes at a
full / mounting reset.  With R_right known, every frame gives W(t) = R_adj R_right^T R_raw^T exactly
(drift compensation, Stay Aligned, yaw-reset smoothing included), and

    reference_adjusted_acc(t) = W(t) @ linearAcceleration(t).

R_right is estimated per tracker from a window with rotation: calibration.fit_heading gives the
window's (constant) world yaw W, then R_right = mean_i(R_raw_i^T W^T R_adj_i) over the SLOW samples.
Validation (docs/25 step 1) showed the per-frame quotient W(t) tilts transiently during fast motion
(rotationReferenceAdjusted and rotation are not time-identical), so W(t) is reduced to its yaw about
+Y and low-pass filtered (W_TAU_S): the world-side chain is yaw-only and changes slowly (drift, Stay
Aligned) or by yaw-reset steps.  A persistent tilt (low-passed) means R_right changed -> refit.
"""
from __future__ import annotations

from collections import deque

import numpy as np
from scipy.spatial.transform import Rotation

from production.calibration import UnobservableHeadingError, fit_heading

FPS = 60
WINDOW_S = 10.0          # samples used to (re)fit R_right
FIT_EVERY_S = 1.0        # while not ready: retry a fit this often
SPREAD_MAX_DEG = 2.0     # p95 spread of per-sample R_right inside the fit window
TILT_MAX_DEG = 8.0       # low-passed W(t) tilt that means R_right changed (motion alone stays < ~6 deg)
TILT_FRAMES = 30         # consecutive frames (0.5 s) of low-passed tilt above TILT_MAX_DEG declare a reset
SLOW_DEG_S = 60.0        # samples rotating slower than this fit R_right
W_TAU_S = 0.5            # low-pass of the world yaw and of the tilt monitor
SUSPECT_DEG = 8.0        # instantaneous W(t) tilt above this: withhold the sample (a reset is likely starting)
YAW_STEP_DEG = 5.0       # yaw differing this much from the low-pass for YAW_STEP_FRAMES = a yaw reset:
YAW_STEP_FRAMES = 6      #   jump to it instead of following with the low-pass lag
UP = np.array([0.0, 1.0, 0.0])


def _yaw_of(world):
    """Heading angle about +Y of a world-side rotation (its x axis projected on the floor)."""
    return float(np.arctan2(world[0, 2], world[2, 2]))


def _yaw_matrix(angle):
    c, s = np.cos(angle), np.sin(angle)
    return np.array([[c, 0.0, s], [0.0, 1.0, 0.0], [-s, 0.0, c]])


def _tilt_deg(world):
    """Angle by which a world-side rotation moves the vertical axis (deg)."""
    return float(np.degrees(np.arccos(np.clip(world[1, 1], -1.0, 1.0))))


class ReferenceAccelEstimator:
    """One tracker.  ``observe`` per sample -> reference-adjusted acceleration (3,) or None (not ready)."""

    def __init__(self, fps: float = FPS):
        self.fps = fps
        self.window = deque(maxlen=int(WINDOW_S * fps))
        self.r_right = None
        self.yaw = None          # low-passed world yaw (rad)
        self.tilt_lp = 0.0
        self.alpha = 1.0 - np.exp(-1.0 / (W_TAU_S * fps))
        self.since_fit = 0
        self.tilted = 0
        self.stepped = 0
        self.withheld = 0
        self.fits = 0
        self.resets = 0
        self.last = {}
        # A full/mounting reset is only detectable after a short delay.  Keep the
        # previous right-side correction available while a new window is fitted;
        # callers can explicitly mark those samples as transitional.
        self.previous_r_right = None

    def reset(self, preserve_previous: bool = False):
        if preserve_previous and self.r_right is not None:
            self.previous_r_right = self.r_right.copy()
        elif not preserve_previous:
            self.previous_r_right = None
        self.window.clear()
        self.r_right = None
        self.yaw = None
        self.tilt_lp = 0.0
        self.since_fit = 0
        self.tilted = 0

    def _fit(self):
        raw = np.asarray([w[0] for w in self.window])
        adj = np.asarray([w[1] for w in self.window])
        try:
            heading = fit_heading(raw, adj)["heading"]
        except UnobservableHeadingError:
            return False
        R_raw = Rotation.from_quat(raw).as_matrix()
        R_adj = Rotation.from_quat(adj).as_matrix()
        per_sample = np.einsum("nji,jk,nkl->nil", R_raw, heading.T, R_adj)      # R_raw^T W^T R_adj
        speed = np.r_[np.inf, np.degrees((Rotation.from_matrix(R_raw[1:]) * Rotation.from_matrix(R_raw[:-1]).inv())
                                          .magnitude()) * self.fps]
        slow = speed < SLOW_DEG_S
        if slow.sum() < 0.2 * len(slow):
            return False
        per_sample = per_sample[slow]
        mean = Rotation.from_matrix(per_sample).mean()
        spread = (Rotation.from_matrix(per_sample) * mean.inv()).magnitude()
        if np.degrees(np.quantile(spread, 0.95)) > SPREAD_MAX_DEG:
            return False                                   # a reset inside the window
        self.r_right = mean.as_matrix()
        self.previous_r_right = None
        self.fits += 1
        self.last.update(spread_p95_deg=float(np.degrees(np.quantile(spread, 0.95))))
        return True

    def observe(self, raw_quat_xyzw, adj_quat_xyzw, linear_acc):
        raw_q = np.asarray(raw_quat_xyzw, np.float64)
        adj_q = np.asarray(adj_quat_xyzw, np.float64)
        self.window.append((raw_q, adj_q))
        if self.r_right is None:
            self.since_fit += 1
            if len(self.window) == self.window.maxlen and self.since_fit >= FIT_EVERY_S * self.fps:
                self.since_fit = 0
                self._fit()
            if self.r_right is None:
                return None
        R_raw = Rotation.from_quat(raw_q).as_matrix()
        R_adj = Rotation.from_quat(adj_q).as_matrix()
        world = R_adj @ self.r_right.T @ R_raw.T
        tilt = _tilt_deg(world)
        yaw = _yaw_of(world)
        if self.yaw is None:
            self.yaw, self.tilt_lp = yaw, tilt
        else:
            delta = float(np.angle(np.exp(1j * (yaw - self.yaw))))
            self.stepped = self.stepped + 1 if abs(np.degrees(delta)) > YAW_STEP_DEG else 0
            if self.stepped >= YAW_STEP_FRAMES:            # yaw reset: world heading jumped
                self.yaw, self.stepped = yaw, 0
            else:
                self.yaw += self.alpha * delta              # wrapped low-pass
            self.tilt_lp += self.alpha * (tilt - self.tilt_lp)
        self.last.update(tilt_deg=tilt, tilt_lp_deg=self.tilt_lp)
        if self.tilt_lp > TILT_MAX_DEG:
            self.tilted += 1
            if self.tilted >= TILT_FRAMES:          # R_right changed: full / mounting reset
                self.resets += 1
                self.reset(preserve_previous=True)
                self.window.append((raw_q, adj_q))
                return None
        else:
            self.tilted = 0
        if tilt > SUSPECT_DEG:
            self.withheld += 1
            return None
        return _yaw_matrix(self.yaw) @ np.asarray(linear_acc, np.float64)

    def transition(self, raw_quat_xyzw, adj_quat_xyzw, linear_acc):
        """Best-effort output during a suspect/reset interval.

        Before reset confirmation this uses the current fit; after confirmation
        it uses the preserved pre-reset fit until the new window is observable.
        """
        correction = self.previous_r_right if self.previous_r_right is not None else self.r_right
        if correction is None:
            return None
        R_raw = Rotation.from_quat(np.asarray(raw_quat_xyzw, np.float64)).as_matrix()
        R_adj = Rotation.from_quat(np.asarray(adj_quat_xyzw, np.float64)).as_matrix()
        world = R_adj @ correction.T @ R_raw.T
        return _yaw_matrix(_yaw_of(world)) @ np.asarray(linear_acc, np.float64)

    def diagnostics(self):
        return {
            "ready": self.r_right is not None,
            "transition": self.r_right is None and self.previous_r_right is not None,
            "fits": self.fits,
            "resets": self.resets,
            "withheld": self.withheld,
            **self.last,
        }
