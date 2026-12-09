# Android SlimeVR core 双卧姿校准

Unity 基线为 `5IMU@481688bf`，原 core SHA-256 为 `78f0b80f5e7858e54893e122e9a536b9a3a0b731211fc3df149f502b755d7c58`。随包服务 AAR SHA-256 为 `8065727604213b2a7471b8bd1da20f7b4e1d525dc9d74d200126d02445e627c3`。其 SlimeVR 和 SolarXR 上游版本见 [UPSTREAM.md](../../Assets/Plugins/Android/SlimeVR-Licenses/UPSTREAM.md)。

`supine-calibration.patch` 从 SpineFlowMobile 提交 `30c0b6f18f936dae3068d09f9209d6412021f81f` 开始应用，包含 core 源码及测试。固定部位读写、UDP 握手、接收报文和保活时的绑定检查根据 Unity 历史 `c1ecdd36:NativeAndroid/slimevr-patches` 恢复，并对照原 JAR 的 `javap -p -c`。两个历史动态依赖固定为 Java-WebSocket 1.6.0 和 jintellitype 1.5.6。

## 构建

在上述提交的干净 SpineFlowMobile 检出中运行，使用 JDK 21，Android SDK 可通过 `local.properties` 的 `sdk.dir` 指定。Gradle 通过 Maven 仓库获取依赖。本地缓存完整时可添加 `--offline`。

```powershell
$unityRepo = 'D:\Code\SpineRecovery_V2'
$env:JAVA_HOME = 'D:\Software\Android\Android Studio\jbr'
git apply --check "$unityRepo\NativeAndroid\slimevr-patches\supine-calibration.patch"
if ($LASTEXITCODE) { throw '补丁与源码基线不匹配' }
git apply "$unityRepo\NativeAndroid\slimevr-patches\supine-calibration.patch"
if ($LASTEXITCODE) { throw '应用补丁失败' }
$env:SUPINE_TEST_EVIDENCE_DIR = (Join-Path $PWD.Path 'build\supine-evidence')
.\gradlew.bat :slimevr-core:test --tests '*MountingResetTests' --tests '*SkeletonResetTests' --tests '*FixedImuPolicyTest' --tests '*SupineCalibration*' :slimevr-core:jar
if ($LASTEXITCODE) { throw 'core 构建或验证失败' }
$coreJar = 'third_party\slimevr\server\core\build\libs\slimevr-core.jar'
Copy-Item $coreJar "$unityRepo\Assets\Plugins\Android\slimevr-core.jar"
Get-FileHash $coreJar
```

本次交付的 JAR SHA-256 为 `f07e1b9467f100e60aff3f80791640eb23be7934a23d5d6b5f7e4c152579cf7e`。在本机命令中另外指定了 `--offline --no-configuration-cache -I D:/Code/SpineRecovery_V2/.codex/supine-acceptance/junit-cache.gradle`，从 Maven Central 的本地镜像解析 JUnit 测试依赖。运行了 72 项测试，其中原生 Mounting 65 项、Skeleton Reset 3 项、固定绑定 1 项、站姿基准 1 项、卧姿动态对照与失败重试 2 项。每次构建的 JUnit XML 在 `third_party/slimevr/server/core/build/test-results/test/`。

## 接口与参考系

`dev.slimevr.tracking.trackers.SupineCalibration` 提供 Java 静态方法 `start()`、`capture(id, "A"|"B")`、`status(id)`、`cancel(id)` 及 `isValid()`。原生 Activity 只向当前 VRServer 的队列发送命令。每段采集为 2 秒，每路至少 10 个实际姿态包，间隔最多 250 毫秒，静止偏差最多 6°。B 缺少有向倾转、移动、断流及改绑均带回对应部位或原因。仅当五套候选都通过才发布，B 失败可重试，A/B 期间不会修改上次的参考。

`TrackerResetsHandler.solveFull` 和 `solveMounting` 同时用于标准重置和虚拟立姿采样。独立真实 Y 轴偏航先由两姿势的有向转轴校正，虚拟立姿明确使用 FORWARD。参考输出乘回病房训练坐标，调试用零参考输出对物理坐标共轭，在 A 仍为单位旋转。UDP 原始数据和世界线加速度沿原数据链输出。标准 Full 或 Clear、设备变化和服务重启使这组参考失效。普通 Yaw 在真实重力轴上更新，随后切到标准 Mounting 需先做标准 Full。标准安装参数照常写入原持久化配置，卧姿参考只存于当前服务内。
