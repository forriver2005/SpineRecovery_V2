using System.Collections.Generic;
using UnityEngine;

// Geometry and quality weights ported from the delivered HipThrustHoldScorer.
// No retargeting or writes to the user's skeleton; arm/hand/foot rotations are untouched.
public sealed class HipThrustHoldGeometry
{
    public sealed class TargetPose
    {
        public readonly Dictionary<HumanBodyBones, Vector3> directions = new Dictionary<HumanBodyBones, Vector3>();
        public float leftHipAngle,rightHipAngle,leftKneeAngle,rightKneeAngle,bridgeLiftRatio;
        public bool hasBridgeLift,valid;
        public float bodyFrontUp,torsoVertical,torsoLift;
        internal float leftFlexion, rightFlexion;
    }
    sealed class QualityRule
    {
        public float perfectHipAngleError=6,zeroHipAngleError=38;
        public float perfectLegDirectionError=10,zeroLegDirectionError=50;
        public float perfectKneeAngleError=8,zeroKneeAngleError=42;
        public float perfectSymmetryError=5,zeroSymmetryError=28;
    }
    readonly QualityRule rule=new QualityRule();
    readonly AnatomicalMotionScoringEngine poseCapture=new AnatomicalMotionScoringEngine(new AnatomicalMotionScoringSettings());
    static readonly HumanBodyBones[] scoredLegBones={HumanBodyBones.LeftUpperLeg,HumanBodyBones.LeftLowerLeg,HumanBodyBones.RightUpperLeg,HumanBodyBones.RightLowerLeg};
    public TargetPose restTarget,holdTarget;
    public static bool HasSupineSupport(TargetPose pose,TargetPose target) => pose!=null&&target!=null&&
        pose.torsoVertical<.7f&&Mathf.Abs(pose.bodyFrontUp)>.35f&&pose.bodyFrontUp*target.bodyFrontUp>0;
    public float currentLeftLegQuality,currentRightLegQuality,currentTorsoQuality;
    float liftStart, holdStart;

    // A strap can move between sets. Keep the model calibration and recorded
    // excursion intact. Only compare stable samples during the game countdown.
    TargetPose firstRest, setRest;
    int observedSet = -1, calibrationId, lastSequence = -1, stableSamples;
    float stableSince, lastSampleAt, initialLift;
    bool sampled;
    float liftAngleOffset;
    readonly Quaternion[] legOffsets = new Quaternion[scoredLegBones.Length];

    internal void ObservePreparation(Animator patient, int completedSets)
    {
        if (observedSet != completedSets)
        {
            observedSet = completedSets;
            stableSamples = 0;
            setRest = null;
            sampled = false;
            lastSequence = -1;
        }
        if (patient == null || !FiveImuVmcSession.TryGetBridgeSample(patient.gameObject.scene, out int id, out int sequence))
        {
            stableSamples = 0;
            setRest = null;
            sampled = false;
            return;
        }
        if (id != calibrationId)
        {
            calibrationId = id;
            firstRest = setRest = null;
            sampled = false;
            stableSamples = 0;
            lastSequence = -1;
        }
        if (sequence == lastSequence) return;
        lastSequence = sequence;
        float now = Time.unscaledTime;
        float lift = MeasureLift(patient);
        if (stableSamples == 0 || now - lastSampleAt > .15f || Mathf.Abs(lift - initialLift) > .025f)
        {
            stableSince = now;
            stableSamples = 0;
            initialLift = lift;
            setRest = null;
            sampled = false;
        }
        lastSampleAt = now;
        if (++stableSamples < 6 || now - stableSince < .25f || sampled) return;
        sampled = true;
        if (!TryMeasurePose(patient,out var pose) || !pose.hasBridgeLift ||
            Mathf.Abs(pose.bodyFrontUp) < .65f || pose.torsoVertical > .55f) return;
        if (completedSets == 0)
        {
            if (Mathf.Abs(lift) <= .30f) firstRest = pose;
            return;
        }
        if (firstRest == null || !HasSupineSupport(pose,firstRest)) return;
        float delta = lift - firstRest.torsoLift;
        // Ignore ordinary variation and large changes of posture. Never
        // learn a new peak or adjust the reference during a repetition.
        if (Mathf.Abs(delta) < .12f || Mathf.Abs(delta) > .32f ||
            (delta > 0 ? lift < .40f : lift > .08f)) return;
        liftAngleOffset = Elevation(lift) - Elevation(firstRest.torsoLift);
        for (int i=0; i<scoredLegBones.Length; i++)
        {
            var bone = scoredLegBones[i];
            legOffsets[i] = Quaternion.FromToRotation(pose.directions[bone],firstRest.directions[bone]);
        }
        setRest = pose;
    }

    static float Elevation(float lift) => Mathf.Asin(Mathf.Clamp(lift,-1,1));
    float CorrectLift(float lift) => setRest == null ? lift : Mathf.Sin(Elevation(lift) - liftAngleOffset);

    internal void CorrectSetOffset(TargetPose pose)
    {
        if (setRest == null) return;
        pose.torsoLift = CorrectLift(pose.torsoLift);
        pose.bridgeLiftRatio -= setRest.bridgeLiftRatio - firstRest.bridgeLiftRatio;
        // Hip extension can cross straight (180 degrees). Preserve its sign
        // until the change from the starting pose has been applied.
        pose.leftHipAngle = 180 - Mathf.Abs(firstRest.leftFlexion + pose.leftFlexion - setRest.leftFlexion);
        pose.rightHipAngle = 180 - Mathf.Abs(firstRest.rightFlexion + pose.rightFlexion - setRest.rightFlexion);
        pose.leftKneeAngle -= setRest.leftKneeAngle - firstRest.leftKneeAngle;
        pose.rightKneeAngle -= setRest.rightKneeAngle - firstRest.rightKneeAngle;
        for (int i=0; i<scoredLegBones.Length; i++)
            pose.directions[scoredLegBones[i]] = legOffsets[i] * pose.directions[scoredLegBones[i]];
    }

    // Sample the same recording on each avatar. The start of the plateau is the
    // game's 100% mark. Keep the recorded peak as the pose quality target.
    internal bool CaptureTargets(Animator coach, Animator user, HipThrustPhaseTimeline timeline,
        string stateName, HipThrustHoldGeometry coachGeometry = null, bool continuousHold = false)
    {
        if (coach == null || !coach.isHuman || timeline == null || timeline.cycles.Length == 0) return false;
        var previous = coach.GetCurrentAnimatorStateInfo(0);
        try
        {
            using var patient = new PatientPoseReference(coach, user);
            void Sample(int frame)
            {
                coach.Play(stateName, 0, frame / timeline.sourceClip.frameRate / timeline.sourceClip.length);
                coach.Update(0);
                patient.Apply();
            }

            var cycle = timeline.cycles[0];
            Sample(cycle.liftStartFrame);
            if (!TryMeasurePose(patient.Animator, out restTarget) ||
                (coachGeometry != null && !coachGeometry.TryMeasurePose(coach, out coachGeometry.restTarget))) return false;

            liftStart = holdStart = 0;
            if (coachGeometry != null) coachGeometry.liftStart = coachGeometry.holdStart = 0;
            if (!continuousHold)
            {
                Sample(cycle.holdStartFrame);
                if (!SetLiftRange(patient.Animator) || (coachGeometry != null && !coachGeometry.SetLiftRange(coach))) return false;
            }

            Sample(HipThrustHold30Timeline.PeakFrame(timeline, 0));
            if (!TryMeasurePose(patient.Animator, out holdTarget) ||
                (coachGeometry != null && !coachGeometry.TryMeasurePose(coach, out coachGeometry.holdTarget))) return false;
            if (restTarget.hasBridgeLift && holdTarget.hasBridgeLift && restTarget.bridgeLiftRatio > holdTarget.bridgeLiftRatio)
                (restTarget, holdTarget) = (holdTarget, restTarget);
            return true;
        }
        finally
        {
            coach.Play(previous.fullPathHash, 0, previous.normalizedTime);
            coach.Update(0);
        }
    }

    bool SetLiftRange(Animator animator)
    {
        liftStart = restTarget.torsoLift;
        holdStart = MeasureLift(animator);
        return holdStart > liftStart + .001f;
    }

    static Transform Chest(Animator animator) =>
        animator.GetBoneTransform(HumanBodyBones.UpperChest) ??
        animator.GetBoneTransform(HumanBodyBones.Chest) ??
        animator.GetBoneTransform(HumanBodyBones.Spine);

    // Signed elevation relative to the chest avoids differences in reconstructed foot placement.
    static float Lift(Vector3 torso, Animator animator) => -Vector3.Dot(torso.normalized, animator.transform.up);
    static float MeasureLift(Animator animator) =>
        Lift(Chest(animator).position - animator.GetBoneTransform(HumanBodyBones.Hips).position, animator);
    float DynamicProgress(float lift) => Mathf.InverseLerp(liftStart, holdStart, lift);

    // Align the accepted low pose with zero without moving the recorded peak.
    // If the low reference is too close to the peak, avoid amplifying noise.
    static float CalibratedLift(float measured, float low, float high, float personalLow)
    {
        float span = high - low;
        if (span <= .001f) return measured;
        float excursion = Mathf.Max(high - personalLow, .6f * span);
        return low + (measured - personalLow) * span / excursion;
    }

    internal float ReadProgress(Animator patient)
    {
        float lift = CorrectLift(MeasureLift(patient));
        var rest = FiveImuVmcSession.BridgeReference(patient);
        return DynamicProgress(rest == null ? lift : CalibratedLift(lift, liftStart, holdStart, rest.torsoLift));
    }

    internal void CalibrateGameHeight(Animator patient, TargetPose pose)
    {
        CorrectSetOffset(pose);
        var rest = FiveImuVmcSession.BridgeReference(patient);
        if (rest == null) return;
        if (holdStart > liftStart)
            pose.torsoLift = CalibratedLift(pose.torsoLift, liftStart, holdStart, rest.torsoLift);
        else if (pose.hasBridgeLift && restTarget.hasBridgeLift && holdTarget.hasBridgeLift)
            pose.bridgeLiftRatio = CalibratedLift(pose.bridgeLiftRatio, restTarget.bridgeLiftRatio,
                holdTarget.bridgeLiftRatio, rest.bridgeLiftRatio);
    }

    public float CalculateProgress(TargetPose pose)
    {
        if (holdStart > liftStart)
            return DynamicProgress(pose.torsoLift);

        // Continuous holds and coaching retain their original scoring reference.
        // Hip and knee angles alone are ambiguous for a glute bridge: a user
        // can keep almost identical joint angles while moving the pelvis from
        // the mat to the raised position. Measure the pelvis distance from the
        // support plane formed by the upper torso and both feet instead. The
        // value is normalized by body span, so it transfers across avatars.
        if (pose.hasBridgeLift && restTarget.hasBridgeLift &&
            holdTarget.hasBridgeLift)
        {
            float lowerLift = Mathf.Min(
                restTarget.bridgeLiftRatio,
                holdTarget.bridgeLiftRatio);
            float upperLift = Mathf.Max(
                restTarget.bridgeLiftRatio,
                holdTarget.bridgeLiftRatio);
            float liftRange = upperLift - lowerLift;
            if (Mathf.Abs(liftRange) >= 0.02f)
            {
                return Mathf.Clamp01(
                    (pose.bridgeLiftRatio - lowerLift) /
                    liftRange);
            }
        }

        // Defensive fallback for malformed rigs whose feet and torso cannot
        // define a stable support plane.
        float fromRest = PoseDistance(pose, restTarget);
        float fromHold = PoseDistance(pose, holdTarget);
        return Mathf.Clamp01(fromRest / Mathf.Max(0.001f, fromRest + fromHold));
    }


    public float CalculatePoseQuality(
        TargetPose pose,
        TargetPose target,
        bool updateDiagnostics)
    {
        float leftHip = AngleScore(
            Mathf.Abs(pose.leftHipAngle - target.leftHipAngle),
            rule.perfectHipAngleError, rule.zeroHipAngleError);
        float rightHip = AngleScore(
            Mathf.Abs(pose.rightHipAngle - target.rightHipAngle),
            rule.perfectHipAngleError, rule.zeroHipAngleError);
        float leftKnee = AngleScore(
            Mathf.Abs(pose.leftKneeAngle - target.leftKneeAngle),
            rule.perfectKneeAngleError, rule.zeroKneeAngleError);
        float rightKnee = AngleScore(
            Mathf.Abs(pose.rightKneeAngle - target.rightKneeAngle),
            rule.perfectKneeAngleError, rule.zeroKneeAngleError);
        float leftDirection = DirectionScoreForLeg(
            pose,
            target,
            HumanBodyBones.LeftUpperLeg,
            HumanBodyBones.LeftLowerLeg);
        float rightDirection = DirectionScoreForLeg(
            pose,
            target,
            HumanBodyBones.RightUpperLeg,
            HumanBodyBones.RightLowerLeg);
        float hip = 0.5f * (leftHip + rightHip);
        float knees = 0.5f * (leftKnee + rightKnee);
        float legDirections = 0.5f * (leftDirection + rightDirection);
        float userSymmetry = Mathf.Abs(pose.leftHipAngle - pose.rightHipAngle);
        float targetSymmetry = Mathf.Abs(target.leftHipAngle - target.rightHipAngle);
        float symmetry = AngleScore(
            Mathf.Abs(userSymmetry - targetSymmetry),
            rule.perfectSymmetryError, rule.zeroSymmetryError);

        if (updateDiagnostics)
        {
            currentLeftLegQuality =
                0.45f * leftHip + 0.35f * leftDirection + 0.2f * leftKnee;
            currentRightLegQuality =
                0.45f * rightHip + 0.35f * rightDirection + 0.2f * rightKnee;
            currentTorsoQuality = 0.7f * hip + 0.3f * symmetry;
        }
        // Deliberately contains no arm, hand, neck or head term. Hip extension,
        // leg direction, knee angle and bilateral symmetry own the score.
        return 0.45f * hip + 0.3f * legDirections + 0.15f * knees + 0.1f * symmetry;
    }

    private float DirectionScoreForLeg(
        TargetPose pose,
        TargetPose target,
        HumanBodyBones upperLeg,
        HumanBodyBones lowerLeg)
    {
        float total = 0f;
        int count = 0;
        HumanBodyBones[] bones = { upperLeg, lowerLeg };
        foreach (HumanBodyBones bone in bones)
        {
            if (pose.directions.TryGetValue(bone, out Vector3 current) &&
                target.directions.TryGetValue(bone, out Vector3 expected))
            {
                total += AngleScore(
                    Vector3.Angle(current, expected),
                    rule.perfectLegDirectionError,
                    rule.zeroLegDirectionError);
                count++;
            }
        }
        return count > 0 ? total / count : 0f;
    }


    private static float PoseDistance(TargetPose left, TargetPose right)
    {
        float hipDistance = 0.5f * (
            Mathf.Abs(left.leftHipAngle - right.leftHipAngle) +
            Mathf.Abs(left.rightHipAngle - right.rightHipAngle));
        float kneeDistance = 0.5f * (
            Mathf.Abs(left.leftKneeAngle - right.leftKneeAngle) +
            Mathf.Abs(left.rightKneeAngle - right.rightKneeAngle));
        return 0.75f * hipDistance + 0.25f * kneeDistance;
    }

    public bool TryMeasurePose(Animator animator, out TargetPose pose)
    {
        pose = new TargetPose();
        if (animator == null || !animator.isHuman)
        {
            return false;
        }
        Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
        Transform chest = Chest(animator);
        Transform leftKnee = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
        Transform rightKnee = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
        Transform leftAnkle = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
        Transform rightAnkle = animator.GetBoneTransform(HumanBodyBones.RightFoot);
        if (hips == null || chest == null || leftKnee == null || rightKnee == null ||
            leftAnkle == null || rightAnkle == null)
        {
            return false;
        }

        pose.leftHipAngle = Vector3.Angle(chest.position - hips.position,
            leftKnee.position - hips.position);
        var leftShoulder=animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        var rightShoulder=animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
        if(leftShoulder==null||rightShoulder==null)return false;
        Vector3 torso=chest.position-hips.position;
        Vector3 poseUp=animator.transform.parent!=null?animator.transform.parent.up:Vector3.up;
        pose.torsoLift = Lift(torso, animator);
        pose.torsoVertical=Mathf.Abs(Vector3.Dot(torso.normalized,poseUp));
        pose.bodyFrontUp=Vector3.Dot(Vector3.Cross(rightShoulder.position-leftShoulder.position,torso).normalized,poseUp);
        pose.rightHipAngle = Vector3.Angle(chest.position - hips.position,
            rightKnee.position - hips.position);
        pose.leftKneeAngle = Vector3.Angle(hips.position - leftKnee.position,
            leftAnkle.position - leftKnee.position);
        pose.rightKneeAngle = Vector3.Angle(hips.position - rightKnee.position,
            rightAnkle.position - rightKnee.position);
        Vector3 ankleMidpoint = 0.5f *
            (leftAnkle.position + rightAnkle.position);
        Vector3 ankleAxis = rightAnkle.position - leftAnkle.position;
        pose.leftFlexion = Vector3.SignedAngle(-torso,leftKnee.position-hips.position,ankleAxis);
        pose.rightFlexion = Vector3.SignedAngle(-torso,rightKnee.position-hips.position,ankleAxis);
        Vector3 torsoToFeet = ankleMidpoint - chest.position;
        Vector3 supportPlaneNormal = Vector3.Cross(ankleAxis, torsoToFeet);
        float bodySpan = torsoToFeet.magnitude;
        if (supportPlaneNormal.sqrMagnitude > 0.000001f && bodySpan > 0.001f)
        {
            pose.bridgeLiftRatio = Mathf.Abs(Vector3.Dot(
                hips.position - chest.position,
                supportPlaneNormal.normalized)) / bodySpan;
            pose.hasBridgeLift = true;
        }
        Dictionary<HumanBodyBones, Vector3> captured = poseCapture.CaptureRawPose(animator);
        foreach (KeyValuePair<HumanBodyBones, Vector3> entry in captured)
        {
            pose.directions[entry.Key] = entry.Value;
        }
        pose.valid = true;
        foreach (var bone in scoredLegBones) pose.valid &= pose.directions.ContainsKey(bone);
        return pose.valid;
    }


    private static float AngleScore(float error, float perfect, float zero)
    {
        float normalized = Mathf.InverseLerp(perfect, Mathf.Max(perfect + 0.01f, zero), error);
        float eased = normalized * normalized * (3f - 2f * normalized);
        return (1f - eased) * 100f;
    }

}
