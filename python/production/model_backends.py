"""Model catalog and inference sessions for the 2.7M Small IMUDINO runtime."""

from __future__ import annotations

import importlib
import sys
from pathlib import Path
from typing import TYPE_CHECKING

import numpy as np
import torch

from production.paths import paths

if TYPE_CHECKING:
    from production.calibration import HeadingCalibration
    from production.layout import ResolvedLayout


V7SMALL_2P7M_MODEL = "v7_imuformer2p7m_joint7_20261128"
EXPERT33_MODEL = "expert33_1m"
SUPPORTED_MODELS = (V7SMALL_2P7M_MODEL, EXPERT33_MODEL)
V7SMALL_MODELS = frozenset(SUPPORTED_MODELS)
DEFAULT_MODEL = V7SMALL_2P7M_MODEL
V7SMALL_ACTIONS = (
    "birddog",
    "deadbug",
    "hipthrust",
    "lyingcat",
    "crunch",
    "sidebridge_left",
    "sidebridge_right",
)

WAIST_MODEL_FILES = {
    EXPERT33_MODEL: ("production.expert33", "expert33_1m/checkpoint.pt"),
    V7SMALL_2P7M_MODEL: ("small_imudino_2p7m", "v7_imuformer2p7m_joint7_20261128/checkpoint.pt"),
}
WAIST_MODEL_LABELS = {
    EXPERT33_MODEL: "33 sessions · 1M experts (raw)",
    V7SMALL_2P7M_MODEL: "Small IMUDINO 2.7M",
}
WAIST_CHECKPOINT_ROOT = paths.waist_checkpoint
ACTION_RUNTIME_MODELS = {action: DEFAULT_MODEL for action in V7SMALL_ACTIONS}


def rules_model_id(model_id: str, action_id: str | None) -> str:
    """Return the active model ID while action rules are selected separately.

    Args:
        model_id: Selected runtime model ID.
        action_id: Current exercise action, or ``None`` before selection.

    Returns:
        The unchanged selected model ID.
    """
    del action_id
    return model_id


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


class SmallImudinoSession:
    """Adapt raw SolarXR samples to a Small IMUDINO streaming adapter."""

    _SUPPORT_JOINTS = {
        "hipthrust": (7, 8, 16, 17),
        "bridge": (7, 8, 16, 17),
        "lyingcat": (4, 5, 20, 21),
        "supine_cat": (4, 5, 20, 21),
        "sidebridge_left": (18, 4),
        "side_plank_left": (18, 4),
        "sidebridge_right": (19, 5),
        "side_plank_right": (19, 5),
    }

    def __init__(self, layout: ResolvedLayout, adapter, heading: HeadingCalibration) -> None:
        """Initialize streaming state.

        Args:
            layout: Resolved waist-mounted five-sensor layout.
            adapter: Loaded 2.7M streaming adapter.
            heading: Runtime acceleration heading transform.
        """
        self.layout = layout
        self.adapter = adapter
        self.heading = heading
        self._action = None
        self._support_start = None
        self._body = None
        self._zero_offsets = None
        self._zero_on_next_infer = False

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
        # WHY: Both models were trained on raw adjusted rotation and raw linear acceleration.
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
        if action != self._action:
            self._action = action
            self._support_start = None
            self._zero_offsets = None
            self._zero_on_next_infer = False
        self.adapter.set_action(action)

    def arm_start_pose_zero(self) -> None:
        """Zero out the network's stationary residual on the next inference after a reset.

        So long as the wearer remains still after a start-pose reset, the output
        equals the action's standard template anchored to the calibrated waist;
        subsequent sensor motion preserves the network's relative joint deltas.
        """
        self._zero_offsets = None
        self._zero_on_next_infer = True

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
        raise RuntimeError("Small IMUDINO requires raw orientation and acceleration samples")

    def infer(self):
        """Infer the newest local SMPL pose.

        Returns:
            A ``(24, 3, 3)`` tensor of local SMPL rotations.
        """
        local = self.adapter.infer()
        if self.adapter.action is None or not self.adapter.window:
            return local
        if self._zero_on_next_infer:
            pred = local.detach().numpy().astype(np.float64)
            tmpl = self.infer_template().detach().numpy().astype(np.float64)
            offsets = np.repeat(np.eye(3, dtype=np.float64)[None], 24, axis=0)
            # Right-relative delta from the stationary reset prediction:
            # out[j](t) = tmpl[j] @ pred0[j].T @ pred[j](t)
            offsets[1:] = tmpl[1:] @ pred[1:].transpose(0, 2, 1)
            self._zero_offsets = offsets
            self._zero_on_next_infer = False
        if self._zero_offsets is not None:
            pred = local.detach().numpy().astype(np.float64)
            out = pred.copy()
            out[1:] = self._zero_offsets[1:] @ pred[1:]
            if self.adapter.root is not None:
                module = sys.modules[type(self.adapter).__module__]
                chain = np.eye(3, dtype=np.float64)
                for joint in module.ROOT_ANCHOR_CHAIN:
                    chain = chain @ out[joint]
                out[0] = self.adapter.root @ chain.T
            return torch.from_numpy(out.astype(np.float32))
        return local

    def infer_template(self):
        """Return the selected action's standard template as a local SMPL pose.

        This optional diagnostic bypasses the learned delta. Live calibration
        uses ``infer()`` throughout the hold so its feature reference remains
        the one established at the reset click.

        Returns:
            A ``(24, 3, 3)`` tensor; identity when no action is selected.
        """
        adapter = self.adapter
        if adapter.action is None:
            return torch.eye(3).repeat(24, 1, 1)
        module = sys.modules[type(adapter).__module__]
        pose = adapter.templates[module.ACTIONS.index(adapter.action)]
        local = np.repeat(np.eye(3)[None], 24, axis=0)
        if adapter.root is not None:
            chain = np.eye(3)
            for joint in module.ROOT_ANCHOR_CHAIN:
                chain = chain @ module._z_to_y(pose[module.POSE_SLOTS.index(joint)])
            local[0] = adapter.root @ chain.T
        else:
            yaw = adapter.yaws[-1] if adapter.yaws else 0.0
            heading = np.array([[np.cos(yaw), -np.sin(yaw), 0.], [np.sin(yaw), np.cos(yaw), 0.], [0., 0., 1.]])
            local[0] = module._z_to_y(heading @ pose[0])
        for i, joint in enumerate(module.POSE_SLOTS[1:], start=1):
            local[joint] = module._z_to_y(pose[i])
        return torch.from_numpy(local.astype(np.float32))

    def finish_replay(self) -> None:
        """Finish replay input; the causal adapters require no flush operation."""

    def support_translation(self, local_pose) -> np.ndarray:
        """Compute translation that keeps the action's support joints fixed.

        Args:
            local_pose: Current local SMPL pose as 24 rotation matrices.

        Returns:
            Right-handed, Y-up SMPL root translation.
        """
        support = self._SUPPORT_JOINTS.get(self._action or "")
        if support is None:
            self._support_start = None
            return np.zeros(3, dtype=np.float32)
        # Empty recurrent context emits identity, not a physical support pose.
        if np.allclose(np.asarray(local_pose), np.eye(3)[None], atol=1e-5):
            return np.zeros(3, dtype=np.float32)
        if self._body is None:
            from mobileposer.articulate.model import ParametricModel

            self._body = ParametricModel(str(paths.smpl_file))
        pose = torch.as_tensor(local_pose, dtype=torch.float32).reshape(1, 24, 3, 3)
        with torch.no_grad():
            joints = self._body.forward_kinematics(pose, calc_mesh=False)[1][0]
        point = joints[list(support)].mean(dim=0).cpu().numpy().astype(np.float32)
        if self._support_start is None:
            self._support_start = point.copy()
        return self._support_start - point


def support_translation_for_action(session: SmallImudinoSession, raw_pose, final_pose,
                                   action: str | None) -> np.ndarray:
    """Anchor bridge supports using the pose that will actually be rendered.

    Args:
        session: Streaming model with its initial support location.
        raw_pose: Network output before action-specific pose corrections.
        final_pose: Output after all contact and trunk corrections.
        action: Active exercise, or None while no exercise is active.

    Returns:
        SMPL root translation keeping the selected support joints stationary.
    """
    # WHY: Bridge contact correction moves the ankles and shoulders after
    # inference; an offset measured from raw joints would move both in world space.
    pose = final_pose if action == "hipthrust" else raw_pose
    return session.support_translation(pose)


def make_waist_session(
    model_id: str,
    resolved: ResolvedLayout,
    heading: HeadingCalibration,
    checkpoint_root: Path = WAIST_CHECKPOINT_ROOT,
    loaded=None,
) -> SmallImudinoSession:
    """Create a session for one supported model.

    Args:
        model_id: Supported runtime model ID.
        resolved: Resolved sensor layout.
        heading: Runtime heading calibration.
        checkpoint_root: Directory containing model checkpoints.
        loaded: Optional tuple returned by :func:`resolve_waist_model`.

    Returns:
        Initialized Small IMUDINO session.

    Raises:
        ValueError: The model ID or sensor order is unsupported.
    """
    _require_supported_model(model_id)
    resolved_model = loaded or resolve_waist_model(model_id, checkpoint_root)
    if resolved_model is None:
        raise ValueError(f"unsupported model: {model_id}")
    _adapter_module, _checkpoint, adapter = resolved_model
    if list(resolved.labels) != ["lw", "rw", "ls", "rs", "waist"]:
        raise ValueError("Small IMUDINO requires sensor order lw,rw,ls,rs,waist")
    return SmallImudinoSession(resolved, adapter, heading)


def model_lag_frames(model_id: str) -> int:
    """Return the causal output lag for a supported model.

    Args:
        model_id: Supported runtime model ID.

    Returns:
        Zero because both models predict the newest resampled frame.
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
    code_root = str(paths.workspace_root / "local_models" / "model_code")
    if code_root not in sys.path:
        sys.path.insert(0, code_root)
    module = importlib.import_module(adapter_module if adapter_module.startswith("production.")
                                     else f"{adapter_module}.stream_entry")
    return module.StreamAdapter(checkpoint)


def _require_supported_model(model_id: str) -> None:
    """Validate that the requested model ID is supported.

    Args:
        model_id: Model ID to validate.

    Raises:
        ValueError: The ID is not a supported model.
    """
    if model_id not in V7SMALL_MODELS:
        supported = ", ".join(SUPPORTED_MODELS)
        raise ValueError(f"unsupported model {model_id!r}; choose one of: {supported}")
