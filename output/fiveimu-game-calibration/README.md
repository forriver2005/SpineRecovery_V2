# 5 IMU game calibration repair

Base: MetaspineApp 40624782d808fc86987d1249d41c8b5d1ebc569c (2026-12-07).
Target: existing remote Gaming branch (case-sensitive name).

## Cause

Game scenes already entered CoachCalibrationPanel and consumed FiveImuVmcSession, but their local admission adapters still ran the former standing/recorded-pose sampling routines. The crunch game added another stable supine check, and BridgeWave required a second lying calibration. GameWorkoutScene also explicitly restarted those old paths after manual 5 IMU recalibration. These checks could reject an exercise start pose that the five-sensor model had already accepted.

## Behavior

- Games using the model share coach mode's authoritative calibration result. Ring/hold scoring uses body-relative anatomical directions without another standing-pose correction.
- Crunch admission follows the calibrated model session. The separate legacy stable-pose sampler remains for scenes outside the model route.
- BridgeWave derives its rest height from the accepted calibration frame on the current avatar. It keeps its recorded lift span, low-position start requirement, fresh-input checks, and qualified-height limit. The reference survives coach-to-game transitions and temporary disconnects; a new model calibration replaces it. Reference evaluation never changes live avatar transforms.
- Manual recalibration opens the shared 5 IMU panel without restarting legacy samplers. The redundant BridgeWave lying-calibration button is hidden on the model route.
- Raw/unaccepted telemetry cannot open the start gate. Lost input still blocks starting and scoring; a brief gap does not discard completed ring calibration or omit the existing zero-score handling.

## Validation

Unity 2022.3.62f3c1. MainIntegrationVerification.Run: 227 checks plus navigation regression passed.

FiveImuGameCalibrationVerification.Run tests the 18 actual game scenes using a synthetic accepted model frame, production retargeting, real loopback UDP, receiver freshness, and public start gates. It checks initial rejection, accepted calibration without legacy sampling, packet loss/recovery, invalidation and a new calibration, BridgeWave reference replacement and transform preservation, and coach-to-game reuse. All 18 scenes and the coach-to-game handoff passed. See verification.txt for the run result.

This is software regression coverage. It does not validate the physical five-IMU input, model fit algorithm, or Android device networking. Repeat the original wearable scenario on the device, including skipping coach, completing coach then entering the same action's game, and manual recalibration.

## Reproduction

Run Unity in batch mode with this project and:

- -quit -executeMethod MainIntegrationVerification.Run
- -executeMethod FiveImuGameCalibrationVerification.Run (the verifier exits with the result code)

The synthetic model acceptance is confined to Editor verification code. Production uses CoachCalibrationPanel's existing validated WebSocket handoff.
