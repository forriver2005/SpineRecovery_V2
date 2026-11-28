# Five-IMU runtime

The Android runtime asset is versioned with Git LFS at `Assets/StreamingAssets/fiveimu-runtime-v7.tgz`. Run `git lfs install` before cloning the project, or run `git lfs pull` in an existing checkout to download the runtime for the checked-out revision. Build the APK with `SpineRecovery.Editor.BuildAndroidApk.PerformBuild`.

To update the runtime asset, run the packaging script with the vendor handoff and the Android ARM64 Python base from MetaSpine5IMUPractice. The base is versioned in that project's Git LFS at `Tools/MobileInference/fiveimu-runtime-v7-base.tgz`. The current asset comes from the 2026-11-29 handoff.

```powershell
$handoff = 'D:/Code/Others/MetaSpine/5IMU/IMUFormer6M'
$base = 'C:/Users/BuaaV/Downloads/MetaSpine5IMUPractice/Tools/MobileInference/fiveimu-runtime-v7-base.tgz'
python Tools/FiveImu/package_v7_runtime.py $base $handoff Assets/StreamingAssets/fiveimu-runtime-v7.tgz --model 2.7m
```

Commit the updated asset together with any Unity changes required by its protocol. The Android launcher AAR comes from MetaSpine5IMUPractice's original V7 handoff integration. Its launcher source and ARM64 compatibility source are included here. The Python entry point runs the handoff's `production.run` with `--v7-2p7m`.

Use the embedded SlimeVR setup to assign the five trackers to the left and right hands, left and right lower legs, and waist. Mount the hand trackers on the forearms near the wrists. The five-IMU calibration page opens before a new action, with separate left and right side bridge diagnostics.

Unity selects the action and starts the handoff's exercise calibration for every new action or manual recalibration. The runtime clears its previous action state before building a reference from the held starting pose. The VMC relay accepts poses only from the completed calibration session. Coaching and games share that session for the same prescription action.

The Android model uses loopback WebSocket 21202. For desktop debugging, start the original model separately and set its WebSocket address in the calibration page. The Unity relay sends poses to EVMC4U on loopback UDP 39541, including per-bone messages and the root translation relative to the first real pose. SlimeVR continues to supply tracker data and motor addresses.
