using UnityEngine;
using Bone = UnityEngine.HumanBodyBones;

// The admin recording defines reach. The lesson's own range still defines
// neutral, opposite-side control and correction cues.
internal sealed class CoachLessonEvidence
{
    readonly CoachLessonData lesson;
    readonly RecordedThresholdPose targets;
    readonly Vector3[] range = new Vector3[2];
    readonly Vector3[] neutral = new Vector3[2];
    readonly Vector3[] current = new Vector3[2];
    readonly float[] progress = new float[2];
    readonly float supportRatio;
    readonly float referenceFront;
    bool ready, supported, firstReached, crossedNeutral, reached, counted;
    string relaxHint;
    int calibration = -1;
    internal int CompleteCycles { get; private set; }

    internal CoachLessonEvidence(Animator coach, Animator patient, CoachMotionPackage package, float supportRatio)
    {
        lesson = package.lesson;
        this.supportRatio = supportRatio;
        if (!lesson.IsCat) targets = new RecordedThresholdPose(lesson.protocol);
        if (lesson.IsRelax) return;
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
        segment >= 1 && segment <= lesson.phases.Length * 2 ? lesson.phases[(segment - 1) / 2].Bones : null;

    bool HasSupport(Animator user, int segment)
    {
        if (!CoachTargetCriterion.Floor(user, out float front, out float tilt) ||
            Mathf.Abs(tilt) >= .7f || Mathf.Abs(front) <= .35f || front * referenceFront <= 0 ||
            !PoseScorer.TryCapturePreparationPose(user, user.transform.up, out var pose)) return false;
        float minimum = Vector3.Distance(pose.hips, pose.upperTorso) * supportRatio;
        if (lesson.protocol == "P03")
        {
            var sensors = FiveImuVmcSession.DeadBugTrackers(user);
            // During leg extension the forearms can move slightly away from calibration.
            float armTolerance = segment == 0 ? 25f : 35f;
            if (sensors != null)
                return CoachTargetCriterion.TabletopTrackerMatches(sensors, BodyPart.LeftArm, armTolerance) &&
                    CoachTargetCriterion.TabletopTrackerMatches(sensors, BodyPart.RightArm, armTolerance);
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

    internal (string hint, string supportCue) Correction(int segment)
    {
        if (lesson.IsRelax) return (ready ? relaxHint : "先仰卧屈膝，双脚踩地", null);
        int side = (segment - 1) / 2;
        string target = lesson.phases[side].Region switch
        {
            PoseGuidanceRegionMask.LeftArm => "左手",
            PoseGuidanceRegionMask.RightArm => "右手",
            PoseGuidanceRegionMask.LeftLeg => "左腿",
            _ => "右腿"
        };
        if (progress[1 - side] >= lesson.phases[1 - side].simple) return ("换侧，只伸" + target, null);
        if (!supported) return lesson.protocol switch
        {
            "P03" => ("双臂保持朝上", "tabletop_arms"),
            "P05" => ("双膝保持支撑", "quadruped_shanks"),
            _ => ("双手保持支撑", "quadruped_arms")
        };
        if (Mathf.Abs(progress[1 - side]) > lesson.phases[1 - side].rest) return ("保持另一侧不动", null);
        return (target + (lesson.protocol == "P03" ? "再伸直一点" :
            lesson.protocol == "P05" ? "再向前伸一点" : "再向后伸一点"), null);
    }

    internal void Reset()
    {
        targets?.Reset();
        ready = false;
        CompleteCycles = 0;
        DiscardPartialCycle();
    }

    internal void DiscardPartialCycle() => firstReached = crossedNeutral = reached = counted = false;

    internal void BeginSegment(int segment)
    {
        if (segment == 0 || segment == 1 || (!lesson.IsCat && (segment & 1) == 1))
            DiscardPartialCycle();
    }

    // Relative to the trunk so that camera rotation and patient scale don't change the test.
    // The three recorded cycles start near -0.8 and hug near +0.7 on this axis.
    internal static bool MeasureRelax(Animator user, CoachLessonData.Phase phase, string level,
        RecordedThresholdPose targets, out bool hug, out bool rest, out string hint)
    {
        hug = rest = false;
        hint = "仰卧屈膝，双脚踩地";
        if (!CoachTargetCriterion.Floor(user, out float front, out float tilt) ||
            Mathf.Abs(tilt) >= .7f || front <= .35f) return false;
        Vector3 At(Bone bone) => user.GetBoneTransform(bone).position;
        var hips = At(Bone.Hips);
        var trunk = At(Bone.Head) - hips;
        var up = user.transform.up;
        bool returned = true;
        int hands = 0;
        for (int i = 0; i < 2; i++)
        {
            var knee = At(i == 0 ? Bone.LeftLowerLeg : Bone.RightLowerLeg);
            var wrist = At(i == 0 ? Bone.LeftHand : Bone.RightHand);
            var ankle = At(i == 0 ? Bone.LeftFoot : Bone.RightFoot);
            if (Vector3.Dot(knee - hips, up) <= 0f) return false;
            float flexion = Vector3.Dot((knee - hips).normalized, trunk.normalized);
            if (Vector3.Distance(wrist, knee) <= .55f * trunk.magnitude) hands |= 1 << i;
            // Knees can return while the shins are still suspended.
            returned &= flexion <= -.8f + phase.rest && Vector3.Dot(ankle - hips, up) <= 0f &&
                Vector3.Dot(wrist - hips, up) < .4f * trunk.magnitude;
        }
        if (returned && !targets.Ready && !targets.Capture(user)) return false;
        rest = returned;
        bool lifted = !rest && targets.Hit(user, level, RhythmBodyTarget.LeftFoot, out _) &&
            targets.Hit(user, level, RhythmBodyTarget.RightFoot, out _);
        hug = lifted && hands == 3;
        hint = !lifted ? "双膝再靠近胸前一点" : hands switch
        {
            0 => "双手抱住双膝", 1 => "右手抱住右膝", 2 => "左手抱住左膝", _ => null
        };
        return true;
    }

    bool ObserveRelax(Animator user, int segment, string level, out bool atTarget)
    {
        atTarget = false;
        int index = Mathf.Clamp((segment - 1) / 2, 0, lesson.phases.Length - 1);
        if (!MeasureRelax(user, lesson.phases[index], level, targets, out bool hug, out bool rest, out relaxHint)) return false;
        if (rest) ready = true;
        if (!ready) return false;
        if (segment == 0) atTarget = rest;
        if (segment > 0 && segment <= 2 * lesson.phases.Length)
        {
            if ((segment & 1) == 1) atTarget = hug;
            else if (rest && reached && !counted)
            {
                counted = true;
                CompleteCycles++;
            }
        }
        return true;
    }

    internal bool Observe(Animator user, int segment, string level, int generation, out bool atTarget)
    {
        atTarget = false;
        if (generation != calibration)
        {
            calibration = generation;
            targets?.Reset();
            ready = false;
            DiscardPartialCycle();
        }
        if (lesson.IsRelax) return ObserveRelax(user, segment, level, out atTarget);
        if (lesson.IsCat)
        {
            if (!LyingCatPose.TryCapture(user, out var pose) || !pose.Supported) return false;
            current[0] = current[1] = new Vector3(pose.SpineBend, pose.ChestBend);
        }
        else
        {
            supported = HasSupport(user, segment);
            if (!ready && !supported) return false;
            for (int i = 0; i < 2; i++)
            {
                current[i] = Point(user, i);
                if (!(current[i].sqrMagnitude < float.PositiveInfinity)) return false;
            }
        }
        if (!ready)
        {
            if (!lesson.IsCat && !targets.Capture(user)) return false;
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
        // Still measure a lifted support limb so the coach can identify a side error.
        if (!lesson.IsCat && !supported) return false;
        atTarget = Evaluate(user, segment, level);
        return true;
    }

    bool Evaluate(Animator user, int segment, string level)
    {
        if (!lesson.IsCat && (segment == 1 || segment == 3))
        {
            int side = (segment - 1) / 2;
            var limb = lesson.phases[side].Region switch
            {
                PoseGuidanceRegionMask.LeftArm => RhythmBodyTarget.LeftHand,
                PoseGuidanceRegionMask.RightArm => RhythmBodyTarget.RightHand,
                PoseGuidanceRegionMask.LeftLeg => RhythmBodyTarget.LeftFoot,
                PoseGuidanceRegionMask.RightLeg => RhythmBodyTarget.RightFoot,
                _ => RhythmBodyTarget.Waist
            };
            return Mathf.Abs(progress[1 - side]) <= lesson.phases[1 - side].rest &&
                targets.Hit(user, level, limb, out _);
        }
        float first = progress[0], second = progress[1];
        var a = lesson.phases[0];
        var b = lesson.phases[1];
        bool neutralPose = Mathf.Abs(first) <= a.rest && Mathf.Abs(second) <= b.rest;
        if (segment == 1)
            return first >= a.Threshold(level) && first > second;
        if (lesson.IsCat && firstReached && (segment == 2 || segment == 3) && neutralPose)
            crossedNeutral = true;
        if (segment == 3)
            return second >= b.Threshold(level) && second > first;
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
