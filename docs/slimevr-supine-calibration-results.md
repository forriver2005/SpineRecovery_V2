# 5IMU 双卧姿校准实施记录

## 当前单帧采集版

卧姿 A/B 沿用原生 Full/Mount 的倒计时设置，结束时各读取一次当前姿态。已移除静止窗口、采样包数、包间隔、摆动幅度、最小和最大转角及转轴方向拦截。三条口播采用项目 AR 教练的 `zh-CN-XiaoxiaoNeural` 和相同默认语速、音调。构建与当前 JAR 指纹见[重建说明](../NativeAndroid/slimevr-patches/README.md)。

新 core 的 73 项 JVM 测试通过。测试覆盖倒计时内改变姿势、偏轴、175°、3°、腰部零转角均能完成校准。对照原生站姿的 3,300 个部位帧，规范姿势下最大角差为 0.000053°。腰部无相对转动时，两个读数不足以确定其独立航向。

本次 ARM64 开发包为 `Builds/MetaSpine-5IMU-Supine-Native.apk`，包名 `com.metaspine.mobile`，SHA-256 为 `193f50fdf9d57375ca2a941351b6d7ea9583dee3c1ed9fab20857d15fc583b14`。已核对签名、DEX 中的单帧校准实现、Unity 提示和三条语音的文件哈希。当前包尚未在手机上实测。

以下为首次交付的历史验收记录。文中的角度门槛、卧姿失败重试、手机实测和安装包指纹对应当时的 2 秒采样版。

## 适用范围

测试基线为 Unity `5IMU@481688bf`。两个正式入口使用同一个 Android 页面和同一套 SlimeVR core 校准，A 采集自然仰卧，B 采集由半蹲、前倾、双臂向前平举整体后转 90° 得到的姿势。训练垫提供参考朝向。两次采集之间要求每台设备的佩戴方向和航向偏差相对稳定。

core 在真实重力轴上分别纠正五台设备的航向，再在虚拟立姿坐标内调用原生 Full 和 FORWARD Mounting 求解。运行帧还原到物理坐标后进入滤波和 SolarXR。腕、小腿的 A→B 最低可测转角设为 15°，腰为 10°。这两个值是传感器可观测性的判定参数。B 不合格时可保留 A 重采，以前的整套校准继续有效。

## 原包站姿对照

以旧 JAR `78f0b80f5e7858e54893e122e9a536b9a3a0b731211fc3df149f502b755d7c58` 的实际输出为基准。旧包的 70 项用例和单独加载交付 JAR 的 72 项用例均通过。每路使用不同的三轴佩戴偏角，首次注入航向偏差依次为 +30°、−20°、+45°、−35°、+15°，累计漂移后再校准。两种垫朝向为 0° 和 67°。每组使用 165 帧独立动作，包含单侧抬臂、小腿屈伸、回位和三轴运动。

对每帧先将旧包站姿输出左乘同一垫变换，再与卧姿输出比较单位四元数的最短弧夹角。四种条件下每部位 660 帧，共 3,300 个部位帧。关闭时间滤波的无噪声 JVM 测试结果如下。

| 部位 | 最大误差 | 阈值 | 验收 |
|---|---:|---:|---|
| 左腕 | 0.00004893° | 1° | 通过 |
| 右腕 | 0.00006783° | 1° | 通过 |
| 左小腿 | 0.00005389° | 1° | 通过 |
| 右小腿 | 0.00006493° | 1° | 通过 |
| 腰部 | 0.00018481° | 1° | 通过 |

再次注入航向偏差后，回位误差一度为 22°、26°、18°、16°、16°，重校准后均小于 0.00005°。腰部 B 与 A 相同会报告腰部倾转不足，右腕只有 ping 会报告姿态数据不足。失败、只采 A 后取消、重试 B 和改绑失效均有运行记录。原生 standing 输出也单独和已知动作比较，最大差小于 0.000018°。

## P50 Pocket 的 SolarXR 实测

五个独立 MAC 通过 WLAN 向安装包内的 UDP 服务注入 60 Hz 数据。手机使用原有 prediction 滤波，参数 0.2。与 JVM 的无滤波连续轨迹另行计算，手机每种动作等待滤波稳定后比较 20 个实际数据帧。下表汇总单侧抬左腕、屈伸右小腿、三轴动作和回到 A 的四个窗口，每部位 80 个读数。期望值取自旧 JAR 相应动作的原生站姿输出，再旋转至训练垫坐标。

| 部位 | 校准前 A 的角差 | 动作后回到 A 的角差 | 最大 SolarXR 校正误差 | 阈值 | 验收 |
|---|---:|---:|---:|---:|---|
| 左腕 | 138.36° | 0.00009447° | 0.00009447° | 1° | 通过 |
| 右腕 | 122.03° | 0.00009028° | 0.00009028° | 1° | 通过 |
| 左小腿 | 75.80° | 0.00006567° | 0.00010399° | 1° | 通过 |
| 右小腿 | 102.86° | 0.00005547° | 0.00015535° | 1° | 通过 |
| 腰部 | 136.66° | 0.00004108° | 0.00024216° | 1° | 通过 |

读数取自被测 APK 发出的 `rotation`、`rotationReferenceAdjusted` 和 `linearAcceleration`。五路 raw 对注入旋转的最大误差为 0.00000725°。非零线加速度对按原来物理轴换算的期望值，最大向量误差为 0.000000417 m/s²，阈值为 0.01 m/s²。

初版验证页直接显示 SlimeVR 的完整骨架。手机上，仰卧时未跟踪肢段仍可能下垂，干扰患者判断。最终版默认用同一服务的五路校正旋转显示腰部、两腕和两小腿的方向，浅色连接线示意未测关节。手机已用静态仰卧、单独抬左臂和回位核对方向。页面可切回原生完整骨架。

## 正式处方流程

验收服务通过证书指纹校验下发三项处方，条目 1000 和 1001 都是臀桥，条目 1002 为右侧桥。测试走训练准备、教练、游戏、反馈和下一动作的正常页面。动作数据由外部电脑按五台传感器的 UDP 协议输入，手机端使用随 APK 打包的模型。

训练准备中点击「IMU 追踪器 → 去校准」。将 B 的腰部保持在 A 朝向，手机拒绝该次采样。摆正后只重采 B，预览并确认，返回准备页，显示五台已连接、已校准。点击「开始训练」才进入首项。

第一项结束时填写强度 3、疼痛 1，选择「卧姿校准并继续」，采完 A 后从 B 返回。问卷保留两处选中状态，此时持久化的处方位置未动，反馈数为 0。再次打开并完成 A/B 后，持久化状态从第一项游戏移到第二项教练，恰好新增条目 1000 的一份原答案。两个同名臀桥分别建立手机模型的准备会话 1 和 2。第二项准备期间又独立读取 75 个 SolarXR 部位快照，对录制起始姿态的最大角差为 0.000359°。

第二项填强度 4、疼痛 2，直接继续，游戏位置 3 进到下一教练位置 4，反馈从一份变为两份。第三项右侧桥重新建立模型准备会话 3，起始姿势为 `side_rest`。末项反馈页只显示「保存反馈」，填强度 5、疼痛 3 后返回历史。直接查询手机 SQLite，测试会话恰有一条正常完成记录，三个条目各保存一份对应答案，待反馈标志为 false，训练检查点已清除。

测试服务收到处方保存与资源就绪回执。结算后可见上传请求，未取得可按本次会话匹配的 V2 结果回执，因此反馈次数的依据为手机持久化记录。验收结束后已停止模拟设备、释放测试服务和 ADB 转发，并逐字节核对测试前的绑定、VR 配置和原有检查点已恢复。

## 等价性结论

在已测固定佩戴偏角、同轮 A/B 间相对稳定的独立竖轴漂移以及可测腰部倾转条件下，两种校准对五路参考旋转按 1° 阈值等价。手机结果覆盖真实 APK 服务、默认滤波的稳态读数和后续 5IMU 准备。现场未进行五台实体 IMU 的同次佩戴对照。床面支撑时腰部能否重复获得足够转角、佩戴滑移、真实训练间隔的漂移以及人体绝对角度精度仍待实测。

## 安装产物

| 产物 | 包名或用途 | SHA-256 |
|---|---|---|
| `Assets/Plugins/Android/slimevr-core.jar` | 两个 APK 共用 | `f07e1b9467f100e60aff3f80791640eb23be7934a23d5d6b5f7e4c152579cf7e` |
| `Builds/MetaSpine-5IMU-Supine.apk` | `com.metaspine.mobile`，工程默认配置 | `dccea63273a477ef101e7176e32f002700437064829e0b94ad2c6348e9a9ce84` |
| `Builds/MetaSpine-5IMU-Supine-Acceptance.apk` | `com.metaspine.acceptance`，P50 实测包 | `f33fbaea98625aa7c304c5149d713a483f7cbfcfac62db8406f970de08807bed` |

两份都是 ARM64 开发构建。测试时直接对已安装的 `base.apk` 计算 SHA-256。独立比较两个 APK，包含卧姿求解器和 Android 校准页面的 DEX、5IMU 模型归档均逐字节相同。两次 Unity 导出生成的 26 份 Assembly-CSharp C++ 源码也相同。两个包各自的 1,057 个 Unity 资源与相应导出目录的大小和 CRC32 一致。

## 源码和重建

core 的 SlimeVR 上游提交为 `c72a30aca54abf01f0336a9bc6bd1b2df215f851`，SolarXR 协议为 `00c38a6dc28070b30850a89c26b17928e56245d4`。构建源为 SpineFlowMobile 的 `30c0b6f18f936dae3068d09f9209d6412021f81f` 加产品固定绑定和本次补丁。原 Android 服务 AAR 的 SHA-256 为 `8065727604213b2a7471b8bd1da20f7b4e1d525dc9d74d200126d02445e627c3`。本次用到的锁定依赖和 core Gradle 命令见[重建说明](../NativeAndroid/slimevr-patches/README.md)。

Android 使用 Unity 2022.3.62f3c1 导出 Gradle，JDK 21 调用 `Tools/Build-Unity2022ExternalApk.ps1`。五路模拟发送器独立运行在电脑上，手机通过原生 SlimeVR UDP 6969 接收数据。协议 17 发送姿态，协议 4 发送线加速度。观察者通过 ADB 转发至手机本机 WebSocket 21110。可复核的对照数据中保留了实际 raw、adjusted 与加速度。

在 Unity 工程根目录的 PowerShell 中，可用下列命令重建常规包。首次检出须已经取得 Git LFS 的模型和 Unity 资源。

```powershell
$env:SPINE_GRADLE_EXPORT = '1'
$env:SPINE_ACCEPTANCE_BUILD = '0'
$env:SPINE_APK_OUTPUT = Join-Path $PWD.Path '.codex/supine-patient/gradle'
$exportLog = Join-Path $PWD.Path '.codex/supine-patient/export.log'
New-Item -ItemType Directory -Force (Split-Path $exportLog) | Out-Null
& 'D:/Software/Unity/Hub/Editor/2022.3.62f3c1/Editor/Unity.exe' -batchmode -nographics -quit -projectPath $PWD.Path -buildTarget Android -executeMethod SpineRecovery.Editor.BuildAndroidApk.PerformBuild -logFile $exportLog | Out-Null
if ($LASTEXITCODE) { throw "Unity export failed ($LASTEXITCODE)" }
& ./Tools/Build-Unity2022ExternalApk.ps1 -GradleProject $env:SPINE_APK_OUTPUT -OutputApk (Join-Path $PWD.Path 'Builds/MetaSpine-5IMU-Supine.apk') -JavaHome 'D:/Software/Android/Android Studio/jbr'
```

手机验收选择 `SPINE_ACCEPTANCE_BUILD=1`，并给该包配置本地测试处方服务的公开证书指纹（Gradle 属性 `spineflowLocalCertificateSha256`）。两个包均使用正常训练页面、同一 core JAR 和同一手机模型。验收机在单独包名 `com.metaspine.acceptance` 中保存测试处方。复跑 Unity 处方场景可使用批处理入口 `PostActionFeedbackVerification.RunSupine`。该入口自行退出，无需 `-quit`。
