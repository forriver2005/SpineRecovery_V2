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
        CalibrationStatusVerification.Run();
        Run();
        string path = JsonFileStore.PathFor("unified-training-session.json");
        SessionState.SetString(PlayKey + ".backup", File.Exists(path) ? Convert.ToBase64String(File.ReadAllBytes(path)) : "-");
        SessionState.SetString(PlayKey + ".account", "supine-qa-" + Guid.NewGuid().ToString("N"));
        SessionState.SetBool(PlayKey, true);
        SessionState.SetFloat(PlayKey + ".started", (float)EditorApplication.timeSinceStartup);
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
            if (EditorApplication.timeSinceStartup - SessionState.GetFloat(PlayKey + ".started", 0) >= 180)
                throw new InvalidOperationException("Supine transition verification timed out");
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
        var user = new UserSession { accountId = account, lifecycle = UserLifecycle.ReturningUser, preTrainingCheckPassed = true };
        Call(shell, "HandleAuthenticated", user);
        Button ButtonNamed(string name) => shell.GetComponentsInChildren<Button>().Single(b => b.name == name);
        Check(app.State.Route == AppRoute.Home && !shell.GetComponentsInChildren<Text>().Any(t => t.text.Contains("校准")),
            "Returning user sees home with no separate calibration");
        ButtonNamed("EnterTraining").onClick.Invoke();
        Check(app.State.Route == AppRoute.PreTraining, "An old pass never skips the questionnaire");
        ButtonNamed("下一步").onClick.Invoke();
        Check(app.State.Route == AppRoute.PreTraining, "Symptom choice required");
        ButtonNamed("明显加重").onClick.Invoke();
        ButtonNamed("下一步").onClick.Invoke();
        Check(app.State.Route == AppRoute.PreTrainingBlocked, "Worsening symptoms stop before devices");
        app.Router.Navigate(AppRoute.Home);

        string nativeId = null;
        int launches = 0, starts = 0;
        bool glasses = false;
        var state = new EmbeddedSlimeVrBridge.RuntimeState { serverReady = true,
            trackers = new[] {"left_hand","right_hand","left_lower_leg","right_lower_leg","waist"}
                .Select(r => new SlimeVrHapticTrackerSnapshot {bodyPosition = "body:" + r, connected = true}).ToArray() };
        typeof(AppShellUi).GetField("EditorDeviceState", Private).SetValue(shell, (Func<EmbeddedSlimeVrBridge.RuntimeState>)(() => state));
        typeof(AppShellUi).GetField("EditorDisplayOnline", Private).SetValue(shell, (Func<bool>)(() => glasses));
        typeof(EmbeddedSlimeVrBridge).GetField("EditorSupineLaunch", Private).SetValue(null, (Action<string>)(id => { nativeId = id; launches++; }));
        typeof(EmbeddedSlimeVrBridge).GetField("EditorSupineValid", Private).SetValue(null, (Func<bool>)(() => true));
        Action<NativeReply> deliver = null;
        typeof(AppShellUi).GetField("EditorPlanRequest", Private).SetValue(shell, (Action<Action<NativeReply>>)(cb => deliver = cb));
        service.TrainingStarted += _ => starts++;
        void PassCheck()
        {
            ButtonNamed("EnterTraining").onClick.Invoke();
            ButtonNamed("好转 / 不变").onClick.Invoke();
            ButtonNamed("下一步").onClick.Invoke();
            Check(app.State.Route == AppRoute.TrainingPreparation, "Questionnaire opens device check");
        }
        PassCheck();
        Button start = ButtonNamed("开始训练");
        Check(!start.interactable, "Five IMUs alone cannot start");
        glasses = true;
        Call(shell, "RefreshDevices");
        Check(start.interactable, "All six devices enable start");
        state.serverReady = false;
        start.onClick.Invoke();
        Check(nativeId == null && !start.interactable, "Tap rechecks sensor service");
        state.serverReady = true;
        Call(shell, "RefreshDevices");
        start.onClick.Invoke();
        start.onClick.Invoke();
        Check(launches == 1 && !start.interactable, "One direct supine launch even after double tap");
        string cancelledId = nativeId;
        Call(shell, "FinishCalibrationAttempt", nativeId, false);
        Check(start.interactable && deliver == null && service.CurrentPlan == null, "Cancellation stays on device check");
        start.onClick.Invoke();
        Call(shell, "FinishCalibrationAttempt", cancelledId, true);
        Check(deliver == null, "A stale success cannot start training");
        glasses = false;
        Call(shell, "FinishCalibrationAttempt", nativeId, true);
        Check(!start.interactable && deliver == null, "Glasses disconnected during calibration");
        glasses = true;
        Call(shell, "RefreshDevices");
        start.onClick.Invoke();
        Call(shell, "FinishCalibrationAttempt", nativeId, true);
        Check(deliver != null && !start.interactable, "Confirmed calibration automatically requests the prescription");
        var stale = deliver;
        ButtonNamed("Back").onClick.Invoke();
        PassCheck();
        start.onClick.Invoke();
        Call(shell, "FinishCalibrationAttempt", nativeId, true);
        stale(new NativeReply {error = "stale"});
        Check(!start.interactable && starts == 0, "Back invalidates the previous request");
        deliver(new NativeReply { error = "offline" });
        Check(start.interactable && starts == 0, "Network error allows retry");
        int attempts = launches;
        start.onClick.Invoke();
        Check(attempts == launches, "Network retry reuses this visit's valid calibration");
        var plan = new TrainingPlan { accountId = account, patientId = account, gender = "female", preTrainingEventId = user.preTrainingEventId,
            prescriptionOrderId = 12, prescriptionContractVersion = 2,
            actions = Enumerable.Range(0, 3).SelectMany(index => new[] {true, false}.Select(coach => {
                string key = index == 0 ? "bird_dog" : "dead_bug";
                var entry = TrainingActionCatalog.Find(key);
                return new TrainingAction { actionId = key, actionName = "动作 " + index,
                    prescriptionPosition = index, prescriptionItemId = 101 + index, arTaskType = coach ? "coach_training" : "game_training",
                    sceneName = coach ? entry.Coach : entry.Game, sets = 1, reps = coach ? 4 : 3, holdSeconds = 0, level = "standard" };
            })).ToArray() };
        var response = new NativeReply {ok = true, dataJson = JsonUtility.ToJson(plan)};
        deliver(response);
        deliver(response);
        Check(starts == 1 && service.CurrentPrescriptionItemNumber == 1, "Exactly one session starts at item one");
        yield return null;
        while (SceneManager.GetActiveScene().name != "BirdDogPractice") yield return null;
        Check(service.CurrentPlan.preTrainingEventId == user.preTrainingEventId, "First prescribed coach loaded with this questionnaire");
        for (int i = 0; i < 3; i++)
        {
            // Simulate the completed lesson, then let the actual controllers load the game.
            yield return null;
            var practice = UnityEngine.Object.FindObjectOfType<PracticeSessionController>();
            var coach = (SegmentedCoachController)Get(practice, "coachActionController");
            typeof(SegmentedCoachController).GetField("completedRepetitionCount", Private).SetValue(coach, 4);
            Call(service, "OnApplicationFocus", false);
            ((Action)Get(coach, "OnAllComplete")).Invoke();
            yield return null;
            Check(SpineFlowTrainingSession.CurrentPrescriptionCoachReady && service.AllowsPrescriptionCoach(practice.gameObject.scene.name),
                "Coach checkpoint precedes navigation and focus loss blocks automatic transition");
            Check(!UnityEngine.Object.FindObjectOfType<DeadBugStartMenuController>(true).ShowPracticeCompletionControls(),
                "No prescribed coach confirmation screen");
            Call(service, "OnApplicationFocus", true);
            string expectedGame = plan.actions[2 * i + 1].sceneName;
            while (SceneManager.GetActiveScene().name != expectedGame) yield return null;
            Check(service.AllowsPrescriptionGame(expectedGame), "Completed coach automatically opens its prescribed game");
            var sets = UnityEngine.Object.FindObjectOfType<PrescriptionGameSets>();
            yield return null;
            while (UnityEngine.Object.FindObjectOfType<SceneLoadingOverlay>() != null) yield return null;
            var pause = sets.GetComponent<TrainingPauseMenu>();
            Set(sets, "RestRemaining", 8f);
            TrainingPauseVerification.Click(TrainingPauseVerification.PauseButton(pause));
            yield return null;
            Call(sets, "UpdateBreak", 10f);
            Check(sets.RestRemaining == 8 && service.CaptureLiveProgress().state == "paused",
                "Pause preserves prescribed rest and reports paused status");
            TrainingPauseVerification.Continue(pause);
            Set(sets, "RestRemaining", 0f);
            yield return null;
            Set(sets, "CompletedSets", sets.Sets);
            SpineFlowTrainingSession.MarkPrescriptionGameCompleted(sets.Sets * sets.Reps);
            Check(sets.AutoContinueRemaining == 5 && SpineFlowTrainingSession.CurrentPrescriptionGameCompleted,
                "Completed game offers a five-second report");
            Call(service, "OnApplicationPause", true);
            Call(sets, "UpdateBreak", 10f);
            Check(sets.AutoContinueRemaining == 5, "Background time cannot dismiss the game report");
            Call(service, "OnApplicationPause", false);
            var score = new FinalTrainingScore();
            score.Reset(FinalTrainingScore.Mode.Repetition, new[] {new FinalTrainingScore.Plan(1,0,.5,.5,.1)});
            score.Finish();
            var resultPanel = TrainingResultPanel.Create(TMPro.TMP_Settings.defaultFontAsset, () => {});
            resultPanel.Show("死虫", score);
            Call(resultPanel, "LateUpdate");
            TrainingPauseVerification.Click(TrainingPauseVerification.PauseButton(pause));
            yield return null;
            Call(sets, "UpdateBreak", 10f);
            Check(sets.AutoContinueRemaining == 5 && service.CaptureLiveProgress().state == "paused",
                "Pause holds the report without advancing a completed item");
            TrainingPauseVerification.Continue(pause);
            Check(resultPanel.CalibrationButton.gameObject.activeSelf == (i < 2), "Recalibration offered only between complete prescription items");
            if (i == 1)
            {
                resultPanel.CalibrationButton.onClick.Invoke();
                string cancelled = nativeId;
                Call(sets, "UpdateBreak", 10f);
                Check(sets.AutoContinueRemaining == 5, "Manual calibration blocks the report countdown");
                service.ContinuePrescription();
                Check(service.CurrentPrescriptionItemNumber == 2 && service.CurrentResult.actionFeedbacks.Length == 0,
                    "Pending calibration cannot advance or invent a questionnaire answer");
                Call(shell, "FinishCalibrationAttempt", cancelled, false);
                Check(service.CurrentPrescriptionItemNumber == 2 && !shell.IsActionCalibrationPending &&
                    !string.IsNullOrEmpty(shell.ActionCalibrationMessage), "Cancel leaves result and current item intact");
                resultPanel.CalibrationButton.onClick.Invoke();
                Check(cancelled != nativeId, "Retry creates a fresh native attempt");
                Call(shell, "FinishCalibrationAttempt", cancelled, true);
                Check(shell.IsActionCalibrationPending, "Stale result cannot consume a new attempt");
                Call(shell, "FinishCalibrationAttempt", nativeId, true);
                Call(shell, "FinishCalibrationAttempt", nativeId, true);
            }
            // Items 1 and 3 advance without clicking the report, including the transition to feedback.
            if (i < 2)
            {
                // Repeated actions reload the same scene; wait for sceneLoaded,
                // not just the name of the scene that is still being unloaded.
                yield return null;
                while (SceneManager.GetActiveScene().name != "DeadBugPractice") yield return null;
                Check(service.CurrentPrescriptionItemNumber == i + 2 && !service.HasPendingFeedback &&
                    service.CurrentResult.actionFeedbacks.Length == 0, "Continue directly without intermediate questionnaires");
                var modelType = typeof(AppShellUi).Assembly.GetType("FiveImuVmcSession");
                var model = modelType.GetField("instance", Private).GetValue(null);
                Check((int)Get(model, "prescriptionItemNumber") == i + 2 && Get(model, "lifetime") == null,
                    "Next item requires its own model start-pose preparation");
            }
            else
            {
                while (SceneManager.GetActiveScene().name != "AppShell") yield return null;
                Check(service.HasPendingFeedback, "All training completed before opening questionnaires");
            }
        }
        var record = service.CurrentResult;
        for (int i = 0; i < 3; i++) service.SubmitFeedback("疼痛 1", "运动强度 3");
        Check(record.actionFeedbacks.Length == 3 && service.CurrentPlan == null,
            "Deferred answers saved once per prescription item after training");
        Check(service.StartTraining(plan), "Start a second prescription for interruption testing");
        yield return null;
        while (SceneManager.GetActiveScene().name != "BirdDogPractice") yield return null;
        FinishGame(service);
        service.ContinuePrescription();
        yield return null;
        while (SceneManager.GetActiveScene().name != "DeadBugPractice") yield return null;
        service.EndTraining(true);
        yield return null;
        while (SceneManager.GetActiveScene().name != "AppShell") yield return null;
        Check(app.State.Route == AppRoute.PostTrainingSurvey, "Offer completed A once on save and exit");
        Call(shell, "HandlePostActionBack");
        ButtonNamed("EnterTraining").onClick.Invoke();
        Check(app.State.Route == AppRoute.PreTraining && !service.HasPendingFeedback,
            "Start after leaving interrupted feedback opens a fresh pre-training check");
        typeof(EmbeddedSlimeVrBridge).GetField("EditorSupineLaunch", Private).SetValue(null, null);
        typeof(EmbeddedSlimeVrBridge).GetField("EditorSupineValid", Private).SetValue(null, null);
    }

    private static object Get(object target, string field) => target.GetType().GetField(field, Private).GetValue(target);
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
            Call(service, "PrepareExit", true);
            result = service.CurrentResult;
            Check(!service.HasResumableFeedback("survey-test") && !result.FinishedTraining,
                "Interrupted feedback cannot block the next training");
            service.DeferFeedback();
            Check(!result.feedbackPending && service.CurrentPlan == null && !File.Exists(path),
                "Backing out of interrupted feedback clears its checkpoint");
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
            Check(service.CurrentResult.FinishedTraining && !service.CurrentResult.completed &&
                service.HasResumableFeedback("survey-test"), "Finishing C after skipping B displays completion and preserves the upload contract");
            service.DeferFeedback(); Call(service, "Awake");
            Check(service.FeedbackActionIndex == 0, "Terminal queue starts with A");
            service.SubmitFeedback("疼痛 1", "强度 2");
            Check(service.FeedbackActionIndex == 2, "Skipped B is excluded from regular queue");
            result = service.CurrentResult;
            service.SubmitFeedback("疼痛 3", "强度 4");
            Check(result.actionFeedbacks.Select(a => a.actionIndex).SequenceEqual(new[] {0, 1, 2}) &&
                result.actionFeedbacks[1].feeling == "跳过原因：不想做" && result.actionFeedbacks[1].difficulty == "",
                "Doctor order A/B/C and exact skip reason preserved");
            Check(!result.feedbackPending && result.deferActionFeedback && service.CurrentPlan == null, "Ordered feedback queue ready for upload");
            Begin(service); FinishGame(service); Complete(service, out _);
            FinishGame(service); Complete(service, out _);
            Call(service, "PrepareSkipFeedback"); Call(service, "RecordSkipFeedback", "其他");
            Check(service.CurrentResult.FinishedTraining && service.FeedbackActionIndex == 0,
                "Skipping the final action after completing A and B still finishes training");
            Begin(service);
            foreach (string reason in new[] {"不舒服", "不想做", "其他"}) {
                Call(service, "PrepareSkipFeedback"); Check(service.IsSkipFeedback, "Every skipped action asks reason");
                Call(service, "RecordSkipFeedback", reason);
            }
            Check(service.CurrentPlan == null && !File.Exists(path), "All-skipped prescription has no regular questionnaire");
            Begin(service); Call(service, "PrepareSkipFeedback"); Call(service, "Awake");
            Check(!service.IsSkipFeedback && !service.HasPendingFeedback && service.CurrentResult.endReason == "PROCESS_RESTART",
                "Restart discards an interrupted skip prompt without resuming lost runtime");
            SpineFlowTrainingSession.EndUnifiedTraining();
            Begin(service); FinishGame(service); Complete(service, out _); Call(service, "PrepareSkipFeedback"); service.DeferFeedback();
            Check(!service.HasPendingFeedback && service.CurrentPlan == null && !File.Exists(path),
                "Leaving a mid-session skip survey closes both the skip prompt and completed A queue");
            Begin(service); Call(service, "PrepareExit", true);
            Check(service.CurrentPlan == null, "Exit before completion has no regular questionnaire");
            Begin(service); FinishGame(service); Complete(service, out _);
            service.CurrentResult.endReason = "USER_EXIT";
            service.CurrentResult.feedbackPending = true; // Legacy incomplete-action questionnaire.
            Call(service, "Persist"); Call(service, "Awake");
            Check(!service.HasPendingFeedback, "Upgrade removes legacy incomplete-action questionnaire");
            var state = new AppState();
            var user = new UserSession { accountId = "survey-test", trainingHistory = new[] { service.CurrentResult } };
            state.SetSession(user); Set(app, "State", state); Set(app, "Users", new JsonUserRepository());
            // Restore from native history after logout removed the active session file.
            Begin(service); Call(service, "PrepareSkipFeedback");
            var interrupted = service.CurrentResult;
            user.trainingHistory = new[] { interrupted };
            Set(service, "CurrentPlan", null); Set(service, "CurrentResult", null);
            SpineFlowTrainingSession.EndUnifiedTraining();
            service.RestoreForCurrentUser();
            Check(service.CurrentPlan == null && !interrupted.feedbackPending && !interrupted.skipFeedbackPending &&
                interrupted.endReason == "PROCESS_RESTART", "History-restored interruption never reopens the skip prompt");
            Begin(service); FinishGame(service); Complete(service, out _); Call(service, "PrepareExit", true);
            var saved = service.CurrentResult;
            Set(service, "CurrentPlan", null); Set(service, "CurrentResult", null);
            service.RestoreForCurrentUser();
            Check(service.CurrentPlan == null && !saved.feedbackPending && saved.endReason == "USER_EXIT" &&
                !app.Users.Load(user.accountId).trainingHistory.Single(row => row.sessionId == saved.sessionId).feedbackPending,
                "Old interrupted questionnaire is retired in saved history even with a completed action");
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
    private static void Begin(TrainingSessionService service, string account = "survey-test")
    {
        service.ClearCurrentPlan();
        var plan = new TrainingPlan { sessionId = Guid.NewGuid().ToString("N"), accountId = account, patientId = account,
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
        var display = new GameObject("Display", typeof(RectTransform)).GetComponent<RectTransform>();
        display.SetParent(parent, false);
        var safe = new GameObject("SafeArea", typeof(RectTransform)).GetComponent<RectTransform>();
        safe.SetParent(display, false);
        safe.offsetMin = safe.offsetMax = Vector2.zero;
        GameObject panel = (GameObject)type.GetMethod("Build").Invoke(screen, new object[] {display, (UnityEngine.Events.UnityAction)(() => {}),
            (Action<int,int>)((_, __) => regular++), (Action<string>)(value => reason = value)});
        type.GetMethod("Show").Invoke(screen, new object[] {2, 3, "B", false, true, true, false});
        type.GetMethod("HandleNext", Private).Invoke(screen, null);
        Check(reason == null && regular == 0, "Skip screen requires selection");
        var buttons = (Button[])type.GetField("skipButtons", Private).GetValue(screen);
        Check(buttons.Select(b => b.GetComponentInChildren<TMPro.TMP_Text>().text).SequenceEqual(new[] {"不舒服", "不想做", "其他"}), "Exactly three requested skip choices");
        var landscape = (GameObject)Get(screen, "skipQuestions");
        Check(landscape.activeSelf && !((GameObject)Get(screen, "regularQuestions")).activeSelf &&
            landscape.GetComponentInChildren<ScrollRect>(true) == null, "Landscape skip uses its own non-scrolling panel");
        var layout = landscape.GetComponent<RectTransform>();
        foreach (var size in new[] {new Vector2(1920, 1080), new Vector2(2340, 1080), new Vector2(1024, 768)})
        {
            display.sizeDelta = size;
            safe.anchorMin = new Vector2(84 / size.x, 24 / size.y);
            safe.anchorMax = new Vector2(1 - 12 / size.x, 1 - 16 / size.y);
            Call(screen, "ApplySafeArea", safe);
            Call(landscape.GetComponent("QuestionnaireDesignRoot"), "Apply");
            var background = panel.GetComponent<Image>();
            Check(background.rectTransform.rect.size == size && background.rectTransform.anchoredPosition == Vector2.zero &&
                background.color == MetaSpine.UI.MetaSpineTheme.RenderBackground, "Skip background covers cutouts " + size);
            var fitted = layout.rect.size * layout.localScale.x;
            Check(Vector3.Distance(layout.position, safe.position) < .1f && fitted.x > fitted.y &&
                fitted.x <= safe.rect.width + .1f && fitted.y <= safe.rect.height + .1f, "Landscape card fits safe area " + size);
        }
        Check(buttons.All(b => ((RectTransform)b.transform).anchoredPosition.y == ((RectTransform)buttons[0].transform).anchoredPosition.y),
            "Reasons share one row");
        buttons[0].onClick.Invoke();
        buttons[2].onClick.Invoke();
        var submit = ((TMPro.TMP_Text)Get(screen, "skipNext")).GetComponentInParent<Button>(true);
        submit.onClick.Invoke();
        Check(reason == "其他" && regular == 0, "Skip screen submits only reason");
        reason = null;
        type.GetMethod("Show").Invoke(screen, new object[] {3, 3, "C", false, false, true, true});
        submit.onClick.Invoke();
        Check(reason == null && ((TMPro.TMP_Text)Get(screen, "skipNext")).text == "保存并继续填写",
            "Last skip resets the selection and leads to deferred feedback");
        type.GetMethod("Show").Invoke(screen, new object[] {1, 3, "A", true, false, false, true});
        Check(!((GameObject)type.GetField("skipQuestions", Private).GetValue(screen)).activeSelf &&
            ((GameObject)type.GetField("regularQuestions", Private).GetValue(screen)).activeSelf, "Regular screen hides skip choices");
        UnityEngine.Object.DestroyImmediate(display.gameObject);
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
