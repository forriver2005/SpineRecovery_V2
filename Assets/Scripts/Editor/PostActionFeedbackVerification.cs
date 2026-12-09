using System;
using System.IO;
using System.Collections;
using System.Linq;
using System.Reflection;
using SpineRecovery.App;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Run only in an isolated batch editor. Restore the pre-existing local session afterwards.
public static class PostActionFeedbackVerification
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private static int checks;
    private const string PlayKey = "PostActionFeedbackVerification.Supine";
    private static IEnumerator steps;

    // Simulate the native callback and the finished games; run real screen buttons,
    // per-item persistence, scene loads, and model-session invalidation in Play Mode.
    public static void RunSupine()
    {
        Run();
        string path = JsonFileStore.PathFor("unified-training-session.json");
        SessionState.SetString(PlayKey + ".backup", File.Exists(path) ? Convert.ToBase64String(File.ReadAllBytes(path)) : "-");
        SessionState.SetString(PlayKey + ".account", "supine-qa-" + Guid.NewGuid().ToString("N"));
        SessionState.SetBool(PlayKey, true);
        EditorSceneManager.OpenScene("Assets/Scenes/AppShell.unity");
        InstallPlayChecks();
        EditorApplication.isPlaying = true;
    }

    [InitializeOnLoadMethod]
    private static void InstallPlayChecks()
    {
        if (!SessionState.GetBool(PlayKey, false)) return;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    private static void Tick()
    {
        if (!EditorApplication.isPlaying || AppBootstrap.Instance == null) return;
        var shell = AppBootstrap.Instance.GetComponent<AppShellUi>();
        if (shell == null || Get(shell, "postActionScreen") == null) return;
        try
        {
            steps ??= CheckPlayFlow(shell);
            if (steps.MoveNext()) return;
            Debug.Log("[SupineFlow] PASS. Android callbacks and completed games supplied by the fixture.");
            Finish(0);
        }
        catch (Exception error) { Debug.LogException(error); Finish(1); }
    }

    private static void Finish(int exitCode)
    {
        EditorApplication.update -= Tick;
        SessionState.SetBool(PlayKey, false);
        string path = JsonFileStore.PathFor("unified-training-session.json");
        string backup = SessionState.GetString(PlayKey + ".backup", "-");
        if (backup == "-") File.Delete(path); else File.WriteAllBytes(path, Convert.FromBase64String(backup));
        File.Delete(JsonFileStore.PathFor("spine-user-" + SessionState.GetString(PlayKey + ".account", "") + ".json"));
        EditorApplication.Exit(exitCode);
    }

    private static IEnumerator CheckPlayFlow(AppShellUi shell)
    {
        var app = AppBootstrap.Instance;
        var service = app.Training;
        var account = SessionState.GetString(PlayKey + ".account", "");
        service.ClearCurrentPlan();
        app.State.SetSession(new UserSession { accountId = account });
        var panel = Get(shell, "postActionScreen");
        var calibrate = (Button)Get(panel, "calibrationButton");
        var direct = ((Text)Get(panel, "nextLabel")).GetComponentInParent<Button>(true);
        string nativeId = null;
        typeof(EmbeddedSlimeVrBridge).GetField("EditorSupineLaunch", Private).SetValue(null, (Action<string>)(id => nativeId = id));
        app.Router.Navigate(AppRoute.TrainingPreparation);
        shell.GetComponentsInChildren<Button>().Single(b => b.name == "IMU 追踪器Action").onClick.Invoke();
        Check(nativeId != null && app.State.Route == AppRoute.TrackingCalibration, "Preparation opens supine activity");
        Call(shell, "FinishCalibrationAttempt", nativeId, true);
        Check(app.State.Route == AppRoute.TrainingPreparation && service.CurrentPlan == null, "Confirmed preparation returns without starting training");
        var plan = new TrainingPlan { accountId = account, sessionId = Guid.NewGuid().ToString("N"), prescriptionOrderId = 23,
            prescriptionContractVersion = 2, actions = Enumerable.Range(0, 6).Select(i => {
                var action = Action(i / 2, "deadbug", "死虫");
                action.arTaskType = i % 2 == 0 ? "coach_training" : "game_training";
                action.sceneName = i % 2 == 0 ? "DeadBugPractice" : "DeadBugGaming";
                return action;
            }).ToArray() };
        Set(service, "CurrentPlan", plan);
        Check(SpineFlowTrainingSession.BeginUnifiedTraining(plan), "Three-item prescription starts");
        for (int i = 0; i < 3; i++)
        {
            SpineFlowTrainingSession.SkipPrescriptionCoach();
            Check(service.AdvancePrescriptionCoach() == "DeadBugGaming", "Coach advances to game in item " + (i + 1));
            var live = typeof(SpineFlowTrainingSession).GetField("instance", Private).GetValue(null);
            typeof(SpineFlowTrainingSession).GetField("prescriptionGameCompleted", Private).SetValue(live, true);
            typeof(SpineFlowTrainingSession).GetField("coachMeasurement", Private).SetValue(live, Call(live, "CreateUnavailableMeasurement", "coach"));
            service.ContinuePrescription();
            while (!direct.gameObject.activeInHierarchy || app.State.Route != AppRoute.PostTrainingSurvey) yield return null;
            var record = service.CurrentResult;
            Check(calibrate.gameObject.activeInHierarchy == (i < 2), "Calibration visibility matches remaining items " + (i + 1));
            ((Button[])Get(panel, "intensityButtons"))[3].onClick.Invoke();
            ((Button[])Get(panel, "painButtons"))[1].onClick.Invoke();
            if (i == 1)
            {
                calibrate.onClick.Invoke();
                string cancelled = nativeId;
                direct.onClick.Invoke();
                Call(shell, "FinishCalibrationAttempt", cancelled, false);
                Check(service.CurrentPrescriptionItemNumber == 2 && record.actionFeedbacks.Length == 1 &&
                    (int)Get(panel, "intensity") == 3 && (int)Get(panel, "pain") == 1, "Cancel retains answers and previous feedback; item unchanged");
                calibrate.onClick.Invoke();
                Check(cancelled != nativeId, "Retry creates a fresh native attempt");
                Call(shell, "FinishCalibrationAttempt", cancelled, true);
                Check(service.HasPendingFeedback, "Stale native result ignored");
                Call(shell, "FinishCalibrationAttempt", nativeId, true);
                Call(shell, "FinishCalibrationAttempt", nativeId, true);
            }
            else direct.onClick.Invoke();
            Check(record.actionFeedbacks.Length == i + 1 && record.actionFeedbacks[i].prescriptionItemId == 101 + i &&
                record.actionFeedbacks[i].feeling.Contains("疼痛 1") && record.actionFeedbacks[i].difficulty.Contains("运动强度 3"),
                "Preserved scores saved exactly once for item " + (i + 1));
            if (i < 2)
            {
                while (SceneManager.GetActiveScene().name != "DeadBugPractice") yield return null;
                var modelType = typeof(AppShellUi).Assembly.GetType("FiveImuVmcSession");
                var model = modelType.GetField("instance", Private).GetValue(null);
                Check(service.CurrentPrescriptionItemNumber == i + 2 && (int)Get(model, "prescriptionItemNumber") == i + 2 &&
                    Get(model, "lifetime") == null, "Next coach enters original model preparation for item " + (i + 2));
            }
            else Check(service.CurrentPlan == null && app.State.Route == AppRoute.History, "Last submission returns to history");
        }
    }

    private static object Get(object target, string field) => target.GetType().GetField(field, Private).GetValue(target);
    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Use batch mode.");
        string path = JsonFileStore.PathFor("unified-training-session.json");
        byte[] original = File.Exists(path) ? File.ReadAllBytes(path) : null;
        var host = new GameObject("Feedback verification");
        host.SetActive(false);
        var service = host.AddComponent<TrainingSessionService>();
        try
        {
            var plan = new TrainingPlan { sessionId = "survey-test", accountId = "survey-test",
                prescriptionOrderId = 12, prescriptionContractVersion = 2, actions = new[] {
                    Action(0, "deadbug", "死虫"), Action(0, "deadbug", "死虫"),
                    Action(1, "deadbug", "死虫"), Action(1, "deadbug", "死虫") } };
            Set(service, "CurrentPlan", plan);
            Set(service, "CurrentResult", new TrainingHistoryRecord { sessionId = plan.sessionId,
                completed = true, feedbackPending = true, feedbackActionIndex = 1, endReason = "COMPLETED" });
            Check(service.FeedbackActionCount == 2 && service.FeedbackActionIndex == 0, "Coach/game pair shares one action questionnaire");
            Check(!service.SubmitFeedback("pain 1", "intensity 2") && service.HasPendingFeedback,
                "First completed action does not discard the second questionnaire");
            Check(service.FeedbackActionIndex == 1 && service.CurrentResult.actionFeedbacks[0].prescriptionItemId == 101,
                "Answer is associated with its prescription position");
            service.DeferFeedback();
            typeof(TrainingSessionService).GetMethod("Awake", Private).Invoke(service, null);
            Check(service.FeedbackActionIndex == 1 && service.CurrentResult.actionFeedbacks[0].feeling == "pain 1",
                "Deferred questionnaire survives reload with earlier answer intact");
            var result = service.CurrentResult;
            service.SubmitFeedback("pain 3", "intensity 4");
            Check(result.actionFeedbacks.Length == 2 && result.actionFeedbacks[1].prescriptionItemId == 102 &&
                result.actionFeedbacks[1].actionId == result.actionFeedbacks[0].actionId,
                "Repeated movement in different prescription positions gets separate answers");
            Check(!result.feedbackPending && service.CurrentPlan == null && !File.Exists(path),
                "Final submission completes the questionnaire queue");
            service.SubmitFeedback("duplicate", "duplicate");
            Check(result.actionFeedbacks.Length == 2, "Repeated final submission is harmless");

            Set(service, "CurrentPlan", plan);
            Set(service, "CurrentResult", new TrainingHistoryRecord { sessionId = plan.sessionId,
                feedbackActionIndex = 0, actionFeedbacks = new[] { result.actionFeedbacks[0] } });
            typeof(TrainingSessionService).GetField("actionOffset", Private).SetValue(service, 2);
            service.SaveCheckpoint("{\"completed\":false,\"createdAt\":\"2026-11-27T10:00:00Z\"}");
            Check(service.CurrentResult.actionFeedbacks.Length == 1 && service.CurrentResult.feedbackActionIndex == 1 &&
                !service.HasPendingFeedback, "Next action checkpoint preserves earlier feedback without reopening it");
            typeof(TrainingSessionService).GetMethod("Awake", Private).Invoke(service, null);
            Check(service.CurrentResult.endReason == "PROCESS_RESTART" && service.HasPendingFeedback &&
                service.FeedbackActionIndex == 1 && !service.CanContinueAfterFeedback,
                "Interrupted session resumes only the unfinished action questionnaire");
            service.SubmitFeedback("pain 0", "intensity 1");
            Check(service.CurrentPlan == null, "Interrupted final questionnaire clears the durable session");
            var app = host.AddComponent<AppBootstrap>();
            Set(app, "Training", service);
            typeof(AppBootstrap).GetField("<Instance>k__BackingField", Private).SetValue(null, app);
            var live = host.AddComponent<SpineFlowTrainingSession>();
            typeof(SpineFlowTrainingSession).GetField("instance", Private).SetValue(null, live);
            Set(service, "CurrentPlan", plan);
            for (int i = 0; i < plan.actions.Length; i++) {
                plan.actions[i].arTaskType = i % 2 == 0 ? "coach_training" : "game_training";
                plan.actions[i].sceneName = i % 2 == 0 ? "DeadBugPractice" : "DeadBugGaming";
            }
            Check(SpineFlowTrainingSession.BeginUnifiedTraining(plan), "Live multi-action prescription starts");
            Check(!(bool)Call(service, "PrepareActionFeedback"), "Unfinished action cannot open a completion questionnaire");
            for (int index = 0; index < 2; index++) {
                SpineFlowTrainingSession.SkipPrescriptionCoach();
                Check(service.AdvancePrescriptionCoach() == "DeadBugGaming", "Coach advances to its game");
                typeof(SpineFlowTrainingSession).GetField("prescriptionGameCompleted", Private).SetValue(live, true);
                var measurement = typeof(SpineFlowTrainingSession).GetMethod("CreateUnavailableMeasurement", Private)
                    .Invoke(null, new object[] { "coach" });
                typeof(SpineFlowTrainingSession).GetField("coachMeasurement", Private).SetValue(live, measurement);
                Check((bool)Call(service, "PrepareActionFeedback") && service.FeedbackActionIndex == index,
                    "Completed action opens its own questionnaire: " + index);
                Check(!(bool)Call(service, "PrepareActionFeedback"), "Repeated result click does not reopen questionnaire");
                var liveResult = service.CurrentResult;
                string next = (string)Call(service, "RecordFeedback", "pain " + index, "intensity " + index);
                if (index == 0) Check(next == "DeadBugPractice" && !service.HasPendingFeedback &&
                    !SpineFlowTrainingSession.CurrentPrescriptionGameCompleted && service.CurrentResult.actionFeedbacks.Length == 1,
                    "First answer advances the live prescription and preserves its feedback");
                else Check(next == null && service.CurrentPlan == null && liveResult.actionFeedbacks.Length == 2,
                    "Last action finishes without an extra aggregate questionnaire");
            }
            Debug.Log("[PostActionFeedbackVerification] PASS: " + checks + " checks");
        }
        finally
        {
            typeof(AppBootstrap).GetField("<Instance>k__BackingField", Private).SetValue(null, null);
            typeof(SpineFlowTrainingSession).GetField("instance", Private).SetValue(null, null);
            UnityEngine.Object.DestroyImmediate(host);
            if (original != null) File.WriteAllBytes(path, original);
            else if (File.Exists(path)) File.Delete(path);
        }
    }
    private static TrainingAction Action(int index, string id, string name) => new TrainingAction {
        actionId = id, actionName = name, prescriptionPosition = index, prescriptionItemId = 101 + index };
    private static void Set(object target, string property, object value) => target.GetType()
        .GetField("<" + property + ">k__BackingField", Private).SetValue(target, value);
    private static object Call(object target, string method, params object[] args) =>
        target.GetType().GetMethod(method, Private).Invoke(target, args);
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        checks++;
        Debug.Log("[PostActionFeedbackVerification] " + message);
    }
}
