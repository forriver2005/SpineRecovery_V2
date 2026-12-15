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
    [Serializable] private sealed class ScoreRow { public string trainingMode; public int overallScore; public bool scoreAvailable; }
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

