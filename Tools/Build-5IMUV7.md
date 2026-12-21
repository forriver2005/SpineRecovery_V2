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

用 Python 3.11 或更高版本运行打包脚本。只需检出移动端仓库并拉取 Git LFS 资源，无需 `MetaSpineModel`、训练数据或桌面 PyTorch 环境。APK 同时包含两套模型。首次使用默认选中「33组 1M · 基础贴地」，之后沿用用户在「设备连接」页保存的选择。

- 新算法的推理权重为 `Models/expert33_1m/checkpoint.pt`，推理代码为 `python/production/expert33.py`。
- `Models/live_2p7m_python_20261205` 提供原版 2.7M 权重、两套模型共用的网络代码、SMPL 数据和协议依赖。保留脚本中的 `--model 2.7m` 即可同时打包两套模型。
- 脚本将上述文件、`python/production` 中的实时模块和 `Tools/MobileInference/fiveimu-runtime-v7-base.tgz` 中的 ARM64 依赖组装为 `Assets/StreamingAssets/fiveimu-runtime-v7.tgz`，再随 Unity 工程导出到 APK。模型更新与测试见 [FiveImu/README.md](FiveImu/README.md)。

Unity 导出日志位于 `.codex/v7-apk-build/unity.log`。确认有 `[BuildAndroidApk] Build succeeded`，随后 Gradle 应报告 `BUILD SUCCESSFUL`。默认输出为开发调试包，应用标识为 `com.metaspine.mobile`。如需指定 Gradle 缓存目录，请在启动脚本前设置 `GRADLE_USER_HOME`。

## 选择医院

在 PowerShell 7 中运行。移动端独立维护[医院资源](../branding/hospitals/)，一键构建和单独重试 Gradle 都默认读取本仓库的 `branding/hospitals`，无需检出医生端。若要使用外部资源，可显式传入 `-HospitalRoot`，指向包含各医院子目录的文件夹。

新增医院时，复制 [puh3](../branding/hospitals/puh3/) 并修改目录名、`brand.json` 和透明底正方形 `logo.png`。目录名使用小写字母、数字和连字符。将 `hospitalKey` 设置为工作站实际签发的医院标识，`displayName` 填医院全名，`aliases` 填允许匹配的旧名称。院徽文件不得超过 4 MB。两个项目的资源各自保存，修改其中一份不会自动同步到另一端。

~~~powershell
& .\Tools\Build-5IMUV7.ps1 -ListHospitals
$unity = 'D:\Unity\Hub\Editor\2022.3.62f3\Editor\Unity.exe'
& .\Tools\Build-5IMUV7.ps1 -UnityExe $unity -JavaHome 'D:\jdk-21' -ChooseHospital
# 也可以直接指定目录名
& .\Tools\Build-5IMUV7.ps1 -UnityExe $unity -JavaHome 'D:\jdk-21' -Hospital puh3
~~~

不指定医院或交互选择 0 时生成通用版。指定医院后，默认输出 `Builds/5IMU-<医院目录名>.apk`，也可以用 `-OutputApk` 指定文件。移动端只显示院徽，保留原启动图标、应用名和包名。未绑定时显示打包所选院徽，绑定后只在医院标识和名称匹配时显示。切换医院不会改变设备绑定。

## 重试和验收

单独重试 Gradle 时也要传入相同的 `-Hospital puh3`。不传医院时脚本会覆盖上次的医院资源，生成通用版。再次选择医院只需重跑此步骤。

仅当 Unity 已成功导出且之后没有修改运行包、场景、脚本或其他打包资源时，才可直接重试 Gradle。

```powershell
& .\Tools\Build-Unity2022ExternalApk.ps1 `
    -GradleProject '.codex\v7-apk-build\Gradle' `
    -JavaHome 'D:\jdk-21' `
    -OutputApk 'Builds\MetaSpine.apk'
```

对比 APK 中 `assets/fiveimu-runtime-v7.tgz` 和项目中同名文件的 SHA-256，确保使用本次运行包。手机启动时，模型服务按该资产的 CRC 和长度决定是否重新解包。启动失败时检查 `FiveImuModel` 和应用私有目录下的 `fiveimu-model.log`。

在 ARM64 真机上连接两颗手部、两颗小腿和一颗腰部追踪器。检查准备倒计时、保持采样、教练到同动作游戏的复用、手动重校准和取消。切到其他动作后检查新会话、接触位置和医生端快照。鸟狗重点看手膝落地与抬起，卧位猫看支撑点与根位置，其他动作检查重置后第一帧高度及后续位移。
