# 评分与医生端结果一致性修复（2026-12-02）

适用代码：Gaming 分支。80/5/15往复公式和保持时间占比公式不变。

## 右侧桥

修正 `RecordedCoachMotionImporter` 的全身左右镜像：沿身体左右轴反射根位置/旋转，交换左右肢体通道，同时反转中轴的左右弯曲/扭转通道。此前根旋转用了错误的反射分量，中轴没有镜像，造成右侧示范的高低位和回位曲线异常。重新生成右侧时间轴和循环衔接动画，保留资源GUID和已有场景。

侧桥规则以达到有效高位作为进入保持的条件，并用当前处方轮次限定可进入保持、可完成回位的时机。准备中的短起伏不能提前消费本轮；保持中调整后允许重新进入，但连续时间不跨越中断。缺测、错误支撑、半程和未回到低位的限制仍然生效。

独立患者骨架、简单难度、30fps合成回放对比：

| 用例 | 修复前 | 修复后 |
|---|---:|---:|
| 右侧桥保持3×30秒正常跟随 | 33.33，计入30/90秒 | 100，计入90/90秒 |
| 右侧桥动态正常跟随 | 87.94 | 100 |
| 右侧桥动态延迟350ms | 58.42 | 98.65 |
| 右侧桥动态延迟500ms | 58.71 | 92.79 |
| 右侧桥动态5度扰动 | 64.65 | 98.86 |

## 游戏结果只结算一次

`GameWorkoutScene` 的真实开始事件为当前游戏登记 `FinalTrainingScore`。结算完成事件产生不可变 `FinalTrainingResult`，同一个分数用于游戏结果页、`actionResults[].overallScore`、`gameResults[].score` 和V2模式结果。游戏采集器复用/重置不会改变已经导出的结果。

- 普通圆环、四个新增保持版、卷腹/猫式独立游戏、星轨与曲线游戏使用同一个接线入口。
- 登记新评分后，旧检查点完成回调不能覆盖它；取消后的迟到回调也被拒绝。
- 重玩清除旧游戏结果，保留本会话已完成的教练结果。
- 有数据但没有完成动作可得到有效0分；缺少可发布数据使用 `scoreAvailable=false`，V2对应 `score:null`。
- 预览不生成实测成绩；有待完成的端点评估时，结果页返回按钮等待结算结束。
- 手机发起的会话可从结果页返回手机；普通独立游戏保留返回选择。

## 医生端与手机端合同核对

参考医生端：`Logarithm33/MetaSpineDoctor`，提交 `697dc280ea8aec22a3f517dd98e75f2757862506`。

- 当前服务器 `/api/training/upload` 仅接收V2，`modeResults[]` 只允许 `mode/status/completedReps/durationSeconds/score/source` 六个字段；没有会话总分字段。
- 医生端V2详情直接显示 `itemResults[].modeResults[].score`，为空时显示“暂无评分”。
- 老V1历史记录仍有会话总分，按练习70%＋游戏30%定义；它不能与单场游戏分混为同一指标。本次没有擅自改动历史会话含义。
- 仓库 `origin/MetaspineApp` 的 `NativeAndroid/mobileData/.../UnifiedPrescriptionV2.kt`（参考提交 `cd55e5c`）显示：Unity到手机仍是V1消息，手机依据处方快照转成V2上传。不能将Unity消息版本号直接改成2。

本次为Unity动作结果补齐手机转换器使用的 `prescriptionItemId`、`prescriptionPosition`、`prescriptionModeCompleted` 和 `scoreAvailable`。身份来自原始启动处方，不能按数组顺序猜测。分数由 `FinalTrainingResult` 提供，不再映射或乘第二次权重。无可用分数时保留已发生的动作结果，由手机按 `scoreAvailable=false` 转成null。

`SpineFlowTrainingSession.GameResultReady` 和 `LastGameResult` 也提供冻结结果；`ToDoctorModeJson()` 输出符合医生端严格模式结构的JSON。外部宿主负责保留原处方/会话身份，将该模式结果放回相应条目，不能构造假的处方版本或资源摘要。

## 验证与复现

- `ScoreDeliveryVerification.Run`：16个实际场景的开始事件绑定、95/90分结算和UI/回传比对、旧回调覆盖防护、取消/重玩/缺测/预览/有效0分、快照不可变性。
- `SideBridgeScoringVerification.Run`：规则边界、支持侧几何、不同难度/帧率与多轮录制回放。
- `FinalScoringV2Verification.Run`、`FinalSpecialGameVerification.Run`：共享游戏和卷腹/猫式分项回归。
- `RecordedHoldGamesVerification.Run`：四个保持场景的处方时长、校准、开始、暂停、结算与返回。
- `AllGamePrescriptionFlowVerification.Run`：16场景真实按钮/计时器，随后17组混合动作串；额外核对自然结算回传来源。
- `node tools/verify-doctor-score-contract.cjs <医生端仓库目录> <ScoreDeliveryVerification输出目录>`：读取医生端原始后端校验器与前端解析器，检查19组Unity输出。另对照手机原始字段映射核对Unity V1动作行与V2模式结果一致。

合成回放和代码合同测试不等同于真人佩戴或真实手机网络上传。此Gaming工作区没有集成版手机应用的完整宿主；若发布包来自 `MetaspineApp` 或其他整合分支，需同时集成这些游戏/结果接线改动，保留该分支的处方切换及保存检查点逻辑。该分支现存 `SaveUnifiedGameAssessment` 旧汇总路径不能再覆盖新结算快照。不能仅更新医生端页面就使旧APK采用新评分。
