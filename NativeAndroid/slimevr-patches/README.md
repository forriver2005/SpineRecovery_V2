# 原始 IMU 采集与卧姿校准运行时

原始数据旁路只读传感器已发送且已被现有 SlimeVR 协议接收的报文，不修改硬件或固件。同一运行时还保留固定传感器绑定及双卧姿校准：校准调整骨架使用的输出姿态，不改写原始采集数据。

源基线：既有 SpineFlowMobile 源码 `30c0b6f`（SlimeVR 上游来源仍见 `Assets/Plugins/Android/SlimeVR-Licenses/UPSTREAM.md`）。本机恢复的构建源位于 `D:/SpineFlow/tmp/sensor-rebind/legacy-source`。

该源码基线早于 Unity `cd55e5c` 的固定绑定功能；不能直接用其构建输出覆盖现有 JAR。本目录补丁还保留既有 `FixedImuPolicy`、Tracker 部位读写约束，以及 UDP 握手、处理和保活时的绑定校验。这部分根据原安装产物的方法字节码逐项恢复，并以 `FixedImuPolicyTest` 验证重新绑定、拒绝旧设备和禁止更改固定部位。

原 JAR SHA-256：`78f0b80f5e7858e54893e122e9a536b9a3a0b731211fc3df149f502b755d7c58`。
IMU 首版 JAR SHA-256：`5a23e472be9e946b676d16f20666ac642201b888070d0d42aa98084a09d2a715`。
合并卧姿校准后的 JAR SHA-256：`dec275ac5006ca3603159b6e29437a356c4e9ba3a5352254694b997d9e642ba6`。
本机恢复源码提交链为 `a7260a7` → `fe91db9`；可从后者直接构建，或按下述步骤从基线重建。

远端 `0144a31` 对原 JAR 的改动仅涉及两个方法：Tracker 的输出旋转接入 `SupinePose.apply`，Quaternion 增加 Java 工厂 `ofLab(float,float,float,float)`。本次在源码层保留这两个行为，并与原始 IMU 旁路合并，避免二进制冲突时任选一侧造成另一功能丢失。

重建步骤：

1. 在该基线的源码检出中使用 `git apply --ignore-space-change` 应用 `raw-imu-tap.patch`。
2. 将 `RawImuTap.kt` 放到 `third_party/slimevr/server/core/src/main/java/dev/slimevr/tracking/trackers/udp/`，`FixedImuPolicy.kt` 放到其上级 `trackers/`；两个测试文件按各自包名放到 `src/test/java/`。
3. 使用 `git apply --ignore-space-change` 应用 `supine-calibration.patch`。将 Unity 仓库的 `Assets/Plugins/Android/SupinePose.java` 原样复制到核心模块的 `src/main/java/com/metaspine/training/`，将 `SupineImuIntegrationTest.kt` 放到 `src/test/java/com/metaspine/training/`。
4. 以 JDK 21 运行 `gradlew :slimevr-core:test --tests '*RawImuTapTest' --tests '*FixedImuPolicyTest' --tests '*SupineImuIntegrationTest' --tests '*QuaternionTest' :slimevr-core:jar`。
5. 将 `third_party/slimevr/server/core/build/libs/slimevr-core.jar` 构建输出复制到 Unity `Assets/Plugins/Android/slimevr-core.jar`。禁止编辑 JAR 内部替换类。

`SupinePose.java` 在核心模块中用于编译和集成测试，JAR 任务明确排除它及其内部类；Android 构建仍由 Unity 的原 Java 文件提供此类，避免重复打包。重新构建时必须同步这份源码。新增测试验证未校准透传、校准作用于骨架输出、原始旋转不变、更换绑定部位后不沿用旧校准，以及 Java 工厂保留四元数分量与符号；连同原有回归共 42 项通过。

接口 `RawImuTap.setListener(Consumer<String>)` 注册只读旁路。每个有效传感器数据包以 JSON 文本送给移动模块的有界队列；网络接收线程不执行磁盘写入或医院 HTTP 请求。

JSON 包含接收时钟（不是硬件采样时钟）、设备硬件编号、协议版本、报文序号、传感器编号及绑定部位、协议解码得到的四元数 WXYZ/加速度 XYZ，以及该 UDP 原包的 Base64。紧凑协议可能在解码时归一化四元数，因此保留原包供精确复核。未出现的字段不填零、不从骨骼推算；只记录当前已绑定部位的真实 IMU。磁力计精度值不等同于三轴磁场。
