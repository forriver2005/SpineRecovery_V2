# SlimeVR 独立三动作分组卧姿校准与实时 IMU 通道

移动端卧姿流程使用独立直接求解器：A 自然仰卧，B 保持仰卧、双臂向天花板伸直且双掌相对、屈膝双脚平行踩垫，C 完全坐直、双手自然放腿上。A+B 仅校准四肢，A+C 仅校准腰部；C 成功后五路统一应用并进入预览。V2 在小腿接入优化版 A，前段和较完整轨迹固定按 25% 和 75% 求解。双腕、腰部保留原重力方案。站姿入口和实时 LiveImuTap 保留。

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
git apply "$unityRepo/NativeAndroid/slimevr-patches/supine-direct-abc-v2.patch"
if ($LASTEXITCODE) { throw '卧姿 V2 补丁应用失败' }
./gradlew.bat :slimevr-core:test --tests '*MountingResetTests' --tests '*SkeletonResetTests' --tests '*FixedImuPolicyTest' --tests '*SupineCalibration*' --tests '*DirectSupine*' --tests '*LiveImuTapTest' --tests '*QuaternionTest' :slimevr-core:jar
if ($LASTEXITCODE) { throw 'core 构建或验证失败' }
Copy-Item "$core/build/libs/slimevr-core.jar" "$unityRepo/Assets/Plugins/Android/slimevr-core.jar"
```

V2 核心库的 SHA-256 为 `362f2f8191c97c48cbbc38f2a4a3d7b12bb24290e9e68f4f6e932eaddabd175e`。上述 123 项核心测试通过。

## 校准与页面衔接

训练准备页提供站姿、卧姿二选一。站姿入口由 `StandingCalibrationActivity` 等待原生服务就绪，在服务队列上应用个人身高和骨架比例，再打开原生 `/quick-calibration`。不向内嵌 GUI 传 `profileHeightCm`：当前捆绑 GUI 在预览阶段读取该参数并发送 `SkeletonResetAllRequest`，会清空刚完成的佩戴校准标记。身高准备只发生在进入校准前，预览、完成和返回都不再重置。站姿有效性继续检查服务、佩戴校准和五个必需 IMU 的连接/reset 状态；五 IMU 配置没有脚部设备，不检查全局脚部校准标志。

`SupineCalibration.start/capture/status/cancel/isValid` 在 VRServer 队列中管理当前五路设备的校准，`capture` 接受 A/B/C。A 使用 `fullResetDelay`，B/C 使用 `mountingResetDelay`，默认各 3 秒，也支持 0 秒；倒计时结束时读取当前姿态。A 自然仰卧，双臂沿身体两侧伸直，掌心朝向身体，采集五路。B 保持仰卧，向上举臂并屈膝踩垫。C 完全坐直，双手放腿上，双脚踩垫。确认前躺回 A 预览。

`supine-direct-abc-v2.patch` 在原三步与实时 IMU 补丁上接入独立求解器。A+B 计算双腕与双小腿，A+C 只计算腰部。五路全部成功才统一应用结果。校准不依赖站姿参数。取消或重采时释放临时轨迹，绑定变化时清除待应用结果。

A 结束后连续屈膝至 B，避免先试做再放下。每腿在 Tracker 内独立暂存 A 到 B 的原始四元数，最多 16384 帧，取消、切换和重采会释放。轨迹不足时回到 A 重采，不应用半套参数。B 以 A、B 局部向上方向所在平面的有向角计算进度，在首次达到 95% 前寻找各自最后一次上穿点并做同号归一化插值。

以 5%、10%、15% 为起点，35% 至 50% 和 75% 至 95% 为两组终点，步长均为 5 个百分点。分别取 12 个和 15 个方向角的中位数，按 25% 和 75% 固定加权。仅右乘局部 Y 旋转，保留 V1 的长轴、世界竖直方向和航向，允许小腿前后轴变化。没有使用自适应权重。

MetaspineApp 在训练准备页打开三步卧姿校准；动作之间的入口放在本项最后一组、最后一侧的结算页。成功后进入下一处方项，取消则留在当前结算页。最后一项不显示入口。问卷仍在整次训练结束后按动作填写，跳过动作仍立即填写原因。每次尝试使用唯一 ID，忽略重复、过期或跨会话返回。

## 实时 IMU 契约

`LiveImuTap.setListener(Consumer<String>)` 注册只读旁路，读取 `tracker.getRotation()`，与 SolarXR 的 `rotationReferenceAdjusted` 一致。保留原来的 `capturedAtNs/rotationAtNs/accelerationAtNs`、设备和部位标识、`quaternionWxyz`、`referenceQuaternionWxyz`、`accelerationXyz` 字段。缺少旋转或加速度、超过 150 ms 的测量不补零；手机不另做坐标转换。网络接收线程不写磁盘或发送医院 HTTP 请求。

现有实时发布、压缩、去重、校准快照同步和医生端保存流程保持不变；不恢复旧 UDP/JSONL 动作归档上传。硬件实戴的滑移、校准姿势可重复性与动作精度需现场验证。
