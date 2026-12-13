# SpineRecovery_V2 五颗 IMU 安卓构建

从含 `Assets`、`NativeAndroid` 和 `python` 的 SpineRecovery_V2 根目录运行。当前工程使用 Unity 2022.3.62f3、Android ARM64、IL2CPP、JDK 21 和仓库自带的 Gradle 9.4.1 wrapper。构建前关闭正在编辑同一工程的 Unity 窗口。Unity Hub 需要有可用的编辑器授权。

## 一次构建

```powershell
git lfs pull
$env:SPINE_CLEAN_BUILD = '1'
try {
    & .\Tools\Build-5IMUV7.ps1 `
        -UnityExe 'D:\Unity\Hub\Editor\2022.3.62f3\Editor\Unity.exe' `
        -JavaHome 'D:\jdk-21' `
        -OutputApk 'Builds\MetaSpine.apk'
} finally {
    Remove-Item Env:SPINE_CLEAN_BUILD -ErrorAction SilentlyContinue
}
```

脚本使用 `Tools/MobileInference/fiveimu-runtime-v7-base.tgz` 中的 ARM64 系统依赖、`Models/live_2p7m_python_20261205` 中的模型与协议依赖，以及 `python/production` 中的实时算法生成 `Assets/StreamingAssets/fiveimu-runtime-v7.tgz`。手机运行包和教练、游戏脚本随同一份 Unity 导出进入 APK。模型入口、增量更新与测试见 [FiveImu/README.md](FiveImu/README.md)。

Unity 导出日志位于 `.codex/v7-apk-build/unity.log`。确认有 `[BuildAndroidApk] Build succeeded`，随后 Gradle 应报告 `BUILD SUCCESSFUL`。默认输出为开发调试包，应用标识为 `com.metaspine.mobile`。如需指定 Gradle 缓存目录，请在启动脚本前设置 `GRADLE_USER_HOME`。

## 重试和验收

仅当 Unity 已成功导出且之后没有修改运行包、场景、脚本或其他打包资源时，才可直接重试 Gradle。

```powershell
& .\Tools\Build-Unity2022ExternalApk.ps1 `
    -GradleProject '.codex\v7-apk-build\Gradle' `
    -JavaHome 'D:\jdk-21' `
    -OutputApk 'Builds\MetaSpine.apk'
```

对比 APK 中 `assets/fiveimu-runtime-v7.tgz` 和项目中同名文件的 SHA-256，确保使用本次运行包。手机启动时，模型服务按该资产的 CRC 和长度决定是否重新解包。启动失败时检查 `FiveImuModel` 和应用私有目录下的 `fiveimu-model.log`。

在 ARM64 真机上连接两颗手部、两颗小腿和一颗腰部追踪器。检查准备倒计时、保持采样、教练到同动作游戏的复用、手动重校准和取消。切到其他动作后检查新会话、接触位置和医生端快照。鸟狗重点看手膝落地与抬起，卧位猫看支撑点与根位置，其他动作检查重置后第一帧高度及后续位移。
