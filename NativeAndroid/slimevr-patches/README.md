# 实时 IMU 与卧姿校准运行时

2026-12-05：实时通道替代按动作归档上传。`LiveImuTap` 在 UDP 报文处理及 `dataTick` 后读取 `tracker.getRotation()`，与 SolarXR 的 `rotationReferenceAdjusted` 使用同一输出，保留既有双卧姿校准。原始四元数和加速度仅作为实时转换输入，不再保存 UDP 原包或 JSONL 归档，不修改硬件或固件。

源基线：既有 SpineFlowMobile 源码 `30c0b6f`（SlimeVR 上游来源仍见 `Assets/Plugins/Android/SlimeVR-Licenses/UPSTREAM.md`）。本机恢复的构建源位于 `D:/SpineFlow/tmp/sensor-rebind/legacy-source`。

该源码基线早于 Unity `cd55e5c` 的固定绑定功能；不能直接用其构建输出覆盖现有 JAR。本目录补丁还保留既有 `FixedImuPolicy`、Tracker 部位读写约束，以及 UDP 握手、处理和保活时的绑定校验。这部分根据原安装产物的方法字节码逐项恢复，并以 `FixedImuPolicyTest` 验证重新绑定、拒绝旧设备和禁止更改固定部位。

原 JAR SHA-256：`78f0b80f5e7858e54893e122e9a536b9a3a0b731211fc3df149f502b755d7c58`。
IMU 首版 JAR SHA-256：`5a23e472be9e946b676d16f20666ac642201b888070d0d42aa98084a09d2a715`。
合并卧姿校准后的 JAR SHA-256：`dec275ac5006ca3603159b6e29437a356c4e9ba3a5352254694b997d9e642ba6`。
实时通道版 JAR SHA-256：`dc39a887c7729d4aea45deb96fc24e9809b739f89aa291af1b2bb133ad9c2cf5`。新增只读 `SupinePose.isCalibrated` 状态查询，避免有效双卧姿校准被旧 `needReset` 标记误判；不改变原来的校准计算。
本机恢复源码提交链为 `a7260a7` → `fe91db9`；可从后者直接构建，或按下述步骤从基线重建。

远端 `0144a31` 对原 JAR 的改动仅涉及两个方法：Tracker 的输出旋转接入 `SupinePose.apply`，Quaternion 增加 Java 工厂 `ofLab(float,float,float,float)`。本次在源码层保留这两个行为，并与原始 IMU 旁路合并，避免二进制冲突时任选一侧造成另一功能丢失。

重建步骤：

1. 在该基线的源码检出中使用 `git apply --ignore-space-change` 应用 `raw-imu-tap.patch`。
2. 将 `LiveImuTap.kt` 放到 `third_party/slimevr/server/core/src/main/java/dev/slimevr/tracking/trackers/udp/`，`FixedImuPolicy.kt` 放到其上级 `trackers/`；对应测试文件按各自包名放到 `src/test/java/`。从旧补丁源码升级时移除 `RawImuTap.kt` 及旧测试，并将钩子替换为报文处理之后调用 `LiveImuTap.record(packets, connection)`。
3. 使用 `git apply --ignore-space-change` 应用 `supine-calibration.patch`。将 Unity 仓库的 `Assets/Plugins/Android/SupinePose.java` 原样复制到核心模块的 `src/main/java/com/metaspine/training/`，将 `SupineImuIntegrationTest.kt` 放到 `src/test/java/com/metaspine/training/`。
4. 以 JDK 21 运行 `gradlew :slimevr-core:test --tests '*LiveImuTapTest' --tests '*FixedImuPolicyTest' --tests '*SupineImuIntegrationTest' --tests '*QuaternionTest' :slimevr-core:jar`。
5. 将 `third_party/slimevr/server/core/build/libs/slimevr-core.jar` 构建输出复制到 Unity `Assets/Plugins/Android/slimevr-core.jar`。禁止编辑 JAR 内部替换类。

`SupinePose.java` 在核心模块中用于编译和集成测试，JAR 任务明确排除它及其内部类；Android 构建仍由 Unity 的原 Java 文件提供此类，避免重复打包。重新构建时必须同步这份源码。新增测试验证未校准透传、校准作用于骨架输出、原始旋转不变、更换绑定部位后不沿用旧校准，以及 Java 工厂保留四元数分量与符号；连同原有回归共 42 项通过。

接口 `LiveImuTap.setListener(Consumer<String>)` 注册只读旁路。每个更新传感器的原始测量与参考校准后旋转以 JSON 文本送给移动模块的有界队列；网络接收线程不执行磁盘写入或医院 HTTP 请求。

JSON 包含 `capturedAtNs/rotationAtNs/accelerationAtNs`（手机接收单调时钟，字符串纳秒）、`hardwareId/sensorId/bodyPosition/protocolVersion/status/needsReset`、`quaternionWxyz`、`referenceQuaternionWxyz` 和 `accelerationXyz`。协议 17 的 correction 包不当成姿态测量；缺少旋转或加速度、超过 150 ms 的测量不补零。手机不转换坐标。

`LiveImuPublisher` 每 50 ms 尝试发送一个 HTTPS 批次，仅启用已有证书绑定的 LAN 发现模式。批次附 version=1、streamId、deviceId、sessionId、itemIndex、stepIndex、actionId、side、state、sequence、sentAtNs、droppedFrames、frames。最多缓存 100 帧；发现服务器和建立 TLS 后才取最新数据，断线不重试旧批次。训练结束、进入问卷、退出登录停止；切换处方条目或左右阶段清空流。升级启动删除应用私有目录旧 `training-imu` 队列。

医生端执行 SlimeVR 固定坐标变换、协议 22 以前的加速度轴修正、WXYZ→XYZW、按 lw/rw/ls/rs/waist 排序、时间对齐及 60 Hz 重采样。HAND 映射沿用本项目的前臂传感器绑定约定；物理佩戴仍须符合模型要求。模型自身的 93.2769 Hz 重采样、特征窗口及动作校准留给模型运行时，不能以 `needsReset=false` 替代模型动作校准完成。
