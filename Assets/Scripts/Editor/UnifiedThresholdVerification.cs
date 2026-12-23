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
        public string actionId, actionClass, motionSha256, coachType, scaleRule;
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

    static void Verify(string action, string resource, params string[] games)
    {
        var json = Resources.Load<TextAsset>(resource).text;
        var doc = JsonUtility.FromJson<Document>(json);
        var profile = ActionThresholds.Parse(action, json);
        foreach (var game in games)
            Check(ReferenceEquals(ActionThresholds.Get(action + "_coach"), ActionThresholds.Get(game + "_game")), game);

        var keys = new[] { "simple", "standard", "hard" };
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
        VerifyPlan(action, extended);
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
        invalid.motionSha256 = "wrong recording";
        Reject(action, invalid);
        if (action == ActionThresholds.Bird)
        {
            invalid = JsonUtility.FromJson<Document>(json);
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
    static void VerifyPlan(string action, ActionThresholds.Profile extended)
    {
        var registry = (System.Collections.IDictionary)typeof(ActionThresholds)
            .GetField("Registry", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        var binding = registry[action];
        var field = binding.GetType().GetField("loaded");
        var original = field.GetValue(binding);
        try
        {
            field.SetValue(binding, extended);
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
            Check(workout.actions[0].difficulty == "advanced" && !ActionThresholds.SupportsLevel("spine_relax_coach","advanced"),
                "Workout isolation");
        }
        finally { field.SetValue(binding, original); }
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

    public static void Run()
    {
        Verify("bird_dog", "CoachMotions/BirdDogThresholds", "bird_dog", "bird_dog_hold30", "bird_dog_star_hold");
        Verify("cat_camel", ActionThresholds.CatResource, "cat_camel", "cat_camel_hold30");
        Check(ActionThresholds.BaseKey("spine_relax_coach") == null, "Isolation");
        Verify("dead_bug", "CoachMotions/DeadBugThresholds", "dead_bug", "dead_bug_hold30", "dead_bug_star_hold");
        Verify("curl_up", "CoachMotions/CrunchThresholds", "curl_up", "curl_up_hold30");
        Verify("hip_thrust", "CoachMotions/HipThrustThresholds", "hip_thrust_curve", "hip_thrust_hold30");
        Verify("side_bridge", "CoachMotions/SideBridgeThresholds", "side_bridge", "side_bridge_right", "side_bridge_hold30", "side_bridge_right_hold30");
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MOTION_LIBRARY")))
            ThresholdSourceVerification.Run();
        Debug.Log("UNIFIED THRESHOLDS PASS");
        BirdDogThresholdVerification.Run();
        LyingCatThresholdVerification.Run();
    }
}
