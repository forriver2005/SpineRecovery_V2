using System;
using System.IO;
using UnityEngine;
using SpineRecovery.App;
using System.Reflection;

public static class UnifiedThresholdVerification
{
#pragma warning disable 0649
    [Serializable] class Document
    {
        public int schemaVersion, actionVersion, startFrame, segmentIndex;
        public string actionKey, actionId, actionClass, motionSha256, coachType, scaleRule;
        public float bodyScale;
        public int sourceStart;
        public string[] parts;
        public Level[] levels;
    }
    [Serializable] class Level { public string name, levelId; public Part[] targets, mirrorTargets; }
    [Serializable] class Part { public string part; public Vector3 displacement; }

#pragma warning restore 0649

    static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    static void Reject(string action, Document doc)
    {
        try { ActionThresholds.Parse(action, JsonUtility.ToJson(doc)); }
        catch (InvalidDataException) { return; }
        throw new Exception("Invalid thresholds accepted: " + action);
    }

    public static string Bundled(string key)
    {
        foreach (var asset in Resources.LoadAll<TextAsset>(SpineRecovery.Thresholds.ThresholdService.ResourceFolder))
            if (JsonUtility.FromJson<Document>(asset.text).actionKey == key) return asset.text;
        throw new InvalidDataException("Missing threshold " + key);
    }

    static void Verify(string action, params string[] games)
    {
        var json = Bundled(action);
        var doc = JsonUtility.FromJson<Document>(json);
        var profile = ActionThresholds.Parse(action, json);
        doc.actionKey = null;
        foreach (var game in games)
            Check(ReferenceEquals(ActionThresholds.Get(action + "_coach"), ActionThresholds.Get(game + "_game")), game);

        var keys = new[] { "simple", "standard", "hard" };
        // Compare the exact same movement at both levels, including mirrored limbs.
        foreach (var parts in new[] { doc.levels[0].targets, doc.levels[0].mirrorTargets ?? Array.Empty<Part>() })
        foreach (var part in parts)
            Check(profile.Measure("simple", part.part, part.displacement, out float easy) && easy >= 1f &&
                profile.Measure("standard", part.part, part.displacement, out float normal) && normal < 1f,
                action + " indistinguishable simple/standard targets: " + part.part);
        for (int i = 0; i < keys.Length; i++)
        {
            var l = doc.levels[i];
            foreach (var parts in new[] { l.targets, l.mirrorTargets ?? Array.Empty<Part>() })
            foreach (var t in parts)
            foreach (float fraction in new[] { -1f, 0f, .99f, 1f, 1.1f })
            {
                Check(profile.Measure(keys[i], t.part, t.displacement * fraction, out float p)
                    && Mathf.Abs(p - fraction) < .00001f && (p >= ActionThresholds.Target) == (fraction >= 1),
                    action + keys[i] + t.part);
            }
            l.name = "难度 " + (i + 1);
        }
        var extra = JsonUtility.FromJson<Level>(JsonUtility.ToJson(doc.levels[0]));
        extra.levelId = "advanced";
        extra.name = "进阶";
        extra.targets[0].displacement *= 2;
        doc.levels = new[] { extra, doc.levels[2], doc.levels[0], doc.levels[1] };
        var extended = ActionThresholds.Parse(action, JsonUtility.ToJson(doc));
        var first = extra.targets[0];
        Check(extended.LevelIds.Count == 4 && extended.Measure("advanced", first.part, first.displacement, out var value)
            && value == 1 && extended.Measure("simple", first.part, first.displacement, out value) && value == 2
            && !profile.Supports("advanced") && !extended.Measure("missing", first.part, first.displacement, out _),
            "Level isolation " + action);
        if (games.Length > 0) VerifyPlan(action, extended);
        extra.levelId = "standard";
        Reject(action, doc);
        extra.levelId = "advanced";
        first.displacement = Vector3.zero;
        Reject(action, doc);
        var invalid = JsonUtility.FromJson<Document>(json);
        Reject(action == "bird_dog" ? "cat_camel" : "bird_dog", invalid);
        if (action == ActionThresholds.Cat)
        {
            invalid.bodyScale = 0;
            Reject(action, invalid);
            invalid = JsonUtility.FromJson<Document>(json);
        }
        invalid.actionVersion = 99;
        Reject(action, invalid);
        invalid = JsonUtility.FromJson<Document>(json);
        invalid.motionSha256 = "wrong recording";
        Reject(action, invalid);
        if (action == ActionThresholds.Bird)
        {
            invalid = JsonUtility.FromJson<Document>(json);
            invalid.actionKey = null;
            invalid.actionVersion = 2;
            Reject(action, invalid); // A v1 layout cannot be relabelled as v2.
            invalid.parts = new[] { "RightHand", "LeftUpperLeg" };
            foreach (var l in invalid.levels)
                (l.targets, l.mirrorTargets) = (l.mirrorTargets, l.targets);
            var v2 = ActionThresholds.Parse(action, JsonUtility.ToJson(invalid));
            foreach (var l in invalid.levels)
            foreach (var pair in new[] { l.targets, l.mirrorTargets })
            foreach (var t in pair)
                Check(v2.Measure(l.name, t.part, t.displacement, out var p) && p == 1f, "P04 v2 " + t.part);
            invalid.levels[0].mirrorTargets = invalid.levels[0].targets;
            Reject(action, invalid);
        }
    }

    // Swap the cache only in this batch test. Never touch a device override file.
    static void VerifyPlan(string action, SpineRecovery.Thresholds.ThresholdProfile extended)
    {
        var original = ActionThresholds.VerificationOverride;
        try
        {
            ActionThresholds.VerificationOverride = extended;
            var entry = TrainingActionCatalog.Find(action + "_hold30");
            var coach = new TrainingAction { actionId = entry.Key + "_coach", prescriptionItemId = 1,
                arTaskType = "coach_training", sceneName = entry.Coach, level = "advanced", reps = 4, holdSeconds = 0 };
            var game = new TrainingAction { actionId = entry.Key + "_game", prescriptionItemId = 1,
                arTaskType = "game_training", sceneName = entry.Game, level = "advanced", reps = 2, holdSeconds = 30 };
            var plan = new TrainingPlan { prescriptionOrderId = 1, actions = new[] { coach, game } };
            if (action == ActionThresholds.Side)
            {
                var right = TrainingActionCatalog.Find("side_bridge_right_hold30");
                coach.reps = 2;
                coach.movementVariant = game.movementVariant = "";
                var rightCoach = JsonUtility.FromJson<TrainingAction>(JsonUtility.ToJson(coach));
                var rightGame = JsonUtility.FromJson<TrainingAction>(JsonUtility.ToJson(game));
                rightCoach.actionId = right.Key + "_coach";
                rightCoach.sceneName = right.Coach;
                rightGame.actionId = right.Key + "_game";
                rightGame.sceneName = right.Game;
                plan.actions = new[] { coach, game, rightCoach, rightGame };
            }
            Check(PrescriptionSequence.TryGetOrderedSteps(plan, out _), "Fourth level prescription " + action);
            Check(ReferenceEquals(extended, ActionThresholds.Get(game.actionId)), "Wrong variant profile");
            if (action == ActionThresholds.Bird || action == ActionThresholds.Dead)
            {
                coach.movementVariant = game.movementVariant = "legs_only";
                Check(!PrescriptionSequence.TryGetOrderedSteps(plan, out _), "Missing leg lesson level " + action);
                coach.movementVariant = game.movementVariant = null;
            }
            CheckLevelSelection(action);
            game.level = "standard";
            Check(!PrescriptionSequence.TryGetOrderedSteps(plan, out _), "Mixed level prescription");
            foreach (var step in plan.actions) step.level = "missing";
            Check(!PrescriptionSequence.TryGetOrderedSteps(plan, out _), "Unknown level prescription");
            var item = new GameWorkoutAction { action = action switch {
                ActionThresholds.Bird => "birddog", ActionThresholds.Dead => "deadbug",
                ActionThresholds.Hip => "hipthrust_curve", ActionThresholds.Side => "sidebridge_right",
                ActionThresholds.Crunch => "crunch", _ => "lyingcat" },
                difficulty = "advanced", reps = 2 };
            var workout = new GameWorkoutPlan { actions = new[] { item } }.ValidatedCopy();
            Check(workout.actions[0].difficulty == "advanced" && !ActionThresholds.SupportsLevel("dead_bug_legs_easy_coach","advanced"),
                "Workout isolation");
        }
        finally { ActionThresholds.VerificationOverride = original; }
    }

    static void CheckLevelSelection(string action)
    {
        var host = new GameObject("Threshold selection test");
        host.SetActive(false);
        try
        {
            if (action == ActionThresholds.Crunch)
            {
                var crunch = host.AddComponent<CrunchHoldScorer>();
                crunch.SetThresholdLevel("advanced");
                Check((string)typeof(CrunchHoldScorer).GetField("level", BindingFlags.NonPublic |
                    BindingFlags.Instance).GetValue(crunch) == "advanced", "Crunch level lost");
            }
            else if (action == ActionThresholds.Cat)
            {
                var cat = host.AddComponent<LyingCatHoldScorer>();
                cat.SetThresholdLevel("advanced");
                Check((string)typeof(LyingCatHoldScorer).GetField("level", BindingFlags.NonPublic |
                    BindingFlags.Instance).GetValue(cat) == "advanced", "Cat level lost");
            }
            else
            {
                var menu = host.AddComponent<DeadBugStartMenuController>();
                var controller = host.AddComponent<CoachActionController>();
                const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
                typeof(DeadBugStartMenuController).GetField("coachActionController", flags).SetValue(menu, controller);
                typeof(DeadBugStartMenuController).GetMethod("SelectWorkoutLevel", flags)
                    .Invoke(menu, new object[] { "advanced" });
                Check(menu.SelectedDifficultyKey == "advanced" && controller.SelectedDifficultyKey == "advanced",
                    "Bird level lost");
                menu.SelectSimpleDifficulty();
                Check(controller.SelectedDifficultyKey == "simple", "Bird level leaked");
            }
        }
        finally { UnityEngine.Object.DestroyImmediate(host); }
    }

    // Start with the lesson's actual preparation pose. Inject just the measured
    // displacements so animation retargeting cannot change a boundary case.
    static void VerifyLesson(string key, string protocol, string asset)
    {
        var assembly = typeof(PoseScorer).Assembly;
        var load = assembly.GetType("CoachLessonData").GetMethod("Load", BindingFlags.Static | BindingFlags.NonPublic);
        var package = (CoachMotionPackage)load.Invoke(null, new object[] { protocol });
        var type = assembly.GetType("CoachLessonEvidence");
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var doc = JsonUtility.FromJson<Document>(Bundled(key));
        bool hug = key == ActionThresholds.Relax;
        Check(ActionThresholds.BaseKey(protocol) == key && ActionThresholds.BaseKey(package.packageId) == key &&
            ActionThresholds.BaseKey(key + "_coach") == key, "Lesson binding " + key);
        foreach (string prefix in new[] { "", "male" })
        {
            string scene = prefix + asset + "Practice";
            Check(ActionThresholds.BaseKey(scene) == key, scene);
            UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/Scenes/" + scene + ".unity");
            var recorder = UnityEngine.Object.FindObjectOfType<MotionRecorder>(true);
            var user = recorder.UserAnimator;
            var coach = recorder.CoachAnimator;
            foreach (var rig in new[] { user, coach })
            {
                rig.gameObject.SetActive(true);
                rig.enabled = true;
                rig.Rebind();
                rig.Update(0);
            }
            using var handler = new HumanPoseHandler(user.avatar, user.transform);
            var pose = new HumanPose();
            package.segments[0].frames[0].ApplyTo(ref pose);
            handler.SetHumanPose(ref pose);
            var offset = ThresholdSourceVerification.WorldOffset(user, key);
            var evidence = Activator.CreateInstance(type, flags, null, new object[] { coach, user, package, .15f }, null);
            int cycles = 0;
            for (int i = 0; i < 3; i++)
            {
                string level = new[] { "simple", "standard", "hard" }[i];
                var row = doc.levels[i];
                void Observe(int segment, bool expected, bool requireSupport = true)
                {
                    object[] args = { user, segment, level, i, false };
                    bool valid = (bool)type.GetMethod("Observe", flags).Invoke(evidence, args);
                    Check((valid || !requireSupport) && (bool)args[4] == expected, $"{scene} {level} segment {segment} valid={valid} expected={expected}");
                }
                // Spine relaxation reports the ready pose itself as segment zero's target.
                Observe(0, hug);
                for (int segment = 1; segment < package.segments.Length - 1; segment += 2)
                {
                    type.GetMethod("BeginSegment", flags).Invoke(evidence, new object[] { segment });
                    var parts = hug || segment == 1 ? row.targets : row.mirrorTargets;
                    Transform Bone(string name) => user.GetBoneTransform((HumanBodyBones)Enum.Parse(typeof(HumanBodyBones), name));
                    var start = Array.ConvertAll(parts, t => Bone(t.part).position);
                    var left = Bone("LeftHand").position;
                    var right = Bone("RightHand").position;
                    void Move(float fraction)
                    {
                        for (int j = 0; j < parts.Length; j++)
                            Bone(parts[j].part).position = start[j] + offset(parts[j].displacement) * fraction;
                    }
                    if (!hug)
                    {
                        Move(1.01f);
                        // Moving the wrong limb may also break support on that side.
                        Observe(4 - segment, false, requireSupport: false);
                    }
                    Move(.99f);
                    if (hug)
                    {
                        Bone("LeftHand").position = Bone("LeftLowerLeg").position;
                        Bone("RightHand").position = Bone("RightLowerLeg").position;
                    }
                    Observe(segment, false);
                    Move(1.01f);
                    if (hug)
                    {
                        var knee = Bone(parts[0].part);
                        var raised = knee.position;
                        knee.position = start[0] + offset(parts[0].displacement) * .99f;
                        Observe(segment, false);
                        knee.position = raised;
                        Bone("RightHand").position = right;
                        Observe(segment, false);
                        Bone("RightHand").position = Bone("RightLowerLeg").position;
                    }
                    Observe(segment, true);
                    type.GetMethod("ConfirmTarget", flags).Invoke(evidence, new object[] { segment });
                    Move(0);
                    Bone("LeftHand").position = left;
                    Bone("RightHand").position = right;
                    Observe(segment + 1, false);
                    Observe(segment + 1, false);
                    Check((int)type.GetProperty("CompleteCycles", flags).GetValue(evidence) == ++cycles, "Return " + scene);
                }
            }
            Debug.Log("LESSON THRESHOLDS PASS " + scene);
        }
    }

    public static void RunLessons()
    {
        VerifyLesson(ActionThresholds.BirdArms, "P05", "BirdDogArmsOnly");
        VerifyLesson(ActionThresholds.BirdLegs, "P06", "BirdDogLegsOnly");
        VerifyLesson(ActionThresholds.DeadLegs, "P03", "DeadBugLegsOnly");
        VerifyLesson(ActionThresholds.Relax, "P16", "SpineRelax");
    }

    static void VerifyCatalogIsolation()
    {
        const string key = "unreleased_threshold_test";
        var routes = (TrainingActionCatalog.Entry[])TrainingActionCatalog.Entries.Clone();
        var scenes = UnityEditor.EditorBuildSettings.scenes;
        var json = Bundled(ActionThresholds.BirdLegs).Replace(ActionThresholds.BirdLegs,key);
        var catalog = new SpineRecovery.Thresholds.ThresholdService(new[] { json });
        Check(catalog.HasAction(key) && catalog.CreateSession(key) != null &&
            TrainingActionCatalog.Find(key) == null && TrainingActionCatalog.ForGame(key) == null &&
            TrainingActionCatalog.ForCoach(key) == null, "Threshold-only action created a route");
        Check(System.Linq.Enumerable.SequenceEqual(routes,TrainingActionCatalog.Entries) &&
            System.Linq.Enumerable.SequenceEqual(System.Linq.Enumerable.Select(scenes,s=>s.path),
                System.Linq.Enumerable.Select(UnityEditor.EditorBuildSettings.scenes,s=>s.path)),
            "Loading a threshold changed scene configuration");
        Debug.Log("ISOLATION PASS " + routes.Length + " game routes unchanged");
    }

    // Batch integration entry point. The standalone contract suite has no scene dependency.
    public static void RunRegression()
    {
        ThresholdContractVerification.Run();
        Run();
        ClinicalPrescriptionVerification.RunSequences();
        MainIntegrationVerification.Run();
        Debug.Log("THRESHOLD REGRESSION PASS");
    }

    public static void Run()
    {
        VerifyCatalogIsolation();
        Verify("bird_dog", "bird_dog", "bird_dog_hold30", "bird_dog_star_hold");
        Verify("cat_camel", "cat_camel", "cat_camel_hold30");
        Verify(ActionThresholds.Relax);
        Verify(ActionThresholds.BirdArms);
        Verify(ActionThresholds.BirdLegs);
        Verify(ActionThresholds.DeadLegs);
        Check(ActionThresholds.BaseKey("dead_bug_legs_easy_coach") == null, "Isolation");
        Verify("dead_bug", "dead_bug", "dead_bug_hold30", "dead_bug_star_hold");
        Verify("curl_up", "curl_up", "curl_up_hold30");
        Verify("hip_thrust", "hip_thrust_curve", "hip_thrust_hold30");
        Verify("side_bridge", "side_bridge", "side_bridge_right", "side_bridge_hold30", "side_bridge_right_hold30");
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MOTION_LIBRARY")))
            ThresholdSourceVerification.Run();
        RunLessons();
        Debug.Log("UNIFIED THRESHOLDS PASS");
        BirdDogThresholdVerification.Run();
        LyingCatThresholdVerification.Run();
    }
}
