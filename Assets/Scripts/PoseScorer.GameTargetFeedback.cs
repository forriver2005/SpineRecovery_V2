using System.Collections.Generic;
using UnityEngine;

// Pose acceptance ported from the game formulas. Lesson phases and feedback
// remain owned by PoseScorer and the coaching playback controllers.
public partial class PoseScorer
{
    CoachLessonEvidence lessonEvidence;
    internal string LessonCorrection => voiceManager != null ? voiceManager.MovementCorrection : null;
    internal int CompletedLessonCycles => lessonEvidence?.CompleteCycles ?? 0;

    internal void ConfigureLesson(Animator coach, CoachMotionPackage package)
    {
        lessonEvidence = new CoachLessonEvidence(coach, userAnimator, package, preparationMinSupportDropTorsoRatio);
        if (package.lesson.IsRelax) scoringBones = lessonEvidence.ScoringBones(1);
        else if (!package.lesson.IsCat)
        {
            var first = lessonEvidence.ScoringBones(1);
            var second = lessonEvidence.ScoringBones(3);
            scoringBones = new[] { first[0], first[1], second[0], second[1] };
        }
    }

    // The same side-specific observation drives the correction, highlight and
    // haptic routing. The legacy paired-limb and one-way cat rules stay separate.
    void ObserveLesson()
    {
        guidancePartsToHighlight.Clear();
        guidancePartColors.Clear();
        var info = currentSegmentInfo;
        var imu = FiveImuVmcSession.ForScene(gameObject.scene);
        bool hit = false;
        bool fresh = guidanceInputIsFresh && !HasHardPoseConstraint();
        bool valid = fresh && lessonEvidence.Observe(userAnimator, info.segmentIndex, coachingDifficultyKeyOverride ?? "standard",
                imu?.CalibrationGeneration ?? 0, out hit);
        bool movement = coachController != null && coachController.Lesson?.IsCat == false;
        bool preparing = movement && info.segmentKind == TrainingSegmentKind.Preparation;
        bool relaxPreparation = preparing && coachController.Lesson.IsRelax;
        if (preparing && !relaxPreparation && ShowRecordedDeadBugAllLimbFeedback(valid)) return;
        string correction = null;
        if (valid && (relaxPreparation || info.segmentKind == TrainingSegmentKind.CoreAction))
        {
            foreach (var part in AllGuidanceParts)
            {
                bool active = relaxPreparation ? part != BodyPart.Torso :
                    info.poseGuidanceRule.GetRole(part) == PoseGuidanceRegionRole.Active;
                if (!active || !HasPositiveTargetTracking(part)) continue;
                if (!hit) correction = part.ToString();
                if (part == BodyPart.Torso) hit = ConfirmLumbarPositiveTarget(hit, Time.deltaTime);
                if (hit)
                {
                    if (!relaxPreparation)
                    {
                        lessonEvidence.ConfirmTarget(info.segmentIndex);
                        voiceManager?.ConfirmLessonTarget();
                    }
                    guidancePartsToHighlight.Add(part);
                    guidancePartColors[part] = GuidanceSuccessColor;
                }
            }
        }
        else ResetLumbarTargetFeedback(false);
        if (movement)
        {
            bool missed = fresh && !hit && info.segmentKind == TrainingSegmentKind.CoreAction &&
                coachController.IsHoldingAtSegment && !coachController.IsPreparingRepetition;
            var (hint, supportCue) = missed ? lessonEvidence.Correction(info.segmentIndex) : (null, null);
            voiceManager?.ObserveMovementCorrection(coachController, hint, supportCue);
        }
        else voiceManager?.ObserveLessonCorrection(correction, correction != null);
        bodyPartFeedback?.Hide();
        if (modelBodyPartHighlighter == null) return;
        if (modelBodyPartHighlighter.TargetAnimator != userAnimator)
            modelBodyPartHighlighter.Configure(userAnimator, lumbarTeachingProfile?.torsoHighlightArea ?? TorsoHighlightArea.Full);
        if (enableModelSurfaceHighlight && guidancePartColors.Count > 0)
            modelBodyPartHighlighter.Show(guidancePartColors);
        else modelBodyPartHighlighter.Hide();
    }

    CoachTargetCriterion coachTargetCriterion;
    public BirdDogThresholds BirdDogTargets { get; private set; }
    RecordedThresholdPose coachDisplacement;
    bool UsesCoachTargetCriterion => coachTargetCriterion != null;
    public void ConfigureCoachTargetCriterion(Animator coach, CoachMotionPackage package)
    {
        BirdDogTargets = package.actionId == "bird_dog" ? new BirdDogThresholds() : null;
        coachDisplacement = package.actionId == "hip_thrust" || package.actionId == "dead_bug"
            ? new RecordedThresholdPose(package.actionId) : lumbarTeachingEvidence?.Recorded;
        coachTargetCriterion = new CoachTargetCriterion(coach, userAnimator, package, preparationMaxKneeBend, BirdDogTargets, coachDisplacement);
    }
    bool IsCoachTargetReached(BodyPart part, bool preparation = false) =>
        coachTargetCriterion != null && coachTargetCriterion.Reached(userAnimator,
            currentSegmentInfo.segmentIndex, part, preparation, coachingDifficultyKeyOverride ?? "standard");
    bool IsCoachPreparationReached()
    {
        if (!guidanceInputIsFresh || HasHardPoseConstraint()) return false;
        foreach (BodyPart part in AllGuidanceParts)
            if (part != BodyPart.Torso && (!HasPositiveTargetTracking(part) || !IsCoachTargetReached(part, true))) return false;
        return true;
    }
}

internal sealed class CoachTargetCriterion
{
    sealed class Reference
    {
        public Dictionary<HumanBodyBones, Vector3> rest, target;
        public float front;
        public HipThrustHoldGeometry.TargetPose hipRest, hipTarget;
        public SideBridgePoseGeometry.Pose sideRest, sideTarget;
    }
    readonly Reference[] references;
    readonly string action;
    readonly BirdDogThresholds birdDog;
    readonly RecordedThresholdPose displacement;
    readonly float straightKneeLimit;
    readonly AnatomicalMotionScoringEngine capture = new AnatomicalMotionScoringEngine(new AnatomicalMotionScoringSettings());
    readonly HipThrustHoldGeometry hip = new HipThrustHoldGeometry();
    readonly SideBridgePoseGeometry side;

    public CoachTargetCriterion(Animator coach, Animator user, CoachMotionPackage package, float straightKneeLimit,
        BirdDogThresholds birdDog, RecordedThresholdPose displacement = null)
    {
        this.displacement = displacement;
        this.birdDog = birdDog;
        this.straightKneeLimit = straightKneeLimit;
        action = package.actionId;
        side = new SideBridgePoseGeometry(action == "side_bridge_right"
            ? SideBridgePoseGeometry.SupportSide.Right : SideBridgePoseGeometry.SupportSide.Left);
        references = new Reference[package.segments.Length];
        using (var patient = new PatientPoseReference(coach, user))
        using (var handler = new HumanPoseHandler(coach.avatar, coach.transform))
        {
            var saved = new HumanPose(); handler.GetHumanPose(ref saved);
            var pose = new HumanPose();
            try
            {
                for (int i = 0; i < references.Length; i++)
                {
                    var frames = package.segments[i].frames;
                    var r = new Reference();
                    frames[0].ApplyTo(ref pose); handler.SetHumanPose(ref pose);
                    r.rest = capture.CaptureRawPose(coach);
                    Floor(coach, out r.front, out _);
                    patient.Apply();
                    hip.TryMeasurePose(patient.Animator, out r.hipRest);
                    SideBridgePoseGeometry.TryMeasure(patient.Animator, side.Side, out r.sideRest);
                    frames[frames.Length - 1].ApplyTo(ref pose); handler.SetHumanPose(ref pose);
                    r.target = capture.CaptureRawPose(coach);
                    patient.Apply();
                    hip.TryMeasurePose(patient.Animator, out r.hipTarget);
                    SideBridgePoseGeometry.TryMeasure(patient.Animator, side.Side, out r.sideTarget);
                    references[i] = r;
                }
                if (action == "dead_bug")
                {
                    var ready = references[0];
                    ready.target = new Dictionary<HumanBodyBones, Vector3>(ready.rest);
                    for (int i = 1; i < references.Length - 1; i += 2)
                    {
                        var active = package.segments[i].poseGuidanceRule.activeRegions;
                        Copy(PoseGuidanceRegionMask.LeftArm, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm);
                        Copy(PoseGuidanceRegionMask.RightArm, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm);
                        Copy(PoseGuidanceRegionMask.LeftLeg, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg);
                        Copy(PoseGuidanceRegionMask.RightLeg, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg);
                        void Copy(PoseGuidanceRegionMask mask, HumanBodyBones a, HumanBodyBones b)
                        {
                            if ((active & mask) == 0) return;
                            if (references[i].target.TryGetValue(a, out var value)) ready.target[a] = value;
                            if (references[i].target.TryGetValue(b, out value)) ready.target[b] = value;
                        }
                    }
                }
            }
            finally { handler.SetHumanPose(ref saved); }
        }
    }

    public bool Reached(Animator user, int segment, BodyPart part, bool preparation, string difficulty)
    {
        if (segment < 0 || segment >= references.Length) return false;
        var r = references[preparation ? 0 : segment];
        if (action == "hip_thrust") return part == BodyPart.Torso && HipReached(user, r, difficulty);
        if (action == "side_bridge" || action == "side_bridge_right")
            return part == BodyPart.Torso && SideReached(user, r, difficulty);
        // RhythmMovementRange endpoint quality and RhythmPoseJudge acceptance,
        // evaluated against the lesson's authored poses rather than game notes.
        if (part == BodyPart.Torso || !Floor(user, out float front, out float tilt) ||
            Mathf.Abs(tilt) >= .7f || Mathf.Abs(front) <= .35f || front * r.front <= 0) return false;
        if (action == "bird_dog" || (action == "dead_bug" && !preparation))
        {
            if (action == "bird_dog" && (birdDog == null || !birdDog.Ready)) return false;
            if (preparation) return true;
            var limb = part switch
            {
                BodyPart.LeftArm => RhythmBodyTarget.LeftHand,
                BodyPart.RightArm => RhythmBodyTarget.RightHand,
                BodyPart.LeftLeg => RhythmBodyTarget.LeftFoot,
                BodyPart.RightLeg => RhythmBodyTarget.RightFoot,
                _ => RhythmBodyTarget.Waist
            };
            if (action == "dead_bug") return displacement != null && displacement.Hit(user,difficulty,limb,out _);
            return birdDog.Hit(user, limb, difficulty, out _);
        }
        Bones(part, out var primary, out var secondary);
        var actual = capture.CaptureRawPose(user);
        // Tabletop is defined by vertical forearms and level shanks. Upper-arm
        // travel towards the extension target is not a measure of wrist elevation.
        if (preparation && action == "dead_bug" && FiveImuVmcSession.DeadBugTrackers(user) is float[] trackers)
        {
            if (!TabletopTrackerMatches(trackers, part)) return false;
            if (part == BodyPart.LeftArm || part == BodyPart.RightArm) return true;
            return actual.TryGetValue(primary, out var thigh) && r.rest.TryGetValue(primary, out var raised) &&
                Vector3.Angle(thigh, raised) <= GameDifficultyPolicy.ThighTolerance && actual.TryGetValue(secondary, out var shank) &&
                r.rest.TryGetValue(secondary, out var level) && Vector3.Angle(shank, level) <= GameDifficultyPolicy.ShinTolerance &&
                Vector3.Angle(thigh, shank) > Mathf.Min(straightKneeLimit, 20f);
        }
        if (!actual.TryGetValue(primary, out var direction) || !r.rest.TryGetValue(primary, out var rest) ||
            !r.target.TryGetValue(primary, out var target)) return false;
        Vector3 excursion = target - rest;
        if (excursion.sqrMagnitude < .005f) return false;
        float progress = Mathf.Clamp01(Vector3.Dot(direction - rest, excursion) / excursion.sqrMagnitude);
        var expected = preparation ? r.rest : r.target;
        if (!actual.TryGetValue(secondary, out var distal) || !expected.TryGetValue(secondary, out var expectedDistal)) return false;
        bool leg = part == BodyPart.LeftLeg || part == BodyPart.RightLeg;
        if (leg && (Vector3.Angle(direction, expected[primary]) > GameDifficultyPolicy.ThighTolerance || Vector3.Angle(distal, expectedDistal) > GameDifficultyPolicy.ShinTolerance)) return false;
        float quality = .85f * DirectionQuality(direction, expected[primary], leg) + .15f * DirectionQuality(distal, expectedDistal, leg);
        quality = Mathf.Min(quality, 100f * (preparation ? Mathf.InverseLerp(leg ? GameDifficultyPolicy.LegRestStart : .6f, leg ? GameDifficultyPolicy.LegRestFull : .1f, progress)
            : Mathf.InverseLerp(leg ? GameDifficultyPolicy.LegExtensionStart : .4f, leg ? GameDifficultyPolicy.LegExtensionFull : .9f, progress)));
        float minimum = leg ? GameDifficultyPolicy.LegExtension(difficulty)
            : (difficulty == "simple" ? .64f : difficulty == "hard" ? .76f : .70f);
        return (preparation ? progress <= (leg ? GameDifficultyPolicy.LegRestLimit : 1f - minimum) : progress >= minimum) &&
            quality >= (leg ? GameDifficultyPolicy.LegHitThreshold(difficulty) : (difficulty == "simple" ? 35f : difficulty == "hard" ? 60f : 45f));
    }

    internal static bool TabletopTrackerMatches(float[] trackers, BodyPart part, float armTolerance = 25f)
    {
        if (trackers.Length != 20) return false;
        int i = part switch
        {
            BodyPart.LeftArm => 0, BodyPart.RightArm => 4,
            BodyPart.LeftLeg => 8, BodyPart.RightLeg => 12,
            _ => -1
        };
        if (i < 0) return false;
        var q = new Quaternion(trackers[i], trackers[i + 1], trackers[i + 2], trackers[i + 3]);
        float norm = Quaternion.Dot(q, q);
        if (!(norm > 0.000001f) || float.IsInfinity(norm)) return false;
        // Same sensor axis as CoachCalibrationPanel and elevation tolerance as start_pose_fit.
        float angle = Vector3.Angle(q.normalized * Vector3.down, Vector3.up);
        return Mathf.Abs(angle - (i < 8 ? 0f : 90f)) <= (i < 8 ? armTolerance : 45f);
    }

    bool HipReached(Animator user, Reference r, string difficulty)
    {
        // Validate support independently of the shared A-to-B projection.
        if (r.hipRest == null || r.hipTarget == null || !hip.TryMeasurePose(user, out var actual) ||
            !HipThrustHoldGeometry.HasSupineSupport(actual, r.hipTarget)) return false;
        return displacement != null && displacement.Measure(user,difficulty,out float progress) &&
            progress >= ActionThresholds.Target;
    }
    bool SideReached(Animator user, Reference r, string difficulty)
    {
        // Compare the active support side before accepting the projected displacement.
        if (r.sideRest == null || r.sideTarget == null || !SideBridgePoseGeometry.TryMeasure(user, side.Side, out var actual) ||
            !side.SetTargets(r.sideRest, r.sideTarget, r.sideRest.lift, r.sideTarget.lift) ||
            !side.HasStableSupportForSide(actual, r.sideTarget)) return false;
        return displacement != null && displacement.Measure(user,difficulty,out float progress) &&
            progress >= ActionThresholds.Target;
    }
    static float DirectionQuality(Vector3 actual, Vector3 expected, bool leg) => 100f * (1f - Mathf.InverseLerp(leg ? GameDifficultyPolicy.LegPerfectAngle : 18f, leg ? GameDifficultyPolicy.LegZeroAngle : 70f, Vector3.Angle(actual, expected)));
    internal static bool Floor(Animator avatar, out float front, out float tilt)
    {
        front = tilt = 0f;
        if (avatar == null || !AnatomicalMotionScoringEngine.TryGetBodyFrame(avatar, out var frame)) return false;
        // The coach presentation rotates avatar roots with its camera. Tracker
        // gravity is encoded in the rig pose, not that display-only rotation.
        frame = Quaternion.Inverse(avatar.transform.rotation) * frame;
        front = Vector3.Dot(frame * Vector3.forward, Vector3.up);
        tilt = Vector3.Dot(frame * Vector3.up, Vector3.up);
        return true;
    }
    static void Bones(BodyPart part, out HumanBodyBones primary, out HumanBodyBones secondary)
    {
        switch (part)
        {
            case BodyPart.LeftArm: primary = HumanBodyBones.LeftUpperArm; secondary = HumanBodyBones.LeftLowerArm; break;
            case BodyPart.RightArm: primary = HumanBodyBones.RightUpperArm; secondary = HumanBodyBones.RightLowerArm; break;
            case BodyPart.LeftLeg: primary = HumanBodyBones.LeftUpperLeg; secondary = HumanBodyBones.LeftLowerLeg; break;
            default: primary = HumanBodyBones.RightUpperLeg; secondary = HumanBodyBones.RightLowerLeg; break;
        }
    }
}
