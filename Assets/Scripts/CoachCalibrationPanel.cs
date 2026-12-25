using System;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Text.RegularExpressions;
using Frame = FiveImuVmcSession.Frame;
using System.Threading;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

// Calibrate and read the handoff's native WebSocket stream.
public sealed class CoachCalibrationPanel : MonoBehaviour
{
    private const string PackagedEndpoint = "ws://127.0.0.1:21202";
    private const string DebugEndpoint = "ws://127.0.0.1:21200";
#if !UNITY_ANDROID || UNITY_EDITOR
    private static readonly Regex PreparationIssue = new Regex(
        @"\b(?<part>lw|rw|ls|rs|waist) (?<kind>moving|pose mismatch)\b|\b(?<part>lw|rw|ls|rs):[^,，;；\r\n]*\bREJECTED\b");
#endif
    private readonly struct PreparationCorrection
    {
        public readonly string Cue;
        public readonly PoseGuidanceRegionMask SpokenRegions;
        public readonly PoseGuidanceRegionMask HighlightedRegions;

        public PreparationCorrection(string cue,
            PoseGuidanceRegionMask spokenRegions = PoseGuidanceRegionMask.None,
            PoseGuidanceRegionMask highlightedRegions = PoseGuidanceRegionMask.None)
        {
            Cue = cue;
            SpokenRegions = spokenRegions;
            HighlightedRegions = highlightedRegions;
        }
    }
    private FiveImuVmcSession poseSource;
    private TMP_Text message, phase;
    private Action<Action> setRetry;
    private bool IsSideBridge => action == "sidebridge_left" || action == "sidebridge_right";
    private static bool IsCatCoach => VoicePromptManager.GetPracticeActionKey() == "catcamel";
    private AudioSource calibrationVoice;
    private Action completed;
    private CoachFlowPresentation guide;
    private Action<bool> showUser;
    private string action, pose, preparationHint;
    private ClientWebSocket socket;
    private CancellationTokenSource lifetime;
    private Task startCommand, interruption;
    private bool running;
    private bool guidancePaused;
    private bool GuidancePaused => guidancePaused || (guide != null && MobileCoachControls.IsPaused);
    private bool autoRetryAvailable = true;
    private bool resumeGuidance;
    private bool waitingForReadyVoice;
    private bool resumingTraining;

    internal static void PrepareGame(GameWorkoutScene game, FiveImuVmcSession source, string modelAction,
        GameFiveImuControls controls, TMP_Text title, TMP_Text hint)
    {
        Prepare(game, source, modelAction, title, hint, controls.SetRetry, controls.FinishPreparation);
    }

    internal static CoachCalibrationPanel Prepare(Component owner, FiveImuVmcSession source, string modelAction,
        TMP_Text title, TMP_Text hint, Action<Action> onRetry, Action onComplete, bool whilePaused = false)
    {
        var panel = owner.gameObject.AddComponent<CoachCalibrationPanel>();
        panel.setRetry = onRetry;
        panel.phase = title;
        panel.message = hint;
        panel.completed = onComplete;
        panel.Initialize(source, modelAction);
        panel.resumingTraining = whilePaused;
        panel.calibrationVoice.ignoreListenerPause = whilePaused;
        panel.Begin();
        return panel;
    }

    internal static CoachCalibrationPanel ShowGuided(PracticeSessionController owner, FiveImuVmcSession source,
        string modelAction, CoachFlowPresentation presentation, Action<bool> showUser, Action onComplete)
    {
        var panel = owner.gameObject.AddComponent<CoachCalibrationPanel>();
        panel.guide = presentation;
        panel.showUser = showUser;
        panel.completed = onComplete;
        presentation.ShowPreparationStage(out panel.phase, out panel.message);
        panel.Initialize(source, modelAction);
        panel.Begin();
        return panel;
    }

    private void Initialize(FiveImuVmcSession source, string modelAction)
    {
        poseSource = source;
        SetAction(modelAction);
        uiRoot = new GameObject("Coach preparation voice");
        uiRoot.transform.SetParent(transform, false);
        InitializeVoice();
    }

    private void SetAction(string modelAction)
    {
        action = modelAction;
        switch (FiveImuVmcSession.BaseAction(action))
        {
            case "curl_up_flat":
                pose = "supine";
                preparationHint = "仰卧屈膝，双脚踩地，双臂平放体侧，掌心向下。";
                break;
            case "dead_bug_legs_easy":
                pose = "supine";
                preparationHint = "仰卧屈膝，双脚踩地，双臂平放体侧。";
                break;
            case "side_bridge_straight_left":
                pose = "side_rest";
                preparationHint = "左侧卧，左肘支撑，右手扶髋，髋贴垫，双腿伸直叠放。";
                break;
            case "side_bridge_straight_right":
                pose = "side_rest";
                preparationHint = "右侧卧，右肘支撑，左手扶髋，髋贴垫，双腿伸直叠放。";
                break;
            case "side_leg_lift_left":
                pose = "side_rest";
                preparationHint = "左侧卧，左肘支撑，右手扶髋，髋贴垫，双腿伸直叠放。";
                break;
            case "side_leg_lift_right":
                pose = "side_rest";
                preparationHint = "右侧卧，右肘支撑，左手扶髋，髋贴垫，双腿伸直叠放。";
                break;
            case "curl_up_overhead":
                pose = "supine";
                preparationHint = "仰卧屈膝，双脚踩地，双臂贴近耳侧伸向头顶。";
                break;
            case "spine_relax":
                pose = "supine";
                preparationHint = "仰卧屈膝，双脚踩地，手臂平放体侧。";
                break;
            case "deadbug":
                pose = "tabletop";
                preparationHint = "仰卧，双臂朝上，大腿竖直，小腿放平。";
                break;
            case "birddog":
                pose = "quadruped";
                preparationHint = "双手双膝撑地，背部平直，先不抬手脚。";
                break;
            case "lyingcat":
                pose = "quadruped";
                preparationHint = IsCatCoach ? "双手双膝撑地，腰部自然放松。" :
                    "双手双膝撑地，背部平直，先不拱背。";
                break;
            case "crunch":
                pose = "supine";
                preparationHint = "仰卧屈膝，肩胛贴垫，双手放在头后。";
                break;
            case "sidebridge_left":
            case "sidebridge_right":
                bool right = action == "sidebridge_right";
                pose = "side_rest";
                string side = right ? "右" : "左";
                preparationHint = side + "侧卧，" + side + "肘放在肩下，双膝弯曲，先不抬髋。";
                break;
            default:
                pose = "supine";
                preparationHint = "仰卧屈膝，双脚踩地，手臂贴身体两侧，先不抬臀。";
                break;
        }
    }

    private GameObject uiRoot;
    internal bool IsOpen => uiRoot != null && uiRoot.activeInHierarchy;

    private void InitializeVoice()
    {
        calibrationVoice = uiRoot.AddComponent<AudioSource>();
        calibrationVoice.playOnAwake = false;
        calibrationVoice.spatialBlend = 0f;
        calibrationVoice.volume = 0.8f;
    }

    private float PlayCalibrationVoice(string cue)
    {
        if (!calibrationVoice.isActiveAndEnabled) return 0f;
        StopCalibrationVoice();
        string clipName = cue == "lyingcat" && IsCatCoach
            ? "Coach_catcamel_setup" : "Coach_calibration_guide_" + cue;
        calibrationVoice.clip = VoicePromptManager.LoadCoachClip(clipName);
        if (calibrationVoice.clip == null) return 0f;
        calibrationVoice.Play();
        return calibrationVoice.clip.length;
    }

    private float PlayPreparationCorrection(PreparationCorrection correction)
    {
        string side = correction.SpokenRegions switch
        {
            PoseGuidanceRegionMask.LeftArm or PoseGuidanceRegionMask.LeftLeg => "left",
            PoseGuidanceRegionMask.RightArm or PoseGuidanceRegionMask.RightLeg => "right",
            _ => null
        };
        string voiceCue = !IsSideBridge && side != null
            ? "feedback_single_" + correction.Cue.Substring("feedback_".Length) + "_" + side
            : correction.Cue;
        float duration = PlayCalibrationVoice(voiceCue);
        if (duration == 0f && voiceCue != correction.Cue)
            duration = PlayCalibrationVoice(correction.Cue);
        if (duration > 0f)
            guide?.ShowPreparationCorrection(correction.Cue, correction.SpokenRegions, correction.HighlightedRegions, calibrationVoice,
                zoomWithoutHighlight: !IsSideBridge);
        return duration;
    }

    private void StopCalibrationVoice()
    {
        if (calibrationVoice != null) calibrationVoice.Stop();
        if (guide != null) guide.HidePreparationCorrection();
    }

    private Task WaitForVoice(string cue, CancellationToken token) =>
        Task.Delay(TimeSpan.FromSeconds(PlayCalibrationVoice(cue)), token);

    internal void SetGuidancePaused(bool paused)
    {
        if (completed == null) return;
        guidancePaused = paused;
        guide?.SetPreparationVisible(!paused);
        if (waitingForReadyVoice) return;
        if (paused)
        {
            resumeGuidance |= running;
            InterruptAttempt();
        }
        else if (resumeGuidance && !running)
        {
            resumeGuidance = false;
            Begin();
        }
    }

    internal void CloseGuidance()
    {
        completed = null;
        InterruptAttempt();
        if (uiRoot != null) uiRoot.SetActive(false);
        Destroy(this);
    }

    internal void RestartOnResume()
    {
        resumeGuidance = true;
        if (waitingForReadyVoice) InterruptAttempt();
    }

    private void InterruptAttempt()
    {
        StopCalibrationVoice();
        if (running && interruption == null)
            interruption = CancelAttempt(lifetime, socket, startCommand);
    }

    private static async Task CancelAttempt(CancellationTokenSource attempt, ClientWebSocket connection, Task start)
    {
        // Publish interruption before Cancel can run Begin's cleanup inline.
        await Task.Yield();
        try
        {
            if (start != null && connection?.State == WebSocketState.Open)
            {
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                await Task.WhenAny(start, Task.Delay(Timeout.Infinite, limit.Token));
                if (start.Status == TaskStatus.RanToCompletion && connection.State == WebSocketState.Open)
                {
                    var cancel = Encoding.UTF8.GetBytes("{\"command\":\"exerciseCalibrationCancel\"}");
                    await connection.SendAsync(new ArraySegment<byte>(cancel), WebSocketMessageType.Text, true, limit.Token);
                }
            }
        }
        catch (Exception ex) when (ex is WebSocketException || ex is InvalidOperationException ||
                                   ex is OperationCanceledException)
        {
            // The socket may have closed before the runtime could receive the cancellation.
        }
        finally { attempt.Cancel(); }
    }

    private void EnterPractice()
    {
        var resume = completed;
        completed = null;
        if (resume == null) return;
        lifetime?.Cancel();
        uiRoot.SetActive(false);
        Destroy(uiRoot);
        Destroy(this);
        resume.Invoke();
    }

    private void ShowRetry(Action retry)
    {
        if (guide != null) guide.ShowPreparationRetry(retry);
        else setRetry(retry);
    }

    private async void Begin(PreparationCorrection retryCorrection = default)
    {
        if (running || completed == null) return;
        if (GuidancePaused)
        {
            resumeGuidance = true;
            guide?.SetPreparationVisible(false);
            return;
        }
        running = true;
        StopCalibrationVoice();
        ShowRetry(null);
        showUser?.Invoke(false);
        phase.text = guide != null ? "跟教练准备" : "准备中";
        message.text = retryCorrection.Cue == null ? preparationHint : "听教练提示，调整一下姿势。";
        lifetime?.Dispose();
        lifetime = new CancellationTokenSource();
        lifetime.CancelAfter(TimeSpan.FromMinutes(5));
        var token = lifetime.Token;
        Scene calibrationScene = gameObject.scene;
        bool poseRejected = false, poseHandedOff = false, succeeded = false, retry = false;
        var correction = new PreparationCorrection("retry");
        try
        {
            if (!poseSource.TryBindReceiver()) throw new IOException("学员角色的 5IMU 姿态接收未就绪。");
            poseSource.StopReceiving();
            var address = new Uri(await StartModelService(token));
            if (interruption != null) return;
            if (retryCorrection.Cue != null)
                await Task.Delay(TimeSpan.FromSeconds(PlayPreparationCorrection(retryCorrection)), token);
            if (retryCorrection.Cue == null || retryCorrection.Cue == "retry")
                await WaitForVoice(FiveImuVmcSession.BaseAction(action), token);
            if (interruption != null) return;
            lifetime.CancelAfter(TimeSpan.FromSeconds(20));
            socket = new ClientWebSocket();
            await socket.ConnectAsync(address, token);
            if (interruption != null) return;
            string lastCountdownCue = null;
            var buffer = new byte[65536];
            using var stream = new MemoryStream();
            Frame previous;
            do
            {
                previous = await FiveImuVmcSession.ReceiveFrame(socket, buffer, stream, token);
                token.ThrowIfCancellationRequested();
                if (interruption != null) return;
            } while (previous?.actionState == null);

            lifetime.CancelAfter(TimeSpan.FromSeconds(90));
            int previousSessionId = previous.actionState.calibrationSessionId;
            // The legacy checkpoint has no relaxation protocol. Keep the saved preference intact.
            const string selectedModel = FiveImuVmcSession.ExpertModel;
            string modelField = ",\"model\":\"" + selectedModel + "\"";
            await Send("{\"command\":\"actionSelect\",\"action\":\"" + action + "\"" + modelField + "}", token);
            if (interruption != null) return;
            // The preparation countdown keeps the old session ID until the runtime resets for capture.
            startCommand = Send("{\"command\":\"exerciseCalibrationStart\",\"action\":\"" + action +
                "\",\"startPose\":\"" + pose + "\"" + modelField + "}", token);
            await startCommand;

            var hold = new System.Collections.Generic.Queue<Quaternion[]>(15);
            var waistHold = new System.Collections.Generic.Queue<float?>(15);
            while (true)
            {
                var frame = await FiveImuVmcSession.ReceiveFrame(socket, buffer, stream, token);
                token.ThrowIfCancellationRequested();
                if (interruption != null) return;
                if (frame == null) continue;
                if (frame.controlMessage != previous.controlMessage &&
                    (frame.controlMessage ?? "").Contains(" failed:"))
                    throw new IOException(frame.controlMessage);

                var state = frame.exerciseCalibration;
                if (state?.action != action || frame.actionState?.action != action)
                    continue;
                int frameSessionId = frame.actionState.calibrationSessionId;
                if (frameSessionId < previousSessionId ||
                    (frameSessionId == previousSessionId && !state.preparing))
                    continue;

                if (frame.model != selectedModel || frame.postprocessingEnabled)
                    throw new IOException("姿态模型或后处理状态不匹配，请重新准备。");
                FiveImuCalibrationSync.Observe(frame);

                if (state.active)
                {
                    string cue = state.preparing ? "prepare" : "hold";
                    if (cue != lastCountdownCue)
                    {
                        if (!state.preparing)
                            message.text = "保持这个姿势，自然呼吸。";
                        PlayCalibrationVoice(cue);
                        lastCountdownCue = cue;
                    }
                }
                if (state.preparing) continue;
                if (state.active &&
                    frame.protocolId == FiveImuVmcSession.ProtocolFor(action) &&
                    frame.joints?.Length == 96 && FiveImuVmcSession.ValidRotations(frame.joints))
                {
                    if (hold.Count == 15) hold.Dequeue();
                    hold.Enqueue(FiveImuVmcSession.Rotations(frame.joints, new Quaternion[24]));
                    if (frame.protocolId is "P11" or "P07")
                    {
                        if (waistHold.Count == 15) waistHold.Dequeue();
                        waistHold.Enqueue(WaistTilt.Tilt(frame));
                    }
                }
                if (state.outcome == "failed" || state.outcome == "cancelled")
                {
                    poseRejected = state.outcome == "failed";
#if !UNITY_ANDROID || UNITY_EDITOR
                    string rawResult = state.results?.Length > 0 ? state.results[state.results.Length - 1] : null;
                    // External debug servers can still report individual misaligned sensors.
                    correction = SelectPreparationCorrection(rawResult ?? frame.controlMessage);
#endif
                    throw new IOException("起始姿势采集未完成。");
                }
                if (state.active || state.outcome != "complete" || frame.actionState.startPose != pose)
                    continue;

                if (frame.protocolId != FiveImuVmcSession.ProtocolFor(action))
                    throw new IOException("模型动作编号与处方不匹配，请重新准备。");
                Debug.Log($"[Five IMU] calibrated {action} model={selectedModel} protocol={frame.protocolId}");
                poseSource.StartReceiving(address, socket, frame, hold, WaistTilt.Reference(waistHold));
                poseHandedOff = true;
                socket = null;
                while (!poseSource.HasAppliedPose)
                {
                    token.ThrowIfCancellationRequested();
                    if (interruption != null) return;
                    await Task.Yield();
                }
                if (this == null || interruption != null) return;
                showUser?.Invoke(true);
                phase.text = resumingTraining ? "动作校准完成，继续训练" : "准备好了";
                message.text = string.Empty;
                lifetime.CancelAfter(Timeout.Infinite);
                if (!resumingTraining)
                {
                    // The pose session is live. Pause the ready cue with the lesson clock and
                    // allow a fresh frame to arrive if input was frozen at the end of the cue.
                    waitingForReadyVoice = true;
                    float readyAt = Time.time + PlayCalibrationVoice("ready");
                    while (GuidancePaused || Time.time < readyAt ||
                           (!poseSource.HasAppliedPose && Time.time < readyAt + 0.5f))
                    {
                        token.ThrowIfCancellationRequested();
                        await Task.Yield();
                    }
                }
                else await WaitForVoice("resume", token);
                token.ThrowIfCancellationRequested();
                if (interruption != null) return;
                if (!poseSource.HasAppliedPose)
                    throw new IOException("角色姿态同步已中断，请重新校准。");
                succeeded = true;
                EnterPractice();
                return;
            }
        }
        catch (Exception ex)
        {
            if (this == null || completed == null || interruption != null) return;
            Debug.LogWarning("Five IMU calibration: " + ex.Message);
            showUser?.Invoke(false);
            retry = poseRejected && autoRetryAvailable;
            autoRetryAvailable = false;
            phase.text = guide != null ? "跟教练准备" : "重新准备";
            message.text = poseRejected
                ? (retry ? "听教练提示，调整一下姿势。" : "听教练提示，调整好后选择「重新准备」。")
                : "请检查五颗传感器的连接，然后重新准备。";
            if (!retry)
            {
                if (poseRejected) PlayPreparationCorrection(correction);
                else PlayCalibrationVoice("connection");
                ShowRetry(() =>
                {
                    autoRetryAvailable = true;
                    Begin(poseRejected && calibrationVoice.isPlaying ? correction : default);
                });
            }
        }
        finally
        {
            waitingForReadyVoice = false;
            if (interruption != null) await interruption;
            socket?.Dispose(); socket = null;
            startCommand = null;
            interruption = null;
            lifetime.Dispose(); lifetime = null;
            if (!succeeded && (this != null && completed != null ||
                poseHandedOff && FiveImuVmcSession.HasCalibration(calibrationScene)))
                poseSource?.StopReceiving();
            running = false;
            if (this != null && completed != null && !GuidancePaused &&
                (retry || resumeGuidance))
            {
                resumeGuidance = false;
                Begin(retry ? correction : default);
            }
        }
    }

#if !UNITY_ANDROID || UNITY_EDITOR
    private PreparationCorrection SelectPreparationCorrection(string result)
    {
        if (string.IsNullOrWhiteSpace(result)) return new PreparationCorrection("retry");

        var adjust = PoseGuidanceRegionMask.None;
        var moving = PoseGuidanceRegionMask.None;
        foreach (Match issue in PreparationIssue.Matches(result))
        {
            var part = issue.Groups["part"].Value switch
            {
                "lw" => PoseGuidanceRegionMask.LeftArm,
                "rw" => PoseGuidanceRegionMask.RightArm,
                "ls" => PoseGuidanceRegionMask.LeftLeg,
                "rs" => PoseGuidanceRegionMask.RightLeg,
                _ => PoseGuidanceRegionMask.Torso
            };
            if (issue.Groups["kind"].Value == "moving") moving |= part;
            else adjust |= part;
        }

        if (result.Contains("躯干姿势不符") || result.Contains("平躺校准失败"))
            adjust |= PoseGuidanceRegionMask.Torso;
        if (result.Contains("腰部未保持稳定")) moving |= PoseGuidanceRegionMask.Torso;

        var (cue, spokenRegions) = SelectPreparationVoice(adjust, moving);
        return new PreparationCorrection(cue, spokenRegions, adjust | moving);
    }

    private (string cue, PoseGuidanceRegionMask regions) SelectPreparationVoice(
        PoseGuidanceRegionMask adjust, PoseGuidanceRegionMask moving)
    {
        const PoseGuidanceRegionMask arms = PoseGuidanceRegionMask.LeftArm | PoseGuidanceRegionMask.RightArm;
        const PoseGuidanceRegionMask legs = PoseGuidanceRegionMask.LeftLeg | PoseGuidanceRegionMask.RightLeg;
        bool rightSide = action == "sidebridge_right";
        if ((adjust & PoseGuidanceRegionMask.Torso) != 0)
        {
            if (IsSideBridge)
                return (rightSide ? "feedback_side_right_torso" : "feedback_side_left_torso", PoseGuidanceRegionMask.Torso);
            return (pose == "quadruped" ? "feedback_quadruped_torso" : "feedback_supine_torso", PoseGuidanceRegionMask.Torso);
        }

        if (IsSideBridge)
        {
            var supportArm = rightSide ? PoseGuidanceRegionMask.RightArm : PoseGuidanceRegionMask.LeftArm;
            if ((adjust & supportArm) != 0)
                return (rightSide ? "feedback_side_right_support" : "feedback_side_left_support", supportArm);
            // Use a secure support arm as the reference before adjusting the lower legs.
            var shanks = adjust & legs;
            if (shanks != PoseGuidanceRegionMask.None)
                return (shanks == legs ? "feedback_side_both_shanks" :
                    shanks == PoseGuidanceRegionMask.LeftLeg ? "feedback_side_left_shank" : "feedback_side_right_shank", shanks);
            if ((adjust & arms) != 0)
                return (rightSide ? "feedback_side_left_top" : "feedback_side_right_top", adjust & arms);
        }
        else if ((adjust & arms) != 0)
        {
            string preparationAction = TrainingActionCatalog.LessonForScene(gameObject.scene.name) != null
                ? FiveImuVmcSession.BaseAction(action) : action;
            string cue = preparationAction switch
            {
                "deadbug" => "feedback_tabletop_arms",
                "birddog" or "lyingcat" => "feedback_quadruped_arms",
                "crunch" => "feedback_crunch_arms",
                _ => "feedback_bridge_arms"
            };
            return (cue, adjust & arms);
        }
        else if ((adjust & legs) != 0)
        {
            string cue = pose switch
            {
                "tabletop" => "feedback_tabletop_shanks",
                "quadruped" => "feedback_quadruped_shanks",
                _ => "feedback_supine_shanks"
            };
            return (cue, adjust & legs);
        }

        if ((moving & PoseGuidanceRegionMask.Torso) != 0)
            return ("feedback_steady_waist", PoseGuidanceRegionMask.Torso);
        if ((moving & arms) != 0)
            return ("feedback_steady_arms", IsSideBridge ? PoseGuidanceRegionMask.None : moving & arms);
        if ((moving & legs) != 0)
            return ("feedback_steady_shanks", IsSideBridge ? PoseGuidanceRegionMask.None : moving & legs);
        return ("retry", PoseGuidanceRegionMask.None);
    }

#endif
    internal static void WarmUpModel()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            using var runtime = new AndroidJavaClass("com.metaspine.model.PackagedModelRuntime");
            StartPackagedModel(runtime);
        }
        catch (AndroidJavaException error)
        {
            Debug.LogWarning("Five IMU model warmup: " + error.Message);
        }
#endif
    }

#if UNITY_ANDROID && !UNITY_EDITOR
    private static void StartPackagedModel(AndroidJavaClass runtime)
    {
        using var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
        using var activity = unity.GetStatic<AndroidJavaObject>("currentActivity");
        runtime.CallStatic("start", activity);
    }
#endif

    private async Task<string> StartModelService(CancellationToken token)
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        using (var probe = new ClientWebSocket())
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            try
            {
                await probe.ConnectAsync(new Uri("ws://127.0.0.1:21110"), timeout.Token);
            }
            catch (Exception) when (!token.IsCancellationRequested)
            {
                throw new IOException("官方 SlimeVR 服务未就绪。请先通过「连接 IMU」打开 SlimeVR，配好五颗追踪器后再校准。");
            }
        }
        using var output = new AndroidJavaClass("com.metaspine.model.FiveImuSlimeVr");
        output.CallStatic("disableSkeletonOutput");
        using var runtime = new AndroidJavaClass("com.metaspine.model.PackagedModelRuntime");
        StartPackagedModel(runtime);
        while (true)
        {
            token.ThrowIfCancellationRequested();
            string status = runtime.CallStatic<string>("status");
            if (status == "ready") return PackagedEndpoint;
            if (status == "error") throw new IOException("手机模型启动失败");
            if (status.StartsWith("模型进程已停止")) throw new IOException(status);
            await Task.Delay(250, token);
        }
#else
        string address = PlayerPrefs.GetString("FiveImuModelEndpoint", DebugEndpoint).Trim();
        await Task.CompletedTask;
        return address;
#endif
    }

    private Task Send(string json, CancellationToken token) =>
        socket.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(json)), WebSocketMessageType.Text, true, token);

    private void OnDestroy()
    {
        completed = null;
        InterruptAttempt();
        if (uiRoot != null) Destroy(uiRoot);
    }
}
