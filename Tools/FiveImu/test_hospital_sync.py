from pathlib import Path
from types import SimpleNamespace
import unittest

from hospital_sync import configure_recording, UnrecordedInput


class HospitalSyncTest(unittest.TestCase):
    def test_recording_disabled_retains_no_frames_and_opt_in_keeps_original_recorder(self):
        original = object()
        run = SimpleNamespace(InputRecorder=original, recording_path_for=lambda name: Path(name))
        configure_recording(run, True)
        self.assertIs(run.InputRecorder, original)
        configure_recording(run, False)
        self.assertIsNone(run.recording_path_for('test'))
        recorder = run.InputRecorder(None, [], {}, None, None, 60)
        for _ in range(600):
            recorder.write_tick({'large': 'sample'}, 1, {})
            recorder.write_prediction([], [], {}, {})
            recorder.write_event('calibration', action='deadbug')
        recorder.close()
        self.assertIsInstance(recorder, UnrecordedInput)
        self.assertEqual(recorder.seconds, 10)
        self.assertEqual(set(vars(recorder)), {'path', 'label_to_key', 'ticks'})
        self.assertFalse(recorder.path.exists())


if __name__ == '__main__':
    unittest.main()
