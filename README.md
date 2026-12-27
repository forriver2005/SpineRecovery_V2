# SpineRecovery_V2

## 动作阈值与场景接入

教练、游戏和处方开发请先看[阈值迁移与分工说明](docs/ThresholdIntegration.md)，其中列出了单肢动作键、测量部位、上线状态和联调步骤。阈值维护见[发布流程](Assets/Thresholds/README.md)，场景调用见[公共接口](Assets/Thresholds/Documentation/API.md)。

## 移动端姿态后处理

所有动作共用 [基础贴地流程](Assets/Scripts/PostProcessing/ExpertGrounding.cs)。需要专项修正的动作在 [动作注册表](Assets/Scripts/PostProcessing/ActionPostProcessor.cs) 中按协议编号选择，具体分工和回放测试见 [后处理说明](docs/pose-postprocessing.md)。

## 躺姿确认

坐直校准腰部后，按语音提示在 10 秒内回到第一步的自然仰卧姿势，保持到倒计时结束。确认和重试提示沿用前三步的晓晓语音（zh-CN-XiaoxiaoNeural，默认语速和音调，24 kHz 单声道）。

应用分别记录双手、双小腿和腰部最近 1 秒的方向，每个部位至少需要 4 次采样，覆盖至少 600 毫秒，采样间隔和最新样本距今均不得超过 300 毫秒。各部位与第一步的方向偏差不得超过 12°，静止抖动的第 95 百分位不得超过 4°。确认失败时会提示具体部位和原因，并自动从第一步重新校准。确认期间切到后台，返回时会重新计满 10 秒。训练前通过后自动继续，动作间重新校准通过后仍需点击“确认完成”。

## 独立构建 Android APK

只需检出本仓库并拉取 Git LFS 资源。构建工具及命令见 [APK 打包说明](Tools/Build-5IMU.md)。医院配置和透明院徽保存在 [branding/hospitals](branding/hospitals/)。

在 PowerShell 7 中运行 `./Tools/Build-5IMU.ps1 -ListHospitals` 查看可选医院。打包时加 `-ChooseHospital` 交互选择，或加 `-Hospital puh3` 指定医院。省略医院参数生成通用版。

## 当前游戏

每个动作的第一组游戏准备就绪后，会自动播放对应教程。左、右侧桥各在本侧第一组播放一次。教程结束或点击返回后，手机重新检查准备状态，再开始 10 秒倒计时。后续组不重复播放，仍可在准备页或暂停菜单手动重看。教程不计入正式训练次数和成绩。

主要游戏场景如下。

| 动作 | 场景 | 视觉与阶段 |
| --- | --- | --- |
| 鸟狗 | `Assets/Scenes/BirdDog_RingSkinC_Recorded.unity` | RingSkinC；伸展、收回 |
| 死虫 | `Assets/Scenes/DeadBug_RingSkinC_Recorded.unity` | RingSkinC；伸展、收回 |
| 臀桥 · 新评分 | `Assets/Scenes/HipThrust_RingBridge_NewScoring.unity` | 同一敲鼓视觉与原节奏，换用交付包 A/B 保持评分 |
| 臀桥 · 保持30秒 | `Assets/Scenes/HipThrust_RingBridge_Hold30.unity` | 同一敲鼓视觉；最高点按处方保持后放下，默认30秒，精确处方次数 |
| 臀桥 · 曲线跟随 | `Assets/Scenes/BridgeWave_StandardFollow.unity` | 按录制臀桥动作生成四段标准轨道；臀部高度单独控制小球，偏离轨道不触发 HIT |
| 侧桥 · 动态 | `Assets/Scenes/SideBridge_RingBridge_Dynamic.unity` | 敲鼓；录制节奏与真实动作评分 |
| 侧桥 · 保持30秒 | `Assets/Scenes/SideBridge_RingBridge_Hold30.unity` | 敲鼓；最高点按处方保持，默认30秒，精确处方次数 |
| 敲鼓臀桥 | `Assets/Scenes/HipThrust_TaikoNight_Dynamic.unity` | 星轨敲鼓；抬起、保持、放下 |
| 卷腹 | `Assets/Scenes/CrunchPractice_TaikoNight.unity` | 星轨敲鼓；卷起、保持、回落 |
| 卧位猫式 | `Assets/Scenes/LyingCatPractice_TaikoNight.unity` | 星轨敲鼓；拱背、保持、还原 |

游戏支持医生动作串。动作串从首组前的准备倒计时开始，每组完成后休息30秒，再按处方动作、难度、组数和次数切换；`hipthrust` 映射到臀桥新评分场景；`hipthrust_curve`（或 `bridgewave`）进入小球轨道臀桥，支持 `sets` 与 `reps`，并要求躺姿校准和有效传感器信号。接入参数见 [臀桥轨道说明](Assets/BridgeWave/INTEGRATION.md)。鸟狗与死虫保留原有评分检查；新游戏通过对应的实时传感器输入和动作评分器计分。新评分规则和处方接入方法见 [HIPTHRUST_NEW_RULES.md](HIPTHRUST_NEW_RULES.md)。

保持类支持处方字段 `holdSeconds`（每次秒数），省略或0默认30秒。臀桥、左/右侧桥的教练保持、圆环进度、剩余时间和最终分母同步使用该值，组间休息仍为30秒。接入示例见 `HIPTHRUST_NEW_RULES.md`。

新增鸟狗、死虫、卷腹和卧位猫式的圆环保持版；开始、倒计时、暂停、结算和返回复用臀桥保持流程。动作键、D01标识与处方示例见 [RECORDED_HOLD_GAMES.md](RECORDED_HOLD_GAMES.md)。动作选择覆盖16款训练变体，均配循环背景音乐。

## 最终总分与结算界面

手机处方训练的教练和游戏暂停页支持“跳过动作”和“结束训练”。跳过动作会跳过当前处方条目剩余的教练、游戏、左右侧与组数。请在横屏问卷中选择“不舒服”“不想做”或“其他”，保存后继续下一条目。跳过最后一项时，先保存跳过原因，再填写已完成动作的竖屏问卷或进入历史记录。跳过的动作无需填写强度和疼痛问卷，上传结果的游戏模式和条目均记录为 `SKIPPED`，不计为已完成。

结束训练可选择保存进度退出，或确认不保存后放弃本次训练记录及动作问卷；其他历史记录保留。保存时保留中途测得的次数、时长，不生成未完成游戏的最终评分。`TrainingPauseVerification.Run` 在 Unity batch mode 中验证暂停按钮、跳过、保存/丢弃及问卷回归。

所有游戏统一使用训练报告页，准备界面不显示上一组成绩。往复类按“到位/目标保持 80% + 往复过程 5% + 回位 15%”逐次汇总；保持类按规定保持窗口内的合格时间占比计分，累计与连续保持分别展示。具体动作评分、HIT 和传感器准入保持原样。公式、适用场景、数据不足处理及回归入口见 [FINAL_SCORING_V2.md](FINAL_SCORING_V2.md)。

## 录制动画与手脚方向

资源位于 `Assets/Movements/Recorded20261018/`，全部为 30 fps。完整 FBX 未修改；`*.coachrecording` 是原始 `.motion.json` 改扩展名后的同一内容，来源和校验值见 `*.source.json`。游戏分段及肢体配置见 `*.phases.json`。

| 动作 | 桌面来源 | 使用的原始帧范围 |
| --- | --- | --- |
| 鸟狗 | 腰椎第一次记录 / 8_鸟狗 / 1 / 8_v1.fbx | 90–1053 |
| 死虫 | 腰椎第一次记录 / 7_死虫 / 1 / 7_v1.fbx | 498–1041 |
| 臀桥 | 第二次膝关节记录 / 5_臀桥 / 1 / 5_v1.fbx | 180–954 |

每份录制选取四次完整往返，原节奏模式的简单、标准、进阶分别播放 1、2、3 轮；30 秒臀桥变体按处方精确次数采样并冻结最高点。自定义导入器直接从原始 HumanPose 生成完整、准备、四组往返及结束动画，保留采样帧和共享边界，避免 FBX 二次重定向改变腕、掌、踝、足的朝向。

鸟狗原始录制为同侧手脚抬起，因此仅在导入生成动画时通过 `mirrorArmChannels` 交换左右肩、臂、腕和手指的配对肌肉通道。腿部、躯干、原始文件和动作节奏保持不变。实际动画与判定均为第 1/3 次右腿配左手、第 2/4 次左腿配右手；不是仅修改界面标签。臀桥整体绕竖直轴旋转 -90° 以显示侧面，不改变骨骼之间的相对旋转。

## HIT 触觉反馈

鸟狗、死虫在命中后向对应前臂或小腿发送一次震动。臀桥只订阅鼓盘实际 HIT 事件，并只发送到 `Abdomen`（腰部/髋部设备绑定）；旧音符事件不会再触发四肢震动。MISS、待机和保持奖励不触发震动。请求沿用 `TrackerHaptics` 的 `/motor?duration_ms=100`。

## 验证

- `Tools > Ring Skin C > Verify Migrated Coach Windows`：实际开始按钮、倒计时、两阶段、全部难度零保持、暂停恢复、对侧配对、预览手脚姿态、完成和返回菜单。
- `Tools > Ring Skin C > Verify HIT-only Tracker Requests`：通过本机 HTTP 接收端验证真实请求路由、命中/未命中、臀桥腰部独占、重复启停和待机静默，不连接真实设备。
- `Tools > Recorded Coach > Verify Recorded Bone Orientation`：逐帧检查三个动作的 2,283 帧；鸟狗与解剖配对后的原始手臂通道比较，腿部保持原始朝向。
- `Tools > Taiko Self > Verify Recorded Visual Skin`：臀桥菜单、三阶段视觉与教练同步、暂停、完成和难度流程。
- `Tools > Ring Bridge > Verify New Scoring and 30 Second Scenes`：新规则边界、骨骼静止30秒、精确剂量、实际动作串组间转换。报告见 `output/hipthrust-new-rules/`。

两阶段、朝向和震动验证报告及截图位于 `output/two-phase-haptics/`。设备佩戴和实际震感仍需硬件联调。`Tools > Ring Skin C > Organize Game Scenes` 可重新登记 RingSkinC 场景。素材接入历史见 `Assets/RingSkinC/DEADBUG_INTEGRATION.md`、`Assets/RingBridge/INTEGRATION.md`、`Assets/TaikoSelf/INTEGRATION.md`。
