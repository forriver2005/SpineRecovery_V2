"""Optional local recording for the phone runtime."""
from pathlib import Path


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
