# 实时 IMU 与标准 SlimeVR 校准运行时

2026-12-05：实时通道替代按动作归档上传。`LiveImuTap` 在 UDP 报文处理及 `dataTick` 后读取 `tracker.getRotation()`，与 SolarXR 的 `rotationReferenceAdjusted` 使用同一输出，使用 SlimeVR 原有快速校准，不叠加双卧姿校准。原始四元数和加速度仅作为实时转换输入，不再保存 UDP 原包或 JSONL 归档，不修改硬件或固件。

源基线：既有 SpineFlowMobile 源码 `30c0b6f`（SlimeVR 上游来源仍见 `Assets/Plugins/Android/SlimeVR-Licenses/UPSTREAM.md`）。本机恢复的构建源位于 `D:/SpineFlow/tmp/sensor-rebind/legacy-source`。

该源码基线早于 Unity `cd55e5c` 的固定绑定功能；不能直接用其构建输出覆盖现有 JAR。本目录补丁还保留既有 `FixedImuPolicy`、Tracker 部位读写约束，以及 UDP 握手、处理和保活时的绑定校验。这部分根据原安装产物的方法字节码逐项恢复，并以 `FixedImuPolicyTest` 验证重新绑定、拒绝旧设备和禁止更改固定部位。

已移除 `0144a31` 的双卧姿页面、语音、`SupinePose.apply` 输出覆盖和 `Quaternion.ofLab` 工厂。实时上报的 `needsReset` 直接使用 SlimeVR 状态。游戏场景自身的动作校准不属于该补丁。

重建步骤：

1. 从上述基线应用 `raw-imu-tap.patch`，复制 `LiveImuTap.kt` 和 `FixedImuPolicy.kt` 到核心源码对应包；复制对应测试。
2. 不应用旧 `supine-calibration.patch`，不复制 `SupinePose.java`；从旧构建源升级时反向移除该补丁和相关测试。
3. JDK 21 执行 `gradlew :slimevr-core:test --tests '*LiveImuTapTest' --tests '*FixedImuPolicyTest' --tests '*QuaternionTest' :slimevr-core:jar`。
4. 将 `third_party/slimevr/server/core/build/libs/slimevr-core.jar` 复制到 Unity `Assets/Plugins/Android/slimevr-core.jar`。禁止编辑 JAR 内部替换类。

接口 `LiveImuTap.setListener(Consumer<String>)` 注册只读旁路。每个更新传感器的原始测量与参考校准后旋转以 JSON 文本送给移动模块的有界队列；网络接收线程不执行磁盘写入或医院 HTTP 请求。

JSON 包含 `capturedAtNs/rotationAtNs/accelerationAtNs`（手机接收单调时钟，字符串纳秒）、`hardwareId/sensorId/bodyPosition/protocolVersion/status/needsReset`、`quaternionWxyz`、`referenceQuaternionWxyz` 和 `accelerationXyz`。协议 17 的 correction 包不当成姿态测量；缺少旋转或加速度、超过 150 ms 的测量不补零。手机不转换坐标。

`LiveImuPublisher` 每 50 ms 尝试发送一个 HTTPS 批次，仅启用已有证书绑定的 LAN 发现模式。批次附 version=1、streamId、deviceId、sessionId、itemIndex、stepIndex、actionId、side、state、sequence、sentAtNs、droppedFrames、frames。最多缓存 100 帧；发现服务器和建立 TLS 后才取最新数据，断线不重试旧批次。训练结束、进入问卷、退出登录停止；切换处方条目或左右阶段清空流。升级启动删除应用私有目录旧 `training-imu` 队列。

医生端执行 SlimeVR 固定坐标变换、协议 22 以前的加速度轴修正、WXYZ→XYZW、按 lw/rw/ls/rs/waist 排序、时间对齐及 60 Hz 重采样。HAND 映射沿用本项目的前臂传感器绑定约定；物理佩戴仍须符合模型要求。模型自身的 93.2769 Hz 重采样、特征窗口及动作校准留给模型运行时，不能以 `needsReset=false` 替代模型动作校准完成。
