using System;
using System.IO;
using System.Reflection;
using System.Linq;
using UnityEditor.SceneManagement;
using SpineRecovery.App;
using UnityEngine;

public static class ClinicalPrescriptionVerification
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private static int checks;

    public static void Run()
    {
        MainIntegrationVerification.Run();
        PostActionFeedbackVerification.Run();
        RunSequences();
    }

    public static void RunSequences()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Run in a batch-mode editor.");
        string path = JsonFileStore.PathFor("unified-training-session.json");
        byte[] original = File.Exists(path) ? File.ReadAllBytes(path) : null;
        var host = new GameObject("Clinical prescription verification");
        host.SetActive(false);
        try
        {
            var service = host.AddComponent<TrainingSessionService>();
            var app = host.AddComponent<AppBootstrap>();
            Set(app, "Training", service);
            typeof(AppBootstrap).GetField("<Instance>k__BackingField", Private).SetValue(null, app);
            var live = host.AddComponent<SpineFlowTrainingSession>();
            typeof(SpineFlowTrainingSession).GetField("instance", Private).SetValue(null, live);
            VerifyVariantsAndPreview(service);
            var cycle = SegmentedCoachController.BuildTrainingPlan(6, 1, 4, false, true);
            Check(cycle.Count == 18 && cycle.Skip(1).Take(4).Select(s => s.segmentIndex).SequenceEqual(new[] { 1, 2, 3, 4 })
                && cycle.Count(s => s.completesRepetition) == 4 && cycle.Where(s => s.completesRepetition).All(s => s.segmentIndex == 4),
                "Lower and arch share one repetition, completed only at the final return");
            foreach (bool hold in new[] { false, true })
            foreach (int sets in new[] { 1, 2, 20 })
            {
                string left = hold ? "side_bridge_hold30" : "side_bridge";
                string right = hold ? "side_bridge_right_hold30" : "side_bridge_right";
                var steps = new System.Collections.Generic.List<TrainingAction>();
                foreach (string key in new[] { left, right })
                {
                    var coach = Action(key, true); coach.reps = 2; coach.actionName = "侧桥"; steps.Add(coach);
                    for (int group = 0; group < sets; group++)
                    { var a = Action(key, false); a.sets = 1; a.holdSeconds = hold ? 45 : 0; steps.Add(a); }
                }
                var plan = new TrainingPlan { accountId = "clinical-test", patientId = "clinical-test", sessionId = "bilateral-test",
                    prescriptionOrderId = 19, prescriptionContractVersion = 2, gender = "female", actions = steps.ToArray() };
                var legacy = new TrainingPlan { prescriptionOrderId = 19, actions = steps.Take(sets + 1)
                    .Zip(steps.Skip(sets + 1), (l, r) => new[] { l, r }).SelectMany(pair => pair).ToArray() };
                Check(PrescriptionSequence.TryGetOrderedSteps(legacy, out var normalized) && normalized.SequenceEqual(steps),
                    "Legacy alternating games normalize to one coach and all sets per side");
                Check(TrainingSessionService.PreparePrescriptionPlan(plan), "Bilateral sequence validates: " + sets + " sets, hold=" + hold);
                Check(plan.actions.SequenceEqual(steps), "Preserve the Android per-side order");
                plan = JsonUtility.FromJson<TrainingPlan>(JsonUtility.ToJson(plan));
                Set(service, "CurrentPlan", plan);
                Check(service.FeedbackActionCount == 1, "Both sides and every set own one questionnaire");
                Check(SpineFlowTrainingSession.BeginUnifiedTraining(plan), "Bilateral session starts");
                for (int side = 0; side < 2; side++)
                {
                    var entry = TrainingActionCatalog.Find(side == 0 ? left : right);
                    Check(service.AllowsPrescriptionCoach(entry.Coach) && !service.AllowsPrescriptionGame(entry.Game),
                        "Each side starts with its own coach");
                    Check(SpineFlowTrainingSession.GetPlannedTrainingVolume("coach", 9, 9).TotalRepetitions == 2, "Each coach has two repetitions");
                    SpineFlowTrainingSession.EndCoachTraining(null, 0, 0, 2, CoachTimelineStatus.Completed, CoachEndReason.NormalCompletion);
                    Check(service.AdvancePrescriptionCoach() == entry.Game, "Coach unlocks the same side's game");
                    for (int group = 0; group < sets; group++)
                    {
                        bool moreSets = group + 1 < sets;
                        Check(service.AllowsPrescriptionGame(entry.Game), "Same side until its last set");
                        var progress = service.CaptureLiveProgress();
                        Check(progress.side == (side == 0 ? "left" : "right") && progress.setIndex == group &&
                            progress.setCount == sets, "Live set numbering restarts on the right");
                        Check(service.RestAfterCurrentPrescriptionStep == moreSets, "Rest only between sets on the same side");
                        SpineFlowTrainingSession.MarkPrescriptionGameCompleted(2);
                        Check(!SpineFlowTrainingSession.CurrentPrescriptionGameCompleted, "Partial set cannot advance");
                        SpineFlowTrainingSession.MarkPrescriptionGameCompleted(3);
                        if (side == 1 && !moreSets) break;
                        Check(!PostActionFeedbackVerification.Complete(service, out _), "No questionnaire between sides or sets");
                        Check(service.AdvanceWithinPrescriptionItem() == (moreSets ? entry.Game : TrainingActionCatalog.Find(right).Coach),
                            "All left games precede right coach and right games");
                    }
                }
                Check(service.AdvanceWithinPrescriptionItem() == null && PostActionFeedbackVerification.Complete(service, out _), "Only final right set opens questionnaire");
                var result = service.CurrentResult;
                Check(result.completed, "All stages complete the prescription");
                Check((string)Call(service, "RecordFeedback", "test feeling", "test difficulty") == null && service.CurrentPlan == null &&
                    result.actionFeedbacks.Length == 1 && result.actionFeedbacks[0].actionName == "侧桥", "One bilateral answer finishes this prescription");
            }
            VerifyRepeatedBilateralItems(service);
            VerifyAllGamesAndRepeats(service);
            Debug.Log("CLINICAL_PRESCRIPTION_VERIFICATION_PASS checks=" + checks);
        }
        finally
        {
            typeof(AppBootstrap).GetField("<Instance>k__BackingField", Private).SetValue(null, null);
            typeof(SpineFlowTrainingSession).GetField("instance", Private).SetValue(null, null);
            UnityEngine.Object.DestroyImmediate(host);
            if (original == null) { if (File.Exists(path)) File.Delete(path); }
            else File.WriteAllBytes(path, original);
        }
    }

    private static void VerifyModelRoutes(TrainingSessionService service, GameObject view)
    {
        var sessionType = typeof(GameWorkoutScene).Assembly.GetType("FiveImuVmcSession", true);
        var sceneAction = sessionType.GetMethod("ActionForScene", Private);
        var resolve = sessionType.GetMethod("ResolveAction", Private);
        var protocol = sessionType.GetMethod("ProtocolFor", Private);
        var offset = typeof(TrainingSessionService).GetField("actionOffset", Private);
        string[] expected = { "P16", "P16", "P05", "P05", "P06", "P06", "P03", "P03" };
        string Code(string action) => (string)protocol.Invoke(null, new object[] { action });
        Check((string)sceneAction.Invoke(null, new object[] { "AppShell" }) == "spine_relax", "Follow-along selects P16");
        foreach (var (scene, code) in new[] { ("DeadBugLegsOnlyPractice", "P03"),
            ("BirdDogArmsOnlyPractice", "P05"), ("BirdDogLegsOnlyPractice", "P06") })
        {
            string name = SpineFlowTrainingSession.ResolveSceneForGender(scene, service.CurrentPlan.gender == "male");
            Check(PracticeSessionController.IsCurrentCoachScene(name) && CoachModeNavigation.IsSupportedCoachScene(name) &&
                Code((string)resolve.Invoke(null, new object[] { name, null })) == code, name + " direct coach");
        }
        var previewStep = service.CurrentPlan.actions[0];
        var paired = service.CurrentPlan.actions[1];
        string relaxCoach = previewStep.sceneName;
        offset.SetValue(service, 0);
        previewStep.sceneName = "AppShell";
        try
        {
            foreach (var route in new[] {
                ("curl_up_flat", "P12"),
                ("dead_bug_legs_easy", "P17"),
                ("side_bridge_straight_left", "P18"),
                ("side_bridge_straight_right", "P19"),
                ("side_leg_lift_left", "P20"),
                ("side_leg_lift_right", "P21"),
                ("curl_up_overhead", "P22"),
            })
            {
                previewStep.actionId = route.Item1 + "_coach";
                paired.actionId = route.Item1 + "_game";
                Check(PrescriptionSequence.TryGetOrderedSteps(service.CurrentPlan, out _), route.Item1 + " pair");
                Check(Code((string)sceneAction.Invoke(null, new object[] { "AppShell" })) == route.Item2, route.Item1);
                paired.actionId = "spine_relax_game";
                Check(!PrescriptionSequence.TryGetOrderedSteps(service.CurrentPlan, out _), "reject mixed preview");
            }
        }
        finally
        {
            previewStep.sceneName = relaxCoach;
            previewStep.actionId = "spine_relax_coach";
            paired.actionId = "spine_relax_game";
        }
        try
        {
            for (int i = 2; i < expected.Length; i++)
            {
                offset.SetValue(service, i);
                var step = service.CurrentPlan.actions[i];
                string resolved = (string)resolve.Invoke(null,
                    new object[] { step.sceneName, step.movementVariant });
                string current = (string)sceneAction.Invoke(null, new object[] { step.sceneName });
                Check(current == resolved && Code(current) == expected[i],
                    service.CurrentPlan.gender + " " + step.sceneName + " " + step.movementVariant + " -> " + expected[i]);
                Check(sceneAction.Invoke(null, new object[] { "AppShell" }) == null, "No P16 outside preview");
            }
        }
        finally { offset.SetValue(service, 0); }

        var receiver = view.GetComponentInChildren<EVMC4U.ExternalReceiver>();
        Check(receiver != null && receiver.Model != null, "P16 has a bound avatar");
        var session = view.AddComponent(sessionType);
        void Assign(string field, object value) => sessionType.GetField(field, Private).SetValue(session, value);
        Assign("trainingScene", view.scene);
        Check((bool)Call(session, "TryBindReceiver"), "P16 receiver has a valid skin");
        Assign("action", "spine_relax");
        Assign("startPose", "supine");
        Assign("calibrationSessionId", 7);
        Call(session, "BeginPoseApplication");
        try
        {
            var animator = receiver.Model.GetComponent<Animator>();
            var head = animator.GetBoneTransform(HumanBodyBones.Head);
            var frameType = sessionType.GetNestedType("Frame", Private);
            var frame = JsonUtility.FromJson("{\"model\":\"expert_1m\",\"protocolId\":\"P11\",\"frame\":1," +
                "\"actionState\":{\"action\":\"spine_relax\",\"startPose\":\"supine\",\"calibrationSessionId\":7}," +
                "\"rootTranslation\":[0,0,0]}", frameType);
            var joints = new float[96];
            for (int j = 3; j < joints.Length; j += 4) joints[j] = 1f;
            frameType.GetField("joints").SetValue(frame, joints);
            Call(session, "Accept", frame);
            Check(sessionType.GetField("pending", Private).GetValue(session) == null, "Reject stale P11 in P16");
            frameType.GetField("protocolId").SetValue(frame, "P16");
            var preview = receiver.GetComponent("RelaxPosePreview");
            var camera = view.GetComponentInChildren<Camera>();
            string sample = Environment.GetEnvironmentVariable("SPINE_TEST_RELAX_FRAMES");
            using var input = string.IsNullOrEmpty(sample) ? null : new BinaryReader(File.OpenRead(sample));
            int count = input == null ? 2 : (int)(input.BaseStream.Length / 384);
            Vector3 start = Vector3.zero;
            float excursion = 0f;
            for (int i = 0; i < count; i++)
            {
                if (input != null)
                    for (int j = 0; j < joints.Length; j++) joints[j] = input.ReadSingle();
                else
                {
                    var q = Quaternion.Euler(90f + i * 25f, 0f, 0f);
                    joints[0] = q.x; joints[3] = q.w;
                }
                frameType.GetField("frame").SetValue(frame, i + 1);
                Call(session, "Accept", frame);
                Call(session, "LateUpdate");
                if (i == 0)
                {
                    start = head.position;
                    Call(preview, "FrameSupinePose");
                }
                excursion = Mathf.Max(excursion, Vector3.Distance(start, head.position));
                var point = camera.WorldToViewportPoint(head.position);
                if (point.z <= 0 || point.x < 0 || point.x > 1 || point.y < 0 || point.y > 1)
                    throw new InvalidOperationException("Preview head outside camera at frame " + i);
            }
            Check((int)sessionType.GetProperty("AppliedPoseVersion", Private).GetValue(session) == count &&
                excursion > .001f, $"P16 {service.CurrentPlan.gender} applied {count} frames, head displacement {excursion:F4}");
        }
        finally { Call(session, "StopReceiving", false); }
    }

    private static void VerifyVariantsAndPreview(TrainingSessionService service)
    {
        foreach (var gender in new[] { "female", "male" })
        {
            var prefab = Resources.Load<GameObject>("ReplayAvatars/" + gender);
            Check(prefab != null && prefab.GetComponentInChildren<SkinnedMeshRenderer>(true) != null,
                "Relax preview avatar is bundled for " + gender);
            var steps = new[] { "spine_relax", "bird_dog", "bird_dog", "dead_bug" }
                .SelectMany((key, index) => new[] { true, false }.Select(coach => {
                    var step = key == "spine_relax" ? new TrainingAction {
                        actionId = coach ? "spine_relax_coach" : "spine_relax_game",
                        arTaskType = coach ? "coach_training" : "game_training", sceneName = "AppShell",
                        reps = coach ? 4 : 3, actionName = "放松脊柱"
                    } : Action(key, coach);
                    step.holdSeconds = 0;
                    step.prescriptionPosition = index;
                    step.prescriptionItemId = 90 + index;
                    step.movementVariant = index == 0 ? null : index == 1 ? "arms_only" : "legs_only";
                    return step;
                })).ToArray();
            var plan = new TrainingPlan { accountId = "clinical-test", patientId = "clinical-test",
                sessionId = "preview-" + gender, gender = gender, prescriptionContractVersion = 2,
                prescriptionOrderId = 22, actions = steps };
            steps[1].sceneName = "BirdDogPractice";
            Check(!TrainingSessionService.PreparePrescriptionPlan(plan), "Preview cannot start a training scene");
            steps[1].sceneName = "AppShell";
            steps[3].movementVariant = "legs_only";
            Check(!TrainingSessionService.PreparePrescriptionPlan(plan), "Reject inconsistent coach and game variants");
            steps[3].movementVariant = "arms_only";
            Check(TrainingSessionService.PreparePrescriptionPlan(plan), "Preview and variants form a valid sequence");
            Set(service, "CurrentPlan", plan);
            Check(SpineFlowTrainingSession.BeginUnifiedTraining(plan), "Preview can start a prescription");
            string relaxScene = SpineFlowTrainingSession.ResolveSceneForGender("SpineRelaxPractice", gender == "male");
            Check(steps[0].sceneName == relaxScene && service.AllowsPrescriptionCoach(relaxScene) &&
                PracticeSessionController.IsCurrentCoachScene(relaxScene), "P16 uses its own practice scene");
            typeof(TrainingSessionService).GetField("actionOffset", Private).SetValue(service, 1);
            var view = new GameObject("Relax follow test");
            try
            {
                typeof(AppShellUi).GetMethod("BuildRelaxPreview", Private).Invoke(null, new object[] { view.transform, service });
                var camera = view.GetComponentInChildren<Camera>();
                var meshes = view.GetComponentsInChildren<SkinnedMeshRenderer>();
                Check(camera != null && camera.orthographicSize > 0 && meshes.Length != 0 &&
                    meshes.Any(mesh => GeometryUtility.TestPlanesAABB(GeometryUtility.CalculateFrustumPlanes(camera), mesh.bounds)),
                    "Relax preview camera frames the avatar for " + gender);
                Check(view.GetComponentInChildren<UnityEngine.UI.Button>() != null, "Preview has a continue button");
                VerifyModelRoutes(service, view);
            }
            finally { UnityEngine.Object.DestroyImmediate(view); }
            Call(service, "SkipRemainingModes");
            string prefix = gender == "male" ? "male" : "";
            string Expected(string code, string scene, string fallback) =>
                prefix + (Resources.Load<TextAsset>("CoachMotions/" + code + ".lesson") != null &&
                    Resources.Load<TextAsset>("CoachMotions/" + code + ".motion") != null ? scene : fallback);
            Check((string)Call(service, "AdvanceStep") == Expected("P05", "BirdDogArmsOnlyPractice", "BirdDogPractice") &&
                steps[4].sceneName == Expected("P06", "BirdDogLegsOnlyPractice", "BirdDogPractice") &&
                steps[6].sceneName == Expected("P03", "DeadBugLegsOnlyPractice", "DeadBugPractice"),
                "Resolve bundled single-limb courses independently");
            Check(service.AllowsPrescriptionCoach(steps[2].sceneName) &&
                !service.AllowsPrescriptionCoach(prefix + "BirdDogLegsOnlyPractice"), "A different limb cannot run this step");
            var result = JsonUtility.FromJson<ScoreExport>(SpineFlowTrainingSession.CaptureUnifiedResult());
            Check(result.actionResults.Length == 2 && result.actionResults.All(row =>
                row.prescriptionModeSkipped && row.completedRepetitions == 0 && !row.scoreAvailable),
                "Skipping both P16 stages records no repetitions or scores");
            service.ClearCurrentPlan();
            foreach (var key in new[] { "side_bridge_straight", "side_leg_lift" })
            {
                var pair = Enumerable.Range(0, 4).Select(i => {
                    var step = JsonUtility.FromJson<TrainingAction>(JsonUtility.ToJson(steps[i % 2]));
                    step.sceneName = "AppShell";
                    step.actionId = key + (i < 2 ? "_left" : "_right") + (i % 2 == 0 ? "_coach" : "_game");
                    if (i % 2 != 0) step.sets = 2;
                    return step;
                }).ToArray();
                plan.actions = pair.Skip(2).Concat(pair.Take(2)).ToArray();
                Check(!PrescriptionSequence.TryGetOrderedSteps(plan, out _), "Reject right side first");
                plan.actions = pair;
                pair[3].reps++;
                Check(!PrescriptionSequence.TryGetOrderedSteps(plan, out _), "Reject different side doses");
                pair[3].reps--;
                if (gender == "male") plan.actions = pair.Concat(steps.Skip(2)).ToArray();
                Check(TrainingSessionService.PreparePrescriptionPlan(plan), key + " bilateral preview validates");
                Set(service, "CurrentPlan", plan);
                Check(SpineFlowTrainingSession.BeginUnifiedTraining(plan), key + " bilateral starts");
                var nextSide = typeof(TrainingSessionService).GetProperty("HasNextPreviewSide", Private);
                Check((bool)nextSide.GetValue(service) && service.CurrentPrescriptionItemNumber == 1, "Starts on left");
                Check((string)Call(service, "AdvancePreview") == "AppShell" && !(bool)nextSide.GetValue(service) &&
                    service.CurrentPrescriptionItemNumber == 1, "Continue to right within one item");
                Check((string)Call(service, "AdvancePreview") == (gender == "male" ? steps[2].sceneName : null),
                    "Right side leads to next action or end");
                var rows = JsonUtility.FromJson<ScoreExport>(SpineFlowTrainingSession.CaptureUnifiedResult()).actionResults;
                Check(rows.Length == 4 && rows.All(row => row.prescriptionModeSkipped &&
                    row.completedRepetitions == 0 && !row.scoreAvailable), "Both sides remain unscored");
                service.ClearCurrentPlan();
            }
            plan.actions = steps.Take(2).ToArray();
            Check(TrainingSessionService.PreparePrescriptionPlan(plan), "Standalone preview validates");
            Set(service, "CurrentPlan", plan);
            Check(SpineFlowTrainingSession.BeginUnifiedTraining(plan), "Standalone preview starts");
            Call(service, "SkipRemainingModes");
            var previewRecord = service.CurrentResult;
            Call(service, "PrepareExit", true);
            Check(previewRecord.ReachedEnd && !previewRecord.FinishedTraining &&
                !service.HasPendingFeedback && service.CurrentPlan == null, "Standalone preview exits without questionnaire");
        }
    }

    private static void VerifyRepeatedBilateralItems(TrainingSessionService service)
    {
        var steps = Enumerable.Range(0, 2).SelectMany(position => new[] { "side_bridge", "side_bridge_right" }.SelectMany(key =>
            new[] { true, false }.Select(coach => {
                var action = Action(key, coach); action.prescriptionItemId = 70 + position;
                action.prescriptionPosition = position; action.sets = 1; action.reps = coach ? 2 : 3;
                action.holdSeconds = 0; action.actionName = "侧桥"; return action;
            }))).ToArray();
        var plan = new TrainingPlan { accountId = "clinical-test", patientId = "clinical-test", sessionId = "repeated-bilateral",
            prescriptionOrderId = 21, prescriptionContractVersion = 2, gender = "male", actions = steps };
        Check(TrainingSessionService.PreparePrescriptionPlan(plan), "Repeated bilateral items accept distinct prescription IDs");
        Set(service, "CurrentPlan", plan);
        Check(SpineFlowTrainingSession.BeginUnifiedTraining(plan), "Repeated bilateral session starts");
        Check(service.FeedbackActionCount == 2, "Two prescribed side bridges need two surveys, not four");
        for (int item = 0; item < 2; item++)
        {
            Check(service.SkipRemainingPrescriptionCoaches() == "SideBridge_RingBridge_Dynamic", "Left coach unlocks the left game");
            SpineFlowTrainingSession.MarkPrescriptionGameCompleted(3);
            Check(service.AdvanceWithinPrescriptionItem() == plan.actions[item * 4 + 2].sceneName, "Left game advances to right coach");
            Check(service.SkipRemainingPrescriptionCoaches() == "SideBridgeRight_RingBridge_Dynamic", "Right coach unlocks the right game");
            SpineFlowTrainingSession.MarkPrescriptionGameCompleted(3);
            Check(PostActionFeedbackVerification.Complete(service, out string next), "Repeated item continues after final side");
            Check(item == 0 ? next == plan.actions[4].sceneName && !service.HasPendingFeedback : next == null && service.HasPendingFeedback,
                "Repeated items defer questions until all training ends");
        }
        var result = service.CurrentResult;
        service.SubmitFeedback("item 0", "difficulty"); service.SubmitFeedback("item 1", "difficulty");
        Check(result.actionFeedbacks.Length == 2 && result.actionFeedbacks[0].prescriptionItemId == 70 &&
            result.actionFeedbacks[1].prescriptionItemId == 71, "Repeated bilateral answers preserve original identities");
    }

    private static void VerifyAllGamesAndRepeats(TrainingSessionService service)
    {
        string[] keys = { "dead_bug_hold30", "bird_dog_hold30", "dead_bug_star_hold", "bird_dog_star_hold", "curl_up_hold30", "cat_camel_hold30", "hip_thrust_curve", "hip_thrust_curve" };
        var actions = keys.SelectMany((key, index) => new[] { true, false }.Select(coach => {
            var action = Action(key, coach);
            action.prescriptionItemId = 100 + index;
            action.prescriptionPosition = index;
            if (key == "hip_thrust_curve") action.holdSeconds = 0;
            return action;
        })).ToArray();
        var plan = new TrainingPlan { accountId = "clinical-test", patientId = "clinical-test", sessionId = "all-games",
            prescriptionOrderId = 20, prescriptionContractVersion = 2, gender = "female", actions = actions };
        Check(TrainingSessionService.PreparePrescriptionPlan(plan), "Four holds, curve and repeated curve form one valid plan");
        Set(service, "CurrentPlan", plan);
        typeof(TrainingSessionService).GetField("actionOffset", Private).SetValue(service, 0);
        Check(SpineFlowTrainingSession.BeginUnifiedTraining(plan), "Expanded plan starts");
        for (int index = 0; index < keys.Length; index++)
        {
            SpineFlowTrainingSession.CompleteCoachTraining(null, 0, 0, actions[index * 2].reps);
            Check(service.AdvancePrescriptionCoach() == TrainingActionCatalog.Find(keys[index]).Game, "Normal coach advances to prescribed game");
            var entry = TrainingActionCatalog.Find(keys[index]);
            var scene = EditorSceneManager.OpenScene("Assets/Scenes/" + entry.Game + ".unity", OpenSceneMode.Additive);
            try
            {
                var workout = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<GameWorkoutScene>(true)).Single();
                if (workout.bridgeWave != null)
                {
                    var curve = workout.bridgeWave;
                    curve.skipCalibrationForFlowTest = true;
                    curve.ApplyPrescriptionDose();
                    Check(!curve.skipCalibrationForFlowTest && curve.game.totalCount == 3, "Curve uses one prescribed set and real sensors");
                    curve.ResetSession();
                    Set(curve.Session, "Elapsed", curve.game.standardTrack.Duration(3));
                    Check(curve.CompletedRepetitions == 3, "Curve reports actual completed chart repetitions");
                    Call(curve, "FinishFinalScore");
                    SpineFlowTrainingSession.SaveUnifiedFinalGameAssessment("hip_thrust_curve", "standard", curve.FinalScore, 0, 60, 6);
                    Check(SpineFlowTrainingSession.CaptureUnifiedResult().Contains("\"scoreAvailable\":false"), "Missing curve sensor evidence never fabricates a score");
                    typeof(GameWorkoutScene).GetField("session", Private).SetValue(workout, GameWorkoutSession.Instance);
                    // Edit-mode contract fixture: the play-mode sets verifier exercises actual aggregation.
                    SpineFlowTrainingSession.MarkPrescriptionGameCompleted(6);
                }
                else
                {
                    var dose = workout.taiko.PrescriptionDose;
                    Call(dose, "Awake");
                    Check(dose.Total == 3 && dose.HoldSeconds == 45, "Recorded hold scene applies one prescribed set and seconds: " + keys[index]);
                    VerifyFrozenPrescriptionScore(entry.Key);
                    SpineFlowTrainingSession.MarkPrescriptionGameCompleted(6);
                }
                Check(SpineFlowTrainingSession.CurrentPrescriptionGameCompleted, "Game completed: " + keys[index]);
                Check(PostActionFeedbackVerification.Complete(service, out string next), "Completed game advances: " + keys[index]);
                Check(index == keys.Length - 1 ? next == null && service.HasPendingFeedback : next == TrainingActionCatalog.Find(keys[index + 1]).Coach && !service.HasPendingFeedback,
                    "Advance directly and defer questionnaires until last game");
            }
            finally { EditorSceneManager.CloseScene(scene, true); }
        }
        var result = service.CurrentResult;
        for (int i = 0; i < keys.Length; i++) service.SubmitFeedback("feeling " + i, "difficulty " + i);
        Check(result.actionFeedbacks.Length == keys.Length && result.actionFeedbacks.Select(a => a.prescriptionItemId).SequenceEqual(Enumerable.Range(0, keys.Length).Select(i => (long)(100+i))),
            "All games retain prescription order in terminal questionnaires");
    }

    [Serializable] private sealed class ScoreExport { public ScoreRow[] actionResults; public GameRow[] gameResults; }
    [Serializable] private sealed class ScoreRow { public string trainingMode; public bool prescriptionModeSkipped; public int completedRepetitions; public int overallScore; public bool scoreAvailable; }
    [Serializable] private sealed class GameRow { public string playedGameId; public int score; public int plannedRepetitions; public float trackingCoverage; }

    private static void VerifyFrozenPrescriptionScore(string key)
    {
        var score = new FinalTrainingScore();
        score.Reset(FinalTrainingScore.Mode.TimedHold, Enumerable.Range(0, 6).Select(_ => new FinalTrainingScore.Plan(47,45,1,1)).ToArray());
        SpineFlowTrainingSession.BeginFinalGameTraining(score,key,"standard",false);
        for (int i=0;i<6;i++) { score.ObserveCoverage(i,47,true); score.ObserveHold(i,45,true,true); }
        score.Finish();
        SpineFlowTrainingSession.SaveUnifiedGameAssessment(key,"standard",new TrainingQualitySummary(),0);
        SpineFlowTrainingSession.SaveUnifiedFinalGameAssessment(key,"standard",new FinalTrainingScore(),0,0,0);
        score.Reset(FinalTrainingScore.Mode.TimedHold,new[]{new FinalTrainingScore.Plan(3,1,1,1)});
        var result=JsonUtility.FromJson<ScoreExport>(SpineFlowTrainingSession.CaptureUnifiedResult());
        var action=result.actionResults.Last(a=>a.trainingMode=="game");
        var game=result.gameResults.Last();
        Check(action.scoreAvailable&&action.overallScore==100&&game.score==100,
            "Frozen prescription score survives legacy callbacks and source reset: "+key);
        Check(game.playedGameId==key&&game.plannedRepetitions==6&&game.trackingCoverage==1,
            "Frozen prescription keeps game identity, dose and coverage: "+key);
    }

    private static TrainingAction Action(string key, bool coach)
    {
        var entry = TrainingActionCatalog.Find(key);
        return new TrainingAction { actionId = key + (coach ? "_coach" : "_game"), actionName = entry.Name,
            arTaskType = coach ? "coach_training" : "game_training", sceneName = coach ? entry.Coach : entry.Game,
            prescriptionItemId = 7, prescriptionPosition = 0, sets = coach ? 1 : 2, reps = coach ? 4 : 3,
            holdSeconds = coach ? 0 : 45, level = "standard" };
    }
    private static void Set(object target, string property, object value) => target.GetType()
        .GetField("<" + property + ">k__BackingField", Private).SetValue(target, value);
    private static object Call(object target, string method, params object[] args) => target.GetType()
        .GetMethod(method, Private).Invoke(target, args);
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        checks++;
        Debug.Log("[ClinicalPrescription] " + message);
    }
}

