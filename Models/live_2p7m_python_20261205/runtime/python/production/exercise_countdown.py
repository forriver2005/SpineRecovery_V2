"""Frame-based preparation state for exercise calibration."""
from __future__ import annotations

import math


class PendingExerciseCalibration:
    """Track the visible preparation countdown before resetting calibration state.

    Args:
        action: Exercise selected for the upcoming calibration.
        start_pose: Requested starting pose identifier.
        duration_frames: Number of model frames in the preparation phase.
        fps: Model frame rate used to present whole seconds to the browser.
        instruction: User-facing selected-pose prompt shown during preparation.
    """

    def __init__(self, action: str, start_pose: str | None, duration_frames: int, fps: int,
                 instruction: str = "倒计时结束前摆好姿势；结束后开始采集"):
        # WHY: the same frame budget drives both countdown display and the reset boundary.
        self.action = action
        self.start_pose = start_pose
        self.duration_frames = max(1, int(duration_frames))
        self.fps = max(1, int(fps))
        self.instruction = instruction
        self.elapsed_frames = 0
        self.cancelled = False

    def advance(self, frames: int) -> bool:
        """Advance by sampled model frames and report whether preparation is complete."""
        if self.cancelled:
            return False
        self.elapsed_frames = min(self.duration_frames, self.elapsed_frames + max(0, int(frames)))
        return self.elapsed_frames >= self.duration_frames

    def status(self) -> dict:
        """Return the browser status for the active preparation countdown."""
        if self.cancelled or self.elapsed_frames >= self.duration_frames:
            return None
        remaining_frames = max(0, self.duration_frames - self.elapsed_frames)
        return {
            "action": self.action,
            "active": True,
            "pending": True,
            "outcome": "preparing",
            "startPose": self.start_pose,
            "step": 1,
            "total": 1,
            "instruction": self.instruction,
            "preparing": True,
            "remaining": math.ceil(remaining_frames / self.fps),
            "results": [],
        }

    def cancel(self) -> None:
        """Exhaust the countdown so a canceled request cannot trigger a reset."""
        self.cancelled = True
