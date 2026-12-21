# Five-IMU runtime

The Android runtime asset is versioned with Git LFS at `Assets/StreamingAssets/fiveimu-runtime-v7.tgz`. Run `git lfs install` before cloning the project, or run `git lfs pull` in an existing checkout to download the runtime for the checked-out revision. Build the APK with `SpineRecovery.Editor.BuildAndroidApk.PerformBuild`.

## Choosing a model

On 设备连接, select **33组 1M · 基础贴地** (default) or **原版模型** before starting
training. Unity saves the choice in `FiveImuInferenceModel` and sends it with
`actionSelect` and `exerciseCalibrationStart`. The service starts with the legacy
checkpoint for older clients. A model change resets the action session even on the
same exercise. Unity checks the selected model when accepting calibrated frames.

`expert33_1m` uses the 33-session checkpoint, its 64-sample window and median
training frequency (32.2543 Hz). The existing live 60 Hz feed is interpolated onto
that time grid. The last second of the steady hold seeds the first 30 reference
samples. Inference routes one shared encoder to one decoder using the dense
protocol index and the local embedding slot. The seven base actions use P01, P04,
P07, P08, P09, P10 and P11. V2 prescription coach and game scenes both read
`movementVariant`. Dead bug legs use `deadbug_legs_only` (P03), bird dog arms
use `birddog_arms_only` (P05) and bird dog legs use `birddog_legs_only` (P06).
The original model keeps its base action names. P16 (`spine_relax`) runs in
the prescription preview with the expert model and a bent-knee, feet-down
supine reference. It leaves the saved model choice unchanged and generates
no score or repetitions. The receiver checks the expert `protocolId` on the
first calibrated frame and on every subsequent frame.

The expert Python stream preserves the predicted pelvis, converts the camera basis to
Y-up SMPL and uses zero root translation. It skips rotation filtering, start-pose
residual correction, sensor anchoring and contact corrections. The comparison
viewer can restore reference-camera heading from labels. Live mobile inference
has no such labels and displays the canonical heading. The original model keeps
its existing behavior.

Unity applies expert grounding after checking the original protocol and raw frame.
The wire flag `postprocessingEnabled` describes Python only. For the 11 expert
protocols, `ExpertGrounding` estimates one floor normal from the final 15 hold
predictions, with the first accepted frame as fallback. It fits a tangent plane
against the support regions of the actual avatar. The bridge priors come from
the recorded starting poses (roughly 12 degrees of trunk inclination for P11
and 0.16–0.17 shoulder-to-ankle spans of clearance over the support line for
P08/P09). The rotation is fixed until recalibration or a change of avatar.
Only the vertical translation changes per frame. The lowest skin point touches
the presentation plane. Individual contact patches may still rise or slide.
Coach views offset that plane by the visible coach's preparation floor.
The service still supplies untouched rotations and zero expert translation.

For offline scene verification set `SPINE_GROUND_INPUT` to a directory containing
`P01X1net.bin` through `P16X2net.bin` for the 11 supported IDs (two trials each,
24 xyzw float32 Unity quaternions per frame). Set `SPINE_GROUND_OUTPUT` to an
existing directory and run Unity in batch mode with `-executeMethod ExpertGroundingCheck.Run`.
The first 15 frames stand in for the hold. The check compares the original and
grounded skins, release offsets, hip height changes, and bridge geometry.

## Mobile source and build

From the SpineRecovery_V2 project root, use Python 3.11+ and the two Git LFS archives.
The live algorithm is maintained in `python/production`. The handoff supplies the 2.7M
checkpoint, model adapter, SMPL data and protocol bindings. The packager takes the live
modules listed in `package_v7_runtime.MODULES` and adds the hospital broadcast field to
`run.py` in memory. Add any new live dependencies to this list. No Python recordings,
desktop analysis programs or old handoff production files are required.

```powershell
$asset = 'Assets/StreamingAssets/fiveimu-runtime-v7.tgz'
$base = 'Tools/MobileInference/fiveimu-runtime-v7-base.tgz'
$handoff = 'Models/live_2p7m_python_20261205'
python -B Tools/FiveImu/package_v7_runtime.py $base $handoff $asset --model 2.7m
```

Both models are packaged. `--model 2.7m` preserves the legacy launch arguments.
`Models/expert33_1m/checkpoint.pt` contains inference tensors and routing metadata.
To reproduce it from the verified training output, run
`python -B Tools/FiveImu/export_expert33.py ../outputs/train33_1m_20261221/runs/moe_1m/checkpoint.pt`
using the desktop PyTorch environment. The APK build itself only needs the exported checkpoint.

To refresh the live modules, launcher and expert weights in an existing archive, use
`python -B Tools/FiveImu/update_packaged_runtime.py $asset`. Both commands replace the
asset after the archive closes successfully. Commit the LFS asset along with the source.
See [Android build](../Build-5IMUV7.md) for the APK build. The launcher uses four CPU
threads, a 16 ms feed interval and inference every two ticks.

Use the embedded SlimeVR setup to assign the five trackers to the left and right hands, left and right lower legs, and waist. Mount the hand trackers on the forearms near the wrists. Coach mode calibrates automatically in its preparation stage. Games reuse the current pose session. If the action changes (for example, switching sides), use 开始准备 in the game menu and follow the voice prompts.

Unity sends `actionSelect` followed by `exerciseCalibrationStart`. At the end of four
seconds of preparation, the service takes the last 30 samples before clearing history,
increments the session ID and establishes a provisional reference. The four-second hold
then resets all five sensors from the mean pose, rebuilds model context and seeds contact
surfaces. Angles are informational. The Unity pose session waits for a matching completed
session and its first populated model window. Coach and game reuse that session for the
same action. Native SlimeVR standing and supine resets remain independent.

The Android model reads SlimeVR's SolarXR feed on loopback 21110 and sends poses to Unity on WebSocket 21202. For desktop debugging, start the model separately and use the FiveImuModelEndpoint PlayerPrefs value (default ws://127.0.0.1:21200). Unity applies the SMPL skin matrices directly to the patient's VRM bones and applies the complete ground-aligned root translation in the imported mesh basis. The receiver still reports frame and bone freshness to scoring. Loopback VMC 39541 is available for diagnostic input while the calibrated pose session is inactive. SlimeVR continues to supply tracker data and motor addresses.

`Assets/Resources/FiveImuSkinTransfer.json` contains the browser reference for the 25-slot `mesh_edit1` skin and the alignment of the 24-slot `skel_male` bind joints to that reference. During model control the generic avatar grounding releases its accumulated offset. The original model uses its own translation and the expert uses Unity skin grounding.

## Workstation integration

The merged app keeps the 5IMU calibration entry, pre-questionnaire flow and pose ownership. The original SlimeVR `LiveImuTap` remains available for the hospital workstation's raw-input stream; SlimeVR's skeleton no longer drives the training avatar.

`hospital_sync.py` observes the original runtime calibration snapshot and adds `calibrationSyncJson` to its existing pose broadcasts. It exports mounting matrices, start-pose constraints, bridge calibration, model sensor references and support origin, together with the runtime UUID and calibration session ID. Unity forwards accepted frames through the existing Android bridge; `/api/training/live-imu` carries the snapshot as `modelCalibration`. Phone and workstation still run separate inference processes. The workstation applies the phone's calibration instead of fitting its own.

The snapshot is scoped to the current training session and prescription item, and expires after one second without a model frame. A missing snapshot is sent explicitly as `null`; coach-to-game transitions reuse the same calibration, while new actions/calibration sessions reset the reconstruction context. Leaving a training action clears the bridge state.

Phone model JSONL recording is disabled by default without retaining samples in memory. The original recorder is preserved and can be enabled with `--record-inputs` in `model-runtime-args.txt` when preparing a diagnostic build. This switch does not disable the workstation's existing live-input recording.

## Verification

Use a host Python with the inference dependencies installed for the tests. The reference
archive is the previously shipped 2.7M mobile asset. Use a new empty directory for extraction.

```powershell
python -B Tools/FiveImu/verify_runtime_merge.py $reference $asset
$env:PYTHONPATH = (Resolve-Path python).Path
python -B -m unittest discover -s Tools/FiveImu
$testRoot = New-Item -ItemType Directory -Path (Join-Path $env:TEMP ([guid]::NewGuid()))
tar -xzf $asset -C $testRoot.FullName live_2p7m_python_20261205 model_pose_runtime.py model-runtime-args.txt hospital_sync.py
python -B Tools/FiveImu/smoke_mobile_runtime.py $testRoot.FullName
python -B Tools/FiveImu/smoke_mobile_runtime.py $testRoot.FullName --expert33
# Optional comparison with saved desktop predictions on the same packet timestamps.
python -B Tools/FiveImu/verify_expert33_replay.py $testRoot.FullName ../outputs/test22_20261221 ../KinectTestSet/sessions
```

The smoke test feeds synthetic five-tracker updates through the packaged service, including
its real CPU weights and serialized Unity messages, with in-memory input and output. It
checks seven original actions or all eleven expert protocols, references,
session IDs and hospital snapshots. Check tracking,
placement, thermal performance and latency separately on an ARM64 phone with five IMUs.
