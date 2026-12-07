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
using UnityEngine.UI;
using UnityEngine.SceneManagement;

// Calibrate and read the handoff's native WebSocket stream.
public sealed class CoachCalibrationPanel : MonoBehaviour
{
    private const float SideWaistLimit = 40.54f; // asin(0.65) in the handoff.
    private const int SideLevelLimit = 25;
    private const int SideHeadingLimit = 45;
    private const int SideSwingLimit = 40;
    private const int SideTwistLimit = 90;
    private const string PackagedEndpoint = "ws://127.0.0.1:21202";
    private const string DebugEndpoint = "ws://127.0.0.1:21200";
    private static readonly Regex PreparationIssue = new Regex(
        @"\b(?<part>lw|rw|ls|rs|waist) (?<kind>moving|pose mismatch)\b|\b(?<part>lw|rw|ls|rs):[^,，;；\r\n]*\bREJECTED\b");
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
    private TMP_FontAsset font;
    private TMP_Text message, phase, buttonLabel, poseReadout, sideFitReadout;
    private bool IsSideBridge => action == "sidebridge_left" || action == "sidebridge_right";
    private int SideSupportOffset => action == "sidebridge_left" ? 0 : 4;
    private const string PendingSideFit = "模型判定  等待校准完成\n上报结果会分左右显示每颗传感器的倾斜、扭转和超限项。";
    private TMP_InputField endpoint;
    private Button begin;
    private AudioSource calibrationVoice;
    private Action completed;
    private CoachFlowPresentation guide;
    private Action<bool> showUser;
    private string action, pose, instruction, preparationHint;
    private ClientWebSocket socket;
    private CancellationTokenSource lifetime;
    private Task startCommand, interruption;
    private bool running;
    private bool attemptStarted;
    private bool autoRetryAvailable = true;
    private bool resumeGuidance;
    private string latestAngleIssue;

    internal static void Show(Component owner, FiveImuVmcSession source, string modelAction, Action onComplete,
        bool returnToGame = false)
    {
        var existing = owner.GetComponent<CoachCalibrationPanel>();
        if (existing != null) return;
        var panel = owner.gameObject.AddComponent<CoachCalibrationPanel>();
        panel.completed = onComplete ?? (() => { });
        panel.poseSource = source;
        Action skipCoach = null;
        if (owner is PracticeSessionController coach &&
            SpineRecovery.App.AppBootstrap.Instance?.Training.IsV2Prescription == true)
            skipCoach = coach.SkipToPrescriptionGame;
        var entry = TrainingActionCatalog.ForGame(owner.gameObject.scene.name) ??
            TrainingActionCatalog.ForCoach(owner.gameObject.scene.name);
        panel.Build(modelAction, entry?.Name ?? "右侧桥", owner is PracticeSessionController, skipCoach, returnToGame);
    }

    internal static CoachCalibrationPanel ShowGuided(PracticeSessionController owner, FiveImuVmcSession source,
        string modelAction, CoachFlowPresentation presentation, Action<bool> showUser, Action onComplete)
    {
        var panel = owner.gameObject.AddComponent<CoachCalibrationPanel>();
        panel.poseSource = source;
        panel.guide = presentation;
        panel.showUser = showUser;
        panel.completed = onComplete;
        panel.SetAction(modelAction);
        panel.uiRoot = new GameObject("Coach preparation voice");
        panel.uiRoot.transform.SetParent(owner.transform, false);
        panel.InitializeVoice();
        presentation.ShowPreparationStage(out panel.phase, out panel.message);
        panel.Begin();
        return panel;
    }

    private void SetAction(string modelAction)
    {
        action = modelAction;
        switch (action)
        {
            case "deadbug":
                pose = "tabletop";
                preparationHint = "仰卧，双臂朝上，大腿竖直，小腿放平。";
                instruction = "仰卧，双臂伸直朝天，可让掌心相对。大腿竖直，双膝约 90°，小腿水平朝脚端。"; break;
            case "birddog":
                pose = "quadruped";
                preparationHint = "双手双膝撑地，背部平直，先不抬手脚。";
                instruction = "四点跪姿，手在肩下、膝在髋下。掌心贴地、手指朝前，背自然平直，先不抬手脚。"; break;
            case "lyingcat":
                pose = "quadruped";
                preparationHint = "双手双膝撑地，背部平直，先不拱背。";
                instruction = "四点跪姿，手在肩下、膝在髋下。掌心贴地、手指朝前，背自然平直，先不拱背。"; break;
            case "crunch":
                pose = "supine";
                preparationHint = "仰卧屈膝，肩胛贴垫，双手放在头后。";
                instruction = "仰卧屈膝，双脚踩地，背和肩胛贴垫。双手放头后，手肘向两侧打开。"; break;
            case "sidebridge_left":
            case "sidebridge_right":
                bool right = action == "sidebridge_right";
                pose = "side_rest";
                string side = right ? "右" : "左";
                preparationHint = side + "侧卧，" + side + "肘放在肩下，双膝弯曲，先不抬髋。";
                instruction = side + "侧卧，" + side + "肘在" + side + "肩下，前臂朝胸前、掌心向下。大腿与身体成直线，双膝弯约90°、小腿向后折放在垫上。上侧手贴大腿外侧，先不抬髋。"; break;
            default:
                pose = "supine";
                preparationHint = "仰卧屈膝，双脚踩地，手臂贴身体两侧，先不抬臀。";
                instruction = "仰卧屈膝，双脚踩地，背和臀贴垫。双臂贴体侧、掌心向下、手指朝脚，先不抬臀。"; break;
        }
    }

    private void Build(string modelAction, string actionName, bool isCoach, Action skipCoach, bool returnToGame)
    {
        SetAction(modelAction);
        foreach (var text in FindObjectsOfType<TMP_Text>(true))
            if (text.font != null && text.font.HasCharacter('校')) { font = text.font; break; }
        if (font == null) font = TMP_Settings.defaultFontAsset;
        var root = new GameObject("Coach calibration", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        root.transform.SetParent(transform, false);
        uiRoot = root;
        InitializeVoice();
        root.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
        root.GetComponent<Canvas>().sortingOrder = 3000;
        var scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920,1080);
        scaler.matchWidthOrHeight = .5f;
        var shade = new GameObject("Background", typeof(RectTransform), typeof(Image));
        shade.transform.SetParent(root.transform, false);
        var sr = shade.GetComponent<RectTransform>();
        sr.anchorMin = Vector2.zero; sr.anchorMax = Vector2.one;
        sr.offsetMin = sr.offsetMax = Vector2.zero;
        shade.GetComponent<Image>().color = new Color(.025f,.045f,.055f,1f);
        var content = new GameObject("Content", typeof(RectTransform));
        content.transform.SetParent(shade.transform, false);
        content.GetComponent<RectTransform>().sizeDelta = new Vector2(1080,850);
        var training = SpineRecovery.App.AppBootstrap.Instance?.Training;
        string step = training?.IsV2Prescription == true
            ? $"处方 {training.CurrentPrescriptionItemNumber}/{training.FeedbackActionCount} · "
            : "";
        Text(content.transform, step + "动作校准 · " + actionName, 27, new Vector2(0,370),
            new Vector2(1000,45), new Color(.4f,.85f,.74f));
        phase = Text(content.transform, "准备校准", 48, new Vector2(0, IsSideBridge ? 315 : 285),
            new Vector2(1000, IsSideBridge ? 65 : 80), Color.white);
        Text(content.transform, instruction + "\n点击「开始校准」，在 4 秒准备倒计时结束前摆好姿势。", IsSideBridge ? 26 : 29,
            new Vector2(0, IsSideBridge ? 222 : 155),
            new Vector2(1000, IsSideBridge ? 120 : 160), Color.white);
        string readyMessage = isCoach ? "校准通过后进入教练练习。" : "校准通过后返回游戏准备页。";
        message = Text(content.transform, "摆好后保持不动，直到采集倒计时结束。\n" + readyMessage,
            IsSideBridge ? 23 : 26, new Vector2(0, IsSideBridge ? 127 : 0),
            new Vector2(1000, IsSideBridge ? 64 : 115), new Color(.7f,.78f,.8f));
        poseReadout = Text(content.transform, "", IsSideBridge ? 21 : 22,
            new Vector2(0, IsSideBridge ? 45 : -93), new Vector2(1000, IsSideBridge ? 95 : 68), new Color(.55f,.89f,.82f));
        UpdatePoseReadout(null);
        var endpointLabel = Text(content.transform, "校准服务地址（调试连接）", 20,
            IsSideBridge ? new Vector2(-345,-267) : new Vector2(0,-194),
            new Vector2(IsSideBridge ? 290 : 1000,26), new Color(.7f,.78f,.8f));
        var input = new GameObject("Service address", typeof(RectTransform), typeof(Image), typeof(TMP_InputField));
        input.transform.SetParent(content.transform, false);
        input.GetComponent<RectTransform>().sizeDelta = IsSideBridge ? new Vector2(660,38) : new Vector2(1000,42);
        input.GetComponent<RectTransform>().anchoredPosition = IsSideBridge ? new Vector2(150,-267) : new Vector2(0,-231);
        input.GetComponent<Image>().color = new Color(.12f,.17f,.19f);
        var inputText = Text(input.transform, "", IsSideBridge ? 20 : 24, Vector2.zero,
            IsSideBridge ? new Vector2(640,36) : new Vector2(960,40), Color.white);
        endpoint = input.GetComponent<TMP_InputField>();
        endpoint.textViewport = input.GetComponent<RectTransform>();
        endpoint.textComponent = inputText;
        endpoint.text = PlayerPrefs.GetString("FiveImuModelEndpoint", DebugEndpoint);
#if UNITY_ANDROID && !UNITY_EDITOR
        endpointLabel.gameObject.SetActive(false);
        input.SetActive(false);
#endif
        string checks = action switch
        {
            "deadbug" => "腰部朝上≥41°；前臂扭转不限，小腿扭转≤90°。",
            "birddog" => "前臂竖直、小腿水平；腰部角度仅参考。安装扭转≤90°。",
            "lyingcat" => "腰部朝下≥41°；前臂竖直、小腿水平。安装扭转≤90°。",
            "hipthrust" => "腰部平躺偏差≤35°；掌心朝下、双脚踩地。安装扭转≤90°。",
            "crunch" => "腰部朝上≥41°；双手抱头、肘向外。安装扭转≤90°。",
            _ => $"四肢离水平≤{SideLevelLimit}°；腰部胸口方向离水平≤{SideWaistLimit:F1}°；双小腿各与支撑前臂反向，偏差≤{SideHeadingLimit}°。\n" +
                 $"每颗 IMU 在同一稳定窗内波动≤6°（约0.5秒）；每侧前臂和小腿的安装倾斜≤{SideSwingLimit}°、扭转≤{SideTwistLimit}°。",
        };
        var checksText = Text(content.transform,
            IsSideBridge ? "模型通过条件\n" + checks : "稳定约0.5秒（波动≤6°），安装倾斜≤40°。\n" + checks,
            18, new Vector2(0, IsSideBridge ? -47 : -151), new Vector2(1000, IsSideBridge ? 77 : 40),
            new Color(.7f,.78f,.8f));
        checksText.enableAutoSizing = true;
        checksText.fontSizeMin = 13;
        checksText.fontSizeMax = 18;
        if (IsSideBridge)
        {
            sideFitReadout = Text(content.transform, PendingSideFit, 21,
                new Vector2(0,-172), new Vector2(1000,155), new Color(.7f,.86f,.85f));
            sideFitReadout.enableAutoSizing = true;
            sideFitReadout.fontSizeMin = 16;
            sideFitReadout.fontSizeMax = 21;
        }
        begin = MakeButton(content.transform, "开始校准", new Vector2(480,76), () => Begin());
        begin.GetComponent<RectTransform>().anchoredPosition = new Vector2(-260, IsSideBridge ? -333 : -301);
        buttonLabel = begin.GetComponentInChildren<TMP_Text>();
        var back = MakeButton(content.transform, returnToGame ? "返回游戏" : "退出训练", new Vector2(480,76), () =>
        {
            CancelFromMenu();
            if (returnToGame)
            {
                if (attemptStarted) poseSource.StopReceiving();
                completed = null;
                uiRoot.SetActive(false);
                Destroy(uiRoot);
                Destroy(this);
                return;
            }
            var training = SpineRecovery.App.AppBootstrap.Instance?.Training;
            if (training?.CurrentPlan != null) training.FinishAndReturn();
            else
            {
                if (GameWorkoutSession.Instance.IsRunning) GameWorkoutSession.Instance.Cancel();
                SceneManager.LoadScene("ActionLibrary");
            }
        });
        back.GetComponent<RectTransform>().anchoredPosition = new Vector2(260, IsSideBridge ? -333 : -301);
        back.GetComponent<Image>().color = new Color(.16f,.21f,.23f);
        if (skipCoach != null)
        {
            var skip = MakeButton(content.transform, "跳过教练，进入游戏校准", new Vector2(480,64), () =>
            {
                CancelFromMenu();
                skipCoach();
            });
            skip.GetComponent<RectTransform>().anchoredPosition = new Vector2(0, IsSideBridge ? -409 : -379);
            skip.GetComponent<Image>().color = new Color(.16f,.21f,.23f);
        }
        PlayCalibrationVoice(action);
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

    private float PlayCalibrationVoice(string cue, bool forGuide = false)
    {
        if (!calibrationVoice.isActiveAndEnabled) return 0f;
        StopCalibrationVoice();
        var prefix = forGuide ? "Coach_calibration_guide_" : "Coach_calibration_";
        calibrationVoice.clip = VoicePromptManager.LoadCoachClip(prefix + cue);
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
        float duration = PlayCalibrationVoice(voiceCue, forGuide: true);
        if (duration == 0f && voiceCue != correction.Cue)
            duration = PlayCalibrationVoice(correction.Cue, forGuide: true);
        if (duration > 0f)
            guide.ShowPreparationCorrection(correction.Cue, correction.SpokenRegions, correction.HighlightedRegions, calibrationVoice,
                zoomWithoutHighlight: !IsSideBridge);
        return duration;
    }

    private void StopCalibrationVoice()
    {
        if (calibrationVoice != null) calibrationVoice.Stop();
        if (guide != null) guide.HidePreparationCorrection();
    }

    private Task WaitForVoice(string cue, CancellationToken token, bool forGuide = false) =>
        Task.Delay(TimeSpan.FromSeconds(PlayCalibrationVoice(cue, forGuide)), token);

    internal void SetGuidancePaused(bool paused)
    {
        if (completed == null) return;
        guide.SetPreparationVisible(!paused);
        if (paused)
        {
            resumeGuidance = running;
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

    private void InterruptAttempt()
    {
        StopCalibrationVoice();
        if (running && interruption == null)
            interruption = CancelAttempt(lifetime, socket, startCommand);
    }

    private static async Task CancelAttempt(CancellationTokenSource attempt, ClientWebSocket connection, Task start)
    {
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

    private void CancelFromMenu()
    {
        calibrationVoice.enabled = false;
        InterruptAttempt();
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

    private async void Begin(PreparationCorrection retryCorrection = default)
    {
        if (running || completed == null) return;
        bool guided = guide != null;
        if (guided && MobileCoachControls.IsPaused)
        {
            resumeGuidance = true;
            guide.SetPreparationVisible(false);
            return;
        }
        running = true;
        StopCalibrationVoice();
        if (guided)
        {
            guide.ShowPreparationRetry(null);
            showUser(false);
            phase.text = "跟教练准备";
            message.text = retryCorrection.Cue == null ? preparationHint : "听教练提示，调整一下姿势。";
        }
        else
        {
            begin.interactable = false;
            endpoint.interactable = false;
        }
        lifetime?.Dispose();
        lifetime = new CancellationTokenSource();
        lifetime.CancelAfter(TimeSpan.FromMinutes(5));
        var token = lifetime.Token;
        Scene calibrationScene = gameObject.scene;
        bool poseRejected = false, poseHandedOff = false, succeeded = false, retry = false;
        var correction = new PreparationCorrection("retry");
        try
        {
            if (!guided)
            {
                UpdatePoseReadout(null);
                if (IsSideBridge) sideFitReadout.text = PendingSideFit;
            }
            if (!poseSource.TryBindReceiver()) throw new IOException("用户角色的 VMC 接收器未就绪。");
            attemptStarted = true;
            poseSource.StopReceiving();
            if (!guided)
            {
                phase.text = "正在连接校准服务";
                message.text = "请保持传感器连接。连接成功后开始准备倒计时。";
            }
            var address = new Uri(await StartModelService(token));
            if (interruption != null) return;
            if (guided)
            {
                if (retryCorrection.Cue != null)
                    await Task.Delay(TimeSpan.FromSeconds(PlayPreparationCorrection(retryCorrection)), token);
                if (retryCorrection.Cue == null || retryCorrection.Cue == "retry")
                    await WaitForVoice(action, token, forGuide: true);
                if (interruption != null) return;
            }
            lifetime.CancelAfter(TimeSpan.FromSeconds(guided ? 20 : 90));
            socket = new ClientWebSocket();
            await socket.ConnectAsync(address, token);
            if (interruption != null) return;
            if (!guided)
            {
                phase.text = "正在等待五路 IMU 数据";
                message.text = instruction;
            }
            bool receivedTrackerAngles = false;
            string lastFitMessage = null;
            string lastCountdownCue = null;
            var buffer = new byte[65536];
            using var stream = new MemoryStream();
            try
            {
                Frame previous;
                do
                {
                    previous = await FiveImuVmcSession.ReceiveFrame(socket, buffer, stream, token);
                    token.ThrowIfCancellationRequested();
                    if (interruption != null) return;
                    if (!guided) UpdatePoseReadout(previous);
                } while (previous?.actionState == null);

                lifetime.CancelAfter(TimeSpan.FromSeconds(90));
                int previousSessionId = previous.actionState.calibrationSessionId;
                await Send("{\"command\":\"actionSelect\",\"action\":\"" + action + "\"}", token);
                if (interruption != null) return;
                // The preparation countdown keeps the old session ID until the runtime resets for capture.
                startCommand = Send("{\"command\":\"exerciseCalibrationStart\",\"action\":\"" + action +
                    "\",\"startPose\":\"" + pose + "\"}", token);
                await startCommand;

                while (true)
                {
                    var frame = await FiveImuVmcSession.ReceiveFrame(socket, buffer, stream, token);
                    token.ThrowIfCancellationRequested();
                    if (interruption != null) return;
                    if (frame == null) continue;
                    if (!guided) UpdatePoseReadout(frame);
                    if (!guided && frame.layout == "wrists_shanks_waist" && frame.trackerRotations?.Length == 20)
                        receivedTrackerAngles = true;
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

                    FiveImuCalibrationSync.Observe(frame);

                    if (!guided && (frame.controlMessage ?? "").Contains("start pose fit ("))
                        lastFitMessage = FormatFitReport(frame.controlMessage);
                    if (!guided)
                    {
                        phase.text = state.preparing ? "准备摆姿势" : "保持不动";
                        string countdown = state.active ? "剩余 " + Mathf.CeilToInt(state.remaining) + " 秒" : "正在确认结果";
                        message.text = IsSideBridge ? countdown :
                            (string.IsNullOrEmpty(state.instruction) ? instruction : state.instruction) + "\n" + countdown;
                    }
                    if (state.active)
                    {
                        string cue = state.preparing ? "prepare" : "hold";
                        if (cue != lastCountdownCue)
                        {
                            if (guided && !state.preparing)
                                message.text = "保持这个姿势，自然呼吸。";
                            PlayCalibrationVoice(cue, forGuide: guided);
                            lastCountdownCue = cue;
                        }
                    }
                    if (state.preparing) continue;
                    if (state.outcome == "failed" || state.outcome == "cancelled")
                    {
                        poseRejected = state.outcome == "failed";
                        string rawResult = state.results?.Length > 0 ? state.results[state.results.Length - 1] : null;
                        if (guided)
                        {
                            correction = SelectPreparationCorrection(rawResult ?? frame.controlMessage);
                            throw new IOException("起始姿势采集未完成。");
                        }
                        string result = rawResult == null ? null : FormatFitReport(rawResult);
                        throw new IOException((IsSideBridge ? result ?? lastFitMessage : lastFitMessage ?? result) ??
                            (string.IsNullOrWhiteSpace(frame.controlMessage)
                                ? "模型未接受这次起始姿势，请按上方提示重试。"
                                : FormatFitReport(frame.controlMessage)));
                    }
                    if (state.active || state.outcome != "complete" || frame.actionState.startPose != pose)
                        continue;

                    if (!guided)
                    {
                        phase.text = "正在同步模型姿态";
                        message.text = "起始姿势已通过，正在等待角色收到并应用模型姿态。";
                    }
                    poseSource.StartReceiving(address, socket, frame);
                    poseHandedOff = true;
                    socket = null;
                    while (!poseSource.HasAppliedPose)
                    {
                        token.ThrowIfCancellationRequested();
                        if (interruption != null) return;
                        await Task.Yield();
                    }
                    if (this == null || interruption != null) return;
                    if (guided)
                    {
                        showUser(true);
                        phase.text = "准备好了";
                        message.text = string.Empty;
                    }
                    else phase.text = "校准完成";
                    lifetime.CancelAfter(Timeout.Infinite);
                    await WaitForVoice(guided ? "ready" : "success", token, forGuide: guided);
                    token.ThrowIfCancellationRequested();
                    if (interruption != null) return;
                    if (!poseSource.HasAppliedPose)
                        throw new IOException("角色姿态同步已中断，请重新校准。");
                    succeeded = true;
                    EnterPractice();
                    return;
                }
            }
            catch (OperationCanceledException) when (!guided && this != null && completed != null && interruption == null)
            {
                string reason = phase.text == "正在同步模型姿态" ? "校准已通过，但角色未收到模型姿态。" :
                    receivedTrackerAngles ? "已收到五路角度，但模型未返回校准结果。" :
                    "未收到五路角度。请检查 SlimeVR 的连接和角色分配。";
                throw new IOException(reason + (lastFitMessage == null ? "" : "\n" + lastFitMessage));
            }
        }
        catch (OperationCanceledException) when (!guided && this != null && completed != null && interruption == null)
        {
            phase.text = "校准未完成";
            message.text = "等待结果超时，请重试。";
            PlayCalibrationVoice("retry");
        }
        catch (Exception ex)
        {
            if (this == null || completed == null || interruption != null) return;
            Debug.LogWarning("Five IMU calibration: " + ex.Message);
            if (guided)
            {
                showUser(false);
                retry = poseRejected && autoRetryAvailable;
                autoRetryAvailable = false;
                phase.text = "跟教练准备";
                message.text = poseRejected
                    ? (retry ? "听教练提示，调整一下姿势。" : "听教练提示，调整好后选择「重新准备」。")
                    : "请检查五颗传感器的连接，然后重新准备。";
                if (!retry)
                {
                    if (poseRejected) PlayPreparationCorrection(correction);
                    else PlayCalibrationVoice("connection", forGuide: true);
                    guide.ShowPreparationRetry(() =>
                    {
                        autoRetryAvailable = true;
                        Begin(poseRejected && calibrationVoice.isPlaying ? correction : default);
                    });
                }
            }
            else
            {
                phase.text = "校准未完成";
                PlayCalibrationVoice("retry");
                if (IsSideBridge)
                {
                    message.text = "请查看下方模型反馈。";
                    sideFitReadout.text = FormatSideFitReport(ex.Message);
                }
                else
                {
                    message.text = ex.Message + (string.IsNullOrEmpty(latestAngleIssue) ? "" : "\n最后一帧越界  " + latestAngleIssue);
                }
                message.enableAutoSizing = true;
                message.fontSizeMin = 16;
                message.fontSizeMax = 26;
            }
        }
        finally
        {
            if (interruption != null) await interruption;
            socket?.Dispose(); socket = null;
            startCommand = null;
            interruption = null;
            lifetime.Dispose(); lifetime = null;
            if (!succeeded && (this != null && completed != null ||
                poseHandedOff && FiveImuVmcSession.HasCalibration(calibrationScene)))
                poseSource?.StopReceiving();
            running = false;
            if (this != null && guided && completed != null && !MobileCoachControls.IsPaused &&
                (retry || resumeGuidance))
            {
                resumeGuidance = false;
                Begin(retry ? correction : default);
            }
            else if (this != null && !guided)
            {
                begin.interactable = true;
                endpoint.interactable = true;
                buttonLabel.text = "重新校准";
            }
        }
    }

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
            string cue = action switch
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

    private static string FormatFitReport(string report)
    {
        return report.Replace("start pose fit", "起始姿势拟合")
            .Replace("lw:", "左小臂：").Replace("rw:", "右小臂：")
            .Replace("ls:", "左小腿：").Replace("rs:", "右小腿：")
            .Replace(" REJECTED", "（超限）")
            .Replace("exercise calibration", "动作校准")
            .Replace("；未修正传感器，请摆好起始姿势后重新校准", "");
    }

    private void UpdatePoseReadout(Frame frame)
    {
        if (IsSideBridge)
        {
            UpdateSidePoseReadout(frame);
            return;
        }

        const float waistLimit = 40.54f; // asin(0.65), as used by the model's torso check.
        float arm = 0f, leg = 0f, waistMin = -90f, waistMax = -waistLimit;
        string waistTarget = "朝上至少41°";
        switch (action)
        {
            case "deadbug": arm = -90f; break;
            case "birddog":
            case "lyingcat":
                arm = 90f;
                waistMin = action == "lyingcat" ? waistLimit : -90f;
                waistMax = 90f;
                waistTarget = action == "lyingcat" ? "朝下至少41°" : "朝下（姿势参考）";
                break;
            case "hipthrust":
                leg = 60f;
                waistMax = -55f;
                waistTarget = "朝上至少55°（平躺偏差≤35°）";
                break;
            case "crunch": arm = 30f; leg = 60f; break;
            default:
                waistMin = -waistLimit;
                waistMax = waistLimit;
                waistTarget = "侧向（离水平约≤41°）";
                break;
        }

        float[] q = frame?.layout == "wrists_shanks_waist" && frame.trackerRotations?.Length == 20
            ? frame.trackerRotations : null;
        var issues = new StringBuilder();
        string range(float min, float max) => $"{-Mathf.Min(90, max):0}° 到 {-Mathf.Max(-90, min):0}°";
        string reading(int offset, string label, float min, float max, Vector3? axis = null)
        {
            if (q == null) return "—";
            float angle = DownwardAngle(q, offset, axis);
            string value = $"{-angle:0}°";
            if (angle >= min && angle <= max) return value;
            if (issues.Length > 0) issues.Append("；");
            issues.Append($"{label} {value}（允许 {range(min, max)}）");
            return $"<color=#FFC692>{value}</color>";
        }
        poseReadout.text = $"朝上为正，朝下为负。小臂 左 {reading(0, "左小臂", arm - 25, arm + 25)} / 右 {reading(4, "右小臂", arm - 25, arm + 25)}（允许 {range(arm - 25, arm + 25)}）\n" +
            $"小腿 左 {reading(8, "左小腿", leg - 25, leg + 25)} / 右 {reading(12, "右小腿", leg - 25, leg + 25)}（允许 {range(leg - 25, leg + 25)}）  " +
            $"腰部正面 {reading(16, "腰部正面", waistMin, waistMax, Vector3.forward)}（{waistTarget}）";
        latestAngleIssue = issues.ToString();
    }

    private void UpdateSidePoseReadout(Frame frame)
    {
        float[] q = frame?.layout == "wrists_shanks_waist" && frame.trackerRotations?.Length == 20
            ? frame.trackerRotations : null;
        string Angle(int offset, float limit, Vector3? axis = null) =>
            q == null ? "—" : ShowSideAngle(-DownwardAngle(q, offset, axis), limit);
        string Heading(int offset)
        {
            if (q == null) return "—";
            Vector3 support = Vector3.ProjectOnPlane(TrackerRotation(q, SideSupportOffset) * Vector3.down, Vector3.up);
            Vector3 shank = Vector3.ProjectOnPlane(TrackerRotation(q, offset) * Vector3.down, Vector3.up);
            if (support.sqrMagnitude < .001f || shank.sqrMagnitude < .001f) return "—";
            return ShowSideAngle(Vector3.Angle(-support, shank), SideHeadingLimit);
        }

        string side = SideSupportOffset == 0 ? "左" : "右";
        poseReadout.text = "实时角度参考（朝上为正，模型最终按稳定窗判定）\n" +
            $"离水平  左前臂 {Angle(0, SideLevelLimit)}   右前臂 {Angle(4, SideLevelLimit)}   " +
            $"左小腿 {Angle(8, SideLevelLimit)}   右小腿 {Angle(12, SideLevelLimit)}   腰 {Angle(16, SideWaistLimit, Vector3.forward)}\n" +
            $"小腿与{side}支撑前臂反向偏差  左 {Heading(8)}   右 {Heading(12)}";
    }

    private static string ShowSideAngle(float angle, float limit)
    {
        string value = $"{angle:0.#}°";
        return Mathf.Abs(angle) <= limit ? value : $"<color=#FFC692>{value}</color>";
    }

    private string FormatSideFitReport(string report)
    {
        var readings = Regex.Matches(report,
            @"(左小臂|右小臂|左小腿|右小腿)：\s*朝向([+-]?\d+)°/倾斜(\d+)°/扭转(\d+)°(（超限）)?");
        if (readings.Count == 0) return "模型反馈\n" + report;

        string support = SideSupportOffset == 0 ? "左小臂" : "右小臂";
        int? supportHeading = null;
        foreach (Match reading in readings)
            if (reading.Groups[1].Value == support) supportHeading = int.Parse(reading.Groups[2].Value);

        var text = new StringBuilder("模型稳定窗结果（每行末尾是该传感器的判定）");
        foreach (Match reading in readings)
        {
            string label = reading.Groups[1].Value;
            int heading = int.Parse(reading.Groups[2].Value);
            int swing = int.Parse(reading.Groups[3].Value);
            int twist = int.Parse(reading.Groups[4].Value);
            bool rejected = reading.Groups[5].Success;
            string headingError = label.EndsWith("小腿") && supportHeading.HasValue
                ? $"   反向偏差 {ShowSideAngle(Mathf.Abs(Mathf.DeltaAngle(supportHeading.Value, heading)), SideHeadingLimit)}"
                : "";
            text.Append($"\n{label}   倾斜 {ShowSideAngle(swing, SideSwingLimit)}   扭转 {ShowSideAngle(twist, SideTwistLimit)}" +
                headingError + (rejected ? "   <color=#FFC692>未通过</color>" : "   通过"));
        }
        return text.ToString();
    }

    private static Quaternion TrackerRotation(float[] values, int offset) =>
        new Quaternion(values[offset], values[offset + 1], values[offset + 2], values[offset + 3]);

    private static float DownwardAngle(float[] values, int offset, Vector3? axis = null)
    {
        var rotation = TrackerRotation(values, offset);
        return Mathf.Asin(Mathf.Clamp(-(rotation * (axis ?? Vector3.down)).y, -1f, 1f)) * Mathf.Rad2Deg;
    }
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
        if (guide == null) phase.text = "正在连接官方 SlimeVR";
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
            if (guide == null) phase.text = status;
            await Task.Delay(250, token);
        }
#else
        string address = (endpoint != null ? endpoint.text :
            PlayerPrefs.GetString("FiveImuModelEndpoint", DebugEndpoint)).Trim();
        if (endpoint != null) PlayerPrefs.SetString("FiveImuModelEndpoint", address);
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

    private TMP_Text Text(Transform parent, string value, int size, Vector2 position, Vector2 dimensions, Color color)
    {
        var go = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        var rect = go.GetComponent<RectTransform>();
        rect.sizeDelta = dimensions; rect.anchoredPosition = position;
        var label = go.GetComponent<TextMeshProUGUI>();
        label.font = font; label.text = value; label.fontSize = size;
        label.color = color; label.alignment = TextAlignmentOptions.MidlineLeft;
        label.raycastTarget = false;
        return label;
    }

    private Button MakeButton(Transform parent, string title, Vector2 size, UnityEngine.Events.UnityAction action)
    {
        var go = new GameObject(title, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        go.GetComponent<RectTransform>().sizeDelta = size;
        go.GetComponent<Image>().color = new Color(.10f,.38f,.32f);
        var button = go.GetComponent<Button>();
        button.targetGraphic = go.GetComponent<Image>();
        button.onClick.AddListener(action);
        var label = Text(go.transform, title, 24, Vector2.zero, size, Color.white);
        label.alignment = TextAlignmentOptions.Center;
        return button;
    }
}
