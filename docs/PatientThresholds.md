# 患者端动作阈值

六个基础动作各自使用一份 `ActionThresholds.Profile`，教练和对应游戏按同一难度 ID 读取目标。每个测量器独立保存患者起始姿态、坐标变换和尺度。动作幅度按归一化位移在目标向量上的投影判断。卧位猫保留原有的 0.0002 浮点误差修正，鸟狗保留对侧肢体比较。节奏、保持时长、追踪质量、姿态约束和计分仍由各自的流程处理。

## 更新已支持动作

在患者端停止运行时，把管理员导出的完整 JSON 复制到 `Application.persistentDataPath/Thresholds/`，按表重命名。每个动作独立更新。无需编辑 Unity 场景或修改管理员工程。

| 文件名 | 管理员动作 | 患者端内置资源 | 适用游戏 |
| --- | --- | --- | --- |
| bird_dog.json | 1，v1，起始帧 0 | CoachMotions/BirdDogThresholds | 普通、星轨保持、三段保持 |
| cat_camel.json | smplx_p07，v2，起始帧 128 | CoachMotions/LyingCatThresholds | 星轨敲鼓、保持 |
| side_bridge.json | 3，v1，起始帧 44 | CoachMotions/SideBridgeThresholds | 左右侧动态、左右侧保持 |
| hip_thrust.json | 5，v1，起始帧 0 | CoachMotions/HipThrustThresholds | 曲线跟随、保持 |
| curl_up.json | 6，v2，起始帧 966 | CoachMotions/CrunchThresholds | 星轨敲鼓、保持 |
| dead_bug.json | 7，v1，起始帧 212 | CoachMotions/DeadBugThresholds | 普通、星轨保持、三段保持 |

卧位猫采用 SMPL-X P07 v2 的胸部相对骨盆位移。患者端以准备姿态的骨盆至颈部距离加双腿平均骨长归一化，并将胸部运动转换至录制起始姿态的坐标系。模型未映射颈骨时，以左右上臂根部的中点估算颈部位置。旧版 2 号骨盆目标与新版本不兼容。死虫的手相对髋部测量，腿部取膝至脚的 70% 位置。卷腹测量胸部相对髋部的位移，臀桥和侧桥测量髋部相对胸部的位移。右侧桥在身体坐标系内镜像后使用左侧目标。侧桥的阈值来自管理员 3 号录制，与旧游戏示范片段不同。旧片段部分循环的幅度不足以达到新困难档，不能据此推定示范回放一定满分。曲线跟随在保持段同时检查高度目标和轨道命中。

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

日志应包含 `UNIFIED THRESHOLDS PASS`、`BIRDSIM PASS` 和 `CATSIM PASS`。可通过原有的 `BIRD_RECORDING` 环境变量附加原始录制回放。运行前将 `MOTION_LIBRARY` 设为包含 `smplx_p07/2/motion.json`、`smplx_p07/2/coach.bin`、`3/1/3_v1.motion.json`、`5/1/5_v1.motion.json`、`6/2/6_v2.motion.json` 和 `7/1/7_v1.motion.json` 的录制库根目录，可核对卧位猫原始骨骼位移，并追加其余四个动作的原始帧回放和场景判定测试。
