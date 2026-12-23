# 新教练动作接入说明

2026-12-23 · Unity 2022.3 · 单肢跟练、双向卧位猫和脊柱放松

## 当前入口

| 协议 | 处方基础场景与 movementVariant | 教练场景 | 教学目标及语音键 |
| --- | --- | --- | --- |
| P03 | DeadBugPractice / legs_only | DeadBugLegsOnlyPractice | LeftLeg、RightLeg · deadbug_legs_only |
| P05 | BirdDogPractice / arms_only | BirdDogArmsOnlyPractice | LeftArm、RightArm · birddog_arms_only |
| P06 | BirdDogPractice / legs_only | BirdDogLegsOnlyPractice | LeftLeg、RightLeg · birddog_legs_only |
| P07 | CatCamelPractice | 沿用原场景 | Lower、Arch · catcamel_cycle |
| P16 | spine_relax_coach 和 spine_relax_game | AppShell | 整段示范，可跳过，随后校准和实时跟练 |

前三项和 P07 的男版场景在名称前加 `male`，男女共用一份录制。单肢课程按配置的目标顺序交替，左右以示范者身体为准。P03 以桌面式准备，P17 脚落地简易版仍走原预览。

处方继续传基础场景和变式。未同时装入某项的录制和教学配置时，正式处方沿用原有教练入口，算法仍按变式选择。直接打开未就绪的新场景会提示缺少示范，不能用场景自带的组合动画开始跟练。P07 在新版录制和配置通过检查后切换，否则保留旧版。P16 缺示范时直接进入实时预览。各动作可分批装入。

## 从剪辑到动作文件

1. 需要 Unity HumanPose 录制或能按 Humanoid 导入的 FBX。视频用于比对动作与时间，无法直接驱动现有骨架。
2. FBX 在 Unity 中使用 `Spine Recovery / Export Coach Motion`，勾选「导出整段教练录制」，从同一个 FBX 选取完整片段，填写协议号、名称和采样帧率。选择能覆盖预备、两侧或两个方向以及回位的片段。保存到 `Assets/Resources/CoachMotions/P05.motion.json` 等对应路径。
3. 已经是 JSON 时使用 `CoachMotionPackage` 格式版本 1，仅含一段 `segments[0].frames`。首帧时间为 0，后续时间按秒严格递增。每帧包含 `time`、`bodyPosition`、`bodyRotation` 和 95 项 `muscles`。保留原始帧率、来源和版本信息。
4. P03、P05、P06、P07 各自还需要同目录的 `Pxx.lesson.json`。P16 仅需 `P16.motion.json`，保持不计次、不评分的回执。将新增资源及 Unity 生成的 `.meta` 一同纳入版本管理。

## 教学配置

根对象只有三个必要字段。下表列出全部字段，不提供未标定的默认阈值。

| 字段 | 含义 |
| --- | --- |
| `protocol` | 与文件名一致的协议号，如 `P05` |
| `motionSha256` | 对应 motion.json 文件字节的 SHA-256，64 位十六进制。整段导出后可从日志复制，改动录制后需重新确认帧位及阈值 |
| `phases` | 恰好两个对象，数组顺序决定教学顺序 |
| `phases[].target` | 取上表目标名。单肢课程各侧一次，P07 固定先 Lower 再 Arch |
| `start`、`peak`、`release`、`end` | 各目标对象内的整数帧号。用导出帧序号，从 0 起算，包含端点。满足 start < peak ≤ release < end。peak 与 release 可相同 |
| `simple`、`standard`、`hard`、`rest` | 各目标对象内的到位和回中阈值，按相对位移比例填写。要求 0 ≤ rest < simple ≤ standard ≤ hard |

手动核对摘要可在项目根目录运行 `(Get-FileHash -Algorithm SHA256 Assets/Resources/CoachMotions/P05.motion.json).Hash`。JSON 按仓库约定使用 LF 换行，重新格式化会改变摘要。

运动段取 start 至 peak，返程段取 release 至 end。两段之间按现有教练流程安排教学保持。单肢课程对比起始帧与峰值帧的 Humanoid 肌肉通道变化量，标记侧需大于对侧，否则提示检查左右标注。P07 的 Lower.end 与 Arch.start 必须是同一中立帧，两个峰值相对初始中立位的躯干屈伸方向应相反。中间经过中立位时不休息、不计次。

## 到位、进度和反馈

- 单肢动作在患者模型上采样教学准备位和峰值。手用腕点，腿用从膝到踝 70% 处的点，均在身体坐标系内相对髋部测量。将患者从自身准备位的位移投影到对应示范位移，达到示范幅度为 1。另一侧需留在自己的回位区。支撑和输入有效性独立检查。
- P07 用 Spine Front-Back 与 Chest Front-Back 沿两个录制方向分别计算进度。完整到位要求下腰到位、经过中立位、弓腰到位、最终回位。界面的到位次数与处方播放次数分开，跟练质量不会阻塞时间轴。重新校准清除未完成的动作证据。
- 沿用原教练的连续姿态评分、校准、保持、暂停、跳过及游戏交接。游戏规则、命中目标、分数和处方组数未修改。换装不改变协议。

## 语音和交付检查

语音放在 `Assets/Resources/CoachLessons/`，文件名为 `Coach_<语音键>_<提示名>`，例如 `Coach_birddog_arms_only_move_RightArm.wav`。支持 `lesson`、`lesson_second`、`recorded_lie_down`、`recorded_prepare`、`move_<目标名>`、`hold`、`return`、`adjust`、`adjust_<目标名>`。P07 还有 `neutral`。缺少专用语音时只保留通用提示或静音，不借用旧动作的专用口令。

接入实录后用男女模型核对第一侧、峰值、回位、字幕和口令时序。用真实 v2 传感器输出核对正确侧、错误侧、未到位、重新校准及断流，分别标定三档和回位区。P07 额外核对只弓腰、缺少中立位和完整往返。P16 核对跳过示范、校准、继续与无分回执。
