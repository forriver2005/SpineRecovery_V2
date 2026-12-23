using UnityEngine;

public sealed class RhythmPoseJudge : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private DeadBugGamingPoseScorer poseScorer;

    [Header("Waist Evaluation")]
    [Min(1f)] [SerializeField] private float waistPerfectAngle = 10f;
    [Min(5f)] [SerializeField] private float waistZeroScoreAngle = 48f;

    private AnatomicalLimbScores limbScores;
    private float waistScore;
    private bool hasWaistTracking;
    GameTrainingAssessment assessment;

    string Difficulty => poseScorer!=null?poseScorer.SelectedDifficultyKey:"standard";
    public float SuccessThreshold => GameDifficultyPolicy.HitThreshold(Difficulty);
    public Animator CoachAnimator => poseScorer != null ? poseScorer.CoachAnimator : null;

    public void ConfigurePoseScorer(DeadBugGamingPoseScorer scorer)
    {
        Unsubscribe();
        poseScorer = scorer;
        Subscribe();
    }

    private void OnEnable()
    {
        ResolveReferences();
        Subscribe();
    }

    private void OnDisable()
    {
        Unsubscribe();
    }

    private void LateUpdate()
    {
        UpdateWaistScore();
    }

    public bool TryHit(RhythmBodyTarget target, out float poseScore)
    {
        return IsTargetReached(target, out poseScore);
    }

    /// <summary>
    /// Evaluates whether the requested game target is currently reached.
    /// This is the pose predicate used by both game hit sampling and any
    /// continuous coaching feedback; it does not apply note timing.
    /// </summary>
    public bool IsTargetReached(RhythmBodyTarget target, out float poseScore)
    {
        if(assessment==null)assessment=FindObjectOfType<GameTrainingAssessment>();
        return IsTargetReached(target,assessment!=null?assessment.CaptureHitReference():null,out poseScore);
    }

    public RhythmMovementRange CaptureTarget(string state)
    {
        if(poseScorer==null)return null;
        var reference=new RhythmMovementRange();reference.Begin(poseScorer,state);return reference;
    }

    public bool TryHit(RhythmBodyTarget target,RhythmMovementRange reference,out float poseScore)
    {
        return IsTargetReached(target, reference, out poseScore);
    }

    /// <summary>
    /// Evaluates the target pose without note timing or HIT resolution.
    /// </summary>
    public bool IsTargetReached(RhythmBodyTarget target,RhythmMovementRange reference,out float poseScore)
    {
        poseScore=0;
        if(!HasTracking(target))return false;
        if(reference==null)
        {
            // Waist/legacy presentations retain their own pose measurement.
            if(target!=RhythmBodyTarget.Waist)return false;
            poseScore=GetScore(target);return poseScore>=SuccessThreshold;
        }
        // The note owns its extension pose throughout the arrival window. The
        // live coach may already be returning or starting the opposite pair.
        return MeetsEndpoint(poseScorer,reference,target,Difficulty,out poseScore);
    }

    public static bool MeetsEndpoint(DeadBugGamingPoseScorer scorer,RhythmMovementRange reference,
        RhythmBodyTarget target,string difficulty,out float score)
    {
        score=0;
        if (scorer != null && scorer.DeadBugTargets != null)
            return reference != null && reference.HasMatchingPosture(scorer) &&
                scorer.DeadBugTargets.Hit(scorer.UserAnimator, difficulty, target, out score);
        if (scorer != null && scorer.BirdDogTargets != null)
            return reference != null && reference.HasMatchingPosture(scorer) &&
                scorer.BirdDogTargets.Hit(scorer.UserAnimator, target, difficulty, out score);
        return reference!=null&&reference.TryEndpoint(scorer,target,out float progress,out score)&&
            progress>=GameDifficultyPolicy.MinimumExtension(difficulty,target)&&score>=GameDifficultyPolicy.HitThreshold(difficulty,target);
    }

    public bool IsTargetAtRest(RhythmBodyTarget target,RhythmMovementRange reference,out float poseScore)
    {
        poseScore=0;
        if(!HasTracking(target)||reference==null)return false;
        if (poseScorer.BirdDogTargets != null)
            return reference.TryRestEndpoint(poseScorer,target,out _,out poseScore) && poseScore > 0;
        return reference.TryRestEndpoint(poseScorer,target,out float progress,out poseScore)&&
            progress<=(GameDifficultyPolicy.IsLeg(target) ? GameDifficultyPolicy.LegRestLimit : 1f-GameDifficultyPolicy.MinimumExtension(Difficulty,target))&&
            poseScore>=GameDifficultyPolicy.HitThreshold(Difficulty,target);
    }

    public float GetScore(RhythmBodyTarget target)
    {
        if(poseScorer==null||!poseScorer.IsSessionActive||poseScorer.IsScoringPaused||!poseScorer.HasFreshInput||!poseScorer.HasMatchingFloorPosture)return 0;
        switch (target)
        {
            case RhythmBodyTarget.LeftHand: return limbScores.leftArm.score;
            case RhythmBodyTarget.RightHand: return limbScores.rightArm.score;
            case RhythmBodyTarget.LeftFoot: return limbScores.leftLeg.score;
            case RhythmBodyTarget.RightFoot: return limbScores.rightLeg.score;
            default: return waistScore;
        }
    }

    private bool HasTracking(RhythmBodyTarget target)
    {
        // Pending notes check posture against their captured target, even if the
        // coach has already moved into the opposite pair or the outro.
        if(poseScorer==null||!poseScorer.IsSessionActive||poseScorer.IsScoringPaused||!poseScorer.HasFreshInput)return false;
        switch (target)
        {
            case RhythmBodyTarget.LeftHand: return limbScores.leftArm.validSegmentCount > 0;
            case RhythmBodyTarget.RightHand: return limbScores.rightArm.validSegmentCount > 0;
            case RhythmBodyTarget.LeftFoot: return limbScores.leftLeg.validSegmentCount > 0;
            case RhythmBodyTarget.RightFoot: return limbScores.rightLeg.validSegmentCount > 0;
            default: return hasWaistTracking;
        }
    }

    private void UpdateWaistScore()
    {
        hasWaistTracking = false;
        waistScore = 0f;
        if (poseScorer == null || poseScorer.CoachAnimator == null || poseScorer.UserAnimator == null)
        {
            return;
        }

        Transform coachHips = poseScorer.CoachAnimator.GetBoneTransform(HumanBodyBones.Hips);
        Transform coachChest = GetChest(poseScorer.CoachAnimator);
        Transform userHips = poseScorer.UserAnimator.GetBoneTransform(HumanBodyBones.Hips);
        Transform userChest = GetChest(poseScorer.UserAnimator);
        if (coachHips == null || coachChest == null || userHips == null || userChest == null)
        {
            return;
        }

        Quaternion coachRelative = Quaternion.Inverse(coachHips.rotation) * coachChest.rotation;
        Quaternion userRelative = Quaternion.Inverse(userHips.rotation) * userChest.rotation;
        float error = Quaternion.Angle(coachRelative, userRelative);
        float normalized = Mathf.InverseLerp(waistPerfectAngle, waistZeroScoreAngle, error);
        waistScore = (1f - normalized * normalized * (3f - 2f * normalized)) * 100f;
        hasWaistTracking = true;
    }

    private static Transform GetChest(Animator animator)
    {
        return animator.GetBoneTransform(HumanBodyBones.UpperChest) ??
            animator.GetBoneTransform(HumanBodyBones.Chest) ??
            animator.GetBoneTransform(HumanBodyBones.Spine);
    }

    private void HandleLimbScoresChanged(AnatomicalLimbScores scores)
    {
        limbScores = scores;
    }

    private void ResolveReferences()
    {
        if (poseScorer == null)
        {
            poseScorer = FindObjectOfType<DeadBugGamingPoseScorer>(true);
        }
    }

    private void Subscribe()
    {
        if (poseScorer == null)
        {
            return;
        }

        poseScorer.LimbScoresChanged -= HandleLimbScoresChanged;
        poseScorer.LimbScoresChanged += HandleLimbScoresChanged;
    }

    private void Unsubscribe()
    {
        if (poseScorer != null)
        {
            poseScorer.LimbScoresChanged -= HandleLimbScoresChanged;
        }
    }
}
