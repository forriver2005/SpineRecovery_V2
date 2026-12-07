using System;
using System.Collections;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EVMC4U;
using SpineRecovery.App;
using UnityEngine;
using UnityEngine.SceneManagement;
using uOSC;

internal sealed class FiveImuVmcSession : MonoBehaviour
{
    internal const int Port = 39541;
    private const float FreshSeconds = 0.5f;
    private static FiveImuVmcSession instance;

    [Serializable] internal class Frame
    {
        public int frame;
        public float[] joints, rootTranslation, trackerRotations;
        public string controlMessage, layout;
        public string calibrationSyncJson;
        public ActionState actionState;
        public CalibrationState exerciseCalibration;
    }

    [Serializable] internal class ActionState
    {
        public string action, startPose;
        public int calibrationSessionId;
    }

    [Serializable] internal class CalibrationState
    {
        public string action, outcome, instruction;
        public bool active, preparing;
        public float remaining;
        public string[] results;
    }

    private readonly IPEndPoint destination = new IPEndPoint(IPAddress.Loopback, Port);
    private readonly MemoryStream packet = new MemoryStream(2048);
    private UdpClient sender;
    private ExternalReceiver receiver;
    private FiveImuVmcRetarget retarget;
    private CancellationTokenSource lifetime;
    private ClientWebSocket modelSocket;
    private Scene trainingScene;
    private string action, startPose, sessionId;
    private int calibrationSessionId;
    private int prescriptionItemNumber;
    private Frame pending, calibrationFrame;
    private int calibrationRevision;
    private int newestFrame;
    private float pendingAt, firstSentAt;

    internal bool HasAppliedPose => receiver != null && firstSentAt > 0f &&
        receiver.GetRemoteTime() >= firstSentAt && receiver.GetAvailable() > 0 &&
        receiver.HasFreshGuidanceBone(HumanBodyBones.Hips, FreshSeconds);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Initialize()
    {
        var host = new GameObject("Five IMU VMC session");
        DontDestroyOnLoad(host);
        instance = host.AddComponent<FiveImuVmcSession>();
    }

    private void Awake()
    {
        sender = new UdpClient(AddressFamily.InterNetwork);
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    internal static string ActionForScene(string scene)
    {
        var entry = TrainingActionCatalog.ForGame(scene) ?? TrainingActionCatalog.ForCoach(scene);
        if (entry != null)
        {
            // Game variants share the model calibration of their recorded coach action.
            scene = entry.Coach;
        }
        else if (scene == "SideBridgeOpposite_RingBridge_Dynamic" || scene == "SideBridgeOpposite_RingBridge_Hold30")
        {
            scene = "SideBridgeOppositePractice";
        }
        return scene switch
        {
            "DeadBugPractice" => "deadbug",
            "BirdDogPractice" => "birddog",
            "HipThrustPractice" => "hipthrust",
            "SideBridgePractice" => "sidebridge_left",
            "SideBridgeOppositePractice" => "sidebridge_right",
            "CurlUpPractice" => "crunch",
            "CatCamelPractice" => "lyingcat",
            _ => null
        };
    }

    internal static bool UsesModel(Scene scene) => ActionForScene(scene.name) != null;

    internal static bool IsReady(Scene scene) => !UsesModel(scene) ||
        (instance != null && instance.trainingScene == scene && instance.HasAppliedPose);

    // Preserve the model's accepted rest pose across coach/game transitions.
    internal static bool TryGetCalibratedHeight(Scene scene, out int revision, out float height)
    {
        revision = CalibrationRevision;
        height = 0f;
        return UsesModel(scene) && IsReady(scene) && instance.calibrationFrame != null &&
            instance.retarget != null && instance.retarget.TryMeasureHeight(instance.calibrationFrame, out height);
    }

    internal static int CalibrationRevision => instance != null ? instance.calibrationRevision : 0;

    internal static bool HasCalibration(Scene scene)
    {
        return instance != null && instance.trainingScene == scene && instance.lifetime != null;
    }

    internal static bool RequireCalibration(Component owner, Action onComplete = null)
    {
        Scene scene = owner.gameObject.scene;
        string required = ActionForScene(scene.name);
        if (required == null || IsReady(scene)) return false;
        if (instance != null)
            CoachCalibrationPanel.Show(owner, instance, required, onComplete);
        return true;
    }

    internal static CoachCalibrationPanel BeginCoachPreparation(PracticeSessionController coach,
        CoachFlowPresentation guide, Action<bool> showUser, Action onComplete)
    {
        string required = ActionForScene(coach.gameObject.scene.name);
        return CoachCalibrationPanel.ShowGuided(coach, instance, required, guide, showUser, onComplete);
    }

    internal static void OpenGameCalibration(GameWorkoutScene game, Action onComplete)
    {
        Scene scene = game.gameObject.scene;
        string required = ActionForScene(scene.name);
        if (required != null && instance != null && instance.trainingScene == scene)
            CoachCalibrationPanel.Show(game, instance, required, onComplete, returnToGame: true);
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        string required = ActionForScene(scene.name);
        var training = AppBootstrap.Instance?.Training;
        string currentSession = training?.CurrentPlan?.sessionId ??
            SpineFlowTrainingSession.CurrentMobileSessionId;
        int currentItemNumber = training?.CurrentPrescriptionItemNumber ?? 0;
        bool itemChanged = currentItemNumber != prescriptionItemNumber;
        if (required == null || required != action || currentSession != sessionId || itemChanged)
            StopReceiving(endRecording: required == null);
        sessionId = currentSession;
        prescriptionItemNumber = currentItemNumber;
        trainingScene = scene;
        receiver = null;
        retarget = null;
        pending = null;
        firstSentAt = 0;
        if (required != null)
        {
            TryBindReceiver();
            StartCoroutine(ConnectScene(scene));
        }
    }

    private IEnumerator ConnectScene(Scene scene)
    {
        // Game bootstrap installs its receiver in sceneLoaded, and EVMC4U
        // subscribes to uOSC in Start.
        yield return null;
        if (trainingScene != scene) yield break;
        if (!TryBindReceiver())
            Debug.LogError("[Five IMU] Missing patient VMC receiver in " + scene.name);

        foreach (var game in FindObjectsOfType<GameWorkoutScene>(true))
        {
            if (game.gameObject.scene != scene) continue;
            if (lifetime != null)
            {
                float deadline = Time.realtimeSinceStartup + 2f;
                while (trainingScene == scene && !HasAppliedPose &&
                       lifetime != null && Time.realtimeSinceStartup < deadline)
                    yield return null;
            }
            if (trainingScene == scene) RequireCalibration(game);
            yield break;
        }
    }

    internal bool TryBindReceiver()
    {
        if (receiver != null) return true;
        foreach (var candidate in FindObjectsOfType<ExternalReceiver>(true))
        {
            if (candidate.gameObject.scene != trainingScene || candidate.Model == null) continue;
            var animator = candidate.Model.GetComponent<Animator>();
            var server = candidate.GetComponent<uOscServer>();
            if (animator == null || !animator.isHuman || server == null) continue;

            receiver = candidate;
            retarget = new FiveImuVmcRetarget(animator, receiver);
            receiver.ConfigureCalibratedModelInput();
            server.UseLoopbackInput(Port);
            return true;
        }
        return false;
    }

    internal void StartReceiving(Uri address, ClientWebSocket connection, Frame firstFrame)
    {
        StopReceiving();
        action = firstFrame.actionState.action;
        startPose = firstFrame.actionState.startPose;
        calibrationSessionId = firstFrame.actionState.calibrationSessionId;
        calibrationFrame = firstFrame;
        calibrationRevision++;
        newestFrame = -1;
        firstSentAt = 0;
        Accept(firstFrame);
        lifetime = new CancellationTokenSource();
        _ = ReceivePoses(address, connection, lifetime.Token);
    }

    internal static async Task<Frame> ReceiveFrame(ClientWebSocket connection, byte[] buffer,
        MemoryStream message, CancellationToken token)
    {
        message.SetLength(0);
        WebSocketReceiveResult part;
        do
        {
            part = await connection.ReceiveAsync(new ArraySegment<byte>(buffer), token);
            if (part.MessageType == WebSocketMessageType.Close) throw new IOException("模型连接已关闭。");
            message.Write(buffer, 0, part.Count);
        } while (!part.EndOfMessage);
        var frame = JsonUtility.FromJson<Frame>(Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length));
        return frame;
    }

    private async Task ReceivePoses(Uri address, ClientWebSocket connection, CancellationToken token)
    {
        var buffer = new byte[65536];
        using var message = new MemoryStream();
        try
        {
            while (!token.IsCancellationRequested)
            {
                connection ??= new ClientWebSocket();
                using (connection)
                {
                    try
                    {
                        if (connection.State != WebSocketState.Open)
                            await connection.ConnectAsync(address, token);
                        if (lifetime == null || lifetime.Token != token) return;
                        modelSocket = connection;
                        while (!token.IsCancellationRequested)
                        {
                            var frame = await ReceiveFrame(connection, buffer, message, token);
                            if (lifetime == null || lifetime.Token != token) return;
                            Accept(frame);
                        }
                    }
                    catch (Exception error) when (error is WebSocketException || error is IOException || error is ArgumentException)
                    {
                        if (lifetime == null || lifetime.Token != token) return;
                        pending = null;
                        Debug.LogWarning("[Five IMU] Model socket lost: " + error.Message);
                    }
                    finally
                    {
                        if (modelSocket == connection) modelSocket = null;
                    }
                }
                connection = null;
                await Task.Delay(1000, token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private void Accept(Frame frame)
    {
        if (frame?.actionState?.action != action || frame.actionState.startPose != startPose ||
            frame.actionState.calibrationSessionId != calibrationSessionId ||
            frame.frame <= newestFrame || frame.joints?.Length != FiveImuVmcRetarget.JointCount * 4 ||
            frame.rootTranslation?.Length != 3) return;

        for (int i = 0; i < frame.joints.Length; i += 4)
        {
            var rotation = new Quaternion(frame.joints[i], frame.joints[i + 1], frame.joints[i + 2], frame.joints[i + 3]);
            float length = Quaternion.Dot(rotation, rotation);
            if (!IsFinite(length) || length < 0.000001f) return;
        }
        if (Array.Exists(frame.rootTranslation, value => !IsFinite(value))) return;
        newestFrame = frame.frame;
        FiveImuCalibrationSync.Observe(frame);
        pending = frame;
        pendingAt = Time.realtimeSinceStartup;
    }

    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

    private void LateUpdate()
    {
        if (pending == null || receiver == null || receiver.Freeze) return;
        Frame frame = pending;
        pending = null;
        float time = Time.realtimeSinceStartup;
        if (time - pendingAt > FreshSeconds) return;
        bool firstPose = firstSentAt == 0;
        packet.SetLength(0);
        retarget.Encode(frame, time, firstPose).Write(packet);
        sender.Send(packet.GetBuffer(), (int)packet.Length, destination);
        if (firstPose) firstSentAt = time;
    }

    internal void StopReceiving(bool endRecording = false)
    {
        FiveImuCalibrationSync.Clear();
        var previousLifetime = lifetime;
        var previousSocket = modelSocket;
        lifetime = null;
        modelSocket = null;
        pending = null;
        calibrationFrame = null;
        firstSentAt = 0;
        action = null;
        startPose = null;
        if (previousLifetime == null) return;
        if (endRecording && previousSocket?.State == WebSocketState.Open)
            _ = EndRecording(previousSocket, previousLifetime);
        else
        {
            previousLifetime.Cancel();
            previousLifetime.Dispose();
        }
    }

    private static async Task EndRecording(ClientWebSocket socket, CancellationTokenSource session)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            byte[] message = Encoding.UTF8.GetBytes("{\"command\":\"stopRecording\"}");
            await socket.SendAsync(new ArraySegment<byte>(message), WebSocketMessageType.Text, true, timeout.Token);
        }
        catch (Exception error) when (error is WebSocketException || error is InvalidOperationException ||
                                      error is OperationCanceledException) { }
        finally
        {
            session.Cancel();
            session.Dispose();
        }
    }

    private void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        StopReceiving();
        sender.Dispose();
        packet.Dispose();
        if (instance == this) instance = null;
    }
}
