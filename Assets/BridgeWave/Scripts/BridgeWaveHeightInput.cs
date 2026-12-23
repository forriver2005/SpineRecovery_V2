using UnityEngine;

namespace BridgeWave
{
    // Pose samples arrive independently of the display. Measure once per pose,
    // then advance one shared height for rendering and judging every game frame.
    internal sealed class WaveHeightFilter
    {
        float value, velocity, target, lead, age, previous, direction;
        bool ready;
        float peakWaist, priorLift, restWaist;
        bool returned;

        internal void Reset() => ready = false;

        float FloorCorrected(float raw, float? waistDegrees)
        {
            // A small residual in the torso estimate is common after lowering.
            // Keep a continuous exit from rest, also when the waist is unavailable.
            float baseHeight = raw * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.09f, .16f, raw));
            if (!waistDegrees.HasValue || waistDegrees.Value < -12f || waistDegrees.Value > 55f)
            {
                priorLift = 0f;
                return baseHeight;
            }

            float angle = waistDegrees.Value;
            // Require two elevated samples with matching torso motion. No
            // knowledge of the track, score or elapsed repetition time.
            float lift = raw >= .48f && angle >= 9f ? angle : 0f;
            float confirmed = Mathf.Min(lift, priorLift);
            priorLift = lift;
            if (confirmed > 0f)
            {
                if (returned) peakWaist = 0f;
                returned = false;
                peakWaist = Mathf.Max(peakWaist, confirmed);
            }
            // Only a real descent close to the calibrated mat can set the
            // next rest angle. Never redefine a half hold as the new zero.
            float floor = .75f;
            if (peakWaist > 0f)
            {
                float band = Mathf.Clamp(.2f * peakWaist, 2f, 5.5f);
                if (!returned && angle <= band && raw <= .42f)
                {
                    returned = true;
                    restWaist = angle;
                }
                if (returned)
                {
                    restWaist = Mathf.Min(restWaist, angle);
                    floor = Mathf.Clamp(restWaist + 1.35f, .75f, band + .5f);
                }
                else floor = band;
            }
            // Blend back to the torso estimate as the waist rises. If the
            // sensors disagree strongly, keep the raised torso visible.
            float rise = Mathf.InverseLerp(floor, floor + 4f, angle);
            float raised = Mathf.InverseLerp(.42f, .65f, raw);
            return Mathf.Min(baseHeight, Mathf.SmoothStep(0f, 1f, Mathf.Max(rise, raised)));
        }

        internal void Sample(float raw, float? waistDegrees, float seconds)
        {
            if (!ready || seconds > .25f)
            {
                peakWaist = priorLift = restWaist = 0f;
                returned = false;
            }
            raw = FloorCorrected(Mathf.Clamp01(raw), waistDegrees);
            age = 0f;
            if (!ready || seconds > .25f)
            {
                ready = true;
                direction = lead = velocity = 0f;
                previous = target = value = raw;
                return;
            }

            // Only reject implausible isolated jumps. Gradual motion, including
            // direction changes, does not have to clear a movement threshold.
            float dt = Mathf.Clamp(seconds, 1f / 60f, .1f);
            float jump = Mathf.Max(.24f, dt * 6f);
            float next = Mathf.Abs(raw - target) > jump && Mathf.Abs(raw - previous) > jump
                ? target : raw;
            // Consistent slow changes deserve the same response as a fast
            // lift. Alternating noise cancels out in this direction estimate.
            float sign = Mathf.Clamp((next - previous) / (.12f * dt), -1f, 1f);
            direction = Mathf.Lerp(direction, sign, 1f - Mathf.Exp(-dt / .085f));
            previous = raw;
            // Give small changes a long time constant only when settled.
            // A sustained slow lift still moves on every sample and can build
            // speed without crossing a hard release threshold.
            float change = Mathf.Max(Mathf.Abs(next - target), .08f * Mathf.Abs(velocity));
            change = Mathf.Max(change, .10f * Mathf.Abs(direction));
            float response = Mathf.SmoothStep(1f - Mathf.Exp(-dt / .47f), 1f,
                Mathf.InverseLerp(.04f, .095f, change));
            if (next > 0f && next < 1f) next = Mathf.Lerp(target, next, response);
            float rate = (next - target) / dt;
            // A small bounded lead during sustained motion offsets damping.
            // Fade it between samples so a stopped stream never drifts away.
            float trend = Mathf.Sign(rate) * Mathf.Min(Mathf.Abs(rate), Mathf.Max(0f, Mathf.Sign(rate) * velocity));
            lead = Mathf.Clamp(trend * .024f, -.08f, .08f);
            target = next;
        }

        internal float Advance(float seconds)
        {
            if (!ready || seconds <= 0f) return ready ? value : 0f;
            float dt = Mathf.Min(seconds, .05f);
            float goal = Mathf.Clamp01(target + lead * Mathf.Clamp01(1f - age / .05f));
            float motion = Mathf.Max(Mathf.Abs(goal - value), .06f * Mathf.Abs(velocity));
            float damping = Mathf.SmoothStep(.085f, .043f, Mathf.InverseLerp(.015f, .095f, motion));
            value = Mathf.SmoothDamp(value, goal, ref velocity, damping, 4.5f, dt);
            age += seconds;
            if (target == 0f && value < .009f) value = velocity = 0f;
            if (target == 1f && value > .999f) { value = 1f; velocity = 0f; }
            return Mathf.Clamp01(value);
        }
    }

    /// <summary>Shared dynamic bridge progress for 5IMU, with legacy VMC input kept separate.</summary>
    [DefaultExecutionOrder(200)]
    public sealed class BridgeWaveHeightInput : MonoBehaviour
    {
        public const float QualifiedHeight = 1f;
        public const int Port = FiveImuVmcSession.Port;
        public const float CalibrationSeconds = 1.5f;
        public Animator patient;
        public AvatarMotionSource motion;
        [Tooltip("Standard low-to-high excursion sampled on this patient avatar, in leg-length units.")]
        public float referenceHeightSpan;
        public float lowHeight, highHeight;
        public bool Calibrated { get; private set; }
        public bool Calibrating { get; private set; }
        public bool Fresh { get; private set; }
        internal bool UsesFiveImu => FiveImuVmcSession.UsesModel(gameObject.scene);
        readonly HipThrustHoldGeometry geometry = new HipThrustHoldGeometry();
        readonly WaveHeightFilter waveFilter = new WaveHeightFilter();
        ExpertGrounding lastSource;
        int lastPose, lastRenderFrame = -1;

        readonly RecordedThresholdPose target = new RecordedThresholdPose(ActionThresholds.Hip);
        string level;
        internal bool TargetReached { get; private set; }

        internal void EndThreshold()
        {
            level = null;
            target.Reset();
            TargetReached = false;
        }

        internal void BeginThreshold(string id)
        {
            level = id;
            target.Reset();
            TargetReached = false;
            if (Valid) target.Capture(patient);
        }

        internal void ResetWaveHeight()
        {
            lastSource = null;
            lastRenderFrame = -1;
            waveFilter.Reset();
        }
        internal HipThrustHoldGeometry Geometry => geometry;
        bool targetsReady;

        void Start()
        {
            if (!UsesFiveImu) return;
            var flow = GetComponent<BridgeWaveFollowController>();
            targetsReady = geometry.CaptureTargets(flow.coachPreview.animator, patient,
                flow.game.standardTrack.source, "hipthrust_routine");
            if (!targetsReady) Debug.LogError("Cannot sample the recorded bridge targets.", this);
        }
        public bool PoseReady => Fresh && SupineGameCalibration.IsLying(patient);
        public float CalibrationProgress => Mathf.Clamp01(stableSeconds / CalibrationSeconds);
        public float Height { get; private set; }
        public float RawHeight { get; private set; }
        public bool AboveQualifiedHeight => Valid && (UsesFiveImu ? Height >= QualifiedHeight : RawHeight > highHeight);
        public string Message { get; private set; } = "请连接动作传感器，再进行躺姿校准";
        public bool Valid => Fresh && Calibrated;
        public bool CanStart => Fresh && Calibrated && !Calibrating;
        public bool EditingAllowed { get; set; } = true;
        float pendingSeconds, stableSeconds, minimumHeight, maximumHeight, sumHeight;
        int samples, lastSampleFrame = -1;
        string calibrationHint;
        readonly HumanBodyBones[] stableBones = { HumanBodyBones.Hips, HumanBodyBones.Chest,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg,
            HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg };
        readonly Quaternion[] firstRotations = new Quaternion[6];

        void Awake()
        {
            if (patient == null) return;
            patient.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            var host = new GameObject("Bridge Wave VMC Input");
            host.transform.SetParent(transform, false);
            host.SetActive(false);
            var receiver = host.AddComponent<EVMC4U.ExternalReceiver>();
            var server = host.AddComponent<uOSC.uOscServer>();
            motion = host.AddComponent<AvatarMotionSource>();
            var bridge = host.AddComponent<VmcGameModeSourceBridge>();
            receiver.Model = patient.gameObject;
            receiver.RootPositionSynchronize = receiver.RootRotationSynchronize = receiver.RootScaleOffsetSynchronize = false;
            receiver.BonePositionSynchronize = false;
            receiver.BonePositionFilterEnable = receiver.BoneRotationFilterEnable = false;
            server.UseLoopbackInput(Port);
            receiver.ConfigureCalibratedModelInput();
            motion.Configure(patient); bridge.Configure(receiver, motion);
            host.SetActive(true);
        }
        public static bool TryHeight(Animator animator, out float value)
        {
            value = 0;
            if (animator == null || !animator.isHuman) return false;
            var hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            var left = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
            var right = animator.GetBoneTransform(HumanBodyBones.RightFoot);
            var thigh = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
            var knee = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
            if (hips == null || left == null || right == null || thigh == null || knee == null) return false;
            float length = Vector3.Distance(thigh.position, knee.position) + Vector3.Distance(knee.position, left.position);
            if (length < .01f) return false;
            value = (hips.position.y - (left.position.y + right.position.y) * .5f) / length;
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
        public static float LimitToQualifiedHeight(float normalizedHeight) => Mathf.Min(normalizedHeight, QualifiedHeight);
        public static float NormalizeHeight(float measured, float low, float high)
        {
            float span = high - low;
            if (float.IsNaN(measured) || float.IsInfinity(measured) || span < .05f) return 0;
            return LimitToQualifiedHeight((measured - low) / span);
        }
        public void Read() => ReadFrame(Time.frameCount, Time.unscaledDeltaTime);

        float ProjectedHeight()
        {
            if (!target.Sample(patient,level,out float p)) { Fresh=false; return 0; }
            TargetReached=p>=ActionThresholds.Target;
            return Mathf.Clamp01(p);
        }

        internal void ReadFrame(int renderFrame, float elapsed)
        {
            TargetReached=false;
            if (UsesFiveImu)
            {
                Calibrated = targetsReady && FiveImuVmcSession.HasCalibration(gameObject.scene);
                Fresh = motion != null && motion.HasFreshFrame && FiveImuVmcSession.IsReady(gameObject.scene);
                if (!Valid)
                {
                    ResetWaveHeight();
                    Height = 0f;
                }
                else
                {
                    float progress = level == null ? geometry.ReadProgress(patient) : ProjectedHeight();
                    var source = FiveImuVmcSession.BridgeSource(patient);
                    if (source == null)
                    {
                        ResetWaveHeight();
                        Height = progress;
                    }
                    else
                    {
                        if (source != lastSource) ResetWaveHeight();
                        if (source != lastSource || lastPose != source.PoseFrame)
                        {
                            lastSource = source;
                            lastPose = source.PoseFrame;
                            waveFilter.Sample(progress,
                                source.WaistExcursion, source.PoseSeconds);
                        }
                        if (renderFrame != lastRenderFrame)
                        {
                            lastRenderFrame = renderFrame;
                            Height = waveFilter.Advance(elapsed);
                        }
                    }
                }
                if (TargetReached) Height=QualifiedHeight;
                Message = !targetsReady ? "标准动作参考缺失" :
                    !Valid ? "请完成准备并等待姿态数据" :
                    AboveQualifiedHeight ? "已达到标准高度 · 小球保持在上限" : "准备完成 · 臀部高度控制小球";
                return;
            }

            float measured = RawHeight;
            Fresh = motion != null && motion.HasFreshFrame && TryHeight(patient, out measured);
            RawHeight = measured;
            if (Fresh && Calibrated) Height = level == null ? NormalizeHeight(RawHeight, lowHeight, highHeight) : ProjectedHeight();
            Message = !Fresh ? "未收到动作传感器信号，请连接设备" :
                referenceHeightSpan < .05f ? "标准动作参考缺失，请重新生成场景" :
                Calibrating ? !PoseReady ? "请仰卧屈膝、臀部放平，保持不动" :
                    stableSeconds > 0 ? $"躺姿校准中 · 保持不动 {CalibrationSeconds - stableSeconds:0.0} 秒" : calibrationHint :
                !Calibrated ? "传感器已连接 · 请仰卧屈膝，点击「躺姿校准」" :
                AboveQualifiedHeight ? "已达到标准高度 · 小球保持在上限" :
                "躺姿校准完成 · 臀部高度控制小球";
        }
        void LateUpdate()
        {
            // BridgeWaveFollowController reads the model once before advancing the game.
            if (UsesFiveImu) return;
            Read();
            StepCalibration(Time.unscaledDeltaTime);
        }
        public void BeginCalibration()
        {
            if (!EditingAllowed) return;
            if (UsesFiveImu) return;
            Read();
            if (!Fresh || referenceHeightSpan < .05f) return;
            Calibrated = false; Calibrating = true; Height = 0;
            ResetSamples();
            calibrationHint = "请保持臀部放平，等待校准完成";
            Read();
        }
        internal void InvalidateCalibration()
        {
            ResetWaveHeight();
            CancelCalibration();
            Calibrated = false;
        }
        public void CancelCalibration()
        {
            Calibrating = false;
            ResetSamples();
        }
        void ResetSamples()
        {
            pendingSeconds = stableSeconds = sumHeight = 0;
            samples = 0;
            lastSampleFrame = -1;
        }
        void StepCalibration(float deltaTime)
        {
            if (!Calibrating || !EditingAllowed) return;
            if (!PoseReady || deltaTime > .1f)
            {
                ResetSamples();
                return;
            }
            // Re-reading the last network frame cannot complete a calibration.
            pendingSeconds += Mathf.Max(0, deltaTime);
            if (lastSampleFrame == motion.LastPacketframeCounterInFrame) return;
            if (pendingSeconds > .1f) { ResetSamples(); return; }
            lastSampleFrame = motion.LastPacketframeCounterInFrame;
            bool moved = false;
            if (samples > 0)
            {
                moved = Mathf.Max(maximumHeight, RawHeight) - Mathf.Min(minimumHeight, RawHeight) > .015f;
                for (int i = 0; i < stableBones.Length; i++)
                {
                    var bone = patient.GetBoneTransform(stableBones[i]);
                    if (bone != null && Quaternion.Angle(bone.rotation, firstRotations[i]) > 8f) moved = true;
                }
            }
            if (moved)
            {
                ResetSamples();
                calibrationHint = "检测到移动 · 请保持臀部放平，重新计时";
                Read();
                return;
            }
            if (samples == 0)
            {
                minimumHeight = maximumHeight = RawHeight;
                for (int i = 0; i < stableBones.Length; i++)
                {
                    var bone = patient.GetBoneTransform(stableBones[i]);
                    if (bone != null) firstRotations[i] = bone.rotation;
                }
            }
            minimumHeight = Mathf.Min(minimumHeight, RawHeight);
            maximumHeight = Mathf.Max(maximumHeight, RawHeight);
            sumHeight += RawHeight;
            samples++;
            stableSeconds += pendingSeconds;
            pendingSeconds = 0;
            if (stableSeconds >= CalibrationSeconds && samples >= 15)
            {
                lowHeight = sumHeight / samples;
                highHeight = lowHeight + referenceHeightSpan;
                Calibrated = true;
                Calibrating = false;
            }
            Read();
        }
    }
}
