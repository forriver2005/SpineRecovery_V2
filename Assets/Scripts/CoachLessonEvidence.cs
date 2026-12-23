using UnityEngine;
using Bone = UnityEngine.HumanBodyBones;

// Only the new courses use this reference. Sample the two endpoints on the
// patient's proportions, then compare live excursions from their own neutral.
internal sealed class CoachLessonEvidence
{
    readonly CoachLessonData lesson;
    readonly Vector3[] range = new Vector3[2];
    readonly Vector3[] neutral = new Vector3[2];
    readonly Vector3[] current = new Vector3[2];
    readonly float[] progress = new float[2];
    readonly float supportRatio;
    readonly float referenceFront;
    bool ready, firstReached, crossedNeutral, reached, counted;
    int calibration = -1;
    internal int CompleteCycles { get; private set; }

    internal CoachLessonEvidence(Animator coach, Animator patient, CoachMotionPackage package, float supportRatio)
    {
        lesson = package.lesson;
        this.supportRatio = supportRatio;
        if (lesson.IsCat)
        {
            for (int i = 0; i < 2; i++)
            {
                var frames = package.segments[1 + 2 * i].frames;
                var peak = frames[frames.Length - 1].muscles;
                var rest = frames[0].muscles;
                range[i] = new Vector3(peak[TorsoProgress.Spine] - rest[TorsoProgress.Spine],
                    peak[TorsoProgress.Chest] - rest[TorsoProgress.Chest]);
            }
            return;
        }
        using var reference = new PatientPoseReference(coach, patient);
        using var handler = new HumanPoseHandler(coach.avatar, coach.transform);
        var saved = new HumanPose();
        handler.GetHumanPose(ref saved);
        var pose = new HumanPose();
        try
        {
            for (int i = 0; i < 2; i++)
            {
                var frames = package.segments[i * 2 + 1].frames;
                Vector3 Sample(CoachMotionFrame frame)
                {
                    frame.ApplyTo(ref pose);
                    handler.SetHumanPose(ref pose);
                    reference.Apply();
                    return Point(reference.Animator, i);
                }
                range[i] = Sample(frames[frames.Length - 1]) - Sample(frames[0]);
                CoachTargetCriterion.Floor(reference.Animator, out referenceFront, out _);
            }
        }
        finally { handler.SetHumanPose(ref saved); }
    }

    Vector3 Point(Animator avatar, int i)
    {
        var bones = lesson.phases[i].Bones;
        bool left = bones[0] == Bone.LeftUpperArm || bones[0] == Bone.LeftUpperLeg;
        bool hand = lesson.protocol == "P05";
        var tip = avatar.GetBoneTransform(hand ? (left ? Bone.LeftHand : Bone.RightHand) :
            (left ? Bone.LeftFoot : Bone.RightFoot));
        var hips = avatar.GetBoneTransform(Bone.Hips);
        var knee = avatar.GetBoneTransform(bones[1]);
        if (!tip || !hips || !knee || !AnatomicalMotionScoringEngine.TryGetBodyFrame(avatar, out var frame))
            return Vector3.positiveInfinity;
        Vector3 position = hand ? tip.position : Vector3.Lerp(knee.position, tip.position, .7f);
        return Quaternion.Inverse(frame) * (position - hips.position);
    }

    internal Bone[] ScoringBones(int segment) =>
        segment is >= 1 and <= 4 ? lesson.phases[(segment - 1) / 2].Bones : null;

    bool HasSupport(Animator user, int segment)
    {
        if (!CoachTargetCriterion.Floor(user, out float front, out float tilt) ||
            Mathf.Abs(tilt) >= .7f || Mathf.Abs(front) <= .35f || front * referenceFront <= 0 ||
            !PoseScorer.TryCapturePreparationPose(user, user.transform.up, out var pose)) return false;
        float minimum = Vector3.Distance(pose.hips, pose.upperTorso) * supportRatio;
        if (lesson.protocol == "P03")
        {
            var sensors = FiveImuVmcSession.DeadBugTrackers(user);
            if (sensors != null)
                return CoachTargetCriterion.TabletopTrackerMatches(sensors, BodyPart.LeftArm) &&
                    CoachTargetCriterion.TabletopTrackerMatches(sensors, BodyPart.RightArm);
            return Vector3.Dot(pose.leftHand - pose.leftShoulder, pose.worldUp) >= minimum &&
                Vector3.Dot(pose.rightHand - pose.rightShoulder, pose.worldUp) >= minimum;
        }
        var active = ready && segment is >= 1 and <= 4
            ? lesson.phases[(segment - 1) / 2].Region : PoseGuidanceRegionMask.None;
        return (active == PoseGuidanceRegionMask.LeftArm || Vector3.Dot(pose.leftShoulder - pose.leftHand, pose.worldUp) >= minimum) &&
            (active == PoseGuidanceRegionMask.RightArm || Vector3.Dot(pose.rightShoulder - pose.rightHand, pose.worldUp) >= minimum) &&
            (active == PoseGuidanceRegionMask.LeftLeg || Vector3.Dot(pose.leftUpperLeg - pose.leftKnee, pose.worldUp) >= minimum * .5f) &&
            (active == PoseGuidanceRegionMask.RightLeg || Vector3.Dot(pose.rightUpperLeg - pose.rightKnee, pose.worldUp) >= minimum * .5f);
    }

    internal void Reset()
    {
        ready = false;
        CompleteCycles = 0;
        DiscardPartialCycle();
    }

    internal void DiscardPartialCycle() => firstReached = crossedNeutral = reached = counted = false;

    internal void BeginSegment(int segment)
    {
        if (segment == 0 || segment == 1 || (!lesson.IsCat && segment == 3))
            DiscardPartialCycle();
    }

    internal bool Observe(Animator user, int segment, string level, int generation, out bool atTarget)
    {
        atTarget = false;
        if (generation != calibration)
        {
            calibration = generation;
            ready = false;
            DiscardPartialCycle();
        }
        if (lesson.IsCat)
        {
            if (!LyingCatPose.TryCapture(user, out var pose) || !pose.Supported) return false;
            current[0] = current[1] = new Vector3(pose.SpineBend, pose.ChestBend);
        }
        else
        {
            if (!HasSupport(user, segment)) return false;
            for (int i = 0; i < 2; i++)
            {
                current[i] = Point(user, i);
                if (!(current[i].sqrMagnitude < float.PositiveInfinity)) return false;
            }
        }
        if (!ready)
        {
            current.CopyTo(neutral, 0);
            ready = true;
        }
        for (int i = 0; i < 2; i++)
        {
            var delta = current[i] - neutral[i];
            Vector3 d = range[i];
            if (!(d.sqrMagnitude > 1e-8f && d.sqrMagnitude < float.PositiveInfinity)) return false;
            progress[i] = lesson.IsCat ? TorsoProgress.Flexion(delta.x, delta.y, d.x, d.y)
                : Vector3.Dot(delta, d) / d.sqrMagnitude;
        }
        atTarget = Evaluate(segment, level, progress[0], progress[1]);
        return true;
    }

    internal bool Evaluate(int segment, string level, float first, float second)
    {
        var a = lesson.phases[0];
        var b = lesson.phases[1];
        bool neutralPose = Mathf.Abs(first) <= a.rest && Mathf.Abs(second) <= b.rest;
        if (segment == 1)
            return first >= a.Threshold(level) && (lesson.IsCat ? first > second : Mathf.Abs(second) <= b.rest);
        if (lesson.IsCat && firstReached && (segment == 2 || segment == 3) && neutralPose)
            crossedNeutral = true;
        if (segment == 3)
            return second >= b.Threshold(level) && (lesson.IsCat ? second > first : Mathf.Abs(first) <= a.rest);
        if ((segment == 4 || segment == 2 && !lesson.IsCat) && neutralPose && reached && !counted)
        {
            counted = true;
            CompleteCycles++;
        }
        return false;
    }

    // Only the same confirmed target that turns green can earn a completed return.
    internal void ConfirmTarget(int segment)
    {
        if (!lesson.IsCat) reached = true;
        else if (segment == 1) firstReached = true;
        else if (segment == 3 && crossedNeutral) reached = true;
    }
}
