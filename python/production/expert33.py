"""Raw 33-session MoE inference for the mobile five-IMU stream."""
from collections import Counter

import numpy as np
import torch
from torch import nn

from small_imudino_2p7m.runtime_model import (
    IMUFormer, JointDecoder, POSE_SLOTS, SENSORS, SmallJointModel, WINDOW, Y_UP_TO_Z_UP,
)
from small_imudino_2p7m.stream_entry import StreamAdapter as BaseStream

# Unity scene action -> global template ID. The two sides share a decoder, not an embedding.
PROTOCOL = {
    "deadbug": "P01", "birddog": "P04", "lyingcat": "P07",
    "sidebridge_left": "P08", "sidebridge_right": "P09", "crunch": "P10", "hipthrust": "P11",
    "deadbug_legs_only": "P03", "birddog_arms_only": "P05", "birddog_legs_only": "P06",
    "spine_relax": "P16",
}
ACTIONS = ("P01", "P03", "P04", "P05", "P06", "P07", "P08", "P09", "P10", "P11", "P16")
ROUTES = ((0, 0), (0, 1), (1, 0), (1, 1), (1, 2), (5, 0), (4, 0), (4, 1), (2, 0), (3, 0), (6, 0))
# The camera uses +Y down. Convert its global frame once, as in the desktop comparison.
CAMERA_TO_SMPL = np.diag([1., -1., -1.]).astype(np.float32)


class Head(JointDecoder):
    """The original decoder operations with the 1M widths and a local embedding table."""
    def __init__(self, dim, count):
        nn.Module.__init__(self)
        self.action = nn.Embedding(count, 48)
        self.encoded = nn.Sequential(nn.LayerNorm(15 * dim), nn.Linear(15 * dim, 192), nn.GELU())
        self.signal = nn.Sequential(nn.Linear(810, 160), nn.LayerNorm(160), nn.GELU())
        self.merge = nn.Sequential(nn.Linear(400, 288), nn.LayerNorm(288), nn.GELU())
        self.refine = nn.Sequential(nn.Linear(288, 288), nn.GELU(), nn.Linear(288, 288))
        self.head = nn.Sequential(nn.LayerNorm(288), nn.Linear(288, 6 * len(POSE_SLOTS)))


class RoutedDecoder(nn.Module):
    def __init__(self, dim):
        super().__init__()
        counts = Counter(expert for expert, slot in ROUTES)
        self.experts = nn.ModuleList(Head(dim, counts[i]) for i in range(len(counts)))

    def forward(self, tokens, signal, action):
        # One selected protocol per live stream, never evaluate other heads.
        expert, slot = ROUTES[action.item()]
        return self.experts[expert](tokens, signal, torch.full_like(action, slot))


class ExpertModel(SmallJointModel):
    """Share the original encoder, 18-channel summary and template reconstruction."""
    def __init__(self, ck):
        nn.Module.__init__(self)
        self.encoder = IMUFormer(**ck["encoder_config"])
        self.decoder = RoutedDecoder(self.encoder.dim)
        for name in ("mean", "std", "templates"):
            self.register_buffer(name, torch.as_tensor(ck[name], dtype=torch.float32))
        self.encoder.load_state_dict(ck["encoder"], strict=True)
        self.decoder.load_state_dict(ck["decoder"], strict=True)


class StreamAdapter(BaseStream):
    def __init__(self, checkpoint):
        ck = torch.load(checkpoint, map_location="cpu", weights_only=True)
        if (ck["architecture"] != "imuformer2p7m_scratch_protocol_experts_1m_template_smplx_v1"
                or tuple(ck["actions"]) != ACTIONS or tuple(ck["sensors"]) != SENSORS
                or ck["window"] != WINDOW or list(ck["pose_slots"]) != POSE_SLOTS
                or ck["routes"] != [(a, *route) for a, route in zip(ACTIONS, ROUTES)]
                or ck["templates"].shape != (len(ACTIONS), len(POSE_SLOTS), 3, 3)):
            raise ValueError(f"Invalid expert33 checkpoint: {checkpoint}")
        self.model = ExpertModel(ck).eval()
        self.rate = float(ck["training_hz"])
        self.templates = self.model.templates.numpy()
        self.action = self.root = None
        self.reset()

    def set_action(self, runtime_action):
        protocol = None if runtime_action is None else PROTOCOL[runtime_action]
        if protocol != self.action:
            self.action = protocol
            self.reset()

    def set_root(self, rotation):
        # Keep the learned pelvis. Waist calibration is already in the input features.
        pass

    def _emit(self, stamp_ns, rotations, accels):
        collecting = not self.features.references
        super()._emit(stamp_ns, rotations, accels)
        if collecting and len(self.features.references) == len(SENSORS):
            # prepare.py uses one fixed first-30 reference even for early/padded samples.
            refs = np.stack([self.features.references[s] for s in SENSORS])
            for sample in self.window:
                axes = sample[:, :6].reshape(5, 2, 3)
                sample[:, 6:12] = (axes @ refs).reshape(5, 6)

    def infer(self):
        if self.action is None or not self.window:
            return torch.eye(3).repeat(24, 1, 1)
        windows = torch.from_numpy(np.stack(self.window)[None])
        pose = self.model(windows, torch.tensor([self.rate], dtype=torch.float32),
                          torch.tensor([ACTIONS.index(self.action)])).numpy()[0]
        local = np.repeat(np.eye(3, dtype=np.float32)[None], 24, axis=0)
        local[POSE_SLOTS] = Y_UP_TO_Z_UP.T @ pose @ Y_UP_TO_Z_UP
        local[0] = CAMERA_TO_SMPL @ local[0]
        return torch.from_numpy(local)
