# 患者端动作阈值

本目录独立维护动作幅度数据、测量算法、接口与测试。`SpineRecovery.Thresholds` 程序集不依赖业务程序集。教练、游戏和处方负责人在模块外选择动作键、准备时机、姿态限制和反馈规则。

## 发布一个动作

1. 在本地 SpineFlowAdmin 的阈值编辑页选择 SMPL-X 稳定教练录制。设置唯一且稳定的动作键，允许 1 至 96 位小写字母、数字和下划线，首位不能是下划线。已有录制默认使用发布键，新录制默认采用录制 ID。更换同一动作的录制时需要沿用原业务键。
2. 确认测量部位、A 帧和简单、标准、困难三档。点击「保存并导出」。文件出现在管理员程序的 `Thresholds` 目录。保留原始录制以便复核。
3. 将完整 JSON 复制到 [Resources/ActionThresholds](Resources/ActionThresholds)，建议命名为 `<actionKey>.json`。同键更新时覆盖原文件并保留其 .meta。新增时一并提交 Unity 生成的 .meta。键取自 JSON，文件名只用于管理。
4. 执行独立验证。交付动作键、部位和难度。场景团队通过[公共接口](Documentation/API.md)接入。阈值文件不登记课程、菜单、处方或场景。

[当前动作清单](Documentation/ActionCatalog.md)记录测量约定。[业务接入说明](../../docs/PatientThresholds.md)记录旧调用兼容性和场景集成测试。

## 数据约定

- 保留 `schemaVersion=2` 的来源、档位和位移，新增 `bindingVersion=1`。管理员导出 `actionKey`、`referenceFrame`、`measurementPoints`、`measurementType`、`normalization`、`calculation` 和 `tolerance`。患者端直接读取，不需要录制库或导入器。
- 目前支持 `smplx.stable.v1` 的单片段、关节相对位移、身体尺度归一化和向量投影。每个点使用 `joint` 相对 `referenceJoint` 的位置，可通过 `endJoint` 和 `fraction` 插值。左右交替的主侧和镜像侧须为不同部位。
- `ThresholdService.Default` 首次使用时扫描内置资源。生产环境跳过非法记录并报告警告，重名的有效动作键全部停用，其他键保持可用。独立测试遇到任一错误立即失败。
- 设备目录 `Application.persistentDataPath/Thresholds/<actionKey>.json` 仅覆盖已注册动作。保留旧版无绑定文件的兼容校验。动作来源、起始姿态或测量定义变化时应重新发布内置资源。应用重启后重新读取。已有运行中的会话不受文件替换影响。

## 独立验证

在患者端项目根目录用对应 Unity 编辑器运行。测试使用合成骨骼输入，无需打开场景、连接设备或准备原片。

```powershell
& $unityEditor -batchmode -quit -projectPath $PWD -executeMethod ThresholdContractVerification.Run -logFile "$PWD/output/threshold-contract.log"
```

测试逐项检查主侧、镜像部位、各档边界、不同坐标和体型、异常输入、会话隔离、无场景动作、重复键与不支持的算法。业务集成测试入口为 `UnifiedThresholdVerification.RunRegression`。
