# Five-IMU Android build on this PC

Run these commands in PowerShell from
`D:\dyh\IMUFormer6M\MetaSpine5IMUPractice\MetaSpine5IMUPractice`.

## Installed tools

| Tool | Location |
| --- | --- |
| Unity 2022.3.62f3 | `D:\Software\unity\2022.3.62f3\Editor\Unity.exe` |
| JDK 21 | `D:\Software\jdk-21` |
| Gradle 9.4.1 | `D:\Gradle\wrapper\dists\gradle-9.4.1-bin\8aopdgr49i4ilucw59ysxa6vx\gradle-9.4.1\bin\gradle.bat` |
| Gradle cache | `D:\Gradle` |
| Comparison Python | `D:\Software\anaconda\envs\mobileposer\python.exe` |
| ADB | `D:\Software\unity\2022.3.62f3\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe` |

The project uses Android Gradle Plugin 9.0.0. The `gradle-8.7-bin` cache under
`C:\Users\dyh\.gradle` is not the build tool for this export. The wrapper URL
has a different cache key from the installed 9.4.1 distribution and may try
to download it; pass `-GradleExe` and `-GradleUserHome` to avoid that.

## Windows command-line build checks

Run the build as the same interactive Windows user who is signed in to Unity
Hub. Do not use SYSTEM or a different Administrator account. Before starting,
close the Unity Editor for this project and check free space on the drive that
contains the Unity export and Gradle build directories:

```powershell
whoami
Get-CimInstance Win32_LogicalDisk -Filter "DeviceID='D:'" |
  Select-Object DeviceID,@{N='FreeGB';E={[math]::Round($_.FreeSpace/1GB,2)}}
```

Allow at least 20 GB free on D: for a fresh export and ARM64 IL2CPP build;
the actual peak depends on cached intermediates. If Unity logs
`Timed-out ... LicenseClient-dyh` or `IPC channel to LicensingClient doesn't exist`,
retry from an ordinary PowerShell started by the Hub user, outside a restricted
Codex execution sandbox. If IPC connects but Unity logs `Token not found in
cache` or `No valid Unity Editor license found`, refresh the login in Unity Hub
and verify a batch-mode Unity launch before rebuilding. Do not delete license
files or change system ACLs on that evidence alone.

The build command below specifies the locally installed Gradle 9.4.1 and
`D:\Gradle` cache. Omitting them can make the wrapper download Gradle and fail
with `SSLHandshakeException` / `PKIX path building failed`; that is a download
certificate error, not a Unity license error. The generated
`UnityPlayerActivity.java` may print `uses or overrides a deprecated API` on
stderr. The external build script now treats this as a diagnostic and checks
Gradle's exit code. `BUILD SUCCESSFUL` and an actual APK file are still required.

If Gradle reports `BuildIl2CppTask` exit code 4, find the underlying IL2CPP
message before changing Android settings. `Copying the file failed: ... disk
space` (Windows error 112) means free space on the export drive is exhausted.
The Unity export log is `.codex\v7-apk-build\unity.log`; capture the external
Gradle console output as well when diagnosing a build failure.

## Source and one-command build

For an APK intended for the phone, rebuild Unity player data from the current
scenes and scripts. On 2026-12-06 an incremental export reported
`Not rebuilding Data files -- no changes` even though its player scripts had
changed; it packaged the old action library and caused a serialization-layout
error. Merely rerunning Gradle cannot repair that export.

Before building, check `ProjectSettings/EditorBuildSettings.asset`: the first
enabled scene must be `Assets/Scenes/ActionLibrary.unity`, followed by the seven
practice scenes. The action list is sourced from
`Assets/Resources/ActionLibrary/catalog.json`: 卧位猫、臀桥、左侧桥、右侧桥、卷腹、死虫、鸟狗。
An APK showing a longer list is stale even if its startup scene is named
`ActionLibrary`. Close the Unity Editor for this project before building.

Unity display transfer: `Assets\Scripts\SmplVrmSkinTransfer.cs`, called by
`Assets\Scripts\FiveImuAvatarPoseSource.cs`. For the 18879 comparison page,
the source is `runtime\python\production\humanoid_compare_template.html`:
it transfers each SMPL skin matrix, including translation, to 25 VRM bones.
`Assets\Resources\FiveImuSkinTransfer.json` contains the matching rest joints,
vertex-weight bone mapping and alignment. Unity's imported mesh has a baked
scale and offset; the transfer fits its basis from corresponding vertices.
For planted bridge contacts, convert the incoming SMPL root translation with
`fromSmpl.MultiplyVector` and the renderer transform, matching the bone skin
deformation. The imported mesh is about 0.3 of its native size; applying the
full root translation directly makes the feet and shoulders rise despite
fixed Python contacts. Changing `SmplVrmSkinTransfer.cs` requires recompiling
IL2CPP; rebuilding Gradle against an older export alone retains old C# code.
The 2026-12-07 APK was built without a new Unity export by also applying the
same root conversion to that export's generated `Assembly-CSharp__13.cpp`.
Future clean Unity exports regenerate that file from the corrected C# source.
Do not replace this with rotation-only Humanoid retargeting.
The APK Python snapshot is
`Models\live_2p7m_python_20261205\runtime\python\production`; the matching
PC source is `D:\dyh\IMUFormer6M\runtime\python\production`. For the confirmed
lying-cat fix, `run.py` and `lyingcat_contact.py` in those two locations must
match before packaging. Do not copy model weights or recorded predictions.

```powershell
$env:SPINE_CLEAN_BUILD = '1'
$env:SPINE_VERIFY_SKIN_TRANSFER = '1'
try {
  & .\Tools\Build-5IMUV7.ps1 `
    -UnityExe 'D:\Software\unity\2022.3.62f3\Editor\Unity.exe' `
    -JavaHome 'D:\Software\jdk-21' `
    -GradleExe 'D:\Gradle\wrapper\dists\gradle-9.4.1-bin\8aopdgr49i4ilucw59ysxa6vx\gradle-9.4.1\bin\gradle.bat' `
    -GradleUserHome 'D:\Gradle' `
    -OutputApk 'Builds\5IMU.apk'
} finally {
  Remove-Item Env:SPINE_CLEAN_BUILD -ErrorAction SilentlyContinue
  Remove-Item Env:SPINE_VERIFY_SKIN_TRANSFER -ErrorAction SilentlyContinue
}
```

`Build-5IMUV7.ps1` repacks `Assets\StreamingAssets\fiveimu-runtime-v7.tgz`,
exports the Unity Android project to `.codex\v7-apk-build\Gradle`, then builds
and copies `launcher-debug.apk` to the requested output path. The default
handoff is `Models\live_2p7m_python_20261205`; pass `-Handoff` only to select
a different model delivery intentionally. The Unity export log is
`.codex\v7-apk-build\unity.log`. Confirm it contains
`Clean build: rebuilding cached player data.` and `Build succeeded`, and that
Gradle reports `BUILD SUCCESSFUL`. The clean export rebuilds scene assets,
serialized script data, IL2CPP metadata and its cache version together; it
takes longer than an incremental build. Use a new APK output name when keeping
an older build for comparison.

If Unity export has already succeeded with the exact current scenes, catalog
and scripts, and only Gradle failed, retry Gradle against that same export.
Do not use this command after changing Unity assets or scripts, or to fix an
APK containing the wrong action list or serialization-layout errors:

```powershell
& .\Tools\Build-Unity2022ExternalApk.ps1 `
  -GradleProject '.codex\v7-apk-build\Gradle' `
  -OutputApk 'Builds\5IMU.apk' `
  -JavaHome 'D:\Software\jdk-21' `
  -GradleExe 'D:\Gradle\wrapper\dists\gradle-9.4.1-bin\8aopdgr49i4ilucw59ysxa6vx\gradle-9.4.1\bin\gradle.bat' `
  -GradleUserHome 'D:\Gradle'
```

## Verify and install

The skin check runs in the same Unity process as the APK export when
`SPINE_VERIFY_SKIN_TRANSFER=1`; it does not launch a second Unity instance.
It reads
`runtime\python\recordings\lyingcat_20261130_042453_336600.jsonl` and tests
all 179 saved pose frames against the imported 6,890-vertex skin and compares
the actual 25 Unity bone skin matrices to the 18879 equations (0.002 maximum
matrix-element tolerance), as well as checking baked mesh bounds. Look for
`Five-IMU 18879 VRM skin: 179 frames` in `.codex\v7-apk-build\unity.log`.
This validates the saved pose transfer, not a fresh replay inference run. For
the latter, use `http://127.0.0.1:18879/` and confirm the streamed `lyingcat`
contact diagnostics and anchored hands/knees before rebuilding.

For the independent browser-side SMPL-versus-VRM surface check, run from
`D:\dyh\IMUFormer6M\runtime\python`:

```powershell
& 'D:\Software\anaconda\envs\mobileposer\python.exe' -m unittest tests.test_humanoid_compare
```

The recorded 179-frame 18879 browser comparison measured maximum surface RMS
`0.0136 m` and minimum-height difference `0.0042 m` for the aligned VRM mesh.
The 2026-12-07 Unity import matrix check measured maximum matrix-element
error `0.000446` against that browser transfer. Re-run both checks and inspect
an actual exercise on the phone after changing this code.

```powershell
$adb = 'D:\Software\unity\2022.3.62f3\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe'
& $adb devices -l
& $adb -s 4849675c install -r 'Builds\5IMU.apk'
& $adb -s 4849675c shell am force-stop com.metaspine.fiveimupractice.v7original
& $adb -s 4849675c shell am start -n com.metaspine.fiveimupractice.v7original/com.unity3d.player.UnityPlayerActivity
Start-Sleep -Seconds 8
$appProcessId = & $adb -s 4849675c shell pidof com.metaspine.fiveimupractice.v7original
if (-not $appProcessId) { throw 'App process is not running; inspect the device crash log.' }
& $adb -s 4849675c logcat -d "--pid=$appProcessId"
```

`install -r` replaces the app without intentionally clearing its data. Confirm
that ADB reports `Success` and `pidof` returns a process ID (wait for startup
and retry `pidof` if it is initially empty). Check the phone:
the action library must show exactly the seven actions listed above and the
`连接 IMU` / `开始练习` buttons. Enter 卧位猫, return to the library, then enter
死虫; both must reach their own calibration pages. Cold-start again and check
the process remains alive. Recheck the current process log after each launch;
it must not contain `different serialization layout`,
`NullReferenceException`, or a new fatal signal. A build is not verified solely
because Gradle succeeds or ADB installs it. Live five-IMU calibration and
model inference require separate on-device testing.

If a newly installed APK still crashes before opening the library, inspect
the phone's `Android/data/com.metaspine.fiveimupractice.v7original/files/il2cpp`
cache version against the exported `unityLibrary/src/main/assets/bin/Data/unity_app_guid`.
Unity can incorrectly reuse unpacked IL2CPP metadata when an APK was assembled
from mixed or manually replaced build artifacts. Do not clear all app data as
a first step: that would also remove SlimeVR settings. Rebuild from one clean
Unity export and retest before shipping.
