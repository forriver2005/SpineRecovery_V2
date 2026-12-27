using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Exercises production SMPL skin transfer -> receiver freshness -> game gates.
// Only the model's accepted calibration result is synthetic; no wearable claim.
[InitializeOnLoad]
public static class FiveImuGameCalibrationVerification
{
    const string Flag = "FiveImuGameCalibrationVerification";
    const string AutoFlag = "GamePreparationAutoStartVerification";
    static bool VerifyAutoStart => SessionState.GetBool(AutoFlag, false);
    static string Report => VerifyAutoStart ? "output/game-auto-start/verification.txt" :
        "output/fiveimu-game-calibration/verification.txt";
    static GamePreparationAutoStart autoStart;
    static UnityEngine.UI.Button startButton;
    static int starts;
    static void CountStart() => starts++;
    const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static readonly Type SessionType = typeof(GameWorkoutScene).Assembly.GetType("FiveImuVmcSession");
    static readonly Type FrameType = SessionType.GetNestedType("Frame", BindingFlags.NonPublic);
    static readonly Type ActionType = SessionType.GetNestedType("ActionState", BindingFlags.NonPublic);
    static int index, stage, frameNumber, checks;
    static double began, at;
    static GameWorkoutScene game;
    static Animator patient;
    static AvatarMotionSource motion;
    static object session, frame;
    static string runtimeError;
    static FiveImuGameCalibrationVerification()
    {
        if (SessionState.GetBool(Flag, false)) Subscribe();
    }
    static void Subscribe() { EditorApplication.update -= Tick; EditorApplication.update += Tick; Application.logMessageReceived += Observe; }
    public static void Run() => StartRun(false);
    public static void RunAutoStart() => StartRun(true);
    static void StartRun(bool auto)
    {
        SessionState.SetBool(AutoFlag, auto);
        Directory.CreateDirectory(Path.GetDirectoryName(Report));
        File.WriteAllText(Report, "Synthetic accepted 5IMU calibration; real SMPL skin transfer, receiver freshness and 18 game scenes. No hardware validation.\n");
        index = stage = checks = 0;
        EditorSceneManager.OpenScene("Assets/Scenes/" + GameTestMenu.Scenes[0] + ".unity");
        SessionState.SetBool(Flag, true); Subscribe(); EditorApplication.isPlaying = true;
    }
    static void Observe(string message, string stack, LogType type)
    { if (type == LogType.Exception && runtimeError == null) runtimeError = message + "\n" + stack; }
    static object Get(object owner, string name) => owner.GetType().GetField(name, Fields).GetValue(owner);
    static void Set(object owner, string name, object value) => owner.GetType().GetField(name, Fields).SetValue(owner, value);
    static object Call(object owner, string name, params object[] args) => owner.GetType().GetMethod(name, Fields).Invoke(owner, args);
    static void Check(bool value, string message) { checks++; if (!value) throw new Exception(message); }
    static void Log(string value) { File.AppendAllText(Report, value + "\n"); Debug.Log(value); }
    static void Admit(float rootAngle = 0)
    {
        Call(session, "StopReceiving", false);
        string action = (string)SessionType.GetMethod("ActionForScene", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[] { SceneManager.GetActiveScene().name });
        var state = Activator.CreateInstance(ActionType); Set(state, "action", action);
        Set(state, "startPose", "synthetic-accepted"); Set(state, "calibrationSessionId", index + 1);
        frame = Activator.CreateInstance(FrameType);
        SetExpertFrameIdentity(frame, action);
        var joints = new float[96]; for (int i = 0; i < 24; i++) joints[i * 4 + 3] = 1;
        var rotation = Quaternion.Euler(rootAngle, 0, 0);
        joints[0] = rotation.x; joints[1] = rotation.y; joints[2] = rotation.z; joints[3] = rotation.w;
        Set(frame, "joints", joints); Set(frame, "rootTranslation", new float[3]); Set(frame, "actionState", state);
        Set(session, "action", action); Set(session, "startPose", "synthetic-accepted");
        Set(session, "calibrationSessionId", index + 1); Set(session, "newestFrame", -1);
        Set(session, "lifetime", new CancellationTokenSource());
        Call(session, "BeginPoseApplication"); frameNumber = 0;
    }
    internal static void SetExpertFrameIdentity(object sample, string action)
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        Set(sample, "model", SessionType.GetField("ExpertModel", flags).GetRawConstantValue());
        Set(sample, "protocolId", SessionType.GetMethod("ProtocolFor", flags).Invoke(null, new object[] {action}));
    }
    static void SetBridgeAngle(float angle)
    {
        var joints = (float[])Get(frame, "joints");
        var q = Quaternion.Euler(angle, 0, 0);
        joints[0] = q.x; joints[1] = q.y; joints[2] = q.z; joints[3] = q.w;
    }
    static void Feed()
    {
        Set(frame, "frame", ++frameNumber); Call(session, "Accept", frame);
    }
    // Share the model boundary fixture with the full workout-flow regression.
    internal static bool PrepareAcceptedModelFixture()
    {
        session = SessionType.GetField("instance", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        if (session == null || !(bool)Call(session, "TryBindReceiver")) return false;
        Admit();
        return true;
    }
    internal static void FeedAcceptedModelFixture() => Feed();
    static void Tick()
    {
        if (!EditorApplication.isPlaying || EditorApplication.isCompiling) return;
        try
        {
            Check(runtimeError == null, "Runtime exception: " + runtimeError);
            if (game != null && TrainingPauseVerification.CloseLesson(game)) return;
            if (began == 0) began = EditorApplication.timeSinceStartup;
            Check(EditorApplication.timeSinceStartup - began < 360, "Timeout stage=" + stage + " scene=" + index);
            if (stage == 10)
            {
                if (SceneManager.GetActiveScene().name != "HipThrustPractice") return;
                session = SessionType.GetField("instance", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
                if (Get(session, "receiver") == null) return;
                Admit(25f); at = EditorApplication.timeSinceStartup; stage = 11; return;
            }
            if (stage == 11)
            {
                Feed();
                if (EditorApplication.timeSinceStartup - at < 1) return;
                Check((bool)SessionType.GetProperty("HasAppliedPose", Fields).GetValue(session), "Coach did not apply accepted pose");
                var coachSource = (AvatarMotionSource)Get(session, "motionSource");
                Check(coachSource != null && coachSource.GetAvailable() > 0 && coachSource.HasFreshFrame,
                    "Coach did not forward the accepted model pose to scoring");
                SceneManager.LoadScene("BridgeWave_StandardFollow"); at = EditorApplication.timeSinceStartup; stage = 12; return;
            }
            if (stage == 12)
            {
                Feed();
                game = UnityEngine.Object.FindObjectOfType<GameWorkoutScene>();
                if (game == null || game.gameObject.scene.name != "BridgeWave_StandardFollow") return;
                if (EditorApplication.timeSinceStartup - at < 2.5) return;
                Check(game.CanStartTraining, "Coach-to-game handoff required another calibration");
                Check(game.GetComponent<CoachCalibrationPanel>() == null, "Coach-to-game handoff started redundant preparation");
                Check(game.bridgeWave.input.Valid && game.bridgeWave.input.Height < .01f, "Handoff lost low pose");
                Log("PASS coach-to-game handoff: accepted pose without another reference frame");
                SetBridgeAngle(145f);
                stage = 14; at = EditorApplication.timeSinceStartup; return;
            }
            if (stage == 14)
            {
                Feed();
                var input = game.bridgeWave.input;
                if (EditorApplication.timeSinceStartup - at < .5) return;
                game.bridgeWave.RefreshHud();
                Check(input.Height > .2f && game.CanStartTraining && game.bridgeWave.startButton.interactable,
                    "Elevated hips blocked BridgeWave start");
                game.bridgeWave.startButton.onClick.Invoke();
                Check(game.bridgeWave.State == BridgeWave.BridgeWaveFollowController.RunState.Countdown,
                    "Elevated hips prevented countdown");
                stage = 13; at = EditorApplication.timeSinceStartup; return;
            }
            if (stage == 13)
            {
                Feed();
                Check(game.bridgeWave.input.Height > .2f, "Elevated hip fixture lost its reference");
                Check(EditorApplication.timeSinceStartup - at < 15, "Elevated hips stalled countdown");
                if (game.bridgeWave.State != BridgeWave.BridgeWaveFollowController.RunState.Playing) return;
                Log("PASS BridgeWave start and countdown above 20% height");
                SetBridgeAngle(25f);
                stage = 15; at = EditorApplication.timeSinceStartup; return;
            }
            if (stage == 15)
            {
                Feed();
                if (EditorApplication.timeSinceStartup - at < .5) return;
                Check(game.bridgeWave.input.Valid && game.bridgeWave.input.Height < .01f, "BridgeWave did not return low");
                Log("PASS BridgeWave live low/high/low without height overrides");
                Log("PASS all 18 scenes and coach handoff; checks=" + checks); Finish(0); return;
            }
            if (stage == 22)
            {
                Feed();
                double elapsed = EditorApplication.timeSinceStartup - at;
                if (elapsed < 9.8) Check(starts == 2, "Live clock started before ten seconds");
                if (starts < 3) { Check(elapsed < 15, "Production LateUpdate did not auto-start"); return; }
                Check(starts == 3 && elapsed >= 9.8, "Live clock did not start exactly once at ten seconds");
                Log("PASS live ten-second clock through production LateUpdate and the real start button");
                game.menu.TrainingStarted -= CountStart;
                game.StopTraining(); NextScene(); return;
            }
            if (stage == 20 || stage == 21)
            {
                Feed();
                if (EditorApplication.timeSinceStartup - at < .8) return;
                Check(game.CanStartTraining, "Game not ready for auto-start test");
                if (stage == 20)
                {
                    autoStart = (GamePreparationAutoStart)typeof(GameWorkoutScene).GetProperty("PreparationAutoStart", Fields).GetValue(game);
                    Check(autoStart != null, "Visible start button has no auto-start timer");
                    startButton = autoStart.GetComponent<UnityEngine.UI.Button>();
                    autoStart.enabled = false; // Test exact deadlines without waiting 10 seconds per case.
                    Call(autoStart, "OnApplicationFocus", true);
                    starts = 0; game.menu.TrainingStarted += CountStart;
                    Call(autoStart, "Tick", 100d);
                    if (TrainingPauseVerification.CloseLesson(game)) { game.menu.TrainingStarted -= CountStart; return; }
                    Check(autoStart.IsCounting && autoStart.SecondsRemaining == 10f, "Timer did not start at ten seconds");
                    Call(autoStart, "Tick", 109.99d); Check(starts == 0, "Started before ten seconds");
                    var admission = game.menu.TrainingStartAllowed;
                    game.menu.TrainingStartAllowed = () => false;
                    Call(autoStart, "Tick", 110d); Check(starts == 0 && !autoStart.IsCounting, "Blocked admission did not cancel timer");
                    game.menu.TrainingStartAllowed = admission;
                    Call(autoStart, "Tick", 111d); Check(autoStart.SecondsRemaining == 10f, "Readiness recovery reused expired timer");
                    if (game.taikoNightAction != null)
                    {
                        game.taikoNightAction.ResultPanel.gameObject.SetActive(true);
                        Call(autoStart, "Tick", 130d);
                        Check(starts == 0 && !autoStart.IsCounting, "Result screen allowed automatic replay");
                        game.taikoNightAction.ResultPanel.Hide();
                    }
                    game.TogglePanel(); Call(autoStart, "Tick", 130d);
                    Check(starts == 0 && !autoStart.IsCounting, "Workout panel allowed auto start"); game.TogglePanel();
                    var navigation = game.GetComponent<GameTestMenu>();
                    if (navigation != null)
                    {
                        navigation.Open(); Call(autoStart, "Tick", 140d);
                        Check(starts == 0 && !autoStart.IsCounting, "Navigation panel allowed auto start"); navigation.Close();
                    }
                    Call(autoStart, "OnApplicationPause", true); Call(autoStart, "Tick", 150d);
                    Check(!autoStart.IsCounting, "Backgrounded game kept counting");
                    Call(autoStart, "OnApplicationPause", false); Call(autoStart, "Tick", 160d);
                    Check(autoStart.SecondsRemaining == 10f, "Resume did not restart ten seconds");
                    startButton.onClick.Invoke();
                    Check(starts == 1, "Manual click did not start exactly once");
                    Call(autoStart, "Tick", 180d); Check(starts == 1, "Manual start was followed by duplicate auto start");
                    game.StopTraining(); at = EditorApplication.timeSinceStartup; stage = 21; return;
                }
                Call(autoStart, "OnEnable"); // The test disabled automatic LateUpdate; reproduce showing the button again.
                Call(autoStart, "Tick", 1000d); Call(autoStart, "Tick", 1009.99d);
                Check(starts == 1, "Returned preparation started before ten seconds");
                Call(autoStart, "Tick", 1010d);
                Check(starts == 2, "Ten-second timeout did not invoke the real start flow exactly once");
                Call(autoStart, "Tick", 1020d); Check(starts == 2, "Auto-start invoked more than once");
                Log("PASS AUTO " + game.gameObject.scene.name + ": ten-second boundary, manual start, single auto start, blocked admission, dialogs, background, return");
                game.StopTraining();
                if (index == GameTestMenu.Scenes.Length - 1)
                {
                    autoStart.enabled = true; Call(autoStart, "OnApplicationFocus", true);
                    at = EditorApplication.timeSinceStartup; stage = 22; return;
                }
                game.menu.TrainingStarted -= CountStart;
                NextScene(); return;
            }
            if (stage == 0)
            {
                game = UnityEngine.Object.FindObjectOfType<GameWorkoutScene>();
                if (game == null || game.gameObject.scene.name != GameTestMenu.Scenes[index]) return;
                if (game.taikoNightAction != null && game.taikoNightAction.ResultPanel == null) return;
                patient = game.bridgeWave != null ? game.bridgeWave.input.patient : game.taikoNightAction != null ?
                    game.taikoNightAction.recorder.UserAnimator : game.scorer.UserAnimator;
                motion = UnityEngine.Object.FindObjectsOfType<AvatarMotionSource>(true).Single(m => m.Model == patient.gameObject);
                session = SessionType.GetField("instance", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
                if (!(bool)Call(session, "TryBindReceiver")) return;
                Call(session, "StopReceiving", false);
                motion.ReportFrame(1, 24);
                Check(!game.CanStartTraining, "Raw telemetry admitted a game without model calibration");
                Admit(); at = EditorApplication.timeSinceStartup; stage = 1; return;
            }
            if (stage == 1 || stage == 3 || stage == 4) Feed();
            if (stage == 1 && EditorApplication.timeSinceStartup - at > 1.5)
            {
                Check(motion.HasFreshFrame, "Direct model frame did not reach patient");
                Check(game.CanStartTraining, "Accepted 5IMU pose still blocked: " + game.ReadinessStatus);
                Check(game.menu.TrainingStartAllowed(), "Start menu rejected accepted calibration");
                if (game.scorer != null && game.taikoNightAction == null && game.bridgeWave == null)
                {
                    Check(game.scorer.IsCalibrated && !game.scorer.IsCalibrationBypassed, "Model route used preview bypass");
                    Check(Get(game.scorer, "calibrationRoutine") == null, "Legacy sampling coroutine still running");
                    game.scorer.BeginCalibration();
                    Check(game.scorer.IsCalibrated && Get(game.scorer, "calibrationRoutine") == null,
                        "Re-entry started legacy calibration");
                }
                if (game.bridgeWave != null)
                {
                    Check(game.bridgeWave.input.Height < .01f, "Initial low pose not recognized");
                    Check(!game.bridgeWave.calibrationButton.gameObject.activeSelf, "Legacy lying calibration button visible");
                }
                at = EditorApplication.timeSinceStartup; stage = 2; return;
            }
            if (stage == 2 && EditorApplication.timeSinceStartup - at > .9)
            {
                Check(!motion.HasFreshFrame, "Stale model frame remained fresh");
                Check(!game.CanStartTraining && !game.menu.TrainingStartAllowed(), "Lost model stream allowed start");
                at = EditorApplication.timeSinceStartup; stage = 3; return;
            }
            if (stage == 3 && EditorApplication.timeSinceStartup - at > .8)
            {
                Check(game.CanStartTraining, "Fresh stream did not restore start");
                if (game.bridgeWave != null)
                    Check(game.bridgeWave.input.Height < .01f, "Reconnect changed progress");
                Call(session, "StopReceiving", false);
                Check(!game.CanStartTraining, "Invalidated model calibration allowed start");
                Admit(game.bridgeWave != null ? 145f : 0f);
                at = EditorApplication.timeSinceStartup; stage = 4; return;
            }
            if (stage == 4 && EditorApplication.timeSinceStartup - at > .8)
            {
                Check(game.CanStartTraining, "New model calibration did not restore readiness");
                if (game.bridgeWave != null)
                {
                    Check(game.bridgeWave.input.Height > .99f, "Recalibration treated the first elevated pose as zero");
                    var rotations = patient.GetComponentsInChildren<Transform>().Select(t => t.localRotation).ToArray();
                    var positions = patient.GetComponentsInChildren<Transform>().Select(t => t.localPosition).ToArray();
                    game.bridgeWave.input.Read();
                    Check(patient.GetComponentsInChildren<Transform>().Select((t, i) => Quaternion.Angle(t.localRotation, rotations[i]) < .001f).All(v => v), "Height evaluation changed live rig");
                    Check(patient.GetComponentsInChildren<Transform>().Select((t, i) => Vector3.Distance(t.localPosition, positions[i]) < .00001f).All(v => v), "Height evaluation changed live bone positions");
                }
                Log("PASS " + game.gameObject.scene.name + ": model admission, no legacy gate, disconnect/reconnect, recalibration");
                if (VerifyAutoStart) { stage = 20; at = EditorApplication.timeSinceStartup; return; }
                NextScene();
            }
        }
        catch (Exception error) { Log("FAIL " + error); Finish(1); }
    }
    static void NextScene()
    {
        Call(session, "StopReceiving", false);
        if (++index == GameTestMenu.Scenes.Length)
        {
            stage = 10; SceneManager.LoadScene("HipThrustPractice"); return;
        }
        stage = 0; SceneManager.LoadScene(GameTestMenu.Scenes[index]);
    }
    static void Finish(int code)
    {
        SessionState.SetBool(Flag, false); EditorApplication.update -= Tick; Application.logMessageReceived -= Observe;
        if (Application.isBatchMode) EditorApplication.Exit(code); else EditorApplication.isPlaying = false;
    }
}
