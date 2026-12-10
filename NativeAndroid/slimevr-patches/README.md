# SlimeVR 三步卧姿校准与实时 IMU 通道

MetaspineApp 合并 `5IMU@e87e247` 的原生三步卧姿校准，并保留实时上传需要的 `LiveImuTap`。三步姿势沿用原生 Full/Mount 倒计时，到点读取当前姿态后求解，不使用历史 `0144a31` 的 `SupinePose.apply` 输出覆盖。四段语音与 AR 教练采用相同的声音、语速和音调。

源码基线为 SpineFlowMobile `30c0b6f18f936dae3068d09f9209d6412021f81f`。SlimeVR、SolarXR 上游版本见 [UPSTREAM.md](../../Assets/Plugins/Android/SlimeVR-Licenses/UPSTREAM.md)。`supine-calibration.patch` 包含三步卧姿求解、固定绑定、测试及依赖版本锁定；`live-imu-after-supine.patch` 在报文处理和 `dataTick` 后恢复只读实时旁路。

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

本次合并构建的 JAR SHA-256：`a8abead673be8a3f92a03b1c54daef00a442282584abe01e83b7eda4858a62f9`。113 项 core 测试通过。不要直接用 5IMU 分支未含实时旁路的 JAR 覆盖本包，也不要编辑 JAR 内部替换类。

## 校准与页面衔接

训练准备页提供站姿、卧姿二选一。站姿入口由 `StandingCalibrationActivity` 等待原生服务就绪，在服务队列上应用个人身高和骨架比例，再打开原生 `/quick-calibration`。不向内嵌 GUI 传 `profileHeightCm`：当前捆绑 GUI 在预览阶段读取该参数并发送 `SkeletonResetAllRequest`，会清空刚完成的佩戴校准标记。身高准备只发生在进入校准前，预览、完成和返回都不再重置。站姿有效性继续检查服务、佩戴校准和五个必需 IMU 的连接/reset 状态；五 IMU 配置没有脚部设备，不检查全局脚部校准标志。

`SupineCalibration.start/capture/status/cancel/isValid` 在 VRServer 队列中管理当前五路设备的校准，`capture` 接受 A/B/C。A 使用 `fullResetDelay`，B/C 使用 `mountingResetDelay`，默认各 3 秒，也支持 0 秒；倒计时结束时读取当前姿态。A 自然仰卧，采集五路；B 头背贴垫、屈膝举臂，采集双腕和双小腿；C 放下双臂、保持屈膝，肩膀和骨盆一起向患者自己的右侧翻身，只采集腰部。C 完成后才统一应用五路新参考，预览前翻回平躺。

腕和小腿用 A/B，腰部用 A/C。腰部的右滚转轴在立姿模板中为 −Y，通过固定换轴 `R=Rz(−90°)` 映到原生前倾 −X，求解后再换回：输入 `R W⁻¹ F raw`，输出 `W R⁻¹ native R`，其中 W 为仰卧参考，F 为实测转轴到 `W(−Y)` 的航向修正。无稳定度、转角或方向门槛；水平投影为零时航向变换取单位旋转，此时不能独立确定航向。三次采集须保持同一组设备和绑定；中途取消保留上一完整结果，设备变化或服务重启使关联结果失效。详见 [原生校准方案](../../docs/slimevr-supine-calibration-plan.md)。

MetaspineApp 在训练准备页打开三步卧姿校准；动作之间的入口放在本项最后一组、最后一侧的结算页。成功后进入下一处方项，取消则留在当前结算页。最后一项不显示入口。问卷仍在整次训练结束后按动作填写，跳过动作仍立即填写原因。每次尝试使用唯一 ID，忽略重复、过期或跨会话返回。

## 实时 IMU 契约

`LiveImuTap.setListener(Consumer<String>)` 注册只读旁路，读取 `tracker.getRotation()`，与 SolarXR 的 `rotationReferenceAdjusted` 一致。保留原来的 `capturedAtNs/rotationAtNs/accelerationAtNs`、设备和部位标识、`quaternionWxyz`、`referenceQuaternionWxyz`、`accelerationXyz` 字段。缺少旋转或加速度、超过 150 ms 的测量不补零；手机不另做坐标转换。网络接收线程不写磁盘或发送医院 HTTP 请求。

现有实时发布、压缩、去重、校准快照同步和医生端保存流程保持不变；不恢复旧 UDP/JSONL 动作归档上传。硬件实戴的滑移、校准姿势可重复性与动作精度需现场验证。
