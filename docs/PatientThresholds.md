# 患者端动作阈值

六个基础动作和四项独立课程各自使用一份 `ActionThresholds.Profile`，教练和对应游戏按同一难度 ID 读取目标。每个测量器独立保存患者起始姿态、坐标变换和尺度。动作幅度按归一化位移在目标向量上的投影判断。卧位猫保留原有的 0.0002 浮点误差修正，鸟狗保留对侧肢体比较。节奏、保持时长、追踪质量、姿态约束和计分仍由各自的流程处理。

## 更新已支持动作

在患者端停止运行时，把管理员导出的完整 JSON 复制到 `Application.persistentDataPath/Thresholds/`，按表重命名。每个动作独立更新。无需编辑 Unity 场景或修改管理员工程。

| 文件名 | 管理员动作 | 患者端内置资源 | 适用场景 |
| --- | --- | --- | --- |
| bird_dog.json | smplx_p04，v1 左手右腿为主（兼容 v2 右手左腿为主），起始帧 123 | CoachMotions/BirdDogThresholds | 普通、星轨保持、三段保持 |
| cat_camel.json | smplx_p07，v2，起始帧 139 | CoachMotions/LyingCatThresholds | 星轨敲鼓、保持 |
| side_bridge.json | smplx_p08，v2，起始帧 142 | CoachMotions/SideBridgeThresholds | 左右侧动态、左右侧保持 |
| hip_thrust.json | smplx_p11，v2，起始帧 138 | CoachMotions/HipThrustThresholds | 曲线跟随、保持 |
| curl_up.json | smplx_p10，v2，起始帧 136 | CoachMotions/CrunchThresholds | 星轨敲鼓、保持 |
| dead_bug.json | smplx_p01，v2，起始帧 116 | CoachMotions/DeadBugThresholds | 普通、星轨保持、三段保持 |
| spine_relax.json | 放松脊柱 P16，v1，起始帧 173 | CoachMotions/SpineRelaxThresholds | 教练、AppShell 自主跟练 |
| bird_dog_arms_only.json | 鸟狗只动手 P05，v1，起始帧 130 | CoachMotions/BirdDogArmsOnlyThresholds | 单手教练 |
| bird_dog_legs_only.json | 鸟狗只动腿 P06，v1，起始帧 153 | CoachMotions/BirdDogLegsOnlyThresholds | 单腿教练 |
| dead_bug_legs_only.json | 死虫只动腿 P03，v1，起始帧 162 | CoachMotions/DeadBugLegsOnlyThresholds | 单腿教练 |

四项课程使用独立的 v1 录制。P05 测量腕点，P03、P06 和 P16 测量膝点（LowerLeg），都相对髋部。P05 先左手，P03、P06 先右腿，第二侧读取镜像目标。P16 两膝分别读取各自的目标，还需双手抱膝。准备位、支撑、对侧稳定和回位计次的要求见[课程说明](coach-mode-redesign/21-coach-motion-integration.md)。单肢变式的配套游戏仍使用基础动作阈值。

十项均采用 SMPL-X，阈值格式 schemaVersion 为 2。鸟狗按 actionVersion 校验主侧，两个版本使用同一录制哈希，按部位名称读取向量。患者端以准备姿态的骨盆至颈部距离加双腿平均骨长归一化，并将目标部位运动转换至录制起始姿态的坐标系。模型未映射颈骨时，以左右上臂根部的中点估算颈部位置。其余五个基础动作的 actionVersion 必须为 2。组合鸟狗和死虫的手相对髋部测量，腿部取膝至脚的 70% 位置。卷腹和卧位猫测量胸部相对髋部的位移，臀桥和侧桥测量髋部相对胸部的位移。右侧桥在身体坐标系内镜像后使用左侧目标。侧桥的阈值来自管理员左侧桥 P08 录制，与旧游戏示范片段不同。旧片段部分循环的幅度不足以达到新困难档，不能据此推定示范回放一定满分。曲线跟随在保持段同时检查高度目标和轨道命中。

只调整同一录制的目标向量或新增档位时只需替换对应 JSON。切换录制、起始姿态、部位或测量方式时，需要重新验证并登记对应的坐标和骨骼绑定。

每个动作首次读取时检查外部文件，之后跨场景复用，重启应用后才重新读取。缺少文件使用内置版本。格式、录制来源、部位或难度校验失败时记录警告并使用该动作内置版本。外部文件应由受信任的部署流程写入。录制哈希用来检查录制兼容性，不能验证发布者身份。本阶段没有远程同步、历史版本回滚或导入界面。

## 扩展难度

保留 simple、standard、hard 三个基础档位。原有“简单、标准或中等、困难”以及“难度 1、难度 2、难度 3”按名称兼容。每个额外档位优先使用唯一的 `levelId`，缺省时按 `name` 原文匹配。用名称作为 ID 时更名会影响已有计划。数组顺序不影响查找。

例如复制完整的某档目标，设置 `"levelId": "advanced"`、`"name": "进阶"`，再按录制数据调整目标。教练和游戏处方的 `level` 都填 `advanced`，独立游戏计划的 `difficulty` 也可使用该 ID。漏配或不同档位的处方无法通过校验。原有三档选择按钮保持不变。额外档位沿用中等的动画和时间预设，位移目标独立取自该档 JSON。

## 扩展动作

在 `ActionThresholds.Registry` 添加录制绑定、基础动作键和已登记的玩法变体。核对动作版本、起始帧、分段、录制哈希、部位和镜像。新增测量器负责生成与录制相同坐标和尺度下的位移，教练与游戏调用同一个测量器与 Profile.Measure。新类型的判定或不同的骨骼测量仍需专门适配。

## 验证

关闭 Unity 项目，在项目根目录运行对应版本的编辑器。验证默认资源时设备目录应无自定义覆盖。测试会在编辑器中切换场景，使用批处理运行。

```powershell
& $unityEditor -batchmode -quit -projectPath $PWD -executeMethod UnifiedThresholdVerification.Run -logFile "$PWD/output/unified-check.log"
```

日志应包含 `UNIFIED THRESHOLDS PASS`、`BIRDSIM PASS` 和 `CATSIM PASS`。八个男女课程场景应各输出一次 `LESSON THRESHOLDS PASS`。设置 `MOTION_LIBRARY` 可追加十份录制的骨骼向量校验。若只校验新增四份录制，设置该变量后单独执行 `ThresholdSourceVerification.VerifyLessonBakes`。每个动作按阈值文件中的 actionId 和 actionVersion 读取 `<ID>/<actionVersion>/motion.json` 和 `<ID>/<actionVersion>/coach.bin`。场景边界测试另用原有 Unity 录制库中的死虫、臀桥和卷腹起始姿态，按新目标向量验证达标判定。
