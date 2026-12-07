# 鸟狗 / 死虫星轨拖尾保持版

素材来源：桌面 `圆环C_星轨光环_Unity交付.zip` 内的 `RingStar.unitypackage`，导入 `Assets/RingStar/`。PNG保持交付原图，修正导入设置为2D Sprite。未使用演示中的自动音符、自动PERFECT或固定节拍HIT。

| 游戏 | 新场景 | 动作串键 |
|---|---|---|
| 鸟狗式 · 星轨保持 | `Assets/Scenes/BirdDog_RingStar_Hold.unity` | `birddog_star_hold` |
| 死虫式 · 星轨保持 | `Assets/Scenes/DeadBug_RingStar_Hold.unity` | `deadbug_star_hold` |

两个场景已加入构建列表和动作选择页。原有往复场景、原圆环保持场景继续保留。

## 行为

- 每次教练开始伸展时生成同一对对角肢体音符，顺序与原往复版一致：右腿＋左手、左腿＋右手交替。回收、准备和循环衔接阶段不额外生成音符。
- 随机象限、出生半径和到达路径使用原往复场景的 `RhythmRingLayout` 设置；入场和入圈缓动共用 `RhythmNoteView.EvaluateHermite`。
- 使用交付包的 `rs_note_A/B/C/D.png`。网格仅拉伸尾部，音符头部尺寸不随处方时长改变。开始保持后尾部随剩余处方时间收短；时间结束音符与粒子立即清除。
- 尾长为剩余秒数×固定显示比例，20秒、30秒、45秒对应不同长度；默认30秒，继续支持既有1–600秒处方范围。超长尾部可延伸至屏幕外，不通过截短处方改变保持时间。
- 每条音符独立判断对应肢体的HIT。与原往复版共用端点几何、最低伸展幅度和难度HIT阈值；达标才高亮尾部、点亮对应区域并播放尾部粒子。姿态不符、信号缺失、暂停、退出或结束时停止并清空粒子，取消高亮；恢复达标可重新点亮。
- 保持总分仍沿用原保持版的双肢合格时间占比。单条音符HIT是肢体反馈，不能冒充整个人体姿势已达到保持计分标准。
- 原保持版的准备校准、5秒倒计时、教练示范、音乐、暂停、处方剂量、有效时间信息、结算页及分数回传继续由现有组件负责。

## 处方示例

```json
{
  "actions": [
    {"action":"birddog_star_hold","difficulty":"standard","sets":1,"reps":4,"holdSeconds":20},
    {"action":"deadbug_star_hold","difficulty":"standard","sets":2,"reps":4,"holdSeconds":45}
  ]
}
```

在对应新场景中，既有 `HipThrustPrescriptionDose.SetPrescriptionJson` 仍接收D01 V2动作ID：鸟狗8、死虫7；`holdSeconds`省略/0按30秒处理。

## 验证

- `RingStarHoldGamesVerification.Run`：两个实际新场景、独立患者骨架；D01处方20/45/省略30秒、5次循环交替、尾长与剩余时间、HIT/不达标/单肢错误/缺测/恢复/暂停/结束、真实开始与5秒倒计时、结算和回传、返回与取消。生成HIT、未命中、单肢命中、菜单、结果，以及4:3/宽屏截图。
- `AllGamePrescriptionFlowVerification.RunStarHolds`：两个新场景真实单项流程和3组混合动作串，保留真实30秒组间休息。
- `FinalScoringV2Verification.RunAdversaries`：原鸟狗/死虫往复版各20种输入回归。
- `ScoreDeliveryVerification.Run`：现有18个场景的UI/回传一致性；医生端合同脚本为 `node tools/verify-doctor-score-contract.cjs <医生端目录> <验证输出目录> 21`。

结果和截图位于 `output/ring-star-holds/`。这些为Unity回放、合成传感器与本地数据合同验证，未代替真人佩戴复测。

新场景生成入口：`Tools > Ring Star > Create BirdDog and DeadBug Hold Games`。已有场景存在时生成器会拒绝覆盖。拖尾比例可在 `RingStarHoldPresentation.tailUnitsPerSecond` 调整，它只改变显示长度，不改变处方时长。
