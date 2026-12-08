using System;
using System.IO;
using System.Reflection;
using System.Linq;
using UnityEngine.UI;
using SpineRecovery.App;
using UnityEngine;

// Run only in an isolated batch editor. Restore the pre-existing local session afterwards.
public static class PostActionFeedbackVerification
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private static int checks;
    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Use batch mode.");
        string path = JsonFileStore.PathFor("unified-training-session.json");
        byte[] original = File.Exists(path) ? File.ReadAllBytes(path) : null;
        string userPath = JsonFileStore.PathFor("spine-user-survey-test.json");
        byte[] originalUser = File.Exists(userPath) ? File.ReadAllBytes(userPath) : null;
        var host = new GameObject("Feedback verification");
        host.SetActive(false);
        var service = host.AddComponent<TrainingSessionService>();
        try
        {
            var app = host.AddComponent<AppBootstrap>(); Set(app, "Training", service);
            typeof(AppBootstrap).GetField("<Instance>k__BackingField", Private).SetValue(null, app);
            var live = host.AddComponent<SpineFlowTrainingSession>();
            typeof(SpineFlowTrainingSession).GetField("instance", Private).SetValue(null, live);
            Begin(service);
            Check(!Complete(service, out _), "Incomplete action cannot advance");
            for (int i = 0; i < 3; i++) {
                FinishGame(service);
                Check(Complete(service, out string next), "Completed action continues");
                Check(i == 2 ? next == null && service.HasPendingFeedback : next == "DeadBugPractice" && !service.HasPendingFeedback,
                    "A/B continue without questionnaires; C opens the queue");
                Check(service.CurrentResult.actionFeedbacks.Length == 0, "No fabricated feedback during training");
            }
            Check(SpineFlowTrainingSession.CaptureUnifiedResult() == null, "Runtime ends before terminal questionnaires");
            for (int i = 0; i < 3; i++) {
                Check(service.FeedbackActionIndex == i, "Questionnaire follows original prescription order");
                service.SubmitFeedback("疼痛 " + i, "强度 " + i);
                if (i == 0) { service.DeferFeedback(); Call(service, "Awake"); }
            }
            Check(service.CurrentPlan == null, "Final answer clears active session");
            Begin(service); FinishGame(service); Complete(service, out _);
            service.SkipRemainingPrescriptionCoaches(); Call(service, "PrepareExit", true);
            Check(service.HasPendingFeedback && service.FeedbackActionIndex == 0, "Exit during B asks completed A only");
            var result = service.CurrentResult;
            service.SubmitFeedback("疼痛 1", "强度 2");
            Check(result.actionFeedbacks.Length == 1 && result.actionFeedbacks[0].prescriptionItemId == 101 && service.CurrentPlan == null,
                "Incomplete B and unstarted C never receive regular questionnaires");
            Begin(service); FinishGame(service); Complete(service, out _);
            Call(service, "PrepareSkipFeedback");
            Check(service.IsSkipFeedback && service.FeedbackActionIndex == 1 && service.CanContinueAfterFeedback,
                "Skipped B asks its reason before deferred A");
            Check(Call(service, "RecordSkipFeedback", "invalid") == null && service.CurrentResult.actionFeedbacks.Length == 0,
                "Reject unknown skip reason");
            Check(!service.SubmitFeedback("wrong", "wrong") && service.IsSkipFeedback, "Regular answers cannot replace skip reason");
            Check((string)Call(service, "RecordSkipFeedback", "不想做") == "DeadBugPractice" && !service.HasPendingFeedback,
                "Skip reason continues directly to C");
            FinishGame(service); Complete(service, out _);
            Check(service.FeedbackActionIndex == 0, "Terminal queue starts with A");
            service.SubmitFeedback("疼痛 1", "强度 2");
            Check(service.FeedbackActionIndex == 2, "Skipped B is excluded from regular queue");
            result = service.CurrentResult;
            service.SubmitFeedback("疼痛 3", "强度 4");
            Check(result.actionFeedbacks.Select(a => a.actionIndex).SequenceEqual(new[] {0, 1, 2}) &&
                result.actionFeedbacks[1].feeling == "跳过原因：不想做" && result.actionFeedbacks[1].difficulty == "",
                "Doctor order A/B/C and exact skip reason preserved");
            Check(!result.feedbackPending && result.deferActionFeedback && service.CurrentPlan == null, "Ordered feedback queue ready for upload");
            Begin(service);
            foreach (string reason in new[] {"不舒服", "不想做", "其他"}) {
                Call(service, "PrepareSkipFeedback"); Check(service.IsSkipFeedback, "Every skipped action asks reason");
                Call(service, "RecordSkipFeedback", reason);
            }
            Check(service.CurrentPlan == null && !File.Exists(path), "All-skipped prescription has no regular questionnaire");
            Begin(service); Call(service, "PrepareSkipFeedback"); Call(service, "Awake");
            Check(service.IsSkipFeedback && !service.CanContinueAfterFeedback && service.CurrentResult.endReason == "PROCESS_RESTART",
                "Restart restores pending skip reason without resuming lost runtime");
            SpineFlowTrainingSession.EndUnifiedTraining();
            Call(service, "RecordSkipFeedback", "其他");
            Check(service.CurrentPlan == null, "Restart cannot create unstarted B/C questionnaires");
            Begin(service); FinishGame(service); Complete(service, out _); Call(service, "PrepareSkipFeedback"); service.DeferFeedback();
            Check(service.IsSkipFeedback && !service.CanContinueAfterFeedback, "Leaving skip survey preserves reason and ends runtime");
            Call(service, "RecordSkipFeedback", "不舒服");
            Check(service.FeedbackActionIndex == 0 && service.HasPendingFeedback, "After deferred reason only completed A remains");
            service.SubmitFeedback("疼痛 1", "强度 2");
            Begin(service); Call(service, "PrepareExit", true);
            Check(service.CurrentPlan == null, "Exit before completion has no regular questionnaire");
            Begin(service);
            service.CurrentResult.endReason = "USER_EXIT";
            service.CurrentResult.feedbackPending = true; // Legacy incomplete-action questionnaire.
            Call(service, "Persist"); Call(service, "Awake");
            Check(!service.HasPendingFeedback, "Upgrade removes legacy incomplete-action questionnaire");
            var state = new AppState();
            var user = new UserSession { accountId = "survey-test", trainingHistory = new[] { service.CurrentResult } };
            state.SetSession(user); Set(app, "State", state); Set(app, "Users", new JsonUserRepository());
            // Restore from native history after logout removed the active session file.
            Begin(service); Call(service, "PrepareSkipFeedback");
            user.trainingHistory = new[] { service.CurrentResult };
            Set(service, "CurrentPlan", null); Set(service, "CurrentResult", null);
            SpineFlowTrainingSession.EndUnifiedTraining();
            service.RestoreForCurrentUser();
            Check(service.IsSkipFeedback && !service.CanContinueAfterFeedback && service.CurrentResult.endReason == "PROCESS_RESTART",
                "History-restored reason cannot advance a missing runtime");
            Call(service, "RecordSkipFeedback", "其他");
            Set(app, "State", null); Set(app, "Users", null);
            Begin(service); FinishGame(service); Complete(service, out _); Call(service, "PrepareExit", false);
            Check(service.CurrentPlan == null && !service.HasPendingFeedback, "Discard clears questionnaire queue");
            VerifyScreen(host.transform);
            Debug.Log("[PostActionFeedbackVerification] PASS: " + checks + " checks");
        }
        finally
        {
            typeof(AppBootstrap).GetField("<Instance>k__BackingField", Private).SetValue(null, null);
            typeof(SpineFlowTrainingSession).GetField("instance", Private).SetValue(null, null);
            UnityEngine.Object.DestroyImmediate(host);
            if (original != null) File.WriteAllBytes(path, original);
            else if (File.Exists(path)) File.Delete(path);
            if (originalUser != null) File.WriteAllBytes(userPath, originalUser);
            else if (File.Exists(userPath)) File.Delete(userPath);
        }
    }
    private static void Begin(TrainingSessionService service)
    {
        service.ClearCurrentPlan();
        var plan = new TrainingPlan { sessionId = Guid.NewGuid().ToString("N"), accountId = "survey-test", patientId = "survey-test",
            startedAt = DateTimeOffset.UtcNow.ToString("O"), prescriptionOrderId = 12, prescriptionContractVersion = 2,
            feedbackGroupedByPrescriptionItem = true, actions = Enumerable.Range(0, 3).SelectMany(index => new[] {true, false}.Select(coach =>
                new TrainingAction { actionId = "dead_bug", actionName = "动作 " + (char)('A' + index),
                    prescriptionPosition = index, prescriptionItemId = 101 + index, arTaskType = coach ? "coach_training" : "game_training",
                    sceneName = coach ? "DeadBugPractice" : TrainingActionCatalog.Find("dead_bug").Game,
                    sets = 1, reps = 3, level = "standard" })).ToArray() };
        Set(service, "CurrentPlan", plan);
        Check(SpineFlowTrainingSession.BeginUnifiedTraining(plan), "Start multi-item session");
        service.SaveCheckpoint(SpineFlowTrainingSession.CaptureUnifiedResult());
    }
    private static void FinishGame(TrainingSessionService service)
    {
        service.SkipRemainingPrescriptionCoaches(); SpineFlowTrainingSession.MarkPrescriptionGameCompleted(3);
        Check(SpineFlowTrainingSession.CurrentPrescriptionGameCompleted, "Game completion does not require score availability");
    }
    public static bool Complete(TrainingSessionService service, out string next)
    {
        object[] args = {null};
        bool result = (bool)typeof(TrainingSessionService).GetMethod("CompletePrescriptionItem", Private).Invoke(service, args);
        next = (string)args[0]; return result;
    }
    private static void VerifyScreen(Transform parent)
    {
        var type = typeof(TrainingSessionService).Assembly.GetType("SpineRecovery.App.PostActionScreen");
        object screen = Activator.CreateInstance(type, true); int regular = 0; string reason = null;
        GameObject panel = (GameObject)type.GetMethod("Build").Invoke(screen, new object[] {parent, (UnityEngine.Events.UnityAction)(() => {}),
            (Action<int,int>)((_, __) => regular++), (Action<string>)(value => reason = value)});
        type.GetMethod("Show").Invoke(screen, new object[] {2, 3, "B", false, true, true, false});
        type.GetMethod("HandleNext", Private).Invoke(screen, null);
        Check(reason == null && regular == 0, "Skip screen requires selection");
        var buttons = (Button[])type.GetField("skipButtons", Private).GetValue(screen);
        Check(buttons.Select(b => b.GetComponentInChildren<Text>().text).SequenceEqual(new[] {"不舒服", "不想做", "其他"}), "Exactly three requested skip choices");
        buttons[2].onClick.Invoke(); type.GetMethod("HandleNext", Private).Invoke(screen, null);
        Check(reason == "其他" && regular == 0, "Skip screen submits only reason");
        type.GetMethod("Show").Invoke(screen, new object[] {1, 3, "A", true, false, false, true});
        Check(!((GameObject)type.GetField("skipQuestions", Private).GetValue(screen)).activeSelf &&
            ((GameObject)type.GetField("regularQuestions", Private).GetValue(screen)).activeSelf, "Regular screen hides skip choices");
        UnityEngine.Object.DestroyImmediate(panel);
    }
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
