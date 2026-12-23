using System.Collections.Generic;
using UnityEngine;

public partial class PoseScorer
{
    private LumbarCoachProfile lumbarTeachingProfile;
    private LumbarTeachingEvidence lumbarTeachingEvidence;
    private readonly HashSet<TrackerWearLocation> lumbarTargetHapticSent =
        new HashSet<TrackerWearLocation>();
    private readonly HashSet<TrackerWearLocation> lumbarTargetHapticCandidates =
        new HashSet<TrackerWearLocation>();
    private readonly Dictionary<TrackerWearLocation, float> lumbarTargetHapticStableSeconds =
        new Dictionary<TrackerWearLocation, float>();
    private readonly List<TrackerWearLocation> pendingLumbarTargetPulses =
        new List<TrackerWearLocation>(2);
    private float pendingLumbarTargetPulsesExpireAt;
    private bool lumbarPositiveHighlightCandidateActive;
    private bool lumbarPositiveHighlightConfirmed;
    private float lumbarPositiveHighlightStableSeconds;
    private float flexionPreparationSeconds;
    private bool UsesLumbarTeaching => lumbarTeachingProfile != null;
    private bool UsesShortTeaching => UsesHipThrustTeaching || UsesLumbarTeaching;
    private IReadOnlyList<HumanBodyBones> EffectiveGuidanceBones =>
        UsesLumbarTeaching ? scoringBones : GuidanceBones;

    public void ConfigureLumbarTeaching(LumbarCoachProfile profile)
    {
        lumbarTeachingProfile = profile;
        lumbarTeachingEvidence?.Dispose();
        lumbarTeachingEvidence = new LumbarTeachingEvidence(profile)
        {
            Difficulty = coachingDifficultyKeyOverride ?? "standard"
        };
        scoringBones = profile.scoringBones;
        guidanceExercise = PoseGuidanceExercise.Generic;
        useSessionStartCalibration = false;
        guidanceDiagnostics.targetAxisMinimumDegrees = profile.axisMinimumDegrees;
    }

    private void ResetLumbarTargetFeedback(bool resetHaptic)
    {
        lumbarPositiveHighlightCandidateActive = false;
        lumbarPositiveHighlightConfirmed = false;
        lumbarPositiveHighlightStableSeconds = 0f;
        if (!resetHaptic)
        {
            lumbarTargetHapticCandidates.Clear();
            lumbarTargetHapticStableSeconds.Clear();
            pendingLumbarTargetPulses.Clear();
            return;
        }

        lumbarTargetHapticSent.Clear();
        lumbarTargetHapticCandidates.Clear();
        lumbarTargetHapticStableSeconds.Clear();
        pendingLumbarTargetPulses.Clear();
        pendingLumbarTargetPulsesExpireAt = 0f;
    }

    private bool UpdateLumbarPositiveTargetHighlight(
        PoseHighlightRegionDiagnostic torsoDiagnostic)
    {
        if (!UsesLumbarTeaching ||
            !lumbarTeachingProfile.positiveHighlightAtTarget ||
            currentSegmentInfo.segmentKind != TrainingSegmentKind.CoreAction ||
            !guidanceInputIsFresh ||
            !HasPositiveTargetTracking(BodyPart.Torso) ||
            HasHardPoseConstraint() ||
            // At segment start the coach may still be in the rest pose, so
            // corrective diagnostics have no active axes until the hold.
            (!lumbarTeachingProfile.UsesTrunkFlexion &&
             (!torsoDiagnostic.isValid || !torsoDiagnostic.shouldClear)) ||
            (!lumbarTeachingEvidence.HasBaseline &&
             !lumbarTeachingEvidence.RecoverFlexionBaseline(userAnimator, coachAnimator)) ||
            !lumbarTeachingEvidence.TryGetProgress(userAnimator, out float progress))
        {
            ResetLumbarPositiveHighlightCandidate();
            return false;
        }

        bool holding = lumbarTeachingProfile.UsesTrunkFlexion && lumbarPositiveHighlightConfirmed;
        float min = holding ? lumbarTeachingProfile.feedbackReleaseMin : lumbarTeachingProfile.feedbackEnterMin;
        float max = holding ? lumbarTeachingProfile.feedbackReleaseMax : lumbarTeachingProfile.feedbackEnterMax;
        return ConfirmLumbarPositiveTarget(progress >= min && progress <= max, Time.deltaTime);
    }

    private bool ConfirmLumbarPositiveTarget(bool isInsideEnterBand, float deltaTime)
    {
        if (!lumbarPositiveHighlightCandidateActive)
        {
            if (!isInsideEnterBand)
            {
                return false;
            }

            lumbarPositiveHighlightCandidateActive = true;
        }
        else if (!isInsideEnterBand)
        {
            ResetLumbarPositiveHighlightCandidate();
            return false;
        }

        lumbarPositiveHighlightStableSeconds += Mathf.Clamp(
            deltaTime,
            0f,
            0.1f);
        if (lumbarPositiveHighlightStableSeconds >= lumbarTeachingProfile.feedbackStableSeconds)
        {
            lumbarPositiveHighlightConfirmed = true;
        }

        return lumbarPositiveHighlightConfirmed;
    }

    private void ResetLumbarPositiveHighlightCandidate()
    {
        lumbarPositiveHighlightCandidateActive = false;
        lumbarPositiveHighlightConfirmed = false;
        lumbarPositiveHighlightStableSeconds = 0f;
    }

    private PoseHighlightRegionDiagnostic FilterLumbarHighlightRegion(
        BodyPart part,
        PoseHighlightRegionDiagnostic diagnostic)
    {
        if (!UsesLumbarTeaching ||
            (lumbarTeachingProfile.active & GetLumbarRegionMask(part)) != 0)
        {
            return diagnostic;
        }

        return default;
    }

    private static PoseGuidanceRegionMask GetLumbarRegionMask(BodyPart part)
    {
        switch (part)
        {
            case BodyPart.LeftArm:
                return PoseGuidanceRegionMask.LeftArm;
            case BodyPart.RightArm:
                return PoseGuidanceRegionMask.RightArm;
            case BodyPart.LeftLeg:
                return PoseGuidanceRegionMask.LeftLeg;
            case BodyPart.RightLeg:
                return PoseGuidanceRegionMask.RightLeg;
            case BodyPart.Torso:
                return PoseGuidanceRegionMask.Torso;
            default:
                return PoseGuidanceRegionMask.None;
        }
    }

    private void UpdateLumbarTargetHaptic()
    {
        if (!UsesLumbarTeaching ||
            currentSegmentInfo.segmentKind != TrainingSegmentKind.CoreAction ||
            !guidanceInputIsFresh)
        {
            lumbarTargetHapticCandidates.Clear();
            lumbarTargetHapticStableSeconds.Clear();
            return;
        }

        TrackerWearLocation[] locations =
            lumbarTeachingProfile.targetHapticLocations;
        if (locations == null)
        {
            return;
        }

        bool alreadyWaitingToDispatch = pendingLumbarTargetPulses.Count > 0;
        foreach (TrackerWearLocation location in locations)
        {
            if (lumbarTargetHapticSent.Contains(location))
            {
                continue;
            }

            if (!lumbarTeachingEvidence.TryGetProgress(
                    userAnimator,
                    location,
                    out float progress))
            {
                lumbarTargetHapticCandidates.Remove(location);
                lumbarTargetHapticStableSeconds.Remove(location);
                continue;
            }

            bool active = lumbarTargetHapticCandidates.Contains(location);
            if (!active && (progress < lumbarTeachingProfile.feedbackEnterMin || progress > lumbarTeachingProfile.feedbackEnterMax))
            {
                lumbarTargetHapticStableSeconds.Remove(location);
                continue;
            }
            if (active && (progress < lumbarTeachingProfile.feedbackReleaseMin || progress > lumbarTeachingProfile.feedbackReleaseMax))
            {
                lumbarTargetHapticCandidates.Remove(location);
                lumbarTargetHapticStableSeconds.Remove(location);
                continue;
            }

            lumbarTargetHapticCandidates.Add(location);
            lumbarTargetHapticStableSeconds.TryGetValue(
                location,
                out float stableSeconds);
            stableSeconds += Mathf.Clamp(Time.deltaTime, 0f, 0.1f);
            if (stableSeconds < Mathf.Max(lumbarTeachingProfile.hapticMinimumSeconds, lumbarTeachingProfile.feedbackStableSeconds - 0.04f))
            {
                lumbarTargetHapticStableSeconds[location] = stableSeconds;
                continue;
            }

            lumbarTargetHapticSent.Add(location);
            lumbarTargetHapticCandidates.Remove(location);
            lumbarTargetHapticStableSeconds.Remove(location);
            pendingLumbarTargetPulses.Add(location);
        }
        if (!alreadyWaitingToDispatch && pendingLumbarTargetPulses.Count > 0)
        {
            pendingLumbarTargetPulsesExpireAt = Time.unscaledTime + 0.4f;
        }
    }

    private void DispatchPendingLumbarTargetPulses()
    {
        if (pendingLumbarTargetPulses.Count == 0)
        {
            return;
        }

        if (Time.unscaledTime > pendingLumbarTargetPulsesExpireAt)
        {
            pendingLumbarTargetPulses.Clear();
            return;
        }

        for (int index = pendingLumbarTargetPulses.Count - 1; index >= 0; index--)
        {
            if (hapticFeedback != null &&
                hapticFeedback.TryPulseOnce(pendingLumbarTargetPulses[index]))
            {
                pendingLumbarTargetPulses.RemoveAt(index);
            }
        }
    }

    private bool IsTeachingPoseReady()
    {
        if (!CanSampleCurrentPose()) return false;
        bool core = currentSegmentInfo.segmentKind == TrainingSegmentKind.CoreAction;
        if (UsesHipThrustTeaching)
        {
            if (!HipThrustPoseGuidance.TryCapture(userAnimator, out HipThrustPoseGeometry pose))
                return false;
            if (core) return hasHipThrustRestPose && pose.torsoTilt <= 55f &&
                IsCoachTargetReached(BodyPart.Torso);
            return HipThrustPoseGuidance.IsResting(pose) && (!hasHipThrustRestPose ||
                HipThrustPoseGuidance.LiftProgress(pose, hipThrustRestPose) <= 5f);
        }
        if (!lumbarTeachingEvidence.Sample(userAnimator, coachAnimator, out float progress))
            return false;
        return core ? lumbarTeachingEvidence.HasBaseline && progress >= lumbarTeachingProfile.readyProgress :
            !lumbarTeachingEvidence.HasBaseline || progress <= lumbarTeachingProfile.relaxedProgress;
    }

    private void CaptureTeachingPreparation()
    {
        // Let the initial tracking pose settle briefly, then freeze the reference
        // before the user begins to move. Never follow the bend during a rep.
        if (UsesLumbarTeaching && lumbarTeachingProfile.UsesTrunkFlexion)
        {
            if (currentSegmentInfo.segmentKind != TrainingSegmentKind.Preparation ||
                !guidanceInputIsFresh || HasHardPoseConstraint() || !HasPositiveTargetTracking(BodyPart.Torso))
                return;
            if (!lumbarTeachingEvidence.HasBaseline) flexionPreparationSeconds = 0f;
            if (flexionPreparationSeconds < 0.3f && lumbarTeachingEvidence.Sample(userAnimator, coachAnimator, out _))
            {
                lumbarTeachingEvidence.CaptureBaseline();
                flexionPreparationSeconds += Mathf.Min(Time.deltaTime, 0.1f);
            }
            return;
        }
        if (!UsesShortTeaching ||
            (UsesLumbarTeaching && lumbarTeachingEvidence.HasBaseline) ||
            (UsesHipThrustTeaching && hasHipThrustRestPose) ||
            currentSegmentInfo.segmentKind != TrainingSegmentKind.Preparation ||
            !guidanceInputIsFresh || !HasPositiveTargetTracking(BodyPart.Torso) ||
            !IsTeachingPoseReady()) return;
        // Capture once from valid preparation. Repeated capture would follow the
        // patient into movement and continuously erase the measured progress.
        if (UsesHipThrustTeaching)
        {
            if (HipThrustPoseGuidance.TryCapture(userAnimator, out HipThrustPoseGeometry pose))
            {
                if (coachDisplacement != null && !coachDisplacement.Capture(userAnimator)) return;
                hipThrustRestPose = pose;
                hasHipThrustRestPose = true;
            }
        }
        else lumbarTeachingEvidence.CaptureBaseline();
    }

}
