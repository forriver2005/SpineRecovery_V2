using System;
using UnityEngine;

// Muscle-space spine flexion is independent of camera yaw and body translation.
public struct LyingCatPose
{
    public float SpineBend, ChestBend, KneeAngle, NeckAngle, ShoulderTilt, Twist, SideBend;
    public float LeftKneeAngle, RightKneeAngle;
    public bool Supported;
    public static bool TryCapture(Animator avatar, out LyingCatPose pose)
    {
        pose = default;
        if (avatar == null || !avatar.isHuman || avatar.avatar == null || !avatar.avatar.isValid) return false;
        var reader = avatar.GetComponent<LyingCatPoseReader>();
        if (reader == null) reader = avatar.gameObject.AddComponent<LyingCatPoseReader>();
        if (!reader.Read(avatar, out HumanPose human)) return false;
        pose.SpineBend = human.muscles[TorsoProgress.Spine];
        pose.ChestBend = human.muscles[TorsoProgress.Chest];
        pose.Twist = human.muscles[System.Array.IndexOf(HumanTrait.MuscleName, "Spine Twist Left-Right")];
        pose.SideBend = human.muscles[System.Array.IndexOf(HumanTrait.MuscleName, "Spine Left-Right")];
        Transform hips = avatar.GetBoneTransform(HumanBodyBones.Hips);
        Transform head = avatar.GetBoneTransform(HumanBodyBones.Head);
        Transform ls = avatar.GetBoneTransform(HumanBodyBones.LeftUpperArm), rs = avatar.GetBoneTransform(HumanBodyBones.RightUpperArm);
        Transform lh = avatar.GetBoneTransform(HumanBodyBones.LeftHand), rh = avatar.GetBoneTransform(HumanBodyBones.RightHand);
        Transform lt = avatar.GetBoneTransform(HumanBodyBones.LeftUpperLeg), rt = avatar.GetBoneTransform(HumanBodyBones.RightUpperLeg);
        Transform lk = avatar.GetBoneTransform(HumanBodyBones.LeftLowerLeg), rk = avatar.GetBoneTransform(HumanBodyBones.RightLowerLeg);
        Transform lf = avatar.GetBoneTransform(HumanBodyBones.LeftFoot), rf = avatar.GetBoneTransform(HumanBodyBones.RightFoot);
        if (hips == null || head == null || ls == null || rs == null || lh == null || rh == null || lt == null || rt == null || lk == null || rk == null || lf == null || rf == null) return false;
        Vector3 shoulders = (ls.position + rs.position) * 0.5f;
        Vector3 up = avatar.transform.parent != null ? avatar.transform.parent.up : Vector3.up;
        float torso = Vector3.Distance(hips.position, shoulders);
        if (torso < 0.05f) return false;
        pose.NeckAngle = Vector3.Angle(head.position - shoulders, shoulders - hips.position);
        pose.LeftKneeAngle = Vector3.Angle(lt.position-lk.position, lf.position-lk.position);
        pose.RightKneeAngle = Vector3.Angle(rt.position-rk.position, rf.position-rk.position);
        pose.KneeAngle = 0.5f * (pose.LeftKneeAngle + pose.RightKneeAngle);
        pose.ShoulderTilt = Mathf.Abs(Vector3.Dot(ls.position-rs.position, up)) / torso;
        pose.Supported = Mathf.Abs(Vector3.Dot((shoulders-hips.position).normalized, up)) < 0.96f &&
            Vector3.Dot(ls.position-lh.position, up) > 0.035f*torso &&
            Vector3.Dot(rs.position-rh.position, up) > 0.035f*torso &&
            Vector3.Dot(hips.position-lk.position, up) > 0.025f*torso &&
            Vector3.Dot(hips.position-rk.position, up) > 0.025f*torso;
        return true;
    }
}

/// <summary>
/// Player-driven lying_cat recognizer. A/B progress is calibrated from the recorded
/// motion, while difficulty changes required curl, form tolerance and valid hold.
/// </summary>
[DefaultExecutionOrder(31000)]
public sealed class LyingCatHoldScorer : MonoBehaviour, ITaikoHoldScorer
{
    private Animator user;
    private AvatarMotionSource tracker;
    private LyingCatAnatomicalConstraint constraint;
    private LyingCatPose restReference;
    private LyingCatPose holdReference;
    private bool calibrated;
    private bool active;
    private float missingSeconds;
    private float previousProgress;
    private float progressSpeed;
    private bool hasPreviousProgress;

    private static readonly LumbarCoachProfile Profile = LumbarCoachMode.ForAction("cat_camel");
    private readonly LumbarGameTarget target = new LumbarGameTarget(Profile);
    public void BreakTargetContinuity() => target.BreakContinuity();
    public float TargetSeconds => target.StableSeconds;
    public bool AtCoachTarget => target.AtTarget;
    private float tolerance;
    private float maximumStableSpeed;

    public HipThrustPhase Phase { get; private set; } = HipThrustPhase.WaitingForRaise;
    public HipThrustDifficultyMode DifficultyMode { get; private set; } = HipThrustDifficultyMode.Medium;
    public float CurrentProgress { get; private set; }
    public float RawProgress { get; private set; }
    public bool UnsafeInput => constraint != null && constraint.enabled && constraint.RejectedInputThisFrame;
    public bool PreparationRecognized => target.Prepared;
    public float CurrentLiveComparisonScore { get; private set; }
    public float CurrentCurlQuality { get; private set; }
    public float CurrentChestBendQuality { get; private set; }
    public float CurrentSymmetryQuality { get; private set; }
    public float CurrentNeckQuality { get; private set; }
    public float PostureQuality => .65f * CurrentCurlQuality + .10f * CurrentChestBendQuality +
        .15f * CurrentSymmetryQuality + .10f * CurrentNeckQuality;
    private LyingCatPose baseline;
    private bool hasBaseline;
    public float StabilityQuality { get; private set; }
    public float LastRoundScore { get; private set; }
    public bool HasCompletedRound { get; private set; }
    public bool TrackingAvailable { get; private set; }
    public bool SupportAvailable { get; private set; }
    public float ValidHoldSeconds => target.ValidSeconds;
    public float TargetHoldSeconds => Profile.feedbackStableSeconds;
    public float HoldEntryProgress => Profile.feedbackEnterMin;

    public event Action<HipThrustPhase> PhaseChanged;
    public event Action<int> SessionStarted;
    public event Action<float> LiveScoreChanged;
    public event Action<HipThrustDifficultyMode> DifficultyChanged;
    public event Action<float> RoundCompleted;

    public void Configure(Animator trackedUser, LyingCatPose restPose, LyingCatPose holdPose)
    {
        user = trackedUser;
        restReference = restPose;
        holdReference = holdPose;
        calibrated = Mathf.Abs(holdPose.SpineBend - restPose.SpineBend) > 0.04f;
        tracker = FindTracker();
        constraint = user != null ? user.GetComponent<LyingCatAnatomicalConstraint>() : null;
        ApplyDifficultyProfile(DifficultyMode);
    }

    public bool BeginContinuousSession()
    {
        if (!calibrated || user == null || !user.isHuman) return false;
        active = true;
        hasBaseline = false;
        TrackingAvailable = SupportAvailable = false;
        ResetForNextRepetition();
        SessionStarted?.Invoke(int.MaxValue);
        return true;
    }

    public void ResetForNextRepetition()
    {
        missingSeconds = 0f;
        HasCompletedRound = false;
        LastRoundScore = 0f;
        ResetRound();
    }

    public void CancelSession()
    {
        active = false;
        TrackingAvailable = SupportAvailable = false;
        ResetRound();
    }

    public void SetScoringEnabled(bool enabled) { active = enabled; if (!enabled) ResetRound(); }

    public bool IsRelaxedPreparationPose(Animator avatar, Vector3 worldUp)
    {
        if (!calibrated || worldUp.sqrMagnitude < 0.0001f ||
            !LyingCatPose.TryCapture(avatar, out LyingCatPose pose)) return false;
        return hasBaseline && pose.Supported && GetProgress(pose) <= Profile.relaxedProgress;
    }

    public void SetDifficultyMode(HipThrustDifficultyMode mode)
    {
        if (DifficultyMode != mode) ResetRound();
        DifficultyMode = mode;
        ApplyDifficultyProfile(mode);
        DifficultyChanged?.Invoke(mode);
    }

    private void ApplyDifficultyProfile(HipThrustDifficultyMode mode)
    {
        switch (mode)
        {
            case HipThrustDifficultyMode.Easy:
                tolerance = 3.50f; maximumStableSpeed = 1.00f;
                break;
            case HipThrustDifficultyMode.Hard:
                tolerance = 2.30f; maximumStableSpeed = 0.65f;
                break;
            default:
                tolerance = 2.90f; maximumStableSpeed = 0.80f;
                break;
        }
    }

    private void LateUpdate()
    {
        if (TaikoNight.TaikoNightPracticeClock.IsPaused) return;
        Sample(Time.unscaledDeltaTime);
    }

    internal void Sample(float deltaTime)
    {
        if (!active || TaikoNight.TaikoNightPracticeClock.IsPaused) return;
        float dt = Mathf.Clamp(deltaTime, 0f, 0.1f);
        if (dt <= 0f) return;
        if (constraint == null && user != null) constraint = user.GetComponent<LyingCatAnatomicalConstraint>();
        if (tracker == null) tracker = FindTracker();
        if (Application.isPlaying && (tracker == null || !tracker.isActiveAndEnabled ||
            tracker.Model != user.gameObject || !tracker.HasFreshFrame))
        {
            LoseTracking(dt);
            return;
        }
        if (UnsafeInput) { LoseTracking(dt); TrackingAvailable = true; return; }
        if (!LyingCatPose.TryCapture(user, out LyingCatPose pose)) { LoseTracking(dt); return; }

        SupportAvailable = pose.Supported;
        if (!pose.Supported) { LoseTracking(dt); TrackingAvailable = true; return; }
        TrackingAvailable = true;
        missingSeconds = 0f;
        if (!hasBaseline) { baseline = pose; hasBaseline = true; }
        RawProgress = GetProgress(pose);
        CurrentProgress = Mathf.Clamp01(RawProgress);
        float speed = hasPreviousProgress ? Mathf.Abs(CurrentProgress - previousProgress) / dt : 0f;
        progressSpeed = Mathf.Lerp(progressSpeed, speed, 1f - Mathf.Exp(-8f * dt));
        previousProgress = CurrentProgress;
        hasPreviousProgress = true;

        CurrentCurlQuality = 100f * CurrentProgress;
        CurrentChestBendQuality = Score(Mathf.Abs((pose.ChestBend - baseline.ChestBend) -
            (holdReference.ChestBend - restReference.ChestBend)), .08f * tolerance, .50f * tolerance);
        CurrentSymmetryQuality = 0.5f * Score(Mathf.Abs(pose.ShoulderTilt - holdReference.ShoulderTilt), 0.025f * tolerance, 0.16f * tolerance) +
            0.25f * Score(Mathf.Abs(pose.Twist - holdReference.Twist), 0.08f * tolerance, 0.45f * tolerance) +
            0.25f * Score(Mathf.Abs(pose.SideBend - holdReference.SideBend), 0.08f * tolerance, 0.45f * tolerance);
        CurrentNeckQuality = Score(Mathf.Abs(pose.NeckAngle - holdReference.NeckAngle), 6f * tolerance, 32f * tolerance);
        StabilityQuality = Score(progressSpeed, maximumStableSpeed * 0.35f, maximumStableSpeed * 1.8f);
        var next = target.Step(Phase, RawProgress, PostureQuality, StabilityQuality, dt);
        if (HasCompletedRound) return;
        if ((Phase == HipThrustPhase.Holding || Phase == HipThrustPhase.Lowering) &&
            next == HipThrustPhase.WaitingForRaise)
        {
            LastRoundScore = target.Score;
            HasCompletedRound = true;
            RoundCompleted?.Invoke(LastRoundScore);
            ResetRound();
            return;
        }
        ChangePhase(next);
        CurrentLiveComparisonScore = AtCoachTarget ?
            .75f * PostureQuality + 20f + .05f * StabilityQuality : 0f;
        LiveScoreChanged?.Invoke(CurrentLiveComparisonScore);
    }

    private void LoseTracking(float dt)
    {
        BreakTargetContinuity();
        TrackingAvailable = false;
        SupportAvailable = false;
        missingSeconds += dt;
        hasPreviousProgress = false;
        CurrentLiveComparisonScore = 0f;
        LiveScoreChanged?.Invoke(0f);
        if (missingSeconds >= 0.35f) ResetRound();
    }

    private AvatarMotionSource FindTracker()
    {
        if (user == null) return null;
        AvatarMotionSource source = user.GetComponentInParent<AvatarMotionSource>();
        if (source != null && source.Model == user.gameObject) return source;
        foreach (AvatarMotionSource candidate in FindObjectsOfType<AvatarMotionSource>())
            if (candidate.Model == user.gameObject) return candidate;
        return null;
    }

    private void ChangePhase(HipThrustPhase next)
    {
        if (Phase == next) return;
        Phase = next;
        PhaseChanged?.Invoke(next);
    }

    private void ResetRound()
    {
        target.Reset();
        progressSpeed = 0f;
        hasPreviousProgress = false;
        CurrentLiveComparisonScore = 0f;
        ChangePhase(HipThrustPhase.WaitingForRaise);
        LiveScoreChanged?.Invoke(0f);
    }

    private void OnDisable() => CancelSession();

    private static float ReferenceProgress(float value, float rest, float hold)
    {
        float delta = hold - rest;
        return Mathf.Abs(delta) < 0.0001f ? 0f : (value - rest) / delta;
    }

    private float GetProgress(LyingCatPose pose) =>
        ReferenceProgress(pose.SpineBend - baseline.SpineBend, 0f, holdReference.SpineBend - restReference.SpineBend);

    private static float Score(float error, float perfect, float zero) =>
        100f * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(perfect, zero, error)));
}
