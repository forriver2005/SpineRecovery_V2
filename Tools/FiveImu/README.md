# Five-IMU runtime

The Android runtime asset is versioned with Git LFS at `Assets/StreamingAssets/fiveimu-runtime-v7.tgz`. Run `git lfs install` before cloning the project, or run `git lfs pull` in an existing checkout to download the runtime for the checked-out revision. Build the APK with `SpineRecovery.Editor.BuildAndroidApk.PerformBuild`.

To update the runtime asset, run the packaging script with the vendor handoff and the Android ARM64 Python base from MetaSpine5IMUPractice. The base is versioned in that project's Git LFS at `Tools/MobileInference/fiveimu-runtime-v7-base.tgz`. The current asset uses the `live_2p7m_python_20261205` handoff from the synchronized Practice project, including its relaxed side-bridge calibration.

```powershell
$handoff = 'C:/Users/BuaaV/Downloads/MetaSpine5IMUPractice/Models/live_2p7m_python_20261205'
$base = 'C:/Users/BuaaV/Downloads/MetaSpine5IMUPractice/Tools/MobileInference/fiveimu-runtime-v7-base.tgz'
python Tools/FiveImu/package_v7_runtime.py $base $handoff Assets/StreamingAssets/fiveimu-runtime-v7.tgz --model 2.7m
```

Commit the updated asset together with any Unity changes required by its protocol. The Android launcher AAR comes from MetaSpine5IMUPractice's V7 integration. Its launcher source and ARM64 compatibility source are included here. The Python entry point runs the handoff's `production.run` from its `runtime/python` directory using the original 2.7M model with four CPU threads, a 16 ms feed interval and inference every two ticks.

Use the embedded SlimeVR setup to assign the five trackers to the left and right hands, left and right lower legs, and waist. Mount the hand trackers on the forearms near the wrists. Coach mode calibrates automatically in its preparation stage. The detailed page remains available from the game's manual calibration. In the Unity Editor or development builds, set the integer PlayerPrefs key `FiveImuCoachCalibrationDebug` to `1` to open it at the coach entry when calibration is needed.

Unity selects the action and starts exercise calibration for each new action or manual recalibration. At the end of the runtime's four-second preparation countdown, it resets the model and assigns a new calibration session ID as the four-second hold begins. On successful fitting the current mobile runtime emits modelContextRebase and starts a new 30-sample feature reference window. The Unity pose session accepts poses from the matching completed session. Coaching and games share that session for the same prescription action.

The Android model reads SlimeVR's SolarXR feed on loopback 21110 and sends poses to Unity on WebSocket 21202. For desktop debugging, start the model separately and set its WebSocket address in the calibration page. Unity applies the SMPL skin matrices directly to the patient's VRM bones and applies the complete ground-aligned root translation in the imported mesh basis. The receiver still reports frame and bone freshness to scoring. Loopback VMC 39541 is available for diagnostic input while the calibrated pose session is inactive. SlimeVR continues to supply tracker data and motor addresses.

`Assets/Resources/FiveImuSkinTransfer.json` contains the browser reference for the 25-slot `mesh_edit1` skin and the alignment of the 24-slot `skel_male` bind joints to that reference. While the model drives a game avatar, its automatic grounding releases its accumulated offset so the model supplies the avatar's ground height.

## MetaspineApp integration (2026-12-07)

The merged app keeps the 5IMU calibration entry, pre-questionnaire flow and pose ownership. The original SlimeVR `LiveImuTap` remains available for the hospital workstation's raw-input stream; SlimeVR's skeleton no longer drives the training avatar.

`hospital_sync.py` observes the original runtime calibration snapshot and adds `calibrationSyncJson` to its existing pose broadcasts. It exports mounting matrices, start-pose constraints, bridge calibration, model sensor references and support origin, together with the runtime UUID and calibration session ID. No calibration algorithm or model weights are changed. Unity forwards accepted frames through the existing Android bridge; `/api/training/live-imu` carries the snapshot as `modelCalibration`. Phone and workstation still run separate inference processes. The workstation applies the phone's calibration instead of fitting its own.

The snapshot is scoped to the current training session and prescription item, and expires after one second without a model frame. A missing snapshot is sent explicitly as `null`; coach-to-game transitions reuse the same calibration, while new actions/calibration sessions reset the reconstruction context. Leaving a training action clears the bridge state.

Phone model JSONL recording is disabled by default without retaining samples in memory. The original recorder is preserved and can be enabled with `--record-inputs` in `model-runtime-args.txt` when preparing a diagnostic build. This switch does not disable the workstation's existing live-input recording.

After editing the integration files, update the packaged archive:

```powershell
python Tools/FiveImu/update_packaged_runtime.py Assets/StreamingAssets/fiveimu-runtime-v7.tgz
python -B Tools/FiveImu/test_hospital_sync.py
# Original archive may be a Git LFS object path:
python -B Tools/FiveImu/verify_runtime_merge.py <original-5IMU.tgz> Assets/StreamingAssets/fiveimu-runtime-v7.tgz
```

Validation includes Android native unit tests, Unity Android export, a complete APK build and the workstation's real-model calibration test. Physical sensor fitting, body tracking quality and device performance still require wearing the five sensors on a phone.

