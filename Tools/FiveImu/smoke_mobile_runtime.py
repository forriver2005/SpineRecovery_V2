"""Run the extracted Android Python service and weights on CPU without a phone or network."""
import json
import os
from pathlib import Path
import sys
import time

import numpy as np

# Run in a separate process so every runtime import comes from the extracted asset.
root = Path(sys.argv[1]).resolve()
os.chdir(root)
os.environ["MOTION_RECOVER_HAND_AS_FOREARM"] = "1"
sys.path[:0] = [str(root), str(root / "live_2p7m_python_20261205/runtime/python")]
import model_pose_runtime
from production import run
from production.exercise_calibration import EXERCISES
from production.input_recording import TimedTrackerUpdate
from production.solarxr_client import BodyPart, TrackerSample, TrackerStatus

ACTIONS = ("birddog", "lyingcat", "deadbug", "hipthrust", "crunch", "sidebridge_left", "sidebridge_right",
           "sidebridge_right")  # Manual recalibration without changing action.


class SyntheticTrackers:
    replaying = False

    def __init__(self, source):
        self.tick = 0
        self.start = time.perf_counter()
        zero, quat = (0., 0., 0.), (0., 0., 0., 1.)
        self.trackers = {
            f"{index}:0": TrackerSample(f"{index}:0", index, 0, part, TrackerStatus.OK,
                                       quat, quat, zero, raw_acceleration_xyz=(0., 9.81, 0.))
            for index, part in enumerate((BodyPart.LEFT_HAND, BodyPart.RIGHT_HAND,
                                          BodyPart.LEFT_LOWER_LEG, BodyPart.RIGHT_LOWER_LEG, BodyPart.WAIST))
        }

    def __aiter__(self):
        return self

    async def __anext__(self):
        if client.done:
            raise StopAsyncIteration
        self.tick += 2
        assert self.tick < 6000, "Calibration timed out"
        return TimedTrackerUpdate(self.trackers, self.start + self.tick / 60)

    def drain_pending(self):
        return []

    def wake(self):
        pass


class UnityClient:
    index = -1
    done = False

    def select_next(self):
        self.index += 1
        self.done = self.index == len(ACTIONS)
        if self.done:
            return
        self.phases = set()
        self.completed_frames = 0
        self.action = ACTIONS[self.index]
        self.pose = EXERCISES[self.action]["default_start_pose"]
        self.controls.put_nowait(dict(command="actionSelect", action=self.action))
        self.controls.put_nowait(dict(command="exerciseCalibrationStart", action=self.action, startPose=self.pose))

    async def send(self, payload):
        frame = json.loads(payload)
        assert " failed:" not in frame["controlMessage"], frame["controlMessage"]
        if self.index < 0:
            self.select_next()
            return
        status = frame["exerciseCalibration"]
        state = frame["actionState"]
        sync = json.loads(frame["calibrationSyncJson"])
        assert state["action"] == sync["action"] == status["action"] == self.action
        assert sync["calibrationSessionId"] == state["calibrationSessionId"]
        assert len(frame["trackerRotations"]) == 20 and len(frame["joints"]) == 96
        assert np.isfinite(frame["joints"] + frame["rootTranslation"]).all()
        outcome = status["outcome"]
        self.phases.add(outcome)
        assert state["calibrationSessionId"] == self.index + int(outcome != "preparing")
        if outcome == "running":
            assert state["startPose"] is None
            assert not np.allclose(sync["calibration"]["corrections"], np.eye(3))
        if outcome == "complete":
            assert self.phases == {"preparing", "running", "complete"}
            assert state["startPose"] == sync["startPose"] == self.pose
            assert frame["postprocessingEnabled"] and "重置" in status["results"][-1]
            assert not np.allclose(np.reshape(frame["joints"], (24, 4)), [0, 0, 0, 1])
            self.completed_frames += 1
            # Keep inferring past the model's reference window after both resets.
            if self.completed_frames == 32:
                assert len(sync["modelReferences"]) == 5
                print("PASS", self.action, state["calibrationSessionId"], flush=True)
                self.select_next()


async def serve(broadcaster, host, port):
    assert (host, port) == ("127.0.0.1", 21202)
    client.controls = broadcaster.controls
    broadcaster._clients.add(client)


client = UnityClient()
run.InputMux = SyntheticTrackers
run.PoseBroadcaster.serve = serve
sys.argv = ["model_pose_runtime.py", "--control-port", "21202"]
model_pose_runtime.main()
assert client.done
