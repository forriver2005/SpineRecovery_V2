# Expert36 五传感器服务

在仓库根目录设置 `PYTHONPATH` 为 `python` 目录的绝对路径。安装 Python 依赖并连接五颗传感器后，运行 `python -m production.run --host 127.0.0.1 --infer-every 2`。模型从仓库的 `Models/expert36_1m/checkpoint.pt` 加载。应用按动作选择专家，准备阶段采集穿戴和腰部参考。

`expert36.py` 负责重采样、构造 64 帧输入、选择专家和输出 SMPL 局部旋转。`frame_chain.py` 处理传感器数据和校准历史。动作后处理在 Unity 执行。

可通过 `production.mesh_replay` 和 `production.mesh_video` 查看已有记录中的姿态，通过 `production.compare_recordings` 对比采集输入和预测。手机运行资源的构建、同步和回放验证见 [五传感器说明](../../Tools/FiveImu/README.md)。
