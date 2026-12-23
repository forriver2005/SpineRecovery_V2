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
/// Player-driven lying_cat recognizer. Coach and games share the admin A/B
/// displacement. The game still owns hold duration, return and round settlement.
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
    private bool preparationSeen;
    private float confirmation;
    private HipThrustPhase pendingPhase;
    private float validHoldSeconds;
    private float missingSeconds;
    private float previousProgress;
    private float progressSpeed;
    private bool hasPreviousProgress;
    private float signedProgressSpeed, phaseSeconds;
    private float postureTotal;
    private float stabilityTotal;
    private int validSamples;
    private bool roundSettled;
    private bool hasPendingRound;
    private float pendingRoundScore;

    private readonly LyingCatThresholds thresholds = new LyingCatThresholds();
    private string level = "standard";
    private const float restProgress = LyingCatThresholds.Rest;
    private const float enterProgress = LyingCatThresholds.Target;
    private float tolerance;
    private float targetHoldSeconds;
    private float maximumStableSpeed;

    public HipThrustPhase Phase { get; private set; } = HipThrustPhase.WaitingForRaise;
    public HipThrustDifficultyMode DifficultyMode { get; private set; } = HipThrustDifficultyMode.Medium;
    public float CurrentProgress { get; private set; }
    public float RawProgress { get; private set; }
    public bool UnsafeInput => constraint != null && constraint.enabled && constraint.RejectedInputThisFrame;
    public bool PreparationRecognized => preparationSeen;
    public float CurrentLiveComparisonScore { get; private set; }
    public float CurrentCurlQuality { get; private set; }
    public float CurrentChestBendQuality { get; private set; }
    public float CurrentSymmetryQuality { get; private set; }
    public float CurrentNeckQuality { get; private set; }
    public float PostureQuality => .65f * CurrentCurlQuality + .10f * CurrentChestBendQuality +
        .15f * CurrentSymmetryQuality + .10f * CurrentNeckQuality;
    private LyingCatPose baseline;
    public float StabilityQuality { get; private set; }
    public float LastRoundScore { get; private set; }
    public bool HasCompletedRound { get; private set; }
    public bool TrackingAvailable { get; private set; }
    public bool SupportAvailable { get; private set; }
    public float ValidHoldSeconds => validHoldSeconds;
    public float TargetHoldSeconds => targetHoldSeconds;
    // The prescribed hold uses the same normalized B as the repetition game.
    public float HoldEntryProgress => enterProgress;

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
        calibrated = trackedUser != null && trackedUser.isHuman;
        tracker = FindTracker();
        constraint = user != null ? user.GetComponent<LyingCatAnatomicalConstraint>() : null;
        ApplyDifficultyProfile(DifficultyMode);
    }

    public bool BeginContinuousSession()
    {
        if (!calibrated || user == null || !user.isHuman) return false;
        active = true;
        thresholds.Reset();
        TrackingAvailable = SupportAvailable = false;
        ResetForNextRepetition();
        SessionStarted?.Invoke(int.MaxValue);
        return true;
    }

    public void ResetForNextRepetition()
    {
        preparationSeen = false;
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
        return pose.Supported && thresholds.Measure(avatar, level, out float p) && p <= restProgress;
    }

    // The legacy preset controls timing and feedback only. Keep the exact
    // threshold identifier even when a new level uses the medium timing preset.
    public void SetThresholdLevel(string id)
    {
        if (!ActionThresholds.Get(ActionThresholds.Cat).Supports(id))
            throw new System.ArgumentException("Unknown lying cat level: " + id);
        if (level != id) { preparationSeen = false; ResetRound(); }
        DifficultyMode = id == "simple" ? HipThrustDifficultyMode.Easy :
            id == "hard" ? HipThrustDifficultyMode.Hard : HipThrustDifficultyMode.Medium;
        ApplyDifficultyProfile(DifficultyMode);
        level = id;
        DifficultyChanged?.Invoke(DifficultyMode);
    }

    public void SetDifficultyMode(HipThrustDifficultyMode mode)
    {
        SetThresholdLevel(mode == HipThrustDifficultyMode.Easy ? "simple" :
            mode == HipThrustDifficultyMode.Hard ? "hard" : "standard");
    }

    private void ApplyDifficultyProfile(HipThrustDifficultyMode mode)
    {
        switch (mode)
        {
            case HipThrustDifficultyMode.Easy:
                tolerance = 3.50f; targetHoldSeconds = 0.15f; maximumStableSpeed = 1.00f;
                break;
            case HipThrustDifficultyMode.Hard:
                tolerance = 2.30f; targetHoldSeconds = 0.30f; maximumStableSpeed = 0.65f;
                break;
            default:
                tolerance = 2.90f; targetHoldSeconds = 0.20f; maximumStableSpeed = 0.80f;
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
        if (!thresholds.Ready)
        {
            if (!thresholds.Capture(user)) { LoseTracking(dt); return; }
            baseline = pose;
        }
        if (!thresholds.Measure(user, level, out float progress)) { LoseTracking(dt); return; }
        TrackingAvailable = true;
        missingSeconds = 0f;
        RawProgress = progress;
        CurrentProgress = Mathf.Clamp01(progress);
        float signedSpeed = hasPreviousProgress ? (CurrentProgress - previousProgress) / dt : 0f;
        float speed = Mathf.Abs(signedSpeed);
        signedProgressSpeed = Mathf.Lerp(signedProgressSpeed, signedSpeed, 1f - Mathf.Exp(-10f * dt));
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
        float posture = PostureQuality;

        if (!preparationSeen)
        {
            preparationSeen = Confirm(HipThrustPhase.WaitingForRaise, CurrentProgress <= restProgress, dt, 0.025f);
            CurrentLiveComparisonScore = 0f;
            LiveScoreChanged?.Invoke(0f);
            return;
        }
        UpdatePhase(posture, dt);
        if (Phase == HipThrustPhase.Holding && !roundSettled && validSamples > 0 && CurrentProgress >= enterProgress)
        {
            float durationScore = 100f * Mathf.Clamp01(validHoldSeconds / targetHoldSeconds);
            CurrentLiveComparisonScore = 0.75f * posture + 0.20f * durationScore + 0.05f * StabilityQuality;
        }
        else CurrentLiveComparisonScore = 0f;
        LiveScoreChanged?.Invoke(CurrentLiveComparisonScore);
    }

    private void UpdatePhase(float posture, float dt)
    {
        phaseSeconds += dt;
        switch (Phase)
        {
            case HipThrustPhase.WaitingForRaise:
                if (Confirm(HipThrustPhase.Raising, CurrentProgress > restProgress, dt, 0.02f))
                    ChangePhase(HipThrustPhase.Raising);
                break;
            case HipThrustPhase.Raising:
                if (CurrentProgress >= enterProgress)
                {
                    if (Confirm(HipThrustPhase.Holding, true, dt, 0.035f))
                        ChangePhase(HipThrustPhase.Holding);
                }
                // A return trend can re-enter the wider A zone; continued
                // outward movement through that zone cannot cancel the raise.
                else if (Confirm(HipThrustPhase.WaitingForRaise,
                    CurrentProgress <= restProgress && (signedProgressSpeed < -0.015f ||
                    (phaseSeconds > 0.35f && Mathf.Abs(signedProgressSpeed) < 0.02f && progressSpeed < 0.04f)),
                    dt, 0.025f)) ResetRound();
                break;
            case HipThrustPhase.Holding:
                if (!roundSettled && CurrentProgress >= enterProgress)
                {
                    validHoldSeconds += dt;
                    postureTotal += posture;
                    stabilityTotal += StabilityQuality;
                    validSamples++;
                }
                if (Confirm(HipThrustPhase.Lowering, phaseSeconds >= 0.035f &&
                    CurrentProgress < enterProgress, dt, 0.025f))
                {
                    CompleteRound();
                    ChangePhase(HipThrustPhase.Lowering);
                }
                break;
            case HipThrustPhase.Lowering:
                if (phaseSeconds >= 0.035f && CurrentProgress <= restProgress)
                {
                    if (Confirm(HipThrustPhase.WaitingForRaise, true, dt, 0.025f))
                    {
                        CommitRound();
                        ResetRound();
                    }
                }
                else if (Confirm(HipThrustPhase.Raising,
                    CurrentProgress >= enterProgress, dt, 0.025f)) ChangePhase(HipThrustPhase.Raising);
                break;
        }
    }

    private void CompleteRound()
    {
        if (roundSettled) return;
        // Even a zero-valid-sample attempt is closed until the user returns A.
        roundSettled = true;
        if (validSamples == 0) return;
        float posture = postureTotal / validSamples;
        float stability = stabilityTotal / validSamples;
        pendingRoundScore = 0.75f * posture +
            20f * Mathf.Clamp01(validHoldSeconds / targetHoldSeconds) + 0.05f * stability;
        hasPendingRound = true;
    }

    private void CommitRound()
    {
        // A repetition requires an observed return to A. If tracking or form
        // is lost during the return, ResetRound discards this pending result.
        if (!hasPendingRound) return;
        LastRoundScore = pendingRoundScore;
        HasCompletedRound = true;
        hasPendingRound = false;
        RoundCompleted?.Invoke(LastRoundScore);
    }

    private void LoseTracking(float dt)
    {
        TrackingAvailable = false;
        SupportAvailable = false;
        missingSeconds += dt;
        confirmation = 0f;
        hasPreviousProgress = false;
        signedProgressSpeed = 0f;
        CurrentLiveComparisonScore = 0f;
        LiveScoreChanged?.Invoke(0f);
        if (missingSeconds >= 0.35f) { preparationSeen = false; ResetRound(); }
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

    private bool Confirm(HipThrustPhase next, bool condition, float dt, float seconds)
    {
        // Time accumulated for one transition must not confirm another one.
        if (pendingPhase != next) confirmation = 0f;
        pendingPhase = next;
        confirmation = condition ? confirmation + dt : 0f;
        return confirmation >= seconds;
    }

    private void ChangePhase(HipThrustPhase next)
    {
        if (Phase == next) return;
        Phase = next;
        confirmation = 0f;
        phaseSeconds = 0f;
        PhaseChanged?.Invoke(next);
    }

    private void ResetRound()
    {
        roundSettled = false;
        hasPendingRound = false;
        pendingRoundScore = 0f;
        confirmation = validHoldSeconds = progressSpeed = postureTotal = stabilityTotal = 0f;
        validSamples = 0;
        hasPreviousProgress = false;
        signedProgressSpeed = 0f;
        CurrentLiveComparisonScore = 0f;
        ChangePhase(HipThrustPhase.WaitingForRaise);
        LiveScoreChanged?.Invoke(0f);
    }

    private void OnDisable() => CancelSession();

    private static float Score(float error, float perfect, float zero) =>
        100f * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(perfect, zero, error)));
}
