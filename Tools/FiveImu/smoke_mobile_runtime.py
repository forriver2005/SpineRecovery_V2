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
sys.path[:0] = [str(root), str(root / "expert/python")]
import model_pose_runtime
from production import run
from production.model_backends import EXPERT_MODEL
from production.exercise_calibration import EXERCISES
from production.input_recording import TimedTrackerUpdate
from production.solarxr_client import BodyPart, TrackerSample, TrackerStatus

ACTIONS = ("birddog", "lyingcat", "deadbug", "hipthrust", "crunch", "sidebridge_left", "sidebridge_right",
           "sidebridge_right")  # Manual recalibration without changing action.
ACTIONS += ("deadbug_legs_only", "birddog_arms_only", "birddog_legs_only", "spine_relax",
            "curl_up_flat", "dead_bug_legs_easy", "side_bridge_straight_left", "side_bridge_straight_right", "side_leg_lift_left", "side_leg_lift_right", "curl_up_overhead", "birddog")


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
        if getattr(self, "selection", None) != client.index:
            self.selection, self.selected_at = client.index, self.tick
        # Bound each independent calibration, including reference rebuild and 32 output frames.
        assert self.tick - self.selected_at < 60 * 18, f"Calibration timed out: {client.action}"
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
        self.model = EXPERT_MODEL
        self.controls.put_nowait(dict(command="actionSelect", action=self.action, model=self.model))
        self.controls.put_nowait(dict(command="exerciseCalibrationStart", action=self.action,
                                      model=self.model, startPose=self.pose))

    async def send(self, payload):
        frame = json.loads(payload)
        assert " failed:" not in frame["controlMessage"], frame["controlMessage"]
        if self.index < 0:
            self.select_next()
            return
        status = frame["exerciseCalibration"]
        state = frame["actionState"]
        assert frame["model"] == state["model"] == self.model
        assert not frame["postprocessingEnabled"] and frame["joints"] == frame["rawJoints"]
        assert frame["rootTranslation"] == [0., 0., 0.]
        assert frame["protocolId"] == {"deadbug":"P01", "birddog":"P04", "lyingcat":"P07",
                                       "sidebridge_left":"P08", "sidebridge_right":"P09",
                                       "crunch":"P10", "hipthrust":"P11", "deadbug_legs_only":"P03",
                                       "birddog_arms_only":"P05", "birddog_legs_only":"P06",
                                       "spine_relax":"P16",
                                       "curl_up_flat":"P12",
                                       "dead_bug_legs_easy":"P17",
                                       "side_bridge_straight_left":"P18",
                                       "side_bridge_straight_right":"P19",
                                       "side_leg_lift_left":"P20",
                                       "side_leg_lift_right":"P21",
                                       "curl_up_overhead":"P22"}[self.action]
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
            assert not frame["postprocessingEnabled"] and "重置" in status["results"][-1]
            assert not np.allclose(np.reshape(frame["joints"], (24, 4)), [0, 0, 0, 1])
            self.completed_frames += 1
            # Keep inferring past the model's reference window after both resets.
            if self.completed_frames == 32:
                assert len(sync["modelReferences"]) == 5
                print("PASS", self.model, self.action, state["calibrationSessionId"], flush=True)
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
