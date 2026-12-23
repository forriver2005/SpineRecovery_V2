using System;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;
using Bone = UnityEngine.HumanBodyBones;
using Mask = PoseGuidanceRegionMask;

// A lesson index belongs to one exact HumanPose recording. Frame indices are
// inclusive. Thresholds are fractions of each target's own recorded excursion.
[Serializable]
internal sealed class CoachLessonData
{
    [Serializable]
    internal sealed class Phase
    {
        public string target;
        public int start, peak, release, end;
        public float simple, standard, hard, rest;
        public float Threshold(string level) => level == "simple" ? simple : level == "hard" ? hard : standard;
        public Mask Region => target switch
        {
            "LeftArm" => Mask.LeftArm, "RightArm" => Mask.RightArm,
            "LeftLeg" => Mask.LeftLeg, "RightLeg" => Mask.RightLeg,
            "Lower" or "Arch" => Mask.Torso, _ => Mask.None
        };
        [NonSerialized] private Bone[] bones;
        internal Bone[] Bones => bones ??= Region switch
        {
            Mask.LeftArm => new[] { Bone.LeftUpperArm, Bone.LeftLowerArm },
            Mask.RightArm => new[] { Bone.RightUpperArm, Bone.RightLowerArm },
            Mask.LeftLeg => new[] { Bone.LeftUpperLeg, Bone.LeftLowerLeg },
            Mask.RightLeg => new[] { Bone.RightUpperLeg, Bone.RightLowerLeg },
            _ => null
        };
    }

    public string protocol, motionSha256;
    public Phase[] phases;
    internal bool IsCat => protocol == "P07";
    internal string TargetAt(int segment) => phases[(segment - 1) / 2].target;
    internal string VoiceKey => IsCat ? "catcamel_cycle" : protocol switch
    {
        "P03" => "deadbug_legs_only", "P05" => "birddog_arms_only", _ => "birddog_legs_only"
    };

    internal static bool IsBundled(string code) =>
        Resources.Load<TextAsset>("CoachMotions/" + code + ".lesson") != null &&
        Resources.Load<TextAsset>("CoachMotions/" + code + ".motion") != null;

    internal static CoachMotionPackage Load(string code)
    {
        string path = "CoachMotions/" + code;
        var index = Resources.Load<TextAsset>(path + ".lesson");
        if (!index) return null;
        var source = Resources.Load<TextAsset>(path + ".motion");
        try
        {
            if (!source) throw new InvalidDataException("缺少动作录制文件");
            var lesson = JsonUtility.FromJson<CoachLessonData>(index.text);
            using var sha = SHA256.Create();
            var hash = BitConverter.ToString(sha.ComputeHash(source.bytes)).Replace("-", "");
            if (lesson == null || lesson.protocol != code ||
                !string.Equals(hash, lesson.motionSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("教学配置与动作录制不匹配");
            return lesson.Build(ReadRecording(source));
        }
        catch (Exception e) when (e is ArgumentException || e is InvalidDataException)
        {
            Debug.LogError($"[CoachLesson] {code}: {e.Message}");
            return null;
        }
    }

    internal static CoachMotionPackage ReadRecording(TextAsset source)
    {
        var recording = JsonUtility.FromJson<CoachMotionPackage>(source.text);
        if (recording?.segments?.Length != 1 || recording.segments[0]?.frames == null ||
            Array.Exists(recording.segments[0].frames, frame => frame == null) || !recording.IsValid(out _))
            throw new InvalidDataException("需要一段完整的 HumanPose 录制");
        var frames = recording.segments[0].frames;
        if (frames.Length < 2 || frames[0].time != 0)
            throw new InvalidDataException("录制需包含从零秒开始的连续动作");
        for (int i = 1; i < frames.Length; i++)
            if (!(frames[i].time > frames[i - 1].time && frames[i].time < float.PositiveInfinity))
                throw new InvalidDataException("录制的关键帧时间必须递增");
        return recording;
    }

    internal CoachMotionPackage Build(CoachMotionPackage recording)
    {
        if (phases?.Length != 2 || phases[0] == null || phases[1] == null)
            throw new InvalidDataException("需要两个教学目标");
        var frames = recording.segments[0].frames;
        var pair = phases[0].Region | phases[1].Region;
        bool validPair = protocol switch
        {
            "P03" or "P06" => pair == (Mask.LeftLeg | Mask.RightLeg),
            "P05" => pair == (Mask.LeftArm | Mask.RightArm),
            "P07" => phases[0].target == "Lower" && phases[1].target == "Arch" &&
                phases[0].end == phases[1].start,
            _ => false
        };
        if (!validPair) throw new InvalidDataException("目标部位、左右侧或下腰弓腰顺序不正确");
        foreach (var p in phases)
            if (!(0 <= p.start && p.start < p.peak && p.peak <= p.release && p.release < p.end &&
                p.end < frames.Length && 0 <= p.rest && p.rest < p.simple && p.simple <= p.standard &&
                p.standard <= p.hard && p.hard < float.PositiveInfinity))
                throw new InvalidDataException("切片帧号或分级阈值不正确");

        var ready = frames[phases[0].start];
        if (IsCat)
        {
            Vector2 Range(Phase p)
            {
                var peak = frames[p.peak].muscles;
                return new Vector2(peak[TorsoProgress.Spine] - ready.muscles[TorsoProgress.Spine],
                    peak[TorsoProgress.Chest] - ready.muscles[TorsoProgress.Chest]);
            }
            var lower = Range(phases[0]);
            var arch = Range(phases[1]);
            if (!TorsoProgress.HasFlexionRange(lower.x, lower.y) || !TorsoProgress.HasFlexionRange(arch.x, arch.y) ||
                Vector2.Dot(lower, arch) >= 0)
                throw new InvalidDataException("下腰和弓腰需要位于中立位两侧");
        }
        else
        {
            // Catch a mirrored label before it sends cues to the wrong tracker.
            foreach (var p in phases)
            {
                float Travel(Bone[] bones)
                {
                    float sum = 0f;
                    foreach (var bone in bones)
                    for (int axis = 0; axis < 3; axis++)
                    {
                        int m = HumanTrait.MuscleFromBone((int)bone, axis);
                        if (m < 0) continue;
                        float d = frames[p.peak].muscles[m] - frames[p.start].muscles[m];
                        sum += d * d;
                    }
                    return sum;
                }
                var opposite = p == phases[0] ? phases[1] : phases[0];
                if (!(Travel(p.Bones) > Travel(opposite.Bones)))
                    throw new InvalidDataException($"示范主运动侧与 {p.target} 标记不符");
            }
        }

        var segments = new CoachMotionSegment[6];
        segments[0] = Segment("准备", new[] { Copy(ready, 0) }, Mask.None);
        for (int i = 0; i < 2; i++)
        {
            var phase = phases[i];
            var move = Slice(frames, phase.start, phase.peak);
            var back = Slice(frames, phase.release, phase.end);
            var peak = move[move.Length - 1];
            CoachMotionFrame.AlignSegmentEndpoints(move, ready, peak);
            CoachMotionFrame.AlignSegmentEndpoints(back, peak, ready);
            string label = IsCat ? (i == 0 ? "下腰" : "弓腰") :
                protocol == "P03" ? "放下" : "伸展";
            segments[1 + i * 2] = Segment(label, move, phase.Region);
            segments[2 + i * 2] = Segment(IsCat && i == 0 ? "经过中立位" : "回位", back, Mask.None);
        }
        segments[5] = Segment("完成", new[] { Copy(ready, 0) }, Mask.None);
        return new CoachMotionPackage
        {
            actionId = IsCat ? "cat_camel" : protocol == "P03" ? "dead_bug" : "bird_dog",
            packageId = VoiceKey, packageVersion = recording.packageVersion, sourceClipName = recording.sourceClipName,
            displayName = recording.displayName, fps = recording.fps, libraryFirstFrame = frames[0], libraryPreparationFrame = ready,
            segments = segments, lesson = this
        };
    }

    CoachMotionSegment Segment(string label, CoachMotionFrame[] frames, Mask active) => new CoachMotionSegment
    {
        label = label, sourceStateName = label, frames = frames,
        scoringDuration = IsCat ? 2f : 5f, scoreLeniency = IsCat ? LumbarCoachMode.ForAction("cat_camel").scoreLeniency : 3f,
        applyFormalActionScoreMapping = active != Mask.None,
        poseGuidanceRule = new SegmentPoseGuidanceRule
        {
            mode = active == Mask.None ? PoseGuidanceProfileMode.Disabled : PoseGuidanceProfileMode.Explicit,
            activeRegions = active,
            stabilizerRegions = IsCat ? Mask.LeftArm | Mask.RightArm | Mask.LeftLeg | Mask.RightLeg : Mask.Torso
        }
    };

    static CoachMotionFrame Copy(CoachMotionFrame source, float time) => new CoachMotionFrame
    {
        time = time, bodyPosition = source.bodyPosition, bodyRotation = source.bodyRotation,
        muscles = (float[])source.muscles.Clone()
    };

    static CoachMotionFrame[] Slice(CoachMotionFrame[] frames, int first, int last)
    {
        var result = new CoachMotionFrame[last - first + 1];
        for (int i = first; i <= last; i++)
            result[i - first] = Copy(frames[i], frames[i].time - frames[first].time);
        return result;
    }
}
