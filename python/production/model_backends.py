"""Model catalog and inference sessions for the Expert36 runtime."""

from __future__ import annotations

import importlib
from pathlib import Path
from typing import TYPE_CHECKING

import numpy as np
import torch

from production.paths import paths

if TYPE_CHECKING:
    from production.calibration import HeadingCalibration
    from production.layout import ResolvedLayout


EXPERT36_MODEL = "expert36_1m"
DEFAULT_MODEL = EXPERT36_MODEL
SUPPORTED_MODELS = (EXPERT36_MODEL,)
WAIST_MODEL_FILES = {EXPERT36_MODEL: ("production.expert36", "expert36_1m/checkpoint.pt")}
WAIST_MODEL_LABELS = {EXPERT36_MODEL: "36 sessions · 1M experts (raw)"}
WAIST_CHECKPOINT_ROOT = paths.waist_checkpoint


def input_orientation_offsets(model_id: str) -> dict[str, np.ndarray]:
    """Return orientation offsets for a supported model.

    Args:
        model_id: Selected runtime model ID.

    Returns:
        Empty mapping because the model consumes raw adjusted rotations.
    """
    _require_supported_model(model_id)
    return {}


def apply_input_offsets(model_id: str, labels: list[str], orientations: torch.Tensor) -> torch.Tensor:
    """Validate the model and return its unmodified input orientations.

    Args:
        model_id: Selected runtime model ID.
        labels: Ordered five-sensor labels.
        orientations: Sensor rotation matrices for the current frame.

    Returns:
        The original orientation tensor.
    """
    del labels
    _require_supported_model(model_id)
    return orientations


def resolve_waist_model(model_id: str, checkpoint_root: Path = WAIST_CHECKPOINT_ROOT):
    """Load the supported adapter from its checkpoint.

    Args:
        model_id: Supported runtime model ID.
        checkpoint_root: Directory containing model checkpoint directories.

    Returns:
        Adapter kind, checkpoint path, and adapter; ``None`` for an unknown ID.

    Raises:
        FileNotFoundError: The selected checkpoint is absent.
    """
    spec = WAIST_MODEL_FILES.get(model_id)
    if spec is None:
        return None
    adapter_module, relative_path = spec
    checkpoint = checkpoint_root / relative_path
    if not checkpoint.is_file():
        raise FileNotFoundError(f"{model_id} checkpoint not found: {checkpoint}")
    return adapter_module, checkpoint, _load_adapter(adapter_module, checkpoint)


class ExpertSession:
    """Adapt raw SolarXR samples to an Expert36 streaming adapter."""

    def __init__(self, layout: ResolvedLayout, adapter, heading: HeadingCalibration) -> None:
        """Initialize streaming state.

        Args:
            layout: Resolved waist-mounted five-sensor layout.
            adapter: Loaded Expert36 streaming adapter.
            heading: Runtime acceleration heading transform.
        """
        self.layout = layout
        self.adapter = adapter
        self.heading = heading
        self._support_start = None  # Calibration wire format, no support translation.

    def prepare_feature(self, quats_xyzw, accel_xyz):
        """Build the compatibility tuple consumed by the common frame chain.

        Args:
            quats_xyzw: Five adjusted quaternions in layout order.
            accel_xyz: Five raw linear-acceleration vectors in layout order.

        Returns:
            Compatibility feature, rotation matrices, and aligned acceleration.
        """
        from production.calibration import bone_orientation

        # 1. Preserve the shared frame-chain contract; the adapter consumes raw samples separately.
        orientations = bone_orientation(quats_xyzw, self.layout.labels)
        acceleration = self.heading.apply(accel_xyz)
        feature = np.concatenate(
            ((acceleration.reshape(-1) / 30.0).numpy(), orientations.reshape(-1).numpy())
        ).astype(np.float32)
        return feature, orientations, acceleration

    def observe_samples(self, samples, keys) -> None:
        """Feed the raw training fields to the model adapter.

        Args:
            samples: Current tracker sample mapping.
            keys: Tracker keys ordered by the resolved layout.
        """
        self.observe_model_input(*self.model_input(samples, keys))

    @staticmethod
    def model_input(samples, keys):
        """Return the raw per-tick model input kept for context replay.

        Args:
            samples: Current tracker sample mapping.
            keys: Tracker keys ordered by the resolved layout.

        Returns:
            ``(quats_xyzw [5,4], accels [5,3])`` float64 arrays.
        """
        # WHY: The experts were trained on raw adjusted rotation and raw linear acceleration.
        quaternions = np.asarray([samples[key].quat_xyzw for key in keys], dtype=np.float64)
        accelerations = np.asarray([samples[key].accel_xyz for key in keys], dtype=np.float64)
        return quaternions, accelerations

    def observe_model_input(self, quaternions, accelerations) -> None:
        """Advance the adapter by one 60 Hz tick of raw model input.

        Live ticks and replayed start-pose context both enter here, so a rebuilt
        session holds exactly the window and feature reference live input would.
        """
        self.adapter.observe(quaternions, accelerations)

    def set_action(self, action: str | None) -> None:
        """Select the current exercise and reset support translation on changes.

        Args:
            action: Current exercise action, or ``None`` outside an exercise.
        """
        self.adapter.set_action(action)

    def prime(self, quats_xyzw, accel_xyz) -> None:
        """Accept the common prime call without synthesizing raw history.

        Args:
            quats_xyzw: Initial quaternions, unused by the causal adapters.
            accel_xyz: Initial acceleration, unused by the causal adapters.
        """
        del quats_xyzw, accel_xyz

    def push_observation(self, feature, orientations, acceleration) -> None:
        """Update the output root from the calibrated waist orientation.

        Args:
            feature: Compatibility feature, unused by the raw adapter.
            orientations: Calibrated sensor rotation matrices.
            acceleration: Aligned acceleration, unused by the root update.
        """
        del feature, acceleration
        waist_index = self.layout.labels.index("waist")
        self.adapter.set_root(orientations[waist_index].numpy())

    def push_feature(self, feature) -> None:
        """Reject feature-only input because raw sensor samples are required.

        Args:
            feature: Feature-only input.

        Raises:
            RuntimeError: Always, because raw samples are mandatory.
        """
        del feature
        raise RuntimeError("Expert36 requires raw orientation and acceleration samples")

    def infer(self):
        """Infer the newest local SMPL pose.

        Returns:
            A ``(24, 3, 3)`` tensor of local SMPL rotations.
        """
        return self.adapter.infer()

    def finish_replay(self) -> None:
        """Finish replay input; the causal adapters require no flush operation."""

def make_waist_session(
    model_id: str,
    resolved: ResolvedLayout,
    heading: HeadingCalibration,
    checkpoint_root: Path = WAIST_CHECKPOINT_ROOT,
    loaded=None,
) -> ExpertSession:
    """Create a session for one supported model.

    Args:
        model_id: Supported runtime model ID.
        resolved: Resolved sensor layout.
        heading: Runtime heading calibration.
        checkpoint_root: Directory containing model checkpoints.
        loaded: Optional tuple returned by :func:`resolve_waist_model`.

    Returns:
        Initialized Expert36 session.

    Raises:
        ValueError: The model ID or sensor order is unsupported.
    """
    _require_supported_model(model_id)
    resolved_model = loaded or resolve_waist_model(model_id, checkpoint_root)
    if resolved_model is None:
        raise ValueError(f"unsupported model: {model_id}")
    _adapter_module, _checkpoint, adapter = resolved_model
    if list(resolved.labels) != ["lw", "rw", "ls", "rs", "waist"]:
        raise ValueError("Expert36 requires sensor order lw,rw,ls,rs,waist")
    return ExpertSession(resolved, adapter, heading)


def model_lag_frames(model_id: str) -> int:
    """Return the causal output lag for a supported model.

    Args:
        model_id: Supported runtime model ID.

    Returns:
        Zero because the model predicts the newest resampled frame.
    """
    _require_supported_model(model_id)
    return 0


def _load_adapter(adapter_module: str, checkpoint: Path):
    """Import and instantiate a local streaming adapter.

    Args:
        adapter_module: Local model-code package name.
        checkpoint: Checkpoint passed to the adapter.

    Returns:
        Loaded streaming adapter.
    """
    module = importlib.import_module(adapter_module)
    return module.StreamAdapter(checkpoint)


def _require_supported_model(model_id: str) -> None:
    """Validate that the requested model ID is supported.

    Args:
        model_id: Model ID to validate.

    Raises:
        ValueError: The ID is not a supported model.
    """
    if model_id not in SUPPORTED_MODELS:
        supported = ", ".join(SUPPORTED_MODELS)
        raise ValueError(f"unsupported model {model_id!r}; choose one of: {supported}")
