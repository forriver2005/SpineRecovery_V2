"""Read-only calibration export and optional disk recording for the phone runtime."""
import json
from pathlib import Path
import uuid

RUNTIME_ID = str(uuid.uuid4())


def calibration_json(calibration, session, action_state, status, frame):
    """Observe the original runtime; never fit or modify its calibration/model state."""
    return json.dumps({
        "version": 1, "runtimeId": RUNTIME_ID, "frame": frame,
        "action": action_state["action"],
        "calibrationSessionId": action_state["calibrationSessionId"],
        "startPose": action_state["startPose"], "status": status,
        "calibration": calibration,
        "modelReferences": {key: value.tolist() for key, value in session.adapter.features.references.items()},
        "supportStart": None if session._support_start is None else session._support_start.tolist(),
    }, separators=(",", ":"), allow_nan=False)


class UnrecordedInput:
    """Keep the runtime's recording lifecycle without retaining samples or opening files."""
    def __init__(self, layout, labels, label_to_key, acceleration_source, upright, model_fps,
                 path=None, metadata=None):
        self.path = Path("recording-disabled")
        self.label_to_key = dict(label_to_key)
        self.ticks = 0

    def write_tick(self, latest, ticks, calibration=None):
        self.ticks += ticks

    def write_coach(self, *args):
        pass

    def write_prediction(self, *args, **kwargs):
        pass

    def write_event(self, *args, **kwargs):
        pass

    @property
    def seconds(self):
        return self.ticks / 60.0

    def close(self):
        pass


def configure_recording(run, enabled):
    if not enabled:
        run.InputRecorder = UnrecordedInput
        run.recording_path_for = lambda name: None


def instrument_run(source):
    """Add one observational field to the Expert36 broadcast; no algorithm edits."""
    marker = '            "exerciseCalibration": exercise_status,'
    addition = '\n            "calibrationSyncJson": calibration_json(calibration_snapshot(), session, action_state(), exercise_status, pose_index),'
    if '"calibrationSyncJson"' in source:
        return source
    if source.count(marker) != 1:
        raise ValueError("Unexpected Expert36 broadcast source")
    # Keep future imports at the top by placing the import beside the existing run imports.
    import_marker = 'from production.solarxr_client import TrackerSample, request_reset, stream_trackers'
    if source.count(import_marker) != 1:
        raise ValueError("Unexpected Expert36 import source")
    return source.replace(import_marker, 'from hospital_sync import calibration_json\n' + import_marker).replace(marker, marker + addition)
