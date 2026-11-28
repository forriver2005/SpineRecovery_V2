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
    private FiveImuVmcSession poseSource;
    private TMP_FontAsset font;
    private TMP_Text message, phase, buttonLabel, poseReadout, sideFitReadout;
    private bool IsSideBridge => action == "sidebridge_left" || action == "sidebridge_right";
    private int SideSupportOffset => action == "sidebridge_left" ? 0 : 4;
    private const string PendingSideFit = "模型判定  等待校准完成\n上报结果会分左右显示每颗传感器的倾斜、扭转和超限项。";
    private TMP_InputField endpoint;
    private Button begin;
    private Action completed;
    private string action, pose, instruction;
    private ClientWebSocket socket;
    private CancellationTokenSource lifetime;
    private bool running;
    private bool attemptStarted;
    private int holdSeconds;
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

    private void Build(string modelAction, string actionName, bool isCoach, Action skipCoach, bool returnToGame)
    {
        action = modelAction;
        holdSeconds = 8;
        switch (action)
        {
            case "deadbug":
                pose = "tabletop";
                instruction = "仰卧，双臂伸直朝天，可让掌心相对。大腿竖直，双膝约 90°，小腿水平朝脚端。"; break;
            case "birddog":
                pose = "quadruped";
                instruction = "四点跪姿，手在肩下、膝在髋下。掌心贴地、手指朝前，背自然平直，先不抬手脚。"; break;
            case "lyingcat":
                pose = "quadruped";
                holdSeconds = 4;
                instruction = "四点跪姿，手在肩下、膝在髋下。掌心贴地、手指朝前，背自然平直，先不拱背。"; break;
            case "crunch":
                pose = "supine";
                instruction = "仰卧屈膝，双脚踩地，背和肩胛贴垫。双手放头后，手肘向两侧打开。"; break;
            case "sidebridge_left":
            case "sidebridge_right":
                bool right = action == "sidebridge_right";
                pose = "side_rest";
                holdSeconds = 10;
                string side = right ? "右" : "左";
                instruction = side + "侧卧，" + side + "肘在" + side + "肩下，前臂朝胸前、掌心向下。大腿与身体成直线，双膝弯约90°、小腿向后折放在垫上。上侧手贴大腿外侧，先不抬髋。"; break;
            default:
                pose = "supine";
                instruction = "仰卧屈膝，双脚踩地，背和臀贴垫。双臂贴体侧、掌心向下、手指朝脚，先不抬臀。"; break;
        }
        foreach (var text in FindObjectsOfType<TMP_Text>(true))
            if (text.font != null && text.font.HasCharacter('校')) { font = text.font; break; }
        if (font == null) font = TMP_Settings.defaultFontAsset;
        var root = new GameObject("Coach calibration", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        root.transform.SetParent(transform, false);
        uiRoot = root;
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
        Text(content.transform, instruction + $"\n保持 {holdSeconds} 秒。", IsSideBridge ? 26 : 29,
            new Vector2(0, IsSideBridge ? 222 : 155),
            new Vector2(1000, IsSideBridge ? 120 : 160), Color.white);
        string readyMessage = isCoach ? "校准通过后进入教练练习。" : "校准通过后返回游戏准备页。";
        message = Text(content.transform, "点击开始后，按上方姿势保持静止。\n" + readyMessage,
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
        endpoint.text = PlayerPrefs.GetString("FiveImuModelEndpoint", "ws://127.0.0.1:21200");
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
        begin = MakeButton(content.transform, "开始校准", new Vector2(480,76), Begin);
        begin.GetComponent<RectTransform>().anchoredPosition = new Vector2(-260, IsSideBridge ? -333 : -301);
        buttonLabel = begin.GetComponentInChildren<TMP_Text>();
        var back = MakeButton(content.transform, returnToGame ? "返回游戏" : "退出训练", new Vector2(480,76), () =>
        {
            lifetime?.Cancel();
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
                lifetime?.Cancel();
                skipCoach();
            });
            skip.GetComponent<RectTransform>().anchoredPosition = new Vector2(0, IsSideBridge ? -409 : -379);
            skip.GetComponent<Image>().color = new Color(.16f,.21f,.23f);
        }
    }
    private GameObject uiRoot;
    internal bool IsOpen => uiRoot != null && uiRoot.activeInHierarchy;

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

    private async void Begin()
    {
        if (running) return;
        running = true;
        begin.interactable = false; endpoint.interactable = false;
        lifetime?.Dispose();
        lifetime = new CancellationTokenSource();
        lifetime.CancelAfter(TimeSpan.FromMinutes(5));
        var token = lifetime.Token;
        try
        {
            UpdatePoseReadout(null);
            if (IsSideBridge) sideFitReadout.text = PendingSideFit;
            if (!poseSource.TryBindReceiver()) throw new IOException("用户角色的 VMC 接收器未就绪。");
            attemptStarted = true;
            poseSource.StopReceiving();
            phase.text = "正在连接校准服务";
            message.text = "请保持传感器连接。连接成功后开始采集起始姿势。";
            var address = new Uri(await StartModelService(token));
            lifetime.CancelAfter(TimeSpan.FromSeconds(90));
            socket = new ClientWebSocket();
            await socket.ConnectAsync(address, token);
            await Send("{\"command\":\"actionSelect\",\"action\":\"" + action + "\"}", token);
            await Send("{\"command\":\"setPoseOptions\",\"armPrior\":" + (action.StartsWith("sidebridge") ? "false" : "true") + "}", token);
            if (action == "birddog")
            {
                await Send("{\"command\":\"calibrationSessionStart\",\"name\":\"birddog\"}", token);
                await Send("{\"command\":\"birdDogStartCalibrate\"}", token);
            }
            else await Send("{\"command\":\"exerciseCalibrationStart\",\"action\":\"" + action + "\",\"startPose\":\"" + pose + "\"}", token);
            phase.text = "正在等待五路 IMU 数据";
            message.text = instruction;
            bool observedRunning = false, birdCaptureSent = false;
            float? holdStart = null;
            bool receivedTrackerAngles = false;
            string lastFitMessage = null;
            var buffer = new byte[65536];
            using var stream = new MemoryStream();
            try
            {
                while (true)
                {
                    var frame = await FiveImuVmcSession.ReceiveFrame(socket, buffer, stream, token);
                    token.ThrowIfCancellationRequested();
                    if (frame == null) continue;
                    UpdatePoseReadout(frame);
                    bool hasAngles = frame.layout == "wrists_shanks_waist" && frame.trackerRotations?.Length == 20;
                    if (hasAngles) receivedTrackerAngles = true;
                    if ((frame.controlMessage ?? "").Contains("start pose fit ("))
                        lastFitMessage = FormatFitReport(frame.controlMessage);
                    if ((frame.controlMessage ?? "").Contains(" failed:")) throw new IOException(frame.controlMessage);
                    if (action == "birddog")
                    {
                        if (!hasAngles) continue;
                        holdStart ??= Time.realtimeSinceStartup;
                        float remaining = Mathf.Max(0, holdSeconds - (Time.realtimeSinceStartup - holdStart.Value));
                        if (!birdCaptureSent)
                        {
                            phase.text = "请保持起始姿势";
                            message.text = instruction + "\n保持静止：" + Mathf.CeilToInt(remaining) + " 秒";
                            if (remaining > 0) continue;
                            await Send("{\"command\":\"birdDogBaseCalibrate\"}", token);
                            birdCaptureSent = true;
                            phase.text = "正在检查稳定窗口和安装方向";
                            message.text = "已提交五路姿态。正在检查约半秒的静止窗口、倾斜和扭转。";
                            continue;
                        }
                        if ((frame.controlMessage ?? "").Contains("未修正传感器"))
                            throw new IOException(lastFitMessage ?? frame.controlMessage);
                        if (!(frame.controlMessage ?? "").Contains("模型已从 quadruped 起始姿态重建上下文")) continue;
                        await Send("{\"command\":\"calibrationSessionEnd\"}", token);
                    }
                    else
                    {
                        var state = frame.exerciseCalibration;
                        if (state == null || state.action != action) continue;
                        if (state.active && state.outcome == "running") observedRunning = true;
                        if (!observedRunning) continue;
                        phase.text = state.preparing ? "准备姿势" : "正在校准";
                        string countdown = state.active ? "剩余 " + Mathf.CeilToInt(state.remaining) + " 秒" : "正在确认结果";
                        message.text = IsSideBridge ? countdown :
                            (string.IsNullOrEmpty(state.instruction) ? instruction : state.instruction) + "\n" + countdown;
                        if (state.outcome == "failed" || state.outcome == "cancelled")
                        {
                            string result = state.results?.Length > 0
                                ? FormatFitReport(state.results[state.results.Length - 1]) : null;
                            throw new IOException((IsSideBridge ? result ?? lastFitMessage : lastFitMessage ?? result) ??
                                (string.IsNullOrWhiteSpace(frame.controlMessage)
                                    ? "模型未接受这次起始姿势，请按上方提示重试。"
                                    : FormatFitReport(frame.controlMessage)));
                        }
                        if (state.active || state.outcome != "complete") continue;
                    }
                    phase.text = "正在同步模型姿态";
                    message.text = "起始姿势已通过，正在等待角色收到并应用模型姿态。";
                    poseSource.StartReceiving(address, socket, action, pose, frame);
                    socket = null;
                    while (!poseSource.HasAppliedPose)
                    {
                        token.ThrowIfCancellationRequested();
                        await Task.Yield();
                    }
                    if (this == null) return;
                    phase.text = "校准完成";
                    EnterPractice();
                    return;
                }
            }
            catch (OperationCanceledException) when (this != null && completed != null)
            {
                string reason = phase.text == "正在同步模型姿态" ? "校准已通过，但角色未收到模型姿态。" :
                    receivedTrackerAngles ? "已收到五路角度，但模型未返回校准结果。" :
                    "未收到五路角度。请检查 SlimeVR 的连接和角色分配。";
                throw new IOException(reason + (lastFitMessage == null ? "" : "\n" + lastFitMessage));
            }
        }
        catch (OperationCanceledException)
        {
            if (this != null && completed != null) { phase.text = "校准未完成"; message.text = "等待结果超时，请重试。"; }
        }
        catch (Exception ex)
        {
            Debug.LogWarning("Five IMU calibration: " + ex.Message);
            if (this != null && completed != null)
            {
                phase.text = "校准未完成";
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
            socket?.Dispose(); socket = null;
            if (this != null && completed != null) poseSource?.StopReceiving();
            if (this != null) { running = false; begin.interactable = true; endpoint.interactable = true; buttonLabel.text = "重新校准"; }
        }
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
    private async Task<string> StartModelService(CancellationToken token)
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        using var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
        using var activity = unity.GetStatic<AndroidJavaObject>("currentActivity");
        phase.text = "正在连接官方 SlimeVR";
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
        runtime.CallStatic("start", activity);
        while (true)
        {
            token.ThrowIfCancellationRequested();
            string status = runtime.CallStatic<string>("status");
            if (status == "ready") return PackagedEndpoint;
            if (status == "error") throw new IOException("手机模型启动失败");
            if (status.StartsWith("模型进程已停止")) throw new IOException(status);
            phase.text = status;
            await Task.Delay(250, token);
        }
#else
        string address = endpoint.text.Trim();
        PlayerPrefs.SetString("FiveImuModelEndpoint", address);
        await Task.CompletedTask;
        return address;
#endif
    }

    private Task Send(string json, CancellationToken token) =>
        socket.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(json)), WebSocketMessageType.Text, true, token);
    private void OnDestroy() { lifetime?.Cancel(); lifetime?.Dispose(); socket?.Dispose(); if (uiRoot != null) Destroy(uiRoot); }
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
