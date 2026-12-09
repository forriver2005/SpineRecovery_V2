# Production runtime

The production runtime supports one local model:

- `v7_imuformer2p7m_joint7_20261128` from `local_models/model_code/small_imudino_2p7m`

Start the default 2.7M model with the browser viewer (including raw IMU replay):

```powershell
conda activate mobileposer
python -m production.run --web
```

`--v7-2p7m` remains as a command alias for existing launch scripts.

`model_backends.py` owns the model catalog and adapter loading. SolarXR
input, action calibration, JSONL recording/replay, and Unity/Web output remain
model-independent runtime components.
