# 原始 IMU 接收旁路

范围：只读传感器已发送且已被现有 SlimeVR 协议接收的报文；不调整硬件、固件、坐标、校准、滤波或骨架算法。

源基线：既有 SpineFlowMobile 源码 `30c0b6f`（SlimeVR 上游来源仍见 `Assets/Plugins/Android/SlimeVR-Licenses/UPSTREAM.md`）。本机恢复的构建源位于 `D:/SpineFlow/tmp/sensor-rebind/legacy-source`。

该源码基线早于 Unity `cd55e5c` 的固定绑定功能；不能直接用其构建输出覆盖现有 JAR。本目录补丁还保留既有 `FixedImuPolicy`、Tracker 部位读写约束，以及 UDP 握手、处理和保活时的绑定校验。这部分根据原安装产物的方法字节码逐项恢复，并以 `FixedImuPolicyTest` 验证重新绑定、拒绝旧设备和禁止更改固定部位。

原 JAR SHA-256：`78f0b80f5e7858e54893e122e9a536b9a3a0b731211fc3df149f502b755d7c58`。
本次构建 JAR SHA-256：`5a23e472be9e946b676d16f20666ac642201b888070d0d42aa98084a09d2a715`。
本机恢复源码已提交为 `a7260a7`；可从该提交直接构建，或按下述步骤从基线重建。

重建步骤：

1. 在该基线的源码检出中应用 `raw-imu-tap.patch`。
2. 将 `RawImuTap.kt` 放到 `third_party/slimevr/server/core/src/main/java/dev/slimevr/tracking/trackers/udp/`，`FixedImuPolicy.kt` 放到其上级 `trackers/`；两个测试文件按各自包名放到 `src/test/java/`。
3. 以 JDK 21 运行 `gradlew :slimevr-core:test --tests '*RawImuTapTest' --tests '*FixedImuPolicyTest' :slimevr-core:jar`。
4. 将 `server/core/build/libs/slimevr-core.jar` 构建输出复制到 Unity `Assets/Plugins/Android/slimevr-core.jar`。禁止编辑 JAR 内部替换类。

接口 `RawImuTap.setListener(Consumer<String>)` 注册只读旁路。每个有效传感器数据包以 JSON 文本送给移动模块的有界队列；网络接收线程不执行磁盘写入或医院 HTTP 请求。

JSON 包含接收时钟（不是硬件采样时钟）、设备硬件编号、协议版本、报文序号、传感器编号及绑定部位、协议解码得到的四元数 WXYZ/加速度 XYZ，以及该 UDP 原包的 Base64。紧凑协议可能在解码时归一化四元数，因此保留原包供精确复核。未出现的字段不填零、不从骨骼推算；只记录当前已绑定部位的真实 IMU。磁力计精度值不等同于三轴磁场。
