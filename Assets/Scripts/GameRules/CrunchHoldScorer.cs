using System;
using UnityEngine;

public struct CrunchPose
{
    public float Lift;
    public float SpineBend, ChestBend;
    public float NeckAngle;
    public float ShoulderTilt;
    public float LeftKnee, RightKnee;
    // Broad setup envelope only. Neither knee participates in measuring flexion.
    public bool Supported => Mathf.Abs(Lift) < .96f && LeftKnee >= 35f && RightKnee >= 35f &&
        LeftKnee <= 170f && RightKnee <= 170f;

    public static bool TryCapture(Animator avatar, out CrunchPose pose)
    {
        pose = default;
        if (avatar == null || !avatar.isHuman || avatar.avatar == null || !avatar.avatar.isValid) return false;
        var reader = avatar.GetComponent<LyingCatPoseReader>();
        if (reader == null) reader = avatar.gameObject.AddComponent<LyingCatPoseReader>();
        if (!reader.Read(avatar, out HumanPose human)) return false;
        pose.SpineBend = human.muscles[TorsoProgress.Spine];
        pose.ChestBend = human.muscles[TorsoProgress.Chest];

        Transform hips = avatar.GetBoneTransform(HumanBodyBones.Hips);
        Transform head = avatar.GetBoneTransform(HumanBodyBones.Head);
        Transform leftShoulder = avatar.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        Transform rightShoulder = avatar.GetBoneTransform(HumanBodyBones.RightUpperArm);
        Transform leftUpperLeg = avatar.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
        Transform rightUpperLeg = avatar.GetBoneTransform(HumanBodyBones.RightUpperLeg);
        Transform leftKnee = avatar.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
        Transform rightKnee = avatar.GetBoneTransform(HumanBodyBones.RightLowerLeg);
        Transform leftFoot = avatar.GetBoneTransform(HumanBodyBones.LeftFoot);
        Transform rightFoot = avatar.GetBoneTransform(HumanBodyBones.RightFoot);
        if (hips == null || head == null || leftShoulder == null || rightShoulder == null ||
            leftUpperLeg == null || rightUpperLeg == null || leftKnee == null || rightKnee == null ||
            leftFoot == null || rightFoot == null) return false;

        Vector3 shoulders = (leftShoulder.position + rightShoulder.position) * 0.5f;
        float torso = Vector3.Distance(hips.position, shoulders);
        if (torso < 0.05f) return false;

        // ViewFollowGroup pitches the shared presentation root for the lying
        // view. Measure against its up axis so camera presentation cannot
        // change the user's physical lift or shoulder symmetry.
        Vector3 poseUp = avatar.transform.parent != null ? avatar.transform.parent.up : Vector3.up;
        pose.Lift = Vector3.Dot(shoulders - hips.position, poseUp) / torso;
        pose.LeftKnee = Vector3.Angle(leftUpperLeg.position - leftKnee.position, leftFoot.position - leftKnee.position);
        pose.RightKnee = Vector3.Angle(rightUpperLeg.position - rightKnee.position, rightFoot.position - rightKnee.position);
        pose.NeckAngle = Vector3.Angle(head.position - shoulders, shoulders - hips.position);
        pose.ShoulderTilt = Mathf.Abs(Vector3.Dot(leftShoulder.position - rightShoulder.position, poseUp)) / torso;
        return true;
    }
}

/// <summary>
/// Player-driven crunch recognizer. A/B progress is calibrated from the recorded
/// motion, while difficulty changes required curl, form tolerance and valid hold.
/// </summary>
[DefaultExecutionOrder(31000)]
public sealed class CrunchHoldScorer : MonoBehaviour, ITaikoHoldScorer
{
    private Animator user;
    private AvatarMotionSource tracker;
    private CrunchPose restReference;
    private CrunchPose holdReference;
    private bool calibrated;
    private bool active;
    private float missingSeconds;
    private float previousProgress;
    private float progressSpeed;
    private bool hasPreviousProgress;

    private static readonly LumbarCoachProfile Profile = LumbarCoachMode.ForAction("curl_up");
    private readonly LumbarGameTarget target = new LumbarGameTarget(Profile);
    public void BreakTargetContinuity() => target.BreakContinuity();
    public float TargetSeconds => target.StableSeconds;
    public bool AtCoachTarget => target.AtTarget;
    private float tolerance;
    private float maximumStableSpeed;

    public HipThrustPhase Phase { get; private set; } = HipThrustPhase.WaitingForRaise;
    public HipThrustDifficultyMode DifficultyMode { get; private set; } = HipThrustDifficultyMode.Medium;
    public float CurrentProgress { get; private set; }
    public float CurrentLiveComparisonScore { get; private set; }
    public float CurrentCurlQuality { get; private set; }
    public float CurrentLiftQuality { get; private set; }
    public float CurrentSymmetryQuality { get; private set; }
    public float CurrentNeckQuality { get; private set; }
    public float PostureQuality => .55f * CurrentCurlQuality + .20f * CurrentLiftQuality +
        .15f * CurrentSymmetryQuality + .10f * CurrentNeckQuality;
    private CrunchPose baseline;
    private bool hasBaseline;
    public float StabilityQuality { get; private set; }
    public float LastRoundScore { get; private set; }
    public bool HasCompletedRound { get; private set; }
    public bool TrackingAvailable { get; private set; }
    public float ValidHoldSeconds => target.ValidSeconds;
    public float TargetHoldSeconds => Profile.feedbackStableSeconds;
    public float HoldEntryProgress => Profile.feedbackEnterMin;

    public event Action<HipThrustPhase> PhaseChanged;
    public event Action<int> SessionStarted;
    public event Action<float> LiveScoreChanged;
    public event Action<HipThrustDifficultyMode> DifficultyChanged;
    public event Action<float> RoundCompleted;

    public void Configure(Animator trackedUser, CrunchPose restPose, CrunchPose holdPose)
    {
        user = trackedUser;
        restReference = restPose;
        holdReference = holdPose;
        calibrated = TorsoProgress.HasFlexionRange(holdPose.SpineBend - restPose.SpineBend,
            holdPose.ChestBend - restPose.ChestBend);
        tracker = FindTracker();
        ApplyDifficultyProfile(DifficultyMode);
    }

    public bool BeginContinuousSession()
    {
        if (!calibrated || user == null || !user.isHuman) return false;
        active = true;
        hasBaseline = false;
        TrackingAvailable = false;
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
        TrackingAvailable = false;
        ResetRound();
    }

    public void SetScoringEnabled(bool enabled) => active = enabled;

    public bool IsRelaxedPreparationPose(Animator avatar, Vector3 worldUp)
    {
        if (!calibrated || worldUp.sqrMagnitude < 0.0001f ||
            !CrunchPose.TryCapture(avatar, out CrunchPose pose)) return false;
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
                tolerance = 3.50f; maximumStableSpeed = 2.20f;
                break;
            case HipThrustDifficultyMode.Hard:
                tolerance = 2.30f; maximumStableSpeed = 1.45f;
                break;
            default:
                tolerance = 2.90f; maximumStableSpeed = 1.80f;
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
        if (!active) return;
        float dt = Mathf.Clamp(deltaTime, 0f, 0.1f);
        if (tracker == null) tracker = FindTracker();
        if (Application.isPlaying && (tracker == null || !tracker.isActiveAndEnabled ||
            tracker.Model != user.gameObject || !tracker.HasFreshFrame))
        {
            LoseTracking(dt);
            return;
        }
        if (!CrunchPose.TryCapture(user, out CrunchPose pose)) { LoseTracking(dt); return; }

        if (!pose.Supported) { LoseTracking(dt); return; }
        if (!hasBaseline) { baseline = pose; hasBaseline = true; }
        TrackingAvailable = true;
        missingSeconds = 0f;
        float rawProgress = GetProgress(pose);
        CurrentProgress = Mathf.Clamp01(rawProgress);
        float speed = hasPreviousProgress ? Mathf.Abs(CurrentProgress - previousProgress) / Mathf.Max(dt, 0.001f) : 0f;
        progressSpeed = Mathf.Lerp(progressSpeed, speed, 1f - Mathf.Exp(-8f * dt));
        previousProgress = CurrentProgress;
        hasPreviousProgress = true;

        CurrentCurlQuality = 100f * CurrentProgress;
        CurrentLiftQuality = 100f * Mathf.Clamp01(LiftProgress(pose));
        CurrentSymmetryQuality = Score(pose.ShoulderTilt, 0.025f * tolerance, 0.16f * tolerance);
        CurrentNeckQuality = Score(Mathf.Abs(pose.NeckAngle - holdReference.NeckAngle), 6f * tolerance, 32f * tolerance);
        StabilityQuality = Score(progressSpeed, maximumStableSpeed * 0.35f, maximumStableSpeed * 1.8f);
        var next = target.Step(Phase, rawProgress, PostureQuality, StabilityQuality, dt);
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

    private float Flexion(CrunchPose pose) => TorsoProgress.Flexion(
        pose.SpineBend - baseline.SpineBend, pose.ChestBend - baseline.ChestBend,
        holdReference.SpineBend - restReference.SpineBend, holdReference.ChestBend - restReference.ChestBend);

    private float LiftProgress(CrunchPose pose)
    {
        float range = holdReference.Lift - restReference.Lift;
        return Mathf.Abs(range) < .007f ? Flexion(pose) : (pose.Lift - baseline.Lift) / range;
    }

    // Lift contributes to quality only; the coach measures sagittal flexion.
    private float GetProgress(CrunchPose pose) => Flexion(pose);

    private static float Score(float error, float perfect, float zero) =>
        100f * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(perfect, zero, error)));
}
