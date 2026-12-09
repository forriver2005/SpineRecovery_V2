import json
from pathlib import Path
from types import SimpleNamespace
import unittest

from hospital_sync import calibration_json, configure_recording, UnrecordedInput


class ListValue:
    def __init__(self, value):
        self.value = value

    def tolist(self):
        return self.value


class HospitalSyncTest(unittest.TestCase):
    def test_snapshot_observes_without_mutating_model_or_calibration(self):
        matrix = [[1, 0, 0], [0, 1, 0], [0, 0, 1]]
        reference = ListValue(matrix)
        session = SimpleNamespace(adapter=SimpleNamespace(features=SimpleNamespace(references={'WAIST': reference})),
                                  _support_start=ListValue([1, 2, 3]))
        calibration = {'headings': [matrix] * 5}
        before = json.dumps(calibration)
        state = {'action': 'deadbug', 'calibrationSessionId': 2, 'startPose': 'supine'}
        result = json.loads(calibration_json(calibration, session, state, {'outcome': 'complete'}, 32))
        self.assertEqual(before, json.dumps(calibration))
        self.assertIs(session.adapter.features.references['WAIST'], reference)
        self.assertEqual(result['modelReferences']['WAIST'], matrix)
        self.assertEqual(result['supportStart'], [1, 2, 3])
        self.assertEqual(result['calibrationSessionId'], 2)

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
