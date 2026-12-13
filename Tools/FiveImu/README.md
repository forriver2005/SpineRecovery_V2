# Five-IMU runtime

The Android runtime asset is versioned with Git LFS at `Assets/StreamingAssets/fiveimu-runtime-v7.tgz`. Run `git lfs install` before cloning the project, or run `git lfs pull` in an existing checkout to download the runtime for the checked-out revision. Build the APK with `SpineRecovery.Editor.BuildAndroidApk.PerformBuild`.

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

To refresh only the live modules and launcher in an existing 2.7M archive, use
`python -B Tools/FiveImu/update_packaged_runtime.py $asset`. Both commands replace the
asset after the archive closes successfully. Commit the LFS asset along with the source.
See [Android build](../Build-5IMUV7.md) for the APK build. The launcher uses four CPU
threads, a 16 ms feed interval and inference every two ticks.

Use the embedded SlimeVR setup to assign the five trackers to the left and right hands, left and right lower legs, and waist. Mount the hand trackers on the forearms near the wrists. Coach mode calibrates automatically in its preparation stage. The detailed page remains available from the game's manual calibration. In the Unity Editor or development builds, set the integer PlayerPrefs key `FiveImuCoachCalibrationDebug` to `1` to open it at the coach entry when calibration is needed.

Unity sends `actionSelect` followed by `exerciseCalibrationStart`. At the end of four
seconds of preparation, the service takes the last 30 samples before clearing history,
increments the session ID and establishes a provisional reference. The four-second hold
then resets all five sensors from the mean pose, rebuilds model context and seeds contact
surfaces. Angles are informational. The Unity pose session waits for a matching completed
session and its first populated model window. Coach and game reuse that session for the
same action. Native SlimeVR standing and supine resets remain independent.

The Android model reads SlimeVR's SolarXR feed on loopback 21110 and sends poses to Unity on WebSocket 21202. For desktop debugging, start the model separately and set its WebSocket address in the calibration page. Unity applies the SMPL skin matrices directly to the patient's VRM bones and applies the complete ground-aligned root translation in the imported mesh basis. The receiver still reports frame and bone freshness to scoring. Loopback VMC 39541 is available for diagnostic input while the calibrated pose session is inactive. SlimeVR continues to supply tracker data and motor addresses.

`Assets/Resources/FiveImuSkinTransfer.json` contains the browser reference for the 25-slot `mesh_edit1` skin and the alignment of the 24-slot `skel_male` bind joints to that reference. While the model drives a game avatar, its automatic grounding releases its accumulated offset so the model supplies the avatar's ground height.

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
```

The smoke test feeds synthetic five-tracker updates through the packaged service, including
its real CPU weights and serialized Unity messages, with in-memory input and output. It
checks all seven actions, references, session IDs and hospital snapshots. Check tracking,
placement, thermal performance and latency separately on an ARM64 phone with five IMUs.
