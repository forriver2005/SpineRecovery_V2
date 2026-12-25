# 阈值模块迁移与场景对接

本次将 10 个动作的阈值从 `Assets/Resources/CoachMotions/*Thresholds.json` 迁到 [Assets/Thresholds/Resources/ActionThresholds](../Assets/Thresholds/Resources/ActionThresholds)。保留原有目标值和 Unity 资源 GUID。每份 JSON 自带动作键、准备帧和测量定义，无需另配 binding.json。已有教练与游戏通过 [ActionThresholds](../Assets/Scripts/ActionThresholds.cs) 和 [RecordedThresholdPose](../Assets/Scripts/RecordedThresholdPose.cs) 继续读取。场景、游戏计分和处方业务代码保持原样。

**阈值登记和场景上线是两个独立步骤。** `HasAction(key)` 仅表示可以读取该动作的幅度配置。菜单、课程、游戏和处方仍以各自已接入的内容为准。拉取本次提交后，现有场景无需手工重新绑定。其他分支若直接按旧资源路径加载 JSON，请改用[公共接口](../Assets/Thresholds/Documentation/API.md)。

## 谁负责哪一步

| 负责人 | 交付内容 | 验收重点 |
|---|---|---|
| 阈值 | 用管理员端「保存并导出」，提交完整 JSON 和对应 .meta。已有动作沿用原键和 .meta，新动作使用唯一键 | 独立验证通过。只登记阈值时，原有场景入口保持不变 |
| 教练 | 将课程与对应动作键关联，选择准备帧、侧别和难度，处理支撑、回位、计次及反馈 | 同一动作的左右侧和难度正确，错误侧不触发 |
| 游戏 | 将玩法与对应动作键关联，接入骨骼输入、命中窗口、保持及结算，登记并打包可用场景 | 在相同输入下与教练的幅度结果一致，另测命中与评分 |
| 处方与客户端 | 核对动作变体、难度、已发布场景路由和结果上报。场景就绪后再开放对应入口 | 已有处方继续运行，缺少场景时不误指向其他动作 |

阈值负责人操作见[模块说明](../Assets/Thresholds/README.md)。完整的十项测量定义见[动作清单](../Assets/Thresholds/Documentation/ActionCatalog.md)。设备上已有的同键覆盖文件可能影响联调，详见[更新说明](PatientThresholds.md)。

## 新场景要用的键

| 课程 | 教练模型标识 | 传入接口的 actionKey | 第一侧 → 第二侧 | 本次发布状态 |
|---|---|---|---|---|
| P05 鸟狗只动手 | `birddog_arms_only` | `bird_dog_arms_only` | `LeftHand` → `RightHand` | 教练已接，单肢游戏待开发 |
| P06 鸟狗只动腿 | `birddog_legs_only` | `bird_dog_legs_only` | `RightLowerLeg` → `LeftLowerLeg` | 教练已接，单肢游戏待开发 |
| P03 死虫只动腿 | `deadbug_legs_only` | `dead_bug_legs_only` | `RightLowerLeg` → `LeftLowerLeg` | 教练已接，单肢游戏待开发 |
| P16 放松脊柱 | `spine_relax` | `spine_relax` | 左右膝分别测量 | 教练及自主跟练已接 |

三个单肢动作分别测量腕或膝相对骨盆的位移。组合鸟狗和组合死虫的腿部使用膝到踝的插值点。新建单肢游戏时请直接传表中完整的 `actionKey`，避免沿用组合动作的键和取点逻辑。现有组合游戏仍使用 `bird_dog` 或 `dead_bug`。

## 接入与联调

1. 引用 `SpineRecovery.Thresholds`，通过 `ThresholdService.Default` 查询动作、部位和难度。教练与游戏使用相同的难度 ID，默认三档为 `simple`、`standard`、`hard`。不要根据显示名称或数组顺序推断难度。
2. 每个参与者、每种模式单独创建会话。在有效准备姿态调用一次 `CaptureReference`。切换人员或重新校准时调用 `Reset()` 并重采。参考[可用的调用示例与骨骼要求](../Assets/Thresholds/Documentation/API.md)。
3. 每个有效帧调用 `Evaluate(currentPose, difficulty, part)`。先检查 `IsValid`，无效时记录 `ErrorCode` 并跳过判定。使用 `Progress` 和 `IsReached` 判断幅度。支撑、时序、连续保持、振动和计分由各场景处理。
4. 新游戏验收时，用相同的配置、准备帧和实时骨骼，同时输入教练与游戏的独立会话。覆盖三档、两侧、目标向量的 99% 与 101%，比较 `IsValid`、`Progress`、`IsReached`。另测错侧、缺失关节、重校准和完整处方路径。幅度达标与最终得分应分开核对。

业务接入可参考[现有场景目录](../Assets/Scripts/TrainingActionCatalog.cs)、[处方顺序校验](../Assets/Scripts/App/Training/PrescriptionSequence.cs)及[主流程检查](../Assets/Scripts/Editor/MainIntegrationVerification.cs)。新路由在业务侧维护。

## 回归入口与本次验证范围

关闭正在使用该项目的 Unity 编辑器，在项目根目录运行。将 `$unityEditor` 设置为本机对应版本的 Unity 可执行文件路径。

```powershell
# 只验证阈值交付，无需场景或原始录制
& $unityEditor -batchmode -quit -projectPath $PWD -executeMethod ThresholdContractVerification.Run -logFile "$PWD/threshold-contract.log"

# 验证阈值、已有课程、处方与主流程
& $unityEditor -batchmode -quit -projectPath $PWD -executeMethod UnifiedThresholdVerification.RunRegression -logFile "$PWD/threshold-regression.log"
```

检查退出码及日志中的 `THRESHOLD API PASS`、`THRESHOLD REGRESSION PASS`。原片复核需要另设 `MOTION_LIBRARY`，见[验证说明](PatientThresholds.md#验证)。

本次在 Unity 编辑器验证了 10 项登记、8 个男女课程场景、840 项处方执行检查和 245 项主流程检查。临时增加第 11 个阈值时，原有 16 个游戏路由保持不变。另用模拟输入检查了 16 个现有游戏的半量与满量结算。上述测试未覆盖待开发的单肢游戏、真实设备振动或跨院部署。
