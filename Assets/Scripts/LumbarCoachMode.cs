using System;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

// The common practice UI stays in the gender-specific scenes. Only recorded
// motion, relevant body regions and teaching instructions vary by exercise.
public sealed class LumbarCoachProfile
{
    public string actionId;
    public string displayName;
    public string sceneName;
    public int clip;
    public float from, peak, returnFrom, to;
    public string preparation, instruction, recovery;
    public PoseGuidanceRegionMask active, support;
    public TorsoHighlightArea torsoHighlightArea;
    public HumanBodyBones[] scoringBones, movementBones;
    public TrackerWearLocation[] targetHapticLocations;
    public HumanBodyBones[][] targetHapticMovementBones;
    public bool positiveHighlightAtTarget;
    public bool UsesTrunkFlexion => actionId == "cat_camel" || actionId == "curl_up";
    public bool rightSupport;
    public float[] recordedStart, recordedTarget;
    public float feedbackEnterMin = 0.88f, feedbackEnterMax = 1.12f;
    public float feedbackReleaseMin = 0.78f, feedbackReleaseMax = 1.22f;
    public float feedbackStableSeconds = 0.2f;
    public float readyProgress = 0.15f, relaxedProgress = 0.3f;
    public float tiltTolerance = 35f, hipTolerance = 60f;
    public float hapticMinimumSeconds = 0.16f, scoreLeniency = 1.8f, axisMinimumDegrees = 5f;
}

public static class LumbarCoachMode
{
    private static readonly HumanBodyBones[] Torso =
    {
        HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest
    };
    private static readonly HumanBodyBones[] TrunkMotion =
    {
        HumanBodyBones.Spine, HumanBodyBones.Chest
    };
    private static readonly HumanBodyBones[] Legs =
    {
        HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg,
        HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg
    };
    private const PoseGuidanceRegionMask BothLegs =
        PoseGuidanceRegionMask.LeftLeg | PoseGuidanceRegionMask.RightLeg;
    private const PoseGuidanceRegionMask BothArms =
        PoseGuidanceRegionMask.LeftArm | PoseGuidanceRegionMask.RightArm;

    public static readonly LumbarCoachProfile[] Profiles =
    {
        new LumbarCoachProfile
        {
            actionId = "cat_camel", displayName = "卧位猫", sceneName = "CatCamelPractice", clip = 23,
            from = 10f, peak = 14.5f, returnFrom = 16f, to = 20f,
            preparation = "四点支撑准备，双手在肩下，双膝在髋下，保持脊柱中立",
            instruction = "缓慢拱起胸腰背部，收紧腹部并随呼吸活动脊柱，不追求极限幅度",
            recovery = "缓慢回到中立支撑位，保持颈部放松，短暂休息",
            active = PoseGuidanceRegionMask.Torso, support = BothLegs | BothArms,
            torsoHighlightArea = TorsoHighlightArea.Back,
            targetHapticLocations = new[] { TrackerWearLocation.Abdomen },
            targetHapticMovementBones = new[] { TrunkMotion },
            positiveHighlightAtTarget = true,
            feedbackEnterMin = LyingCatThresholds.Target, feedbackEnterMax = float.PositiveInfinity,
            feedbackReleaseMin = LyingCatThresholds.Target, feedbackReleaseMax = float.PositiveInfinity, feedbackStableSeconds = 0.100f,
            readyProgress = LyingCatThresholds.Target, relaxedProgress = LyingCatThresholds.Rest,
            scoreLeniency = 3.8f, axisMinimumDegrees = 1.5f, hapticMinimumSeconds = 0.060f,
            scoringBones = Torso,
            movementBones = TrunkMotion
        },
        CreateSideBridgeProfile(false),
        new LumbarCoachProfile
        {
            actionId = "curl_up", displayName = "卷腹", sceneName = "CurlUpPractice", clip = 28,
            from = 7f, peak = 10.5f, returnFrom = 12.5f, to = 15.5f,
            preparation = "仰卧屈膝准备，双脚着地，腰背保持舒适，颈部放松",
            instruction = "收紧腹部，小幅抬起肩胛下角，保持腰椎舒适并正常呼吸",
            recovery = "缓慢放下上背，保持腹部控制，回到仰卧准备位休息",
            active = PoseGuidanceRegionMask.Torso, support = BothLegs,
            torsoHighlightArea = TorsoHighlightArea.Abdomen,
            targetHapticLocations = new[] { TrackerWearLocation.Abdomen },
            targetHapticMovementBones = new[] { TrunkMotion },
            positiveHighlightAtTarget = true,
            feedbackEnterMin = 1f, feedbackEnterMax = float.PositiveInfinity, feedbackReleaseMin = 1f, feedbackReleaseMax = float.PositiveInfinity, feedbackStableSeconds = 0.100f,
            readyProgress = 1f, relaxedProgress = .5f, tiltTolerance = 70f, hipTolerance = 105f, scoreLeniency = 3.8f, axisMinimumDegrees = 1.5f, hapticMinimumSeconds = 0.060f,
            scoringBones = Torso, movementBones = TrunkMotion
        },
        CreateSideBridgeProfile(true)
    };

    private static LumbarCoachProfile CreateSideBridgeProfile(bool rightSupport)
    {
        var movement = Join(TrunkMotion, new[] { HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg });
        var supportArm = rightSupport
            ? new[] { HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm }
            : new[] { HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm };
        return new LumbarCoachProfile
        {
            actionId = rightSupport ? "side_bridge_right" : "side_bridge",
            displayName = rightSupport ? "右侧桥" : "侧桥",
            sceneName = rightSupport ? CoachModeNavigation.SideBridgeRightCoachScene : CoachModeNavigation.SideBridgeCoachScene,
            rightSupport = rightSupport, clip = 27,
            feedbackEnterMin = 1f, feedbackEnterMax = float.PositiveInfinity,
            feedbackReleaseMin = 1f, feedbackReleaseMax = float.PositiveInfinity,
            readyProgress = 1f, relaxedProgress = .5f,
            from = 14f, peak = 17f, returnFrom = 23f, to = 26f,
            preparation = rightSupport ? "右侧卧，右前臂支撑准备" : "侧卧支撑准备，先看清示范侧别",
            instruction = "按录制侧别短暂撑起，正常呼吸；可随时回落",
            recovery = "缓慢放下骨盆，回到侧卧支撑位休息",
            active = PoseGuidanceRegionMask.Torso,
            support = BothLegs | (rightSupport ? PoseGuidanceRegionMask.RightArm : PoseGuidanceRegionMask.LeftArm),
            torsoHighlightArea = rightSupport ? TorsoHighlightArea.RightWaist : TorsoHighlightArea.LeftWaist,
            targetHapticLocations = new[] { TrackerWearLocation.Abdomen },
            targetHapticMovementBones = new[] { movement },
            positiveHighlightAtTarget = true,
            scoringBones = Join(Torso, Legs, supportArm),
            movementBones = movement
        };
    }

    public static LumbarCoachProfile ForScene(string scene)
    {
        foreach (LumbarCoachProfile profile in Profiles)
            if (scene == profile.sceneName || scene == "male" + profile.sceneName) return profile;
        return null;
    }

    public static LumbarCoachProfile ForAction(string actionId)
    {
        string id = (actionId ?? "").ToLowerInvariant().Replace("_", "").Replace("-", "").Replace(" ", "");
        foreach (LumbarCoachProfile profile in Profiles)
        {
            string key = profile.actionId.Replace("_", "");
            if (id == key || id == "clip" + profile.clip || id == profile.displayName) return profile;
        }
        if (id == "catcamel" || id == "catcow") return Profiles[0];
        if (id == "sideplank" || id == "sidebridge") return Profiles[1];
        if (id == "curlup" || id == "crunch") return Profiles[2];
        if (id == "rightsidebridge" || id == "rightsidebridgehold30" || id == "sidebridgerighthold30")
            return Profiles[3];
        return null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Register()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    internal static CoachMotionPackage LoadPracticePackage(LumbarCoachProfile profile)
    {
        if (profile.actionId == "cat_camel")
        {
            var cycle = CoachLessonData.Load("P07");
            if (cycle != null) return cycle;
        }
        TextAsset source = Resources.Load<TextAsset>("ActionLibrary/Motions/clip_" + profile.clip);
        string json = source?.text;
        var recorded = string.IsNullOrEmpty(json) ? null : JsonUtility.FromJson<CoachMotionPackage>(json);
        return recorded?.segments?.Length == 1 ? BuildPackage(profile, recorded) : recorded;
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        LumbarCoachProfile profile = ForScene(scene.name);
        if (profile == null) return;
        var package = LoadPracticePackage(profile);
        if (package == null || !package.IsValid(out _))
        {
            Debug.LogError($"{profile.displayName}教练录制不可用。");
            return;
        }
        SpineFlowTrainingSession.CacheMotionPackage(package);
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            SegmentedCoachController coach = root.GetComponentInChildren<SegmentedCoachController>(true);
            if (coach != null)
            {
                coach.SetMotionBackend(package);
                coach.ReturnIdle();
            }
            PoseScorer scorer = root.GetComponentInChildren<PoseScorer>(true);
            if (scorer != null)
            {
                scorer.ConfigureLumbarTeaching(profile);
                if (package.lesson != null || profile.actionId == "side_bridge" || profile.rightSupport)
                {
                    foreach (var coachRoot in scene.GetRootGameObjects())
                    {
                        var controller = coachRoot.GetComponentInChildren<SegmentedCoachController>(true);
                        if (controller == null) continue;
                        if (package.lesson != null) scorer.ConfigureLesson(controller.CoachAnimator, package);
                        else scorer.ConfigureCoachTargetCriterion(controller.CoachAnimator, package);
                    }
                }
            }
        }
    }

    public static CoachMotionPackage BuildPackage(LumbarCoachProfile profile, CoachMotionPackage recorded)
    {
        if (recorded?.segments == null || recorded.segments.Length == 0) return null;
        CoachMotionFrame[] up = Slice(recorded.segments[0].frames, profile.from, profile.peak);
        CoachMotionFrame[] down = Slice(recorded.segments[0].frames, profile.returnFrom, profile.to);
        if (up.Length < 2 || down.Length < 2) return null;
        var libraryPreparation = profile.rightSupport ? Copy(up[0], 0f) : null;
        if (profile.rightSupport)
            MirrorSideBridge(up, down);
        CoachMotionFrame.AlignSegmentEndpoints(
            down,
            up[up.Length - 1],
            up[0]);
        profile.recordedStart = up[0].muscles;
        profile.recordedTarget = up[up.Length - 1].muscles;
        return new CoachMotionPackage
        {
            actionId = profile.actionId, displayName = profile.displayName,
            libraryFirstFrame = recorded.segments[0].frames[0],
            libraryPreparationFrame = libraryPreparation,
            packageId = "clip_" + profile.clip + (profile.rightSupport ? "_right_teaching" : "_teaching"), packageVersion = "1",
            sourceClipName = recorded.sourceClipName, fps = recorded.fps, setCount = 1,
            segments = new[]
            {
                Segment(profile, profile.preparation, new[] { Copy(up[0], 0f) }, false),
                Segment(profile, profile.instruction, up, true),
                Segment(profile, profile.recovery, down, false),
                Segment(profile, "舒适放松结束，可暂停或结束练习", new[] { Copy(down[down.Length - 1], 0f) }, false)
            }
        };
    }

    private static void MirrorSideBridge(CoachMotionFrame[] up, CoachMotionFrame[] down)
    {
        string[] names = HumanTrait.MuscleName;
        var leftIndices = new List<int>();
        var rightIndices = new List<int>();
        var midlineIndices = new List<int>();
        for (int i = 0; i < names.Length; i++)
        {
            if (names[i].StartsWith("Left", StringComparison.Ordinal))
            {
                leftIndices.Add(i);
                rightIndices.Add(Array.IndexOf(names, "Right" + names[i].Substring(4)));
            }
            else if (!names[i].StartsWith("Right", StringComparison.Ordinal) &&
                     names[i].EndsWith("Left-Right", StringComparison.Ordinal))
            {
                midlineIndices.Add(i);
            }
        }

        foreach (var frames in new[] { up, down })
        foreach (CoachMotionFrame frame in frames)
        {
            for (int i = 0; i < leftIndices.Count; i++)
            {
                int left = leftIndices[i], right = rightIndices[i];
                (frame.muscles[left], frame.muscles[right]) = (frame.muscles[right], frame.muscles[left]);
            }
            foreach (int index in midlineIndices)
                frame.muscles[index] = -frame.muscles[index];
            frame.bodyPosition.x = -frame.bodyPosition.x;
            Quaternion rotation = frame.bodyRotation;
            frame.bodyRotation = new Quaternion(rotation.x, -rotation.y, -rotation.z, rotation.w);
        }
    }

    private static CoachMotionSegment Segment(LumbarCoachProfile profile, string label, CoachMotionFrame[] frames, bool core)
    {
        return new CoachMotionSegment
        {
            label = label, sourceStateName = label, repeatCount = 1,
            scoreLeniency = profile.scoreLeniency, scoringDuration = 2f, applyFormalActionScoreMapping = core,
            poseGuidanceRule = new SegmentPoseGuidanceRule
            {
                mode = PoseGuidanceProfileMode.Explicit,
                activeRegions = core ? profile.active : PoseGuidanceRegionMask.None,
                stabilizerRegions = core ? profile.support : profile.support | profile.active
            },
            frames = frames
        };
    }

    private static CoachMotionFrame[] Slice(CoachMotionFrame[] source, float from, float to)
    {
        var result = new List<CoachMotionFrame>();
        float firstTime = 0f;
        foreach (CoachMotionFrame frame in source)
        {
            if (frame.time >= from && frame.time <= to)
            {
                if (result.Count == 0) firstTime = frame.time;
                result.Add(Copy(frame, frame.time - firstTime));
            }
        }
        return result.ToArray();
    }

    private static CoachMotionFrame Copy(CoachMotionFrame frame, float time) => new CoachMotionFrame
    {
        time = time, bodyPosition = frame.bodyPosition, bodyRotation = frame.bodyRotation,
        muscles = (float[])frame.muscles.Clone()
    };

    private static HumanBodyBones[] Join(params HumanBodyBones[][] lists)
    {
        var result = new List<HumanBodyBones>();
        foreach (HumanBodyBones[] list in lists) result.AddRange(list);
        return result.ToArray();
    }
}

// Relative movement on the exercise's selected joints, projected onto the
// recorded direction. This is teaching evidence, not a clinical ROM measure.
public sealed class LumbarTeachingEvidence : IDisposable
{
    private readonly LumbarCoachProfile profile;
    private readonly List<int> muscleIndices = new List<int>();
    private readonly Dictionary<TrackerWearLocation, List<int>> hapticMuscleIndices =
        new Dictionary<TrackerWearLocation, List<int>>();
    private HumanPoseHandler handler;
    private HumanPose pose;
    private float[] baseline;
    readonly LyingCatThresholds cat;
    readonly SideBridgePoseGeometry supportGeometry;
    public RecordedThresholdPose Recorded { get; }
    Animator catUser;
    public string Difficulty { get; set; } = "standard";
    public bool HasBaseline => cat != null ? cat.Ready : Recorded?.Ready ?? (baseline != null);

    public LumbarTeachingEvidence(LumbarCoachProfile profile)
    {
        this.profile = profile;
        if (profile.actionId == "cat_camel") cat = new LyingCatThresholds();
        if (profile.actionId == "curl_up") Recorded = new RecordedThresholdPose(ActionThresholds.Crunch);
        if (profile.actionId == "side_bridge" || profile.rightSupport)
        {
            Recorded = new RecordedThresholdPose(ActionThresholds.Side, profile.rightSupport);
            supportGeometry = new SideBridgePoseGeometry(profile.rightSupport ?
                SideBridgePoseGeometry.SupportSide.Right : SideBridgePoseGeometry.SupportSide.Left);
        }
        foreach (HumanBodyBones bone in profile.movementBones)
            for (int axis = 0; axis < 3; axis++)
            {
                int index = HumanTrait.MuscleFromBone((int)bone, axis);
                if (index >= 0) muscleIndices.Add(index);
            }

        if (profile.targetHapticLocations == null) return;
        for (int locationIndex = 0;
             locationIndex < profile.targetHapticLocations.Length;
             locationIndex++)
        {
            HumanBodyBones[] targetBones =
                profile.targetHapticMovementBones != null &&
                locationIndex < profile.targetHapticMovementBones.Length
                    ? profile.targetHapticMovementBones[locationIndex]
                    : profile.movementBones;
            var indices = new List<int>();
            foreach (HumanBodyBones bone in targetBones)
                for (int axis = 0; axis < 3; axis++)
                {
                    int index = HumanTrait.MuscleFromBone((int)bone, axis);
                    if (index >= 0) indices.Add(index);
                }
            hapticMuscleIndices[profile.targetHapticLocations[locationIndex]] =
                indices;
        }
    }

    public bool Sample(Animator user, Animator coach, out float progress)
    {
        progress = 0f;
        if (cat != null)
        {
            if (!LyingCatPose.TryCapture(user, out var support) || !support.Supported) return false;
            catUser = user;
            return !cat.Ready || cat.Measure(user, Difficulty, out progress);
        }
        if (Recorded != null)
        {
            catUser = user;
            return Supported(user) && (!Recorded.Ready || Recorded.Measure(user, Difficulty, out progress));
        }
        if (!HipThrustPoseGuidance.TryCapture(user, out HipThrustPoseGeometry current) ||
            !HipThrustPoseGuidance.TryCapture(coach, out HipThrustPoseGeometry target) ||
            Mathf.Abs(current.torsoTilt - target.torsoTilt) > profile.tiltTolerance ||
            Mathf.Abs(current.pelvisTilt - target.pelvisTilt) > profile.tiltTolerance ||
            Mathf.Abs(current.hipFlexion - target.hipFlexion) > profile.hipTolerance) return false;
        if (!TryReadPose(user)) return false;
        if (HasBaseline) progress = MeasureProgress(pose.muscles, baseline,
            profile.recordedStart, profile.recordedTarget, muscleIndices);
        return true;
    }

    public bool TryGetProgress(Animator user, out float progress)
    {
        return TryGetProgress(user, muscleIndices, out progress);
    }

    public bool TryGetProgress(
        Animator user,
        TrackerWearLocation location,
        out float progress)
    {
        progress = 0f;
        return hapticMuscleIndices.TryGetValue(
                location,
                out List<int> indices) &&
            TryGetProgress(user, indices, out progress);
    }

    private bool TryGetProgress(
        Animator user,
        IReadOnlyList<int> indices,
        out float progress)
    {
        progress = 0f;
        if (cat != null)
            return LyingCatPose.TryCapture(user, out var support) && support.Supported &&
                cat.Measure(user, Difficulty, out progress);
        if (Recorded != null) return Supported(user) && Recorded.Measure(user, Difficulty, out progress);
        if (!HasBaseline || profile.recordedStart == null ||
            profile.recordedTarget == null || !TryReadPose(user)) return false;
        progress = MeasureProgress(pose.muscles, baseline,
            profile.recordedStart, profile.recordedTarget, indices);
        return !float.IsNaN(progress) && !float.IsInfinity(progress);
    }

    bool Supported(Animator user)
    {
        if (profile.actionId == "curl_up") return CrunchPose.TryCapture(user, out var p) && p.Supported;
        var side = profile.rightSupport ? SideBridgePoseGeometry.SupportSide.Right : SideBridgePoseGeometry.SupportSide.Left;
        return SideBridgePoseGeometry.TryMeasure(user, side, out var pose) && supportGeometry.IsSupport(pose);
    }

    private bool TryReadPose(Animator user)
    {
        if (user == null || !user.isHuman || user.avatar == null) return false;
        if (handler == null)
        {
            handler = new HumanPoseHandler(user.avatar, user.transform);
            pose = new HumanPose { muscles = new float[HumanTrait.MuscleCount] };
        }
        handler.GetHumanPose(ref pose);
        return pose.muscles != null && pose.muscles.Length >= HumanTrait.MuscleCount;
    }

    public void CaptureBaseline()
    {
        if (Recorded != null) { Recorded.Capture(catUser); return; }
        if (cat != null) { cat.Capture(catUser); return; }
        baseline ??= new float[pose.muscles.Length];
        pose.muscles.CopyTo(baseline, 0);
    }

    public bool RecoverFlexionBaseline(Animator user, Animator coach)
    {
        if (Recorded != null) return profile.UsesTrunkFlexion && Supported(user) && Recorded.Capture(user);
        if (cat != null) return Sample(user, coach, out _) && cat.Capture(user);
        if (!profile.UsesTrunkFlexion || profile.recordedStart == null || profile.recordedTarget == null ||
            !Sample(user, coach, out _)) return false;

        // Tracking may start after preparation. Only use the clip's neutral pose
        // when the first sample already matches the authored end pose.
        int spine = TorsoProgress.Spine, chest = TorsoProgress.Chest;
        Vector2 Bend(float[] muscles) => new Vector2(muscles[spine], muscles[chest]);
        Vector2 target = Bend(profile.recordedTarget);
        float range = Vector2.Distance(Bend(profile.recordedStart), target);
        if (Vector2.Distance(Bend(pose.muscles), target) <= range * profile.feedbackEnterMin)
            baseline = (float[])profile.recordedStart.Clone();
        else
            CaptureBaseline();
        return true;
    }

    private float MeasureProgress(float[] current, float[] rest, float[] start, float[] target,
        IReadOnlyList<int> indices)
    {
        int spine = TorsoProgress.Spine, chest = TorsoProgress.Chest;
        if (profile.UsesTrunkFlexion)
        {
            // The tracker rig can distribute the same forward bend between
            // Spine and Chest differently from the recorded coach.
            float lumbar = current[spine] - rest[spine], thoracic = current[chest] - rest[chest];
            float spineRange = target[spine] - start[spine], chestRange = target[chest] - start[chest];
            // The recorded curl has lumbar counter-rotation. When both joints
            // flex together, don't let that mismatch cancel chest flexion.
            if (thoracic * chestRange > 0f && lumbar * spineRange < 0f)
                lumbar = 0f;
            return TorsoProgress.Flexion(lumbar, thoracic, spineRange, chestRange);
        }
        return ProjectProgress(current, rest, start, target, indices);
    }

    public static float ProjectProgress(float[] current, float[] rest, float[] start,
        float[] target, IReadOnlyList<int> indices)
    {
        float dot = 0f, length = 0f, movement = 0f;
        foreach (int i in indices)
        {
            float direction = target[i] - start[i];
            float delta = current[i] - rest[i];
            dot += direction * delta;
            length += direction * direction;
            movement += delta * delta;
        }
        // Reject very small/noisy motion instead of counting a static pose.
        return length > 0.0001f && movement >= 0.0025f ? dot / length : 0f;
    }

    public void Reset() { baseline = null; Recorded?.Reset(); cat?.Reset(); catUser = null; }
    public void Dispose() => handler?.Dispose();
}
