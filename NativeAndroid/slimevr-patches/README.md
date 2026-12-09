# Android SlimeVR core 三步卧姿校准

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

当前 JAR SHA-256 为 `6ace91d463da35cf5680785e9df2897cdb904179313d971e5923c28e4076eb25`。本机另外指定了 `--offline --no-configuration-cache -I D:/Code/SpineRecovery_V2/.codex/supine-acceptance/junit-cache.gradle`，从本地镜像解析 JUnit 测试依赖。74 项测试通过，包含原生 Mounting、Skeleton Reset、固定绑定、站姿基准和卧姿对照。JUnit XML 在 `third_party/slimevr/server/core/build/test-results/test/`。

## 接口与参考系

`dev.slimevr.tracking.trackers.SupineCalibration` 提供 Java 静态方法 `start()`、`capture(id, "A"|"B"|"C")`、`status(id)`、`cancel(id)` 及 `isValid()`。原生 Activity 向当前 VRServer 的队列发送命令。A 沿用 SlimeVR 的 `fullResetDelay`，B、C 沿用 `mountingResetDelay`，默认各 3 秒，可设为 0。到点单帧采集，三步共用同一组设备和绑定。C 完成后才一起应用五路新参考，中途取消保留上一组有效参考。

A 自然仰卧，读取五路。B 头背继续贴垫，双膝弯曲，双脚踩垫，双臂指向天花板，只读取双腕、双小腿。C 放下双臂，保持屈膝，向患者自己的右侧翻身，肩膀和骨盆一起转，只读取腰部。检查动作前先翻回平躺。无转角、方向或稳定度门槛。水平投影为零时航向变换取单位旋转，仍交给原生求解，此时无法独立确定航向。

腕和小腿用 A/B，腰部用 A/C。骨架右肩和右髋位于 +X，向右滚时其高度降低，腰部在立姿模板中绕 −Y 转动。令 W 为仰卧参考，F 为把实测转轴朝向校到 W(−Y) 的物理航向修正。用固定换轴 R=Rz(−90°) 将 −Y 映到原生前倾的 −X。腰部输入 `R W⁻¹ F raw`，输出 `W R⁻¹ native R`。R 是坐标系变换，不规定患者翻身角度。若向相反方向翻身或腰带没有随身体转动，校准可能不准。

`TrackerResetsHandler.solveFull` 和 `solveMounting` 同时用于标准重置和虚拟立姿采样。独立真实 Y 轴偏航先由两姿势的有向转轴校正，虚拟立姿明确使用 FORWARD。参考输出乘回病房训练坐标，调试用零参考输出对物理坐标共轭，在 A 仍为单位旋转。UDP 原始数据和世界线加速度沿原数据链输出。标准 Full 或 Clear、设备变化和服务重启使这组参考失效。普通 Yaw 在真实重力轴上更新，随后切到标准 Mounting 需先做标准 Full。标准安装参数照常写入原持久化配置，卧姿参考只存于当前服务内。
