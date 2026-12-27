# 移动端姿态后处理

代码位于 [Assets/Scripts/PostProcessing](../Assets/Scripts/PostProcessing)。一个校准会话持有一套处理实例。切换动作或左右侧时，由新的协议编号选择实例，滤波状态和接触点跟随会话重建。

## 一帧如何传递

1. `FiveImuVmcSession` 提供模型输出的 24 个局部旋转、帧间隔、腰部倾角和五路 IMU。建立会话时，`ExpertGrounding` 用校准姿态和 `Shared/GroundPlane` 拟合统一地面。各体位的支撑点组合在这里维护。
2. `ActionPostProcessor.Create` 在会话创建时选定专项。关节角修正通过 `LocalPose` 在原局部坐标执行。基础流程将姿态复制到工作数组，给根关节应用校准旋转。需要手、腿与地面几何关系的专项通过 `GroundedPose` 在该数组中处理。
3. 收到新姿态后，`SmplVrmSkinTransfer` 直接将当前帧的旋转应用到显示骨架。卧位猫通过 `AfterTransfer` 修正手膝支撑。全部动作最后用 `GroundSampler` 测量实际蒙皮最低点，并整体平移到地面。两帧之间保持上一帧的姿态。

未注册的动作自动跳过专项。当前 P06、P10、P16 只有基础处理，四肢关节直接使用模型当前帧的旋转。

P03、P05 共用 [SingleLimbReach](../Assets/Scripts/PostProcessing/Shared/SingleLimbReach.cs)，左右侧分别记录模型预测的伸展幅度。到位且传感器稳定 0.12 秒后，仅补偿超过 0.5° 的回落，最多补偿 36°。继续伸展时更新峰值。退出前要求连续两帧确认，修正和退出时限制关节角速度。缺少传感器时平滑退出，帧间隔达到 0.2 秒时清空状态。

P03 在保持时记录小腿的重力方向和它与起始方向的夹角。该夹角减少 1.6° 时开始减小补偿，减少 4° 时完全退出。对于其他方向的调整，允许额外 2° 的活动范围，偏离保持方向达到 6° 时同样退出。两个条件以较早触发的为准。P05 仍按手腕相对保持方向的偏转量判定，2.4° 开始减小补偿，6° 完全退出。

## 专项文件

每个协议在 [Actions](../Assets/Scripts/PostProcessing/Actions) 里有一个入口。成对协议各自指定支撑侧，共享的几何计算在 [Shared](../Assets/Scripts/PostProcessing/Shared) 中维护。

| 协议 | 文件 | 负责内容 |
| --- | --- | --- |
| P01 | P01DeadBug.cs | 右手、左腿到达低位且传感器静止时抑制回弹，动作恢复或断流时释放 |
| P03 | P03DeadBugLegs.cs | 单腿下放后补偿髋到踝的仰角回升和额外屈膝，髋膝同步收回 |
| P04 | P04BirdDog.cs | 右手支撑时根据左腕、右小腿和膝关节角度，补足左臂前伸和右腿抬升 |
| P05 | P05BirdDogArms.cs | 单臂前伸后仅在肩部补偿肩到腕的仰角下降，肘腕自由活动 |
| P07 | P07LyingCat.cs | 上弓和下腰分别计算，腰部倾角只增强同向动作，稳定手膝支撑 |
| P08、P09 | P08SideBridgeLeft.cs、P09SideBridgeRight.cs | 仅动态曲线场景使用 SideBridgeRetarget，保留压缩前的侧屈角供小球输入使用 |
| P11 | P11HipThrust.cs | 腰部信号、抬髋补偿、顶端保持及回落 |
| P12 | P12CurlFlat.cs | 根据脊柱屈曲和肩部抬升辅助卷起，回落时抑制残余屈曲。仅约束双脚，手臂跟随模型 |
| P17 | P17DeadBugEasy.cs | 交替抬脚时稳定躯干，左右脚分别解除接触 |
| P18、P19 | P18StraightBridgeLeft.cs、P19StraightBridgeRight.cs | StraightBridgeRetarget 处理支撑线和上侧手贴近髋腿 |
| P20、P21 | P20SideLiftLeft.cs、P21SideLiftRight.cs | SideLiftRetarget 处理前臂、骨盆、双腿共同抬升和脚部间距 |
| P22 | P22CurlOverhead.cs | 胸部和双腕共同活动时增加抬升，限制腰椎额外弯曲并保持脚部支撑 |

## 曲线游戏输入

臀桥与左右动态侧桥共用 `BridgeWaveHeightInput.cs` 中的 `WaveHeightFilter.Read`。每个新姿态采样一次，每个显示帧推进一次。侧桥通过 `HipThrustRuleScoring` 接入，`SideBridgeWaveView` 直接显示同一份进度。侧桥以原始侧屈角限制位移投影的过早饱和，腰部倾角按侧卧范围换算。教练模式、静态保持和原动作达标门槛独立于该输入。

## 维护与验证

新增专项时，在 `Actions` 中增加对应文件，在 `ActionPostProcessor.Create` 注册。只实现需要的处理阶段。原始预测与校准姿态是只读输入。避免在逐帧路径分配数组或重复烘焙网格。手脚表面采样、骨架比例适配放在校准阶段。

运行 Unity 编辑器方法 `ExpertGroundingCheck.RunSpecialists` 前，将 `SPINE_GROUND_INPUT` 指向本机测试回放目录。输入包括 P01X1、P03X1、P04X1、P05X1、P07X1 的姿态以及 P12、P17 至 P22 各自 X1 和 X2 的姿态与 IMU 文件。姿态文件以 `net.bin` 结尾，每帧含 24 个 xyzw 四元数。传感器文件以 `imu.bin` 结尾，每帧含一个时间间隔及五个 xyzw 四元数，均为小端 float32。

P03、P05 用录制姿态配合可控的传感器输入，在男女模型左右两侧分别验证 15、30、60 Hz 下的伸展、峰值保持、单帧干扰、慢速收回、断流重置和其他关节隔离。

检查覆盖四元数符号翻转、长间隔重置、输入保护、地面残差、死虫低位保持和慢速收回、鸟狗左右隔离、卧位猫两方向、臀桥保持、普通侧桥滤波、简单卷腹回落与手臂自由度、直腿侧桥手部接触、双脚叠放与过头卷腹。成功标志为 `SPECIALIST_CHECKS_PASS`。回放验证使用固定录制，不能替代穿戴实测。
