# 阈值调用接口

程序集和命名空间均为 `SpineRecovery.Thresholds`。有独立 asmdef 的调用方添加该程序集引用。调用方解析当前动作键，模块不接收场景名、玩法名或处方对象。

## 获取动作与创建会话

```csharp
using SpineRecovery.Thresholds;

IThresholdService service = ThresholdService.Default;
const string key = "bird_dog_legs_only";
if (!service.HasAction(key)) return;
var ids = service.GetLevels(key);
var parts = service.GetParts(key);
var session = service.CreateSession(key);
```

`GetActions()` 枚举已登记动作。未知键应先用 `HasAction` 判断，直接查询或创建未知键会抛出 `ArgumentException`。不同参与者各自持有一个会话。右侧桥传入 `reflectLateral: true`。左右交替动作使用各自的目标部位。

## 传入骨骼位置

```csharp
// 合格的准备帧只捕获一次
if (!session.CaptureReference(readyPose)) return;

// 此后每个有效帧调用
var result = session.Evaluate(currentPose, "standard", "RightLowerLeg");
if (result.IsValid)
{
    float progress = result.Progress;
    bool amplitudeReached = result.IsReached;
}
```

`PoseSnapshot.Set(HumanBodyBones, Vector3)` 接受同一坐标系、同一单位下的位置。准备帧提供 Hips、Chest、Neck、左右 UpperLeg、LowerLeg、Foot 和所有已登记测量关节。无 Neck 时可提供左右 UpperArm。实时帧提供被测点、参考关节和需要的插值端点。复用快照时先 `Clear()`，避免沿用掉线关节。

Unity Humanoid 可使用 `HumanoidPoseReader.Fill(avatar, ThresholdService.Default.GetProfile(key), pose)` 构造完整快照。单部位实时测量时可传入第四个参数 `part`，每次调用会刷新快照。切换人员或重新校准后调用 `Reset()` 并重采准备帧。

## 结果

`Progress` 是沿目标向量的投影比例，保留负值和超过 1 的数值。经容差修正后达到 1 即 `IsReached`。缺少准备帧、未知档位、未知部位或无效姿态会返回 `IsValid=false` 及具体 `ErrorCode`。业务端独立检查输入时效、支撑、时间窗口和计次。动作键相同的不同会话共享一份阈值，互不共享校准状态。
