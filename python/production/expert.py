"""v2 inference with eight shared decoders and five private action adapters."""
from collections import Counter
from copy import deepcopy

import numpy as np
import torch
from torch import nn

from collections import deque
from scipy.spatial.transform import Rotation
from torch.nn import functional as F

from .imudino_backbone import IMUFormer

TICK_NS = 1_000_000_000 // 60
SENSORS = ("LEFT_HAND", "RIGHT_HAND", "LEFT_LOWER_LEG", "RIGHT_LOWER_LEG", "WAIST")
POSE_SLOTS = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 13, 14, 16, 17, 18, 19, 20, 21]
WINDOW = 64
Y_UP_TO_Z_UP = np.asarray([[1., 0., 0.], [0., 0., 1.], [0., -1., 0.]], np.float32)

# Order is the global template index. An adapter references its parent's decoder slot.
# (runtime action, protocol, decoder, local slot, optional parent protocol)
ROUTING = (
    ("deadbug",                    "P01", 0, 0, None),
    ("deadbug_legs_only",          "P03", 0, 1, None),
    ("birddog",                    "P04", 1, 0, None),
    ("birddog_arms_only",          "P05", 1, 1, None),
    ("birddog_legs_only",          "P06", 1, 2, None),
    ("lyingcat",                   "P07", 5, 0, None),
    ("sidebridge_left",            "P08", 4, 0, None),
    ("sidebridge_right",           "P09", 4, 1, None),
    ("crunch",                     "P10", 2, 0, None),
    ("hipthrust",                  "P11", 3, 0, None),
    ("spine_relax",                "P16", 6, 0, None),
    ("curl_up_flat",               "P12", 2, 0, "P10"),
    ("dead_bug_legs_easy",         "P17", 0, 1, "P03"),
    ("side_bridge_straight_left",  "P18", 4, 0, "P08"),
    ("side_bridge_straight_right", "P19", 4, 1, "P09"),
    ("side_leg_lift_left",         "P20", 7, 0, None),
    ("side_leg_lift_right",        "P21", 7, 1, None),
    ("curl_up_overhead",           "P22", 2, 0, "P10"),
)
PROTOCOL = {name: pid for name, pid, *_ in ROUTING}
ACTIONS = tuple(PROTOCOL.values())
ROUTES = tuple((head, slot) for _, _, head, slot, _ in ROUTING)
PARENTS = {pid: parent for _, pid, _, _, parent in ROUTING if parent}
ADAPTED = frozenset(PARENTS)
# The camera uses +Y down. Convert its global frame once, as in the desktop comparison.
CAMERA_TO_SMPL = np.diag([1., -1., -1.]).astype(np.float32)


def rot6d_to_matrix(x):
    a1 = F.normalize(x[..., :3], dim=-1)
    a2 = x[..., 3:6]
    b2 = F.normalize(a2 - (a1 * a2).sum(-1, keepdim=True) * a1, dim=-1)
    b3 = torch.cross(a1, b2, dim=-1)
    return torch.stack((a1, b2, b3), dim=-1)


def summarize(windows):
    latest = windows[:, -1].flatten(1)
    pooled = windows.reshape(len(windows), 8, 8, 5, 18).mean(2).flatten(1)
    return torch.cat((latest, pooled), dim=-1)


class Head(nn.Module):
    """The original decoder operations with the 1M widths and a local embedding table."""
    def __init__(self, dim, count):
        super().__init__()
        self.action = nn.Embedding(count, 48)
        self.encoded = nn.Sequential(nn.LayerNorm(15 * dim), nn.Linear(15 * dim, 192), nn.GELU())
        self.signal = nn.Sequential(nn.Linear(810, 160), nn.LayerNorm(160), nn.GELU())
        self.merge = nn.Sequential(nn.Linear(400, 288), nn.LayerNorm(288), nn.GELU())
        self.refine = nn.Sequential(nn.Linear(288, 288), nn.GELU(), nn.Linear(288, 288))
        self.head = nn.Sequential(nn.LayerNorm(288), nn.Linear(288, 6 * len(POSE_SLOTS)))


    def forward(self, tokens, signal, action):
        merged = self.merge(torch.cat((self.encoded(tokens), self.signal(signal), self.action(action)), dim=1))
        return self.head(merged + self.refine(merged)).reshape(len(tokens), len(POSE_SLOTS), 6)

class RoutedDecoder(nn.Module):
    def __init__(self, dim):
        super().__init__()
        counts = Counter(route[0] for action, route in zip(ACTIONS, ROUTES) if action not in ADAPTED)
        self.experts = nn.ModuleList(Head(dim, counts[i]) for i in range(len(counts)))
        self.active = self.merged = None

    @torch.no_grad()
    def select(self, index):
        expert, slot = ROUTES[index]
        pid = ACTIONS[index]
        if pid not in ADAPTED:
            return self.experts[expert], slot
        if self.active != pid:
            # Merge into a private copy once per switch, never mutate the parent decoder.
            head = deepcopy(self.experts[expert])
            weights = self.adapters[pid]
            head.action.weight[slot].copy_(weights["vector"])
            for j, key in enumerate(("merge.0", "refine.0", "refine.2", "head.1")):
                head.get_submodule(key).weight.add_(weights[f"up.{j}"] @ weights[f"down.{j}"])
            self.merged = head.eval().requires_grad_(False)
            self.active = pid
        return self.merged, slot

    def forward(self, tokens, signal, action):
        # One selected protocol per live stream, never evaluate other heads.
        head, slot = self.select(action[0].item())
        if action.numel() > 1 and not torch.all(action == action[0]):
            raise ValueError("A batch must contain one protocol")
        return head(tokens, signal, torch.full_like(action, slot))


class ExpertModel(nn.Module):
    """Share the original encoder, 18-channel summary and template reconstruction."""
    def __init__(self, ck):
        super().__init__()
        self.encoder = IMUFormer(**ck["encoder_config"])
        self.decoder = RoutedDecoder(self.encoder.dim)
        for name in ("mean", "std", "templates"):
            self.register_buffer(name, torch.as_tensor(ck[name], dtype=torch.float32))
        self.encoder.load_state_dict(ck["encoder"], strict=True)
        self.decoder.load_state_dict(ck["decoder"], strict=True)
        self.decoder.adapters = ck["adapters"]


    @torch.no_grad()
    def forward(self, windows, hz, action):
        """windows [B,64,5,18] unnormalised, hz [B], action [B] long -> pose [B,18,3,3] (Z-up)."""
        batch, width, sensors, _ = windows.shape
        absolute = windows[..., :6].transpose(1, 2).reshape(batch * sensors, width, 6)
        encoded = self.encoder({"imu_data": absolute, "freqs": hz.repeat_interleave(sensors)})["patch_tokens"]
        tokens = encoded.reshape(batch, sensors, -1, self.encoder.dim).transpose(1, 2).flatten(2)
        tokens = torch.cat((tokens[:, -1], tokens[:, -2], tokens.mean(1)), dim=-1)
        signal = summarize(((windows - self.mean) / self.std).clamp(-15, 15))
        return self.templates[action] @ rot6d_to_matrix(self.decoder(tokens, signal, action).float())


class StreamFeatures:
    """Per-sample 5x18 features; arithmetic of the Lili live client.

    ``dt_floor`` defaults to 1e-4 s, the value of the training-feature code
    for the training set; the Lili live client uses 1e-3 s, which
    changes the gyro channel on the sub-millisecond packet gaps present in training data.
    """

    def __init__(self, dt_floor=1e-4):
        self.dt_floor = dt_floor
        self.reset()

    def reset(self):
        self.prev, self.prev_t, self.gyro_state, self.reference_samples = {}, {}, {}, {}
        self.references = {}           # sensor -> reference rotation once its 30 samples are collected

    def step(self, quats_wxyz, accels, timestamp_ns):
        """quats_wxyz / accels: dicts SENSOR -> sequence (or None).  Returns float32 [5,18]."""
        rotations = {}
        for name in SENSORS:
            q = quats_wxyz.get(name)
            if q is not None:
                src = Rotation.from_quat([q[1], q[2], q[3], q[0]]).as_matrix().astype(np.float32)
                rotations[name] = np.einsum("ij,jk,kl->il", Y_UP_TO_Z_UP, src, Y_UP_TO_Z_UP.T)
        return self._step_rotations(rotations, accels, timestamp_ns)

    def step_matrices(self, matrices, accelerations, timestamp_ns):
        """Build identical features from the stream resampler's five rotation matrices.

        Args:
            matrices: Rotation matrices in SENSOR order with shape ``(5, 3, 3)``.
            accelerations: Linear accelerations in SENSOR order with shape ``(5, 3)``.
            timestamp_ns: Resampled sensor timestamp in nanoseconds.

        Returns:
            The same ``(5, 18)`` float32 features as :meth:`step`.
        """
        # WHY: The resampler already holds Rotation objects; converting through quaternions
        # and reconstructing five SciPy rotations does not add information.
        rotations = {
            name: np.einsum("ij,jk,kl->il", Y_UP_TO_Z_UP,
                            matrices[index].astype(np.float32), Y_UP_TO_Z_UP.T)
            for index, name in enumerate(SENSORS)
        }
        if all(name in self.references and name in self.prev for name in SENSORS):
            return self._step_matrices_ready(rotations, accelerations, timestamp_ns)
        accels = {name: accelerations[index] for index, name in enumerate(SENSORS)}
        return self._step_rotations(rotations, accels, timestamp_ns)

    def _step_matrices_ready(self, rotations, accelerations, timestamp_ns):
        """Update five steady-state sensors with one batched SciPy gyro conversion."""
        # WHY: After reference capture, every streamed tick contains all five sensors;
        # the five independent rotation-log calls can be evaluated as one batch.
        matrices = np.stack([rotations[name] for name in SENSORS])
        waist = rotations["WAIST"]
        yaw = float(np.arctan2(waist[1, 0], waist[0, 0]))
        canonical = np.asarray([[np.cos(yaw), np.sin(yaw), 0.],
                                [-np.sin(yaw), np.cos(yaw), 0.], [0., 0., 1.]], np.float32)
        rc = canonical @ matrices
        refs = np.stack([self.references[name] for name in SENSORS])
        rr = refs.transpose(0, 2, 1) @ rc
        previous = np.stack([self.prev[name] for name in SENSORS])
        raw = previous.transpose(0, 2, 1) @ rc
        rotvec = Rotation.from_matrix(raw).as_rotvec()
        gyro = np.empty((5, 3), np.float32)
        for index, name in enumerate(SENSORS):
            dt = max((timestamp_ns - self.prev_t[name]) / 1e9, self.dt_floor)
            gyro[index] = (.25 * (rotvec[index] / dt)
                           + .75 * self.gyro_state.get(name, np.zeros(3)))
            self.prev[name] = rc[index]
            self.prev_t[name] = timestamp_ns
            self.gyro_state[name] = gyro[index]
        aw = (Y_UP_TO_Z_UP @ np.asarray(accelerations, np.float32).T).T
        acc = (rc.transpose(0, 2, 1) @ aw[:, :, None])[:, :, 0]
        out = np.empty((5, 18), np.float32)
        out[:, 0:3], out[:, 3:6] = rc[:, :, 0], rc[:, :, 1]
        out[:, 6:9], out[:, 9:12] = rr[:, :, 0], rr[:, :, 1]
        out[:, 12:15] = np.clip(acc, -50, 50)
        out[:, 15:18] = np.clip(gyro, -8, 8)
        return out

    def _step_rotations(self, rotations, accels, timestamp_ns):
        """Update reference and gyro state from Z-up matrices and return model features."""
        out = np.zeros((5, 18), np.float32)
        waist = rotations.get("WAIST", np.eye(3, dtype=np.float32))
        yaw = float(np.arctan2(waist[1, 0], waist[0, 0]))
        canonical = np.asarray([[np.cos(yaw), np.sin(yaw), 0.], [-np.sin(yaw), np.cos(yaw), 0.], [0., 0., 1.]], np.float32)
        for i, name in enumerate(SENSORS):
            a, r = accels.get(name), rotations.get(name)
            if a is None or r is None:
                continue
            rc = canonical @ r
            samples = self.reference_samples.setdefault(name, [])
            reference = self.references.get(name)
            if reference is None:
                if len(samples) < 30:
                    samples.append(rc.copy())
                reference = Rotation.from_matrix(np.stack(samples)).mean().as_matrix().astype(np.float32)
                if len(samples) == 30:   # the mean of a fixed sample set: computed once, not every step
                    self.references[name] = reference
            rr = reference.T @ rc
            gyro = np.zeros(3, np.float32)
            if name in self.prev:
                dt = max((timestamp_ns - self.prev_t[name]) / 1e9, self.dt_floor)
                raw = self.prev[name].T @ rc
                gyro = .25 * (Rotation.from_matrix(raw).as_rotvec() / dt) + .75 * self.gyro_state.get(name, np.zeros(3))
            aw = Y_UP_TO_Z_UP @ np.asarray(a, np.float32)
            acc = rc.T @ aw
            self.prev[name], self.prev_t[name], self.gyro_state[name] = rc, timestamp_ns, gyro
            out[i] = np.concatenate([np.concatenate([rc[:, 0], rc[:, 1]]), np.concatenate([rr[:, 0], rr[:, 1]]),
                                     np.clip(acc, -50, 50), np.clip(gyro, -8, 8)]).astype(np.float32)
        return out


class StreamAdapter:
    def __init__(self, checkpoint):
        ck = torch.load(checkpoint, map_location="cpu", weights_only=True)
        if (ck.get("version") != "v2" or ck.get("training_hz") != 32 or set(ck["adapters"]) != ADAPTED
                or ck["architecture"] != "imuformer2p7m_scratch_protocol_experts_1m_template_smplx_v1"
                or tuple(ck["actions"]) != ACTIONS or tuple(ck["sensors"]) != SENSORS
                or ck["window"] != WINDOW or list(ck["pose_slots"]) != POSE_SLOTS
                or ck["routes"] != [(a, *route) for a, route in zip(ACTIONS, ROUTES)]
                or ck["templates"].shape != (len(ACTIONS), len(POSE_SLOTS), 3, 3)):
            raise ValueError(f"Invalid routed expert checkpoint: {checkpoint}")
        self.model = ExpertModel(ck).eval()
        self.rate = float(ck["training_hz"])
        self.templates = self.model.templates.numpy()
        self.action = self.root = None
        self.reset()

    def reset(self):
        self.features = StreamFeatures()
        self.window = deque(maxlen=WINDOW)
        self.tick = 0
        self.previous = None            # (tick_ns, rotations[5], accels[5,3]) of the last 60 Hz tick
        self.next_grid_ns = None

    def set_action(self, runtime_action):
        protocol = None if runtime_action is None else PROTOCOL[runtime_action]
        if protocol != self.action:
            self.action = protocol
            self.reset()

    def set_root(self, rotation):
        # Keep the learned pelvis. Waist calibration is already in the input features.
        pass

    def observe(self, quats_xyzw, accels):
        """One 60 Hz tick: quats_xyzw [5,4] (rotationReferenceAdjusted), accels [5,3] (linearAcceleration)."""
        now = self.tick * TICK_NS
        self.tick += 1
        rotations = Rotation.from_quat(np.asarray(quats_xyzw, np.float64))
        accels = np.asarray(accels, np.float64)
        if self.previous is None:
            self.previous = (now, rotations, accels)
            self.next_grid_ns = now
            self._emit(now, rotations, accels)
            self.next_grid_ns += 1e9 / self.rate
            return
        t0, r0, a0 = self.previous
        if self.next_grid_ns <= now:
            # Per-sensor scipy Slerp([0, 1], [r0, r1])(u) = r0 * exp(u * log(r0^-1 r1)); the relative
            # rotation is fixed within one tick, so it is computed once for all five sensors.
            delta = (r0.inv() * rotations).as_rotvec()
        while self.next_grid_ns <= now:
            u = (self.next_grid_ns - t0) / (now - t0)
            rot = r0 * Rotation.from_rotvec(u * delta)
            self._emit(int(round(self.next_grid_ns)), rot, a0 + (accels - a0) * u)
            self.next_grid_ns += 1e9 / self.rate
        self.previous = (now, rotations, accels)

    def _emit(self, stamp_ns, rotations, accels):
        collecting = not self.features.references
        # WHY: SciPy has already interpolated these rotations; features can consume their
        # matrices directly without a quaternion round trip for every resampled tick.
        sample = self.features.step_matrices(rotations.as_matrix(), accels, stamp_ns)
        if not self.window:
            # WHY: Viser fills a fresh 64-frame window with its first post-reset sample;
            # the real samples then replace that padding without changing the reference.
            self.window.extend([sample] * (WINDOW - 1))
        self.window.append(sample)
        self.last_sample_ns = stamp_ns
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
