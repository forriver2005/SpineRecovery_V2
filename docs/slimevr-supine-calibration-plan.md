# SlimeVR 双卧姿校准实施与验收方案

> 此文档记录初版设计。现行流程为自然仰卧、平躺屈膝举臂、向自己的右侧整体翻身。四肢使用第一、二步，腰部使用第一、三步，均沿用原生 Full/Mount。下文关于抬起躯干和额外姿势门槛的设计已停用。实现见[当前校准说明](../NativeAndroid/slimevr-patches/README.md)。

面向下一次开发对话。方案基于 2026-12-09 的 SpineRecovery_V2 `5IMU@481688bf`、随包 Android 插件和 SpineFlowMobile 的 SlimeVR 源码。交付目标是让佩戴五台 IMU 的用户在**正式训练前和处方动作之间**都能打开同一个双卧姿校准页面。两个入口共用原生 **Full Reset + Mounting Reset**，成功后新的参考立即作用于 SlimeVR 和 SolarXR。训练前回准备页，动作间按原处方继续到下一项。

## 一、确定用户要做的两个姿势

随包快速校准页的第二步原文是“双腿弯曲下蹲，上身向前倾斜，双臂向前伸直”。选择 SlimeVR 的 `ArmsResetModes.FORWARD(1)`。源码默认值为 `BACK(0)`，所以实现和站姿对照测试都要显式指定 FORWARD。这个选择仅作用于本次两步校准。五个角色为 `LEFT_HAND / RIGHT_HAND / LEFT_LOWER_LEG / RIGHT_LOWER_LEG / WAIST`，腕部传感器按项目约定佩戴于靠近腕部的前臂。SlimeVR 的左右手均属于对应的 arm。

| 步骤 | 原立姿模板 | 整个人向后放平 90° 后的模板 | 实际采集 |
| --- | --- | --- | --- |
| A，Full | 身体直立、手臂自然下垂 | 仰卧，面朝天花板，双腿伸直平行，手臂沿身体两侧，腕部自然 | 五台传感器在同一个静止窗口内的原始姿态 |
| B，Mounting | 半蹲、上身前倾、两臂向正前方平举 | 保留半蹲的屈髋屈膝关系，双臂伸直指向天花板。原先上身相对竖直的前倾，变成躯干相对床面的倾角。小腿、腰部也要达到侧视图所示方向 | 五个部位从 A 到 B 的有向转动，尤其是腰部 IMU 自己的转动 |

制作引导图时，以现有 AAR 的 `assets/web-gui/images/metaspine-mounting-reset-pose.jpg` 为姿势参考，先画准站姿的侧视骨架，再对所有关节坐标做同一个刚体旋转。可调整整个人物在画面中的平移。用这两幅图和相符的语音引导患者。B 的判断依据是佩戴部位的方向变化。单纯把脚踩在床上、屈膝举手，同时让腰和 A 一样平贴，会使腰部安装方向缺少一个可测条件。五路传感器也无法直接判断脚掌接触或精确的髋、膝关节角。面向患者的 B 姿和支撑方式应结合实际佩戴演示确认。

## 二、从正确的源码和运行包开始

| 对象 | 已核对的基线 | 实施用途 |
| --- | --- | --- |
| Unity 项目 | `D:/Code/SpineRecovery_V2`，`5IMU@481688bf` | 集成患者快速入口及正式运行的 core |
| SlimeVR Android 构建源 | `D:/Code/SpineFlowMobile`，从 `30c0b6f18f936dae3068d09f9209d6412021f81f` 取隔离工作树 | 从工程根运行 Gradle。此提交需要补回产品的固定绑定功能 |
| 上游来源 | SlimeVR `c72a30aca54abf01f0336a9bc6bd1b2df215f851`，SolarXR `00c38a6dc28070b30850a89c26b17928e56245d4` | 版本出处见 `Assets/Plugins/Android/SlimeVR-Licenses/UPSTREAM.md` |
| 当前 core | `Assets/Plugins/Android/slimevr-core.jar`，SHA-256 `78f0b80f5e7858e54893e122e9a536b9a3a0b731211fc3df149f502b755d7c58` | 对应 Unity 的固定绑定改动 `cd55e5cb` |
| 当前 Android 页面和服务 | `Assets/Plugins/Android/slimevr-android-runtime.aar`，SHA-256 `8065727604213b2a7471b8bd1da20f7b4e1d525dc9d74d200126d02445e627c3` | 内含患者专用 Web GUI、设备页和前台服务 |

在 Unity 仓库用 `git show c1ecdd36:NativeAndroid/slimevr-patches/README.md` 查产品补丁来源。按同目录的 `FixedImuPolicy.kt`、`FixedImuPolicyTest.kt` 以及 `raw-imu-tap.patch` 中的固定绑定修改恢复基线：Tracker 部位读写、UDP 握手、已连接设备的收包和保活检查。跳过专用于实时上传的 `LiveImuTap.record` 及其解析顺序改动。用当前 JAR 的类清单及相关方法的 `javap -p -c` 对照恢复结果。若实施时目标分支或 JAR 指纹已变化，按实际分支重查这些定制。SpineFlowMobile 当前 `main@35db93f` 带有另一套 `exerciseOrientation` 实验，旧文档中的临时检出路径在本机已不存在。

把最终**可重建**的源码改动随交付保存。建议在 Unity 仓库的 `NativeAndroid/slimevr-patches/` 放从上述固定基线可应用的补丁、必要新增源码及短构建说明，注明源码提交、实际 Gradle 命令和新 JAR 哈希。这样新检出也能生成同功能 core。

## 三、SlimeVR 运行链及改点

以下 Kotlin 文件位于 `third_party/slimevr/server/core/src/main/java/dev/slimevr/`。实现时按方法名定位，避免混用不同 checkout 的行号。

| 环节 | 源码位置 | 负责的事及修改位置 |
| --- | --- | --- |
| 传感器输入 | `tracking/trackers/udp/TrackersUDPServer.kt` → `tracking/trackers/Tracker.kt` | UDP 旋转经过协议的 `AXES_OFFSET`，写入 `setRotation`。从此处之后的 `getRawRotation()` 采样。以实际姿态包更新的序号或单调时间区分新帧。Ping 也能触发 `dataTick()`，在线状态和 UI 轮询次数均不足以证明有新姿态 |
| 重置调度 | `protocol/rpc/reset/RPCResetHandler.kt` → `VRServer` → `tracking/processor/HumanPoseManager.kt` → `tracking/processor/skeleton/HumanSkeleton.kt` | 原生 RPC 只有重置类型、延时、部位。新增供同进程 Android 调用的卧姿会话 API，通过 `server.queueTask` 进入 VR 线程。保留原生 Full 先于 Mounting 的顺序，按实际成功更新状态与完成标志 |
| 每台 IMU 的求解 | `tracking/trackers/TrackerResetsHandler.kt` 的 `resetFull`、`resetMounting`、`fixYaw`、`adjustToReference` | Full 求 `gyroFix / attachmentFix / yawFix` 等。Mounting 把部位的上轴旋转，再以 `atan2(x,z)` 和部位规则求 `mountRotFix`。**复用这些公式和 FORWARD 分支**，让其读指定的采样姿态及参考方向 |
| 输出 | `Tracker.getAdjustedRotation / dataTick / getRotationNoResetSmooth / getRotation` → `HumanSkeleton.updatePose`、`protocol/datafeed/DataFeedBuilder.kt` | 校准后的物理世界旋转进入原有滤波，再供骨架和 SolarXR `rotationReferenceAdjusted` 使用。原始 `rotation` 可用于和输入逐帧比对。`linearAcceleration` 走现有 `getAcceleration()` 路径，可重置设备上已有世界轴变换 |
| 患者入口 | Unity 的 `Assets/Scripts/App/UI/AppShellUi.cs`、`Assets/Scripts/App/EmbeddedSlimeVrBridge.cs` | 当前由 `OpenEmbeddedSlimeVrQuickCalibration` 打开 AAR 的 `EmbeddedSlimeVrActivity` 与 `/quick-calibration`。目前仅打开页面就会点亮“我已完成”，要改为消费本次核心会话返回的成功结果 |

历史提交 `0144a316` 的 `SupineCalibrationActivity.java` 可借鉴连接检查、倒计时和双姿势采样。其 `SupinePose.apply` 对有拟合结果的 tracker 丢弃已处理的旋转，用原始值重新算输出；腰部无转动时回退到预设安装方向。新的实现应落在上述原生求解链中。仓库里的 `BetweenActionCalibration.java` 读取站姿胸部和大腿倾角，和本次患者快速校准入口无调用关系。

## 四、统一坐标及逐路航向求解

采用 SlimeVR/KtMath 的主动旋转四元数，乘积从右向左作用在向量上。所有样本均为传感器局部到世界的旋转。标定时用同一套训练空间，并把头脚方向约定为训练垫的纵向。当前五路均为肢体 IMU，没有独立房间朝向参考，因此输出方位以训练垫为准。

1. 以立姿正前方为 `−Z`、上为 `+Y`。令 `S = H · Rx(+90°)` 为规范立姿到卧姿世界的变换。`H` 是整张垫子绕真实竖直轴的朝向。在无外部参考的患者入口取训练坐标的 `H = I`。有参考的台架测试可给定其他 `H`。用向量断言定正负号：立姿正前方转到天花板，头顶方向转到沿垫子朝头端。局部佩戴坐标不随定义改变。
2. 每台设备得到两次稳定旋转均值 `qA, qB`。同一窗口把四元数和首样本作点积，负值翻号，再求和归一化。计算 `Δ = qB · qA⁻¹`，取最短弧的**有向**单位轴 `a`。固定在传感器局部的安装偏角在这一相对旋转中抵消。
3. 从所选站姿模板取得同部位 A→B 的有向活动轴，再用 `S` 转到卧姿世界得到 `b`。腕部和小腿的符号取决于实际旋转方向，腰部按所选模板的前倾方向。定义 `y=(0,1,0)`，把 `a,b` 各自投影到垂直于 `y` 的平面并归一化得 `aₕ,bₕ`。求 `ψ = atan2(y·(aₕ×bₕ), aₕ·bₕ)`，令 `Dᵢ = Ry(ψ)`。它把实测活动轴对齐到训练垫对应的活动轴。这里保留正负号，使用绝对点积会引入 180° 歧义。
4. 先在**真实重力轴**上对齐每路航向，再转换输入，`qV = S⁻¹ · Dᵢ · qRaw`。在虚拟立姿空间内用 A 的 `qV` 运行原生 Full 求解，再用 B 的 `qV` 运行原生 Mounting 求解。五 IMU 无头显，虚拟正前方使用 `IDENTITY`。已经对准 A 的第一帧只说明参考姿态拟合成功，等价性由另外的动态帧验证。
5. 在运行帧使用同一 `S, Dᵢ` 和已解出的原生参数。在滤波前把参考校准输出还原到卧姿世界，即 `qOut = S · nativeAdjusted(S⁻¹ · Dᵢ · qRaw)`。`nativeAdjusted` 在这里代表原生重置的几何修正。真实世界的 Stay Aligned、漂移补偿及 yaw 平滑分别在其原有物理轴上处理一次；避免先在虚拟 Y 轴算一次、回到物理世界后再算一次。保留 `rotationIdentityAdjusted` 的零参考语义，分别检查它和 `rotationReferenceAdjusted`。保留 UDP 输入、加速度语义及地面/重力所在的真实世界。用 core 解决输入输出差异即可，Unity 角色无需再乘 90°。

腰部是本方案的可观测性限制。若 B 中腰部保持 A 的朝向，两个样本不能同时区分未知佩戴角和未知航向。默认行为是指出“腰部传感器未产生足够倾转”，允许重新摆 B，上一套完整结果仍可用。抬头、弯膝或手腕已经到位都不能替腰部提供这项信息。同样，仅凭两个静态样本也不能区分所有“肢段摆反”和“初始航向恰差 180°”的情形，因此要保留有方向的图示、成功后的实时动作预览，并如实报告测量能力。

## 五、实施顺序

1. **建立对照。** 建隔离的 core 检出，恢复产品固定绑定，先运行现有 `MountingResetTests`、`SkeletonResetTests` 和固定绑定用例。保留一个使用原生站姿 Full/Mount 的测试入口，供第六节直接调用。站姿代码路径的默认参数和行为保持兼容。
2. **采集和求解。** 在 core 增加一个短生命周期卧姿会话。开始时记录五个角色和硬件标识，A、B 各取一段新鲜的静止旋转。取样建议初值为连续 2 秒、各路至少 10 个不同旋转包、同路相邻包不超过 250 ms、窗口相对首帧偏差不超过 6°。B 相对 A 的建议初始可测转角为腕和小腿至少 15°、腰部至少 10°，避开接近 180° 的解。将转轴明显偏离水平或水平投影接近零的情况报告到具体部位。以上是实现初值，需结合实录噪声和摆位调整，不作为患者训练幅度要求。
3. **提交原生重置。** 从 `TrackerResetsHandler` 中提取接收显式样本的计算步骤。原来的入口传当前 raw，卧姿入口传两个历史均值。覆盖内部再次读取 raw 的辅助函数，包括 identity 调整、yaw 和漂移历史处理。先在临时状态算好全部五路，再在 VR 线程的一次任务内安装成功结果。A 结束只记录样本。取消、断线、改绑或 B 失败时，丢弃本次候选，不留下半套 Full、更改过的配置或提前亮起的 checklist。成功时按原生语义处理 `needReset`、mounting 完成状态、滤波缓冲、骨架/输出对齐及缓存。滤波以提交时的当前物理姿态重新初始化。
4. **定义有效期。** `S, Dᵢ` 和对应的校准参数属于同一会话与同一批设备。主动重做成功时整套替换；再次开始但取消时保留原有效结果。设备替换、角色更改或 SlimeVR 服务重启使关联结果失效。普通站姿 Full 接管时清掉卧姿状态并走原生流程。处理普通 Yaw、Mounting 和 Clear Mounting 时显式处理当前参考系及失效范围；切回标准安装校准需要匹配的标准 Full。历史 `saveMountingReset` 在站姿模式仍按原设置。卧姿模式避免单独把虚拟参考系下的 `mountRotFix` 存成立姿安装偏角，重启后也不能沿用上次会话的完成标志。
5. **接入正常患者入口。** 在 Unity 的 Android 插件中增加专用卧姿 Activity，在 `TrackerBindings.androidlib/AndroidManifest.xml` 注册。只将患者“快速校准”入口指向它。沿用随包服务的启动、固定绑定及设备连接能力，在 Activity 内调用同进程 core API，显示 A/B 图示、倒计时、具体失败部位和重试。原快速页还提供身高应用、动作验证和骨架预览，保留这几个能力，并把验证页上的“重新校准”接回卧姿 A。如果复用旧 verify 页，要处理它硬编码返回旧站姿 calibration 的按钮。当前五点方案没有足部 IMU，直接按这五个部位完成。管理员的设备发现、重绑和完整 SlimeVR 界面继续走现有 AAR。以本轮尝试 ID 和实际完成结果驱动 Unity 确认按钮，覆盖返回键、失败和上一次成功后再次取消。历史音频只有口令与新模板相符时才复用。

**Android 与 core 的接口约定。** 可以沿用项目已有的调用命名；需要提供四个操作：开始并返回本次 ID、为该 ID 触发 A 或 B 的静止采集、读取状态、取消。状态按“等待 A → 采 A → 等待 B → 采 B → 已应用”推进。快照至少返回尝试 ID、阶段、失败部位与原因。采 A 移动则重采 A；采 B 移动或活动幅度不足可以保留 A 并重采 B；采样期间硬件或角色变化须重新从 A 开始。成功返回前应能从同一个服务读取五路已应用的结果。Unity 的“我已完成”消费的是刚返回这一轮的成功，服务中的上一套有效校准和 UI 上这一轮是否成功需分别保存。

### 训练前和处方动作之间怎样调用

| 使用时机 | 患者看到什么 | 完成、取消和返回 |
| --- | --- | --- |
| 正式训练前 | “训练准备 → IMU 追踪器 → 去校准”打开双卧姿引导。按 A、B 各做一次，预览本人动作 | 确认成功回到训练准备，患者点“开始训练”进入现有流程。从首页设备入口打开则回首页。准备页仍允许患者按原流程开始训练 |
| 两个处方动作之间 | 当前处方项完成后，照常填写疼痛和运动强度。仅在还能继续到下一处方项时，在原“保存并继续下一动作”旁增加“卧姿校准并继续” | 直接继续沿用当前传感器参考。选校准则打开同一套 A/B 引导，完成并确认后自动进入下一动作；中止时返回本动作反馈页，已选答案仍在，可重试或直接继续 |

1. **训练准备。** 复用 `AppShellUi.OpenTrackingCalibrationFromPreparation`、`ConfirmTrackingCalibration` 和 `trackingReturnRoute`。准备页当前以 `trackingCalibratedAt` 显示“已校准”；将“本次有效”的显示依据改为当前服务与五台绑定设备对应的有效校准，时间戳用于展示上次成功时间。服务重启或更换追踪器后刷新状态。原生 Activity 的打开事件、失焦和重新获得焦点都不能单独触发成功。
2. **处方换项。** 在 `Assets/Scripts/App/UI/QuestionnaireScreens.cs` 的 `PostActionScreen` 复用现有两项答案校验。依据 `TrainingSessionService.CanContinueAfterFeedback` 显示次按钮，直接继续仍调用 `AppShellUi.HandlePostActionSubmitted`。选校准时保留当前问卷和答案，带上训练会话 ID、当前处方项和本次校准 ID 打开同一 Activity。此时尚未调用 `SubmitFeedback`，处方位置仍在当前项。
3. **只推进一次。** 用户在预览页确认成功返回后，核对待处理 ID、当前会话与条目，重新确认可以继续，消费回调，再把原答案交给同一个 `HandlePostActionSubmitted`。现有 `SubmitFeedback → RecordFeedback → AdvanceStep` 一次完成保存、换项和加载。失败或返回时恢复原问卷界面；避免调用会把选项重置为未回答的 `PostActionScreen.Show`。双击和重复焦点回调只消费一次，进程重启沿用原训练中断及反馈恢复语义。处方入口直接返回问卷或下一动作，区别于训练前返回首页/准备页的导航。
4. **校准发生在计分区间之外。** 一项内教练转游戏、同项左右侧、重复次数和组间休息照现有逻辑推进。最后一项和已终止训练按原方式收尾。新 SlimeVR 参考在下一个动作自己的 5IMU 模型起始姿势校准之前生效。`FiveImuVmcSession.OnSceneLoaded` 通过训练会话、动作和处方项编号区分校准作用域；即便连续两项动作同名，下一项也要按其自己的准备流程建立模型基准。同一动作从教练进入游戏继续沿用本动作有效的模型基准。

例：处方为“死虫 → 臀桥”。患者在训练准备做一次双卧姿校准，进入死虫教练、游戏。死虫结束时填写反馈，可以直接进入臀桥，也可以选“卧姿校准并继续”，在垫上重新完成 A/B 后进入臀桥准备。臀桥按自身起始姿势完成模型校准，再开始训练。

## 六、怎样证明做对了

主判据是**未参与校准的动态姿态与原版站姿输出等价**。一组 JVM 参数化测试加一次手机端贯通即可覆盖主要实现风险。把模拟、手机运行和实体佩戴的结论分别记录。

| 检查 | 方法 | 可复核结果 |
| --- | --- | --- |
| 原生站姿与卧姿逐帧对照 | 创建两组相同角色、配置和局部佩戴偏角 `Mᵢ` 的真实 SlimeVR Tracker。构造独立的标准动作轨迹 `Tᵢ(t)`。原生组输入 `Tᵢ(t)·Mᵢ`，执行原生 FORWARD Full/Mount。卧姿组输入 `Ry(δᵢ)·S·Tᵢ(t)·Mᵢ`，只把模拟测量交给待测实现。`δᵢ` 仅测试夹具知晓。A 为直立标准，B 可用 KtMath 绕 X 的手腕 +90°、两小腿 −33°/−41°、腰 −21° 作为数值例，先验证站姿原生解和解剖活动方向。再输入未参与求解的三轴旋转、单侧抬臂、屈伸及返回 A | 对每台 tracker 比较 `actualLie` 与 `S·actualStanding`，单位四元数误差为 `2 acos(clamp(abs(dot),0,1))`，换算成度。无噪、关闭滤波的逐样本最大误差建议 ≤1°。同时检查两组的原生参考输出并与夹具的已知方向对照，避免两组走进同一个错误实现 |
| 对应真实漂移、换向和失败 | 在同一组测试里换垫朝向，例如 0° 和 67°；给五路注入不同的真实世界 yaw，例如 +30°、−20°、+45°、−35°、+15°，并交替四元数正负号。加一个重新校准用例，模拟积累航向后重新采 A/B。再令腰部 A/B 相同或一只腕在 B 中断流 | 报告校准前后角差和每路动态最大误差。重校准回到上述误差范围。失败能指出设备或姿势，原结果及原生完成状态与尝试前一致。注入公式中 `Ry(δᵢ)` 必须位于 `S` 的左侧 |
| 手机 APK 和产品数据链 | 在正式快速入口走 A/B、确认、返回和重试。可用五路 UDP 旋转序列自动驱动同一个随包 SlimeVR 服务，按协议逆换轴生成线上的测试数据。打开正常滤波，从 loopback SolarXR 读取五路 raw 与 `rotationReferenceAdjusted`，做一次稳态、一次单侧动作并回到 A | 原始旋转与注入的协议换轴后数据吻合，raw 和线加速度未额外转 90°，校正旋转稳定后与 JVM 预期一致。进入骨架验证页时是仰卧，抬一只手时对应侧动，B 成功才可确认，重试回到卧姿。V7 输入为 `rotationReferenceAdjusted + linearAcceleration`，可直接取帧核对，无需修改模型 |
| 实体五 IMU 验收 | 同一次佩戴，记录 A、B 和单侧抬臂/小腿回位时五路 raw/adjusted、每路 A→B 转角和时间戳。训练一段时间后再做同样的 A/B 和回位，对比同一摆位相对初始基准的偏差。腰部 B 转动不足时实际重试一次 | 保存原始采样、校准前后角差、左右方向和一段骨架预览。记录真实间隔、腰部有效转角及能否重复完成。没有实体 IMU 或独立姿态参考时，明确记录实物或绝对精度待验证；模拟漂移给出的是已知注入量下的结果 |

**用一条两项处方验收返回和推进。** 从训练准备打开校准，成功回原页，点开始后才进入首项。完成首项后选择“卧姿校准并继续”，中途退出一次，确认答案保留、项编号未动；再完成一次，确认只记一份反馈、只进一次下一项，并能在下一项的模型准备阶段收到新参考下的姿态。再覆盖一次“保存并继续下一动作”直通和末项收尾。可复用 `Assets/Scripts/Editor/PostActionFeedbackVerification.cs` 的两项处方夹具，手机继续用上面的正式入口验收。

手机模拟可参考 SpineFlowMobile 的 `app/src/androidTest/java/com/metaspine/mobile/EmbeddedSlimeVrRuntimeInstrumentedTest.kt` 中的 `fiveImuSimulationProducesSameDeviceSkeleton`。移用其五台设备接入思路时，将流量发往**待测 Unity APK 内**的 SlimeVR 服务（默认 UDP 6969），从该服务的 SolarXR 21110 获取数据。把注入另一测试应用、模型重放文件或 Unity VMC 骨骼的结果计入各自测试层。

方案阶段另用双精度四元数核对了第四节的坐标公式。在 3 种垫朝向、5 路独立 yaw 和三轴佩戴偏角下，从仿真卧姿重建的虚拟立姿输入最大角差约 `3.4×10⁻¹⁴°`。这一数值只验证乘法顺序及有向轴公式。上表中的原生 Kotlin 结果、手机结果和实体数据均须在实施阶段取得。

## 七、本机构建、产物及交付

在核对过的 **core 隔离工作树根目录**运行以下 PowerShell。新增核心测试类统一以 `SupineCalibration` 开头，使过滤参数能实际选中用例。保留 Gradle 输出中执行的用例数。核心测试与 JAR 打包用 JDK 21。

```powershell
$env:JAVA_HOME = 'D:\Software\Android\Android Studio\jbr'
$env:Path = "$env:JAVA_HOME\bin;$env:Path"
.\gradlew.bat :slimevr-core:test --tests '*MountingResetTests' --tests '*SkeletonResetTests' --tests '*FixedImuPolicyTest' --tests '*SupineCalibration*' :slimevr-core:jar
if ($LASTEXITCODE -ne 0) { throw 'SlimeVR 核心构建或测试失败' }
$unityRepo = 'D:\Code\SpineRecovery_V2'
$newCore = '.\third_party\slimevr\server\core\build\libs\slimevr-core.jar'
Copy-Item -LiteralPath $newCore -Destination "$unityRepo\Assets\Plugins\Android\slimevr-core.jar"
Get-FileHash $newCore, "$unityRepo\Assets\Plugins\Android\slimevr-core.jar"
```

若历史基线在查询 Maven 动态版本时出现 TLS 握手失败，可在隔离检出中参考 SpineFlowMobile `35db93f`，固定已缓存的 Java-WebSocket 1.6.0、jintellitype 1.5.6，再带 `--offline` 重试并记录实际依赖。

从 Unity 工程根目录导出 Android，再运行仓库已有的外部打包脚本。若实施使用 Unity 工作树，以上 `$unityRepo` 与下方项目路径均指向实际工作树。使用新导出目录，避开原包和现有工程缓存。

```powershell
$unityRepo = (Get-Location).Path
$tag = Get-Date -Format 'yyyyMMdd-HHmmss'
$exportDir = Join-Path $unityRepo ".codex\supine-$tag\gradle"
$logFile = Join-Path $unityRepo ".codex\supine-$tag\unity.log"
$apk = Join-Path $unityRepo "Builds\MetaSpine-Supine-$tag.apk"
New-Item -ItemType Directory -Force -Path (Split-Path $logFile) | Out-Null
$env:SPINE_GRADLE_EXPORT = '1'
$env:SPINE_APK_OUTPUT = $exportDir
$editor = 'D:\Software\Unity\Hub\Editor\2022.3.62f3c1\Editor\Unity.exe'
& $editor -batchmode -nographics -quit -projectPath $unityRepo -buildTarget Android -executeMethod SpineRecovery.Editor.BuildAndroidApk.PerformBuild -logFile $logFile | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Unity 导出失败，请检查 $logFile" }
& .\Tools\Build-Unity2022ExternalApk.ps1 -GradleProject $exportDir -OutputApk $apk -JavaHome 'D:\Software\Android\Android Studio\jbr'
Get-FileHash -LiteralPath $apk
```

交付时给出源码与可重建补丁、JAR/APK 路径及 SHA-256、一次 JVM 对照报告、手机实际走过的入口和 SolarXR 输出记录。报告按五个角色列出最大动态误差，并标出实体佩戴结果或具体阻塞。正式 APK 的调试日志和验收用 UDP 发送器应彼此独立。

### 新对话可直接使用

> 请按 `docs/slimevr-supine-calibration-plan.md` 在当前 5IMU 工程实施完整的 SlimeVR 双卧姿校准。原始模板固定为竖直站立、半蹲且双臂向前平举。完成 core、正式训练前和处方动作间的两个入口，共用同一个校准流程。实际运行原生站姿动态对照、两项处方换项测试和手机 APK 验收，交付补丁、APK、误差及设备验证结果。

原生两种 Reset 的用户语义和上游说明可参阅 [SlimeVR 术语表](https://docs.slimevr.dev/glossary.html#full-reset) 与 [SlimeVR 快速设置](https://docs.slimevr.dev/quick-setup.html)。本方案描述的是实施任务和验收方法。源码、APK 与实体佩戴效果由实施对话交付。
