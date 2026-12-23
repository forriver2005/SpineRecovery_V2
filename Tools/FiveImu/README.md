# 手机五传感器推理

本仓库使用统一模型 `expert_1m`（v2）。`Models/expert_1m/` 下的 `checkpoint.pt` 和 `release.json` 对应一个共享编码器、八个专家、五个适配器和十八条动作路由。手机不依赖训练工程。

## 运行资源

`Tools/Build-5IMU.ps1` 负责独立构建。只更新内置运行资源时，在仓库根目录使用 Python 3.11 或更新版本运行以下命令。

```powershell
git lfs pull
$base = 'Tools/MobileInference/fiveimu-runtime-base.tgz'
$asset = 'Assets/StreamingAssets/fiveimu-runtime.tgz'
python Tools/FiveImu/package_runtime.py $base $asset
python Tools/FiveImu/verify_runtime_merge.py $base $asset
```

基础包仅保存 ARM64 依赖。构建过程从本仓库加载模型源码、权重、SMPL 资源和 SolarXR 协议，并生成独立的手机运行包。更新算法时，先在 MetaSpineModel 根目录运行 `python 04_inference/release.py --sync-mobile ../SpineRecovery_V2`，再回到移动端工程重新生成运行包。

## 推理和后处理

`model_runtime.py` 在设备上作为 `model_pose_runtime.py` 运行。服务通过本机 WebSocket 接收动作和校准命令，使用 SolarXR 的五个追踪器。60 Hz 输入按训练频率重采样，默认每两个输入时钟推理一次。输出为原始关节旋转，携带动作协议和校准会话标识。

Unity 通过 `FiveImuVmcSession` 校验模型和动作，在 `ExpertGrounding` 中贴地并选择专项处理。卧位猫使用 `LyingCatRetarget`，动态侧桥游戏使用 `SideBridgeRetarget`。臀桥使用腰部校准和幅度补偿，曲线游戏的回落、连续跟随和去抖由 `BridgeWaveHeightInput` 处理。显示和游戏计分共用处理后的高度。

### 七个预览变式

`ExpertGrounding` 以校准姿态拟合一次地面。七个预览协议使用 `PreviewRetarget` 在同一地面坐标系内修正关节，最终用实际蒙皮最低点统一贴地。首次校准成功帧的五路传感器作为参考，切换场景沿用，停止或重新校准时清除。原始模型输出保持不变。

| 协议 | 约束 |
| --- | --- |
| P12 | 稳定双脚和放平的双手，允许上身卷起 |
| P17 | 小腿角度分别控制双脚接触，腰部稳定时减弱躯干晃动 |
| P18、P19 | 由髋轴估计支撑侧，调整前臂到脚外侧的支撑线，保留模型的髋部屈伸 |
| P20、P21 | 以骨盆和前臂为支撑，双小腿倾角一致时辅助侧抬。分腿、明显翻身或信号无效时退出相应补偿 |
| P22 | 稳定双脚，双臂跟随上身 |

用 Unity 批处理入口 `ExpertGroundingCheck.RunPreviews` 做回归。环境变量 `SPINE_GROUND_INPUT` 指向回放目录，每个协议两轮，文件名形如 `P20X1net.bin`、`P20X1imu.bin`。前者每帧为 24 个 Unity 局部 xyzw 四元数，后者为帧间隔秒数和左腕、右腕、左小腿、右小腿、腰部的 5 个 xyzw 四元数，均为小端 float32。回放用前 15 帧估计静止姿态，首帧近似校准参考。检查男女预览模型、无效传感器、原始姿态未修改、地面残差和侧抬行程。

## 工作站同步

`hospital_sync.py` 将穿戴校准、起始姿态、模型参考、运行标识与会话编号写入 `calibrationSyncJson`。Unity 通过原 Android 接口把校准快照作为 `modelCalibration` 提交给 `/api/training/live-imu`。手机默认不保存原始输入记录。需要本地诊断时可显式启用 `--record-inputs`。本设置不影响工作站的采集配置。

## 验证

在具备 CPU 版 PyTorch、NumPy、SciPy 和运行依赖的环境里，使用全新目录解出手机端 Python 文件和权重。

```powershell
$testRoot = New-Item -ItemType Directory -Path (Join-Path $env:TEMP ([guid]::NewGuid()))
tar -xzf $asset -C $testRoot.FullName expert model_pose_runtime.py hospital_sync.py model-runtime-args.txt
python Tools/FiveImu/smoke_mobile_runtime.py $testRoot.FullName
$env:PYTHONPATH = (Resolve-Path python).Path
python -m unittest discover -s Tools/FiveImu -p 'test_*.py'
```

`verify_runtime_merge.py` 校验运行包内容，`smoke_mobile_runtime.py` 覆盖十八个动作的切换和姿态输出。
