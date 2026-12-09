# SlimeVR 双卧姿校准与实时 IMU 通道

MetaspineApp 合并 `5IMU@80f2853` 的原生双卧姿校准，并保留实时上传需要的 `LiveImuTap`。两步姿势、稳定窗口和原生 Full/Mount 求解来自该提交，不使用历史 `0144a31` 的 `SupinePose.apply` 输出覆盖。

源码基线为 SpineFlowMobile `30c0b6f18f936dae3068d09f9209d6412021f81f`。SlimeVR、SolarXR 上游版本见 [UPSTREAM.md](../../Assets/Plugins/Android/SlimeVR-Licenses/UPSTREAM.md)。`supine-calibration.patch` 包含双卧姿求解、固定绑定、测试及依赖版本锁定；`live-imu-after-supine.patch` 在报文处理和 `dataTick` 后恢复只读实时旁路。

## 重建

在上述基线的干净检出中，以 JDK 21 和 Android SDK 构建：

```powershell
$unityRepo = 'D:/SpineFlow/SpineRecovery_V2'
git apply "$unityRepo/NativeAndroid/slimevr-patches/supine-calibration.patch"
if ($LASTEXITCODE) { throw '卧姿补丁应用失败' }
git apply "$unityRepo/NativeAndroid/slimevr-patches/live-imu-after-supine.patch"
if ($LASTEXITCODE) { throw '实时旁路补丁应用失败' }
$core = 'third_party/slimevr/server/core'
Copy-Item "$unityRepo/NativeAndroid/slimevr-patches/LiveImuTap.kt" "$core/src/main/java/dev/slimevr/tracking/trackers/udp/LiveImuTap.kt"
New-Item -ItemType Directory -Force "$core/src/test/java/dev/slimevr/tracking/trackers/udp" | Out-Null
Copy-Item "$unityRepo/NativeAndroid/slimevr-patches/LiveImuTapTest.kt" "$core/src/test/java/dev/slimevr/tracking/trackers/udp/LiveImuTapTest.kt"
./gradlew.bat :slimevr-core:test --tests '*MountingResetTests' --tests '*SkeletonResetTests' --tests '*FixedImuPolicyTest' --tests '*SupineCalibration*' --tests '*LiveImuTapTest' --tests '*QuaternionTest' :slimevr-core:jar
if ($LASTEXITCODE) { throw 'core 构建或验证失败' }
Copy-Item "$core/build/libs/slimevr-core.jar" "$unityRepo/Assets/Plugins/Android/slimevr-core.jar"
```

本次合并构建的 JAR SHA-256：`847d01006896c9fde2a6c093d21b1f61c71174e4a04b5274e7bb3a7436b45e03`。111 项 core 测试通过。不要直接用 5IMU 分支未含实时旁路的 JAR 覆盖本包，也不要编辑 JAR 内部替换类。

## 校准与页面衔接

`SupineCalibration.start/capture/status/cancel/isValid` 在 VRServer 队列中管理当前五路设备的校准。A/B 各采集 2 秒，每路至少 10 个姿态包，间隔最多 250 ms，静止偏差最多 6°。候选全部通过后才应用；失败、取消保留上一完整结果，设备变化或服务重启使关联结果失效。详见 [原生校准方案](../../docs/slimevr-supine-calibration-plan.md)。

MetaspineApp 在训练准备页打开双卧姿校准；动作之间的入口放在本项最后一组、最后一侧的结算页。成功后进入下一处方项，取消则留在当前结算页。最后一项不显示入口。问卷仍在整次训练结束后按动作填写，跳过动作仍立即填写原因。每次尝试使用唯一 ID，忽略重复、过期或跨会话返回。

## 实时 IMU 契约

`LiveImuTap.setListener(Consumer<String>)` 注册只读旁路，读取 `tracker.getRotation()`，与 SolarXR 的 `rotationReferenceAdjusted` 一致。保留原来的 `capturedAtNs/rotationAtNs/accelerationAtNs`、设备和部位标识、`quaternionWxyz`、`referenceQuaternionWxyz`、`accelerationXyz` 字段。缺少旋转或加速度、超过 150 ms 的测量不补零；手机不另做坐标转换。网络接收线程不写磁盘或发送医院 HTTP 请求。

现有实时发布、压缩、去重、校准快照同步和医生端保存流程保持不变；不恢复旧 UDP/JSONL 动作归档上传。硬件实戴的滑移、校准姿势可重复性与动作精度需现场验证。
