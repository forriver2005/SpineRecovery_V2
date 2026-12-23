using UnityEngine;

namespace BridgeWave
{
    // Pose samples arrive independently of the display. Measure once per pose,
    // then advance one shared height for rendering and judging every game frame.
    internal sealed class WaveHeightFilter
    {
        // WaistExcursion is relative to the accepted lying calibration, in degrees.
        // Keep the range fixed across repetitions, including partial lifts.
        const float RestDegrees = 4f;
        const float TopDegrees = 22f;
        float value, velocity, target, previous, missingSeconds;
        bool ready, usingWaist;

        ExpertGrounding lastSource;
        int lastPose, lastRenderFrame = -1;

        internal void Reset()
        {
            ready = false;
            lastSource = null;
            lastRenderFrame = -1;
        }

        // Both dynamic bridge games sample the belt and model once per pose.
        // One height is then shared by the input consumer and renderer.
        internal float Read(ExpertGrounding source, float progress, int frame, float elapsed)
        {
            if (source == null) { Reset(); return progress; }
            if (source != lastSource) Reset();
            if (source != lastSource || lastPose != source.PoseFrame)
            {
                lastSource = source;
                lastPose = source.PoseFrame;
                var side = source.SideWave;
                if (side != null)
                {
                    // The recorded projection saturates early. Confirm lift with
                    // the uncompressed lateral angle relative to calibration.
                    float torso = Mathf.InverseLerp(2f, 10f, side.BendDegrees);
                    progress = Mathf.Min(progress, torso);
                }
                Sample(progress, source.WaistExcursion, source.PoseSeconds, side);
            }
            if (frame == lastRenderFrame) return value;
            lastRenderFrame = frame;
            return Advance(elapsed);
        }

        static float WaistHeight(float angle, float torso, SideBridgeRetarget side)
        {
            // The belt rotates much less on the side than on the back.
            // Fixed ranges avoid learning a new top from a partial repetition.
            float height = side == null ? Mathf.InverseLerp(RestDegrees, TopDegrees, angle)
                : Mathf.InverseLerp(.6f, side.Left ? 4f : 6f, angle);
            // A belt tilt alone shouldn't raise the ball while the model is flat.
            // Once the torso has lifted, the waist controls the entire descent.
            float supported = Mathf.InverseLerp(.10f, .70f, torso);
            // Retain the model cue for side supports with little belt rotation.
            if (side != null) height = Mathf.Lerp(torso, height, .65f);
            return Mathf.Min(height, supported);
        }

        internal void Sample(float raw, float? waistDegrees, float seconds, SideBridgeRetarget side = null)
        {
            bool restart = !ready || seconds > .25f;
            float angle = waistDegrees.GetValueOrDefault();
            bool valid = waistDegrees.HasValue && angle >= -12f && angle <= 55f;
            if (restart || valid) missingSeconds = 0f;
            if (!valid && !restart && usingWaist)
            {
                // Ignore a short dropout instead of alternating input scales.
                missingSeconds += Mathf.Max(0f, seconds);
                if (missingSeconds < .15f) return;
            }

            raw = Mathf.Clamp01(raw);
            float next = valid ? WaistHeight(angle, raw, side)
                : raw * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.09f, .16f, raw));
            usingWaist = valid;
            if (restart)
            {
                ready = true;
                velocity = 0f;
                previous = target = value = next;
                return;
            }

            // Reject a single implausible jump, but accept a confirmed change.
            float jump = Mathf.Max(.24f, Mathf.Min(seconds, .1f) * 6f);
            if (Mathf.Abs(next - target) <= jump || Mathf.Abs(next - previous) <= jump)
                target = next;
            previous = next;
        }

        internal float Advance(float seconds)
        {
            if (!ready || seconds <= 0f) return ready ? value : 0f;
            float dt = Mathf.Min(seconds, .05f);
            float motion = Mathf.Max(Mathf.Abs(target - value), .06f * Mathf.Abs(velocity));
            float damping = Mathf.SmoothStep(.13f, .06f, Mathf.InverseLerp(.02f, .10f, motion));
            value = Mathf.SmoothDamp(value, target, ref velocity, damping, 4.5f, dt);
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
                    Height = waveFilter.Read(source, progress, renderFrame, elapsed);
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
