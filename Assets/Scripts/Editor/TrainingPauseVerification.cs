using System;
using System.IO;
using System.Linq;
using System.Reflection;
using SpineRecovery.App;
using UnityEngine;
using UnityEngine.UI;

// Isolated batch verification; restores any existing checkpoint and test account.
public static class TrainingPauseVerification
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private static int checks;
    [Serializable] private class Result { public bool completed; public string endReason; public Step[] actionResults; }
    [Serializable] private class Step {
        public long prescriptionItemId; public string trainingMode;
        public bool prescriptionModeSkipped, prescriptionModeCompleted, scoreAvailable;
        public int durationSeconds;
    }

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Use batch mode.");
        string sessionPath = JsonFileStore.PathFor("unified-training-session.json");
        string userPath = JsonFileStore.PathFor("spine-user-pause-verification.json");
        byte[] sessionBackup = Read(sessionPath), userBackup = Read(userPath);
        var host = new GameObject("Pause verification"); host.SetActive(false);
        float originalTime = Time.timeScale; bool originalAudio = AudioListener.pause;
        try
        {
            var service = host.AddComponent<TrainingSessionService>();
            var app = host.AddComponent<AppBootstrap>();
            var state = new AppState();
            var repository = new JsonUserRepository();
            var user = new UserSession { accountId = "pause-verification", trainingHistory = new[] {
                new TrainingHistoryRecord { sessionId = "previous-session" } } };
            state.SetSession(user);
            Set(app, "State", state); Set(app, "Users", repository); Set(app, "Training", service);
            typeof(AppBootstrap).GetField("<Instance>k__BackingField", Private).SetValue(null, app);
            var live = host.AddComponent<SpineFlowTrainingSession>();
            typeof(SpineFlowTrainingSession).GetField("instance", Private).SetValue(null, live);

            var blocked = Plan();
            Set(service, "CurrentPlan", blocked);
            Check(SpineFlowTrainingSession.BeginUnifiedTraining(blocked), "Begin coach gate test");
            SpineFlowTrainingSession.SkipCurrentPrescriptionStep();
            Check(service.AdvancePrescriptionCoach() == null, "Skipping a coach cannot open its game");
            Call(service, "AdvanceStep");
            Check(!service.AllowsPrescriptionGame(blocked.actions[1].sceneName), "Skipped coach cannot unlock a game during whole-action skip");
            SpineFlowTrainingSession.EndUnifiedTraining();

            foreach (int start in new[] { 0, 1, 3 })
            {
                var plan = Plan();
                Set(service, "CurrentPlan", plan); Set(service, "CurrentResult", null);
                typeof(TrainingSessionService).GetField("actionOffset", Private).SetValue(service, 0);
                Check(SpineFlowTrainingSession.BeginUnifiedTraining(plan), "Begin grouped bilateral prescription");
                for (int i = 0; i < start; i++)
                {
                    if (i == 0)
                    {
                        SpineFlowTrainingSession.CompleteCoachTraining(null, 0, 0, 2);
                        Check(service.AdvancePrescriptionCoach() == plan.actions[1].sceneName, "Finished coach unlocks the game");
                        continue;
                    }
                    if(start==3&&i==1)
                    {
                        var completed=new FinalTrainingScore();
                        completed.Reset(FinalTrainingScore.Mode.TimedHold,new[]{new FinalTrainingScore.Plan(20,20,0,0)});
                        completed.ObserveCoverage(0,20,true);completed.ObserveHold(0,20,true,true);
                        SpineFlowTrainingSession.BeginFinalGameTraining(completed,"sidebridge_hold30","standard",false);completed.Finish();
                        SpineFlowTrainingSession.MarkPrescriptionGameCompleted(2);
                    }
                    else SpineFlowTrainingSession.MarkPrescriptionGameCompleted(2);
                    Call(service, "AdvanceStep");
                }
                if(start==1)
                {
                    var measured=new FinalTrainingScore();
                    measured.Reset(FinalTrainingScore.Mode.TimedHold,new[]{new FinalTrainingScore.Plan(20,20,0,0)});
                    measured.ObserveCoverage(0,20,true);measured.ObserveHold(0,10,true,true);
                    SpineFlowTrainingSession.BeginFinalGameTraining(measured,"sidebridge_hold30","standard",false);
                    SpineFlowTrainingSession.CapturePartialGameTraining();
                }
                Call(service, "PrepareSkipFeedback");
                Check(service.IsSkipFeedback && service.FeedbackActionIndex == 0, "Bilateral item immediately asks one skip reason");
                var skipped = JsonUtility.FromJson<Result>(SpineFlowTrainingSession.CaptureUnifiedResult());
                var remaining = skipped.actionResults.Skip(start == 0 ? 0 : 1).ToArray();
                Check(skipped.actionResults.Length == 6 && remaining.All(row => row.prescriptionModeSkipped), "All remaining sides and sets explicitly marked skipped");
                Check(!skipped.completed && remaining.All(row => !row.prescriptionModeCompleted), "Skipped doses never counted as completed");
                if (start > 0) Check(skipped.actionResults[0].prescriptionModeCompleted, "Already completed coach remains recorded");
                Check(skipped.actionResults.Where(row=>row.trainingMode=="game").All(row=>!row.scoreAvailable), "Skipped game retained a partial score");
                if(start==1)Check(skipped.actionResults.Where(row=>row.trainingMode=="game").Sum(row=>row.durationSeconds)>=20,"Skip decreased already observed duration");
                Directory.CreateDirectory("output/game-ratio");
                File.WriteAllText("output/game-ratio/skip-"+start+"-legacy.json",SpineFlowTrainingSession.CaptureUnifiedResult());
                Check((string)Call(service, "RecordSkipFeedback", "其他") == "DeadBugPractice" && !service.HasPendingFeedback,
                    "Skip answer advances past all sides and sets");
                Call(service, "PrepareSkipFeedback");
                Check(service.CurrentResult.endReason == "SKIPPED_ACTIONS" && service.IsSkipFeedback, "Last skipped action still asks reason");
                Call(service, "RecordSkipFeedback", "不想做");
                Check(service.CurrentPlan == null && !File.Exists(sessionPath), "All-skipped answers close active checkpoint");
                Check(repository.Load(user.accountId).trainingHistory.Any(row => row.sessionId == plan.sessionId && !row.completed), "All-skipped progress survives disk reload");
            }

            var partial = Plan();
            Set(service, "CurrentPlan", partial);
            Check(SpineFlowTrainingSession.BeginUnifiedTraining(partial), "Begin partial game session");
            service.SkipRemainingPrescriptionCoaches();
            var score = new FinalTrainingScore();
            score.Reset(FinalTrainingScore.Mode.Repetition, new[] { new FinalTrainingScore.Plan(10, 2, 3, 3) });
            score.ObserveCoverage(0, 3, true);
            SpineFlowTrainingSession.BeginFinalGameTraining(score, "side_bridge", "standard", false);
            SpineFlowTrainingSession.CapturePartialGameTraining();
            SpineFlowTrainingSession.ReleaseFinalGameTraining(score);
            Call(service, "PrepareExit", true);
            var saved = repository.Load(user.accountId).trainingHistory.Single(row => row.sessionId == partial.sessionId);
            var result = JsonUtility.FromJson<Result>(saved.resultJson);
            Check(saved.endReason == "USER_EXIT" && result.endReason == "USER_EXIT" && !result.completed, "Save exit preserves interrupted status in both history and upload JSON");
            Check(result.actionResults.Last().durationSeconds == 3 && !result.actionResults.Last().scoreAvailable, "Unfinished game retains measured duration without fabricating a final score");
            Check(!service.HasPendingFeedback && service.CurrentPlan == null && SpineFlowTrainingSession.CaptureUnifiedResult() == null, "Incomplete first item creates no questionnaire and stops runtime");
            Call(service, "Awake");
            Check(service.CurrentPlan == null && saved.endReason == "USER_EXIT", "Saved result survives without a pending questionnaire");
            Set(service, "CurrentPlan", partial); Set(service, "CurrentResult", saved);
            Call(service, "PrepareExit", false);
            Check(repository.Load(user.accountId).trainingHistory.All(row => row.sessionId != partial.sessionId), "Discard removes the current checkpoint from durable history");
            Check(user.trainingHistory.Any(row => row.sessionId == "previous-session"), "Discard preserves older training records");
            Check(service.CurrentPlan == null && !service.HasPendingFeedback && !File.Exists(sessionPath), "Discard clears pending questionnaires and active session");

            Set(service, "CurrentPlan", Plan());
            var owner = host.AddComponent<DeadBugStartMenuController>();
            var controls = host.AddComponent<MobileCoachControls>();
            controls.SetPaused(true);
            TrainingPauseMenu.ShowCoach(owner, TMPro.TMP_Settings.defaultFontAsset);
            var menu = host.GetComponent<TrainingPauseMenu>();
            Check(Buttons(menu).Any(button => button.name == "SwitchCoach"), "Prescription pause exposes coach appearance selection");
            Check(Buttons(menu).Where(button => button.name.Contains("跳过")).Single().name == "跳过动作",
                "Coach pause only offers a whole-action skip");
            Buttons(menu).Single(button => button.name == "跳过动作").onClick.Invoke();
            Check(Buttons(menu).Any(button => button.name == "确认跳过动作"), "Skipping the action requires confirmation");
            Buttons(menu).Single(button => button.name == "取消").onClick.Invoke();
            Check(MobileCoachControls.IsPaused && Time.timeScale == 0, "Cancelling skip keeps training paused");
            Buttons(menu).Single(button => button.name == "结束训练").onClick.Invoke();
            Check(Buttons(menu).Any(button => button.name == "保存进度退出") && Buttons(menu).Any(button => button.name == "不保存进度退出"), "End dialog provides both save policies");
            Buttons(menu).Single(button => button.name == "取消").onClick.Invoke();
            Check(MobileCoachControls.IsPaused && Time.timeScale == 0, "Cancelling end keeps training paused");
            Buttons(menu).Single(button => button.name == "继续训练").onClick.Invoke();
            Check(!MobileCoachControls.IsPaused && Time.timeScale == originalTime && AudioListener.pause == originalAudio, "Resume restores coach clock and audio");
            VerifyActionCalibrationMenu(host, owner, controls, menu);
            Debug.Log("[TrainingPauseVerification] PASS: " + checks + " checks");
        }
        finally
        {
            typeof(AppBootstrap).GetField("<Instance>k__BackingField", Private).SetValue(null, null);
            typeof(SpineFlowTrainingSession).GetField("instance", Private).SetValue(null, null);
            UnityEngine.Object.DestroyImmediate(host);
            Time.timeScale = originalTime; AudioListener.pause = originalAudio;
            Restore(sessionPath, sessionBackup); Restore(userPath, userBackup);
        }
        PostActionFeedbackVerification.Run();
    }

    private static void VerifyActionCalibrationMenu(GameObject host, DeadBugStartMenuController owner,
        MobileCoachControls controls, TrainingPauseMenu menu)
    {
        // In the isolated edit-mode scene there is no active action or model receiver.
        try
        {
            controls.SetPaused(true);
            TrainingPauseMenu.ShowCoach(owner, TMPro.TMP_Settings.defaultFontAsset);
            Call(menu, "Recalibrate");
            Check(MobileCoachControls.IsPaused && Time.timeScale == 0 && AudioListener.pause,
                "Coach remains paused when the action receiver is unavailable");
            Buttons(menu).Single(b => b.name == "返回暂停菜单").onClick.Invoke();
            Buttons(menu).Single(b => b.name == "继续训练").onClick.Invoke();
            Check(!MobileCoachControls.IsPaused, "Coach can resume after returning from unavailable calibration");

            var game = host.AddComponent<GameWorkoutScene>();
            game.taiko = host.AddComponent<HipThrustTaikoController>();
            typeof(HipThrustTaikoController).GetField("paused", Private).SetValue(game.taiko, true);
            typeof(TrainingPauseMenu).GetField("game", Private).SetValue(menu, game);
            Call(menu, "Update");
            Call(menu, "Recalibrate");
            Check(game.taiko.IsPaused && Time.timeScale == 0 && AudioListener.pause,
                "Game remains paused when the action receiver is unavailable");
            Buttons(menu).Single(b => b.name == "返回暂停菜单").onClick.Invoke();
            Check(Buttons(menu).Any(b => b.name == "继续训练"), "Calibration failure leaves game controls available");
            VerifyImuInterruption(game, menu);
        }
        finally
        {
            Call(menu, "Close");
        }
    }

    private static void VerifyImuInterruption(GameWorkoutScene game, TrainingPauseMenu menu)
    {
        var state = new EmbeddedSlimeVrBridge.RuntimeState {
            serverReady = true,
            trackers = new[] { "left_hand", "right_hand", "left_lower_leg", "right_lower_leg", "waist", "left_hand" }
                .Select(role => new SlimeVrHapticTrackerSnapshot { bodyPosition = "body:" + role, connected = true }).ToArray()
        };
        var provider = typeof(TrainingPauseMenu).GetProperty("EditorImuState", Private);
        provider.SetValue(null, new Func<EmbeddedSlimeVrBridge.RuntimeState>(() => state));
        try
        {
            typeof(GameWorkoutScene).GetField("usesFiveImu", Private).SetValue(game, true);
            state.trackers[4].connected = false;
            Check((bool)Call(menu, "CheckImus"), "Ignore missing IMUs outside active play");
            Call(menu, "Close");
            typeof(HipThrustTaikoController).GetField("paused", Private).SetValue(game.taiko, false);
            Set(game, "IsPlaying", true);
            Call(menu, "Update");
            Check(Time.timeScale == 0 && AudioListener.pause && !Buttons(menu).Any(b => b.name == "继续训练"),
                "Missing IMU automatically pauses even during a countdown without a running game clock");
            Button Reconnect() => Buttons(menu).Single(b => b.name == "重新校准");
            Check(!Reconnect().interactable, "Duplicate wrist cannot replace a disconnected waist");
            state.trackers[4].connected = true;
            Call(menu, "CheckImus");
            Check(Reconnect().interactable && Time.timeScale == 0 && AudioListener.pause,
                "All roles online enables recalibration without automatic resume");
            Call(menu, "Resume");
            Check(Time.timeScale == 0 && AudioListener.pause, "Resume cannot bypass required calibration after reconnect");
            state.serverReady = false;
            Reconnect().onClick.Invoke();
            Check(!Reconnect().interactable, "Recheck connection at click even before next poll");
            Buttons(menu).Single(b => b.name == "结束训练").onClick.Invoke();
            state.serverReady = true;
            Call(menu, "CheckImus");
            Buttons(menu).Single(b => b.name == "取消").onClick.Invoke();
            Check(Reconnect().interactable && !Buttons(menu).Any(b => b.name == "继续训练"),
                "Cancel exit returns to updated IMU status and still requires calibration");
            Check(Resources.Load<AudioClip>("CoachLessons/Coach_calibration_guide_resume") != null,
                "Resume calibration has a dedicated audio clip");
        }
        finally { provider.SetValue(null, null); }
    }

    private static Button[] Buttons(TrainingPauseMenu menu) => ((RectTransform)typeof(TrainingPauseMenu)
        .GetField("card", Private).GetValue(menu)).GetComponentsInChildren<Button>();
    private static TrainingPlan Plan() => new TrainingPlan {
        sessionId = Guid.NewGuid().ToString("N"), accountId = "pause-verification", patientId = "pause-verification",
        prescriptionOrderId = 19, prescriptionContractVersion = 2, feedbackGroupedByPrescriptionItem = true,
        actions = new[] { Action("side_bridge", true, 0), Action("side_bridge", false, 0), Action("side_bridge", false, 0),
            Action("side_bridge_right", true, 0), Action("side_bridge_right", false, 0), Action("side_bridge_right", false, 0),
            Action("deadbug", true, 1), Action("deadbug", false, 1) }
    };
    private static TrainingAction Action(string key, bool coach, int index) {
        var entry = TrainingActionCatalog.Find(key);
        return new TrainingAction { actionId = key, actionName = key, arTaskType = coach ? "coach_training" : "game_training",
            sceneName = coach ? entry.Coach : entry.Game, sets = 1, reps = 2, level = "standard",
            prescriptionItemId = 101 + index, prescriptionPosition = index };
    }
    private static void Set(object target, string property, object value) => target.GetType().GetField("<" + property + ">k__BackingField", Private).SetValue(target, value);
    private static object Call(object target, string method, params object[] args) => target.GetType().GetMethod(method, Private).Invoke(target, args);
    private static byte[] Read(string path) => File.Exists(path) ? File.ReadAllBytes(path) : null;
    private static void Restore(string path, byte[] bytes) { if (bytes != null) File.WriteAllBytes(path, bytes); else if (File.Exists(path)) File.Delete(path); }
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); checks++; Debug.Log("[TrainingPauseVerification] " + message); }
}
