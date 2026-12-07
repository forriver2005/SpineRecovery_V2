# Five-IMU runtime

The Android runtime asset is versioned with Git LFS at `Assets/StreamingAssets/fiveimu-runtime-v7.tgz`. Run `git lfs install` before cloning the project, or run `git lfs pull` in an existing checkout to download the runtime for the checked-out revision. Build the APK with `SpineRecovery.Editor.BuildAndroidApk.PerformBuild`.

To update the runtime asset, run the packaging script with the vendor handoff and the Android ARM64 Python base from MetaSpine5IMUPractice. The base is versioned in that project's Git LFS at `Tools/MobileInference/fiveimu-runtime-v7-base.tgz`. The current asset uses the `live_2p7m_python_20261130` handoff.

```powershell
$handoff = 'D:/Code/Others/MetaSpine/5IMU/live_2p7m_python_20261130'
$base = 'C:/Users/BuaaV/Downloads/MetaSpine5IMUPractice/Tools/MobileInference/fiveimu-runtime-v7-base.tgz'
python Tools/FiveImu/package_v7_runtime.py $base $handoff Assets/StreamingAssets/fiveimu-runtime-v7.tgz --model 2.7m
```

Commit the updated asset together with any Unity changes required by its protocol. The Android launcher AAR comes from MetaSpine5IMUPractice's V7 integration. Its launcher source and ARM64 compatibility source are included here. The Python entry point runs the handoff's `production.run` from its `runtime/python` directory using the original 2.7M model with four CPU threads, a 16 ms feed interval and inference every two ticks.

Use the embedded SlimeVR setup to assign the five trackers to the left and right hands, left and right lower legs, and waist. Mount the hand trackers on the forearms near the wrists. Coach mode calibrates automatically in its preparation stage. The detailed page remains available from the game's manual calibration. In the Unity Editor or development builds, set the integer PlayerPrefs key `FiveImuCoachCalibrationDebug` to `1` to open it at the coach entry when calibration is needed.

Unity selects the action and starts exercise calibration for each new action or manual recalibration. At the end of the runtime's four-second preparation countdown, it resets the model and assigns a new calibration session ID as the four-second hold begins. The runtime keeps that model reference on success. The VMC relay accepts poses from the matching completed session. Coaching and games share that session for the same prescription action.

The Android model uses loopback WebSocket 21202. For desktop debugging, start the original model separately and set its WebSocket address in the calibration page. The Unity relay sends poses to EVMC4U on loopback UDP 39541, including per-bone messages and the root translation relative to the first real pose. SlimeVR continues to supply tracker data and motor addresses.
