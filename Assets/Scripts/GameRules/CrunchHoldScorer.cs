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
    private bool preparationSeen;
    private bool active;
    private float confirmation;
    private HipThrustPhase pendingPhase;
    private float validHoldSeconds;
    private float missingSeconds;
    private float previousProgress;
    private float progressSpeed;
    private bool hasPreviousProgress;
    private float postureTotal;
    private float stabilityTotal;
    private int validSamples;
    private bool roundSettled;

    private float startProgress;
    private const float enterProgress = ActionThresholds.Target;
    private readonly RecordedThresholdPose targets = new RecordedThresholdPose(ActionThresholds.Crunch);
    private string level = "standard";
    private float exitProgress;
    private float restProgress;
    private float restBaselineProgress;
    private float tolerance;
    private float targetHoldSeconds;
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
    public float ValidHoldSeconds => validHoldSeconds;
    public float TargetHoldSeconds => targetHoldSeconds;
    // Read-only threshold for prescribed hold tasks; the existing recognizer is unchanged.
    public float HoldEntryProgress => enterProgress;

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
        targets.Reset();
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
        return hasBaseline && pose.Supported && targets.Measure(avatar,level,out var p) && p <= restProgress;
    }

    public void SetDifficultyMode(HipThrustDifficultyMode mode) => SetThresholdLevel(
        mode == HipThrustDifficultyMode.Easy ? "simple" : mode == HipThrustDifficultyMode.Hard ? "hard" : "standard");

    public void SetThresholdLevel(string id)
    {
        if (!ActionThresholds.Get(ActionThresholds.Crunch).Supports(id)) throw new ArgumentException(id);
        if (level != id) { preparationSeen = false; ResetRound(); }
        level = id;
        DifficultyMode = id == "simple" ? HipThrustDifficultyMode.Easy :
            id == "hard" ? HipThrustDifficultyMode.Hard : HipThrustDifficultyMode.Medium;
        ApplyDifficultyProfile(DifficultyMode);
        DifficultyChanged?.Invoke(DifficultyMode);
    }

    private void ApplyDifficultyProfile(HipThrustDifficultyMode mode)
    {
        switch (mode)
        {
            case HipThrustDifficultyMode.Easy:
                startProgress = .10f; exitProgress = .5f; restProgress = .25f;
                tolerance = 3.50f; targetHoldSeconds = 0.15f; maximumStableSpeed = 2.20f;
                break;
            case HipThrustDifficultyMode.Hard:
                startProgress = .10f; exitProgress = .5f; restProgress = .25f;
                tolerance = 2.30f; targetHoldSeconds = 0.35f; maximumStableSpeed = 1.45f;
                break;
            default:
                startProgress = .10f; exitProgress = .5f; restProgress = .25f;
                tolerance = 2.90f; targetHoldSeconds = 0.20f; maximumStableSpeed = 1.80f;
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
        if (!targets.Sample(user,level,out float progress)) { LoseTracking(dt); return; }
        CurrentProgress = Mathf.Clamp01(progress);
        float speed = hasPreviousProgress ? Mathf.Abs(CurrentProgress - previousProgress) / Mathf.Max(dt, 0.001f) : 0f;
        progressSpeed = Mathf.Lerp(progressSpeed, speed, 1f - Mathf.Exp(-8f * dt));
        previousProgress = CurrentProgress;
        hasPreviousProgress = true;

        CurrentCurlQuality = 100f * Mathf.Clamp01(Flexion(pose));
        CurrentLiftQuality = 100f * Mathf.Clamp01(LiftProgress(pose));
        CurrentSymmetryQuality = Score(pose.ShoulderTilt, 0.025f * tolerance, 0.16f * tolerance);
        CurrentNeckQuality = Score(Mathf.Abs(pose.NeckAngle - holdReference.NeckAngle), 6f * tolerance, 32f * tolerance);
        StabilityQuality = Score(progressSpeed, maximumStableSpeed * 0.35f, maximumStableSpeed * 1.8f);
        float posture = PostureQuality;

        if (!preparationSeen)
        {
            preparationSeen = Confirm(HipThrustPhase.WaitingForRaise, CurrentProgress <= restProgress, dt, .025f);
            if (preparationSeen) restBaselineProgress = CurrentProgress;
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
        switch (Phase)
        {
            case HipThrustPhase.WaitingForRaise:
                // A may now be entered before the user fully relaxes. Require
                // fresh upward movement so that this wider A zone cannot
                // immediately start another raise while the user is resting.
                restBaselineProgress = Mathf.Min(restBaselineProgress, CurrentProgress);
                float departureProgress = Mathf.Max(startProgress, restBaselineProgress + 0.005f);
                if (Confirm(HipThrustPhase.Raising, CurrentProgress >= departureProgress, dt, 0.020f))
                    ChangePhase(HipThrustPhase.Raising);
                break;
            case HipThrustPhase.Raising:
                if (CurrentProgress >= enterProgress)
                {
                    if (Confirm(HipThrustPhase.Holding, true, dt, 0.025f))
                        ChangePhase(HipThrustPhase.Holding);
                }
                // Returning to A during an aborted raise requires a genuinely
                // relaxed pose. restProgress is only for the B-to-A descent;
                // using it here would immediately cancel a newly started raise.
                else if (Confirm(HipThrustPhase.WaitingForRaise,
                    CurrentProgress <= startProgress * 0.5f, dt, 0.025f)) ResetRound();
                break;
            case HipThrustPhase.Holding:
                if (!roundSettled && CurrentProgress >= enterProgress)
                {
                    validHoldSeconds += dt;
                    postureTotal += posture;
                    stabilityTotal += StabilityQuality;
                    validSamples++;
                }
                if (Confirm(HipThrustPhase.Lowering, CurrentProgress <= exitProgress, dt, 0.025f))
                {
                    CompleteRound();
                    ChangePhase(HipThrustPhase.Lowering);
                }
                break;
            case HipThrustPhase.Lowering:
                if (CurrentProgress <= restProgress)
                {
                    if (Confirm(HipThrustPhase.WaitingForRaise, true, dt, 0.025f)) ResetRound();
                }
                else if (Confirm(HipThrustPhase.Raising,
                    CurrentProgress >= enterProgress, dt, 0.020f)) ChangePhase(HipThrustPhase.Raising);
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
        LastRoundScore = 0.75f * posture +
            20f * Mathf.Clamp01(validHoldSeconds / targetHoldSeconds) + 0.05f * stability;
        HasCompletedRound = true;
        RoundCompleted?.Invoke(LastRoundScore);
    }

    private void LoseTracking(float dt)
    {
        TrackingAvailable = false;
        missingSeconds += dt;
        confirmation = 0f;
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
        PhaseChanged?.Invoke(next);
    }

    private void ResetRound()
    {
        roundSettled = false;
        preparationSeen = false;
        restBaselineProgress = CurrentProgress;
        confirmation = validHoldSeconds = progressSpeed = postureTotal = stabilityTotal = 0f;
        validSamples = 0;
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

    private static float Score(float error, float perfect, float zero) =>
        100f * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(perfect, zero, error)));
}
