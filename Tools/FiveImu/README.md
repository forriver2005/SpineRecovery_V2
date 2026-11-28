# Five-IMU runtime

Build the Android asset from the 2026-11-27 handoff and the Android ARM64 Python base distributed with MetaSpine5IMUPractice. The base is stored in that project's Git LFS at `Tools/MobileInference/fiveimu-runtime-v7-base.tgz`.

```powershell
$handoff = 'D:/Code/Others/MetaSpine/5IMU/latest/IMUFormer6M_complete_mobile_20261127'
$base = 'C:/Users/BuaaV/Downloads/MetaSpine5IMUPractice/Tools/MobileInference/fiveimu-runtime-v7-base.tgz'
python Tools/FiveImu/package_v7_runtime.py $base $handoff Assets/StreamingAssets/fiveimu-runtime-v7.tgz --model 2.7m
```

Build the APK with `SpineRecovery.Editor.BuildAndroidApk.PerformBuild`. The Android launcher AAR comes from MetaSpine5IMUPractice's original V7 handoff integration. Its launcher source and ARM64 compatibility source are included here. The Python entry point runs the handoff's `production.run` with `--v7-2p7m`.

Use the embedded SlimeVR setup to assign the five trackers to the left and right hands, left and right lower legs, and waist. Mount the hand trackers on the forearms near the wrists. The five-IMU calibration page opens before a new action, with separate left and right side bridge diagnostics.

The Android model uses loopback WebSocket 21202. For desktop debugging, start the original model separately and set its WebSocket address in the calibration page. The Unity relay sends poses to EVMC4U on loopback UDP 39541, including per-bone messages and the root translation relative to the first real pose. SlimeVR continues to supply tracker data and motor addresses.
