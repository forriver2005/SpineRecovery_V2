# 新教练动作接入说明

2026-12-25 · Unity 2022.3 · 单肢跟练和脊柱放松

## 当前入口

| 协议 | 处方基础场景与 movementVariant | 教练场景 | 教学目标及语音键 |
| --- | --- | --- | --- |
| P03 | DeadBugPractice / legs_only | DeadBugLegsOnlyPractice | LeftLeg、RightLeg · deadbug_legs_only |
| P05 | BirdDogPractice / arms_only | BirdDogArmsOnlyPractice | LeftArm、RightArm · birddog_arms_only |
| P06 | BirdDogPractice / legs_only | BirdDogLegsOnlyPractice | LeftLeg、RightLeg · birddog_legs_only |
| P07 | CatCamelPractice | 沿用原场景 | 保留 clip_23 原有分段和口令 |
| P16 | AppShell / spine_relax_coach、spine_relax_game | SpineRelaxPractice → AppShell | Hug · spine_relax，正式带练后自主跟练 |

上述动作的男版教练场景在名称前加 `male`，男女共用一份录制。单肢课程按配置的目标顺序交替，左右以示范者身体为准。P03 以桌面式准备，P17 脚落地简易版仍走原预览。

处方继续传基础场景和变式。未同时装入某项的录制和教学配置时，正式处方沿用原有教练入口，算法仍按变式选择。直接打开未就绪的新场景会提示缺少示范，不能用场景自带的组合动画开始跟练。P16 课件不全时保留原 AppShell 预览路径。

## Recordings-1225 接入记录

四项均使用本次交付的 `coach.bin` 关节轨迹和 `motion.json` 时间轴。按身体朝向和支撑点消除漂移，转为 30 Hz 的 Unity Humanoid 姿态。动作示范库使用整段资源，四个动作均可从动作库进入对应教练场景。

| 协议 | 素材目录 | 示范库帧数 | 正式教学帧号（从 0 开始，依次为起始、到位、松开、回位） |
| --- | --- | ---: | --- |
| P03 | 死虫只动腿 | 902 | 右腿 137 / 221 / 234 / 298，左腿 308 / 393 / 406 / 467 |
| P05 | 鸟狗只动手 | 900 | 左手 283 / 342 / 359 / 400，右手 400 / 453 / 467 / 516 |
| P06 | 鸟狗只动腿 | 901 | 右腿 119 / 195 / 202 / 257，左腿 257 / 326 / 338 / 389 |
| P16 | 放松脊柱 | 601 | 原片 143–743。片段内三轮分别为 30 / 94 / 111 / 175、228 / 293 / 315 / 384、429 / 497 / 507 / 575 |

单肢课程每侧到位并收回记一次，左右交替。三档到位目标读取[患者端动作阈值](../PatientThresholds.md)中对应课程的管理员导出文件。P05、P06 回位区为 ±18%，P03 为 ±22%。P03 的腕部朝向偏差在准备时要求不超过 25°，伸腿及收腿期间容许 35°。游戏阈值不变。

P16 从毛的实录中切出三轮抱膝、保持和放回。示范模型按臂长调整握膝位置，患者模型保留传感器输入。正式教练按处方循环这三轮，默认 4 次。第二个处方记录位 `spine_relax_game` 在 AppShell 沿用同一校准，按处方组数、次数、组间休息计次，不生成独立游戏分数。完成与主动跳过分别记录。

P07 沿用原有卧位猫，以下 P07 双目标说明仅描述未启用的配置格式，本批不提供或加载新的 P07 资源。

## 从剪辑到动作文件

1. 需要 Unity HumanPose 录制或能按 Humanoid 导入的 FBX。视频用于比对动作与时间，无法直接驱动现有骨架。
2. FBX 在 Unity 中使用 `Spine Recovery / Export Coach Motion`，勾选「导出整段教练录制」，从同一个 FBX 选取完整片段，填写协议号、名称和采样帧率。选择能覆盖预备、两侧或两个方向以及回位的片段。保存到 `Assets/Resources/CoachMotions/P05.motion.json` 等对应路径。
3. 已经是 JSON 时使用 `CoachMotionPackage` 格式版本 1，仅含一段 `segments[0].frames`。首帧时间为 0，后续时间按秒严格递增。每帧包含 `time`、`bodyPosition`、`bodyRotation` 和 95 项 `muscles`。保留原始帧率、来源和版本信息。
4. P03、P05、P06、P16 各自还需要同目录的 `Pxx.lesson.json`。将新增资源及 Unity 生成的 `.meta` 一同纳入版本管理。

## 教学配置

根对象只有三个必要字段。下表列出全部字段，不提供未标定的默认阈值。

| 字段 | 含义 |
| --- | --- |
| `protocol` | 与文件名一致的协议号，如 `P05` |
| `motionSha256` | 对应 motion.json 文件字节的 SHA-256，64 位十六进制。整段导出后可从日志复制，改动录制后需重新确认帧位及阈值 |
| `phases` | P16 为三个对象，其余为两个，数组顺序决定教学顺序 |
| `phases[].target` | 取上表目标名。单肢课程各侧一次，P16 三次均为 Hug，P07 固定先 Lower 再 Arch |
| `start`、`peak`、`release`、`end` | 各目标对象内的整数帧号。用导出帧序号，从 0 起算，包含端点。满足 start < peak ≤ release < end。peak 与 release 可相同 |
| `simple`、`standard`、`hard`、`rest` | 保留原教学配置，rest 用于回位，单肢 simple 用于错侧提示。仅 P07 在此读取三档到位阈值。要求 0 ≤ rest < simple ≤ standard ≤ hard |

手动核对摘要可在项目根目录运行 `(Get-FileHash -Algorithm SHA256 Assets/Resources/CoachMotions/P05.motion.json).Hash`。JSON 按仓库约定使用 LF 换行，重新格式化会改变摘要。

运动段取 start 至 peak，返程段取 release 至 end。两段之间按现有教练流程安排教学保持。单肢课程对比起始帧与峰值帧的 Humanoid 肌肉通道变化量，标记侧需大于对侧，否则提示检查左右标注。P07 的 Lower.end 与 Arch.start 必须是同一中立帧，两个峰值相对初始中立位的躯干屈伸方向应相反。中间经过中立位时不休息、不计次。

## 到位、进度和反馈

- 四个新动作共用准备达标的四肢绿显与短振。单侧动作只反馈目标肢体，抱膝要求两手与双膝同时达标。保持段按错侧、支撑或幅度给出提示。教练进度沿用分段时间轴，到位再回位才计入实际完成数和回执。四项教练的 `passed` 同时要求原有评分有效和完成规定次数，`prescriptionModeCompleted` 仍用于标识时间轴播完。P16 自主跟练只按完成剂量标记通过。掉线重校丢弃未完成的半次。
- P16 要求仰卧，双膝相对髋部的位移分别达到本档目标，且双腕到同侧膝的距离不超过髋头距离的 55% 才算抱膝。回位时两侧髋到膝与髋到头的单位向量点积均回到 −0.8 + rest 以下，两侧脚踝均不高于髋部，手臂放回。自主跟练使用同一判定。
- P05、P16 对上臂和前臂按人体坐标系中的骨段方向评分，避免把绕轴旋转差异当作伸展偏差。其余部位沿用原评分。
- 单肢到位使用腕点或膝点相对髋部的位移，从患者准备位起算，归一化后投影到本档录制向量，达到目标为 1。回位和错侧提示仍按教学准备位与峰值计算，使用腕点或膝至踝 70% 处的点。另一侧需留在自己的回位区。支撑和输入有效性独立检查。
- P07 用 Spine Front-Back 与 Chest Front-Back 沿两个录制方向分别计算进度。完整到位要求下腰到位、经过中立位、弓腰到位、最终回位。界面的到位次数与处方播放次数分开，跟练质量不会阻塞时间轴。重新校准清除未完成的动作证据。
- 沿用原教练的连续姿态评分、校准、保持、暂停、跳过及游戏交接。游戏规则、命中目标、分数和处方组数未修改。换装不改变协议。

## 语音和交付检查

语音放在 `Assets/Resources/CoachLessons/`。六条分侧口令由项目原声的左右部位和伸展、放下片段剪成，例如 `Coach_birddog_arms_only_move_RightArm.wav`。两项鸟狗共用剪去对侧手腿指令的准备和讲解录音。保持、回位和躯干稳定提示复用已有通用原声。P16 使用原声中的仰卧、保持和回位提示，`Coach_spine_relax_move_Hug.wav` 剪自 `Coach_calibration_guide_feedback_supine_shanks.wav` 的“弯起双膝”。抱膝方向和漏抱一侧由字幕说明。

替换实录后用男女模型核对第一侧、峰值、回位、字幕和口令时序。用真实 v2 传感器输出核对正确侧、错误侧、未到位、重新校准及断流，分别标定三档和回位区。P16 核对跳过示范、校准、回放、单手漏抱、分组计次以及教练有分和自主跟练无分的两条回执。
