using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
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
    internal const string ExpertModel = "expert_1m";
    private const float FreshSeconds = 0.5f;
    private const int JointCount = 24;
    private static FiveImuVmcSession instance;
    private static readonly HumanBodyBones[] ModelBones =
    {
        HumanBodyBones.Hips, HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg,
        HumanBodyBones.Spine, HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg,
        HumanBodyBones.Chest, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot,
        HumanBodyBones.UpperChest, HumanBodyBones.LeftToes, HumanBodyBones.RightToes,
        HumanBodyBones.Neck, HumanBodyBones.LeftShoulder, HumanBodyBones.RightShoulder,
        HumanBodyBones.Head, HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm,
        HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm, HumanBodyBones.LeftHand,
        HumanBodyBones.RightHand
    };

    [Serializable] internal class Frame
    {
        public int frame;
        public float[] joints, rootTranslation, trackerRotations;
        public string controlMessage, layout, model, protocolId;
        public bool postprocessingEnabled;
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

    private readonly Quaternion[] localRotations = new Quaternion[JointCount];
    private readonly Dictionary<HumanBodyBones, Vector3> birdDogPose = new Dictionary<HumanBodyBones, Vector3>();
    private float[] deadBugTrackers;
    private readonly List<HumanBodyBones> mappedBones = new List<HumanBodyBones>();
    private ExternalReceiver receiver;
    private AvatarMotionSource motionSource;
    private Animator animator;
    private SmplVrmSkinTransfer skinTransfer;
    private ExpertGrounding grounding;
    private float lastExpertPoseTime;
    private readonly float[] livePose = new float[3 + JointCount * 4];
    private Quaternion[] neutralPose;
    private float? waistRest;
    private float[] trackerRest;

    internal static ExpertGrounding BridgeSource(Animator patient) =>
        DrivesAnimator(patient) ? instance.grounding : null;
    internal static HipThrustHoldGeometry.TargetPose BridgeReference(Animator patient) =>
        BridgeSource(patient)?.BridgeRest;
    internal bool HasGrounding => grounding != null;
    private bool applyingPose, animatorWasEnabled;
    private CancellationTokenSource lifetime;
    private ClientWebSocket modelSocket;
    private Scene trainingScene;
    private string action, startPose, sessionId;
    private int calibrationSessionId;
    private int prescriptionItemNumber;
    private Frame pending;
    private int newestFrame;
    private float pendingAt;

    internal int AppliedPoseVersion { get; private set; }
    internal int CalibrationGeneration { get; private set; }
    internal bool HasAppliedPose => applyingPose && receiver != null && receiver.GetAvailable() > 0 &&
        receiver.HasFreshGuidanceBone(HumanBodyBones.Hips, FreshSeconds);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Initialize()
    {
        var host = new GameObject("Five IMU pose session");
        DontDestroyOnLoad(host);
        instance = host.AddComponent<FiveImuVmcSession>();
    }

    private void Awake()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    internal static string ActionForScene(string scene)
    {
        var training = AppBootstrap.Instance?.Training;
        if (scene == "AppShell")
            return training?.ShowingRelaxPreview == true ? training.PreviewAction : null;
        return ResolveAction(scene, training?.CurrentMovementVariant);
    }

    internal static string ResolveAction(string scene, string variant)
    {
        var lesson = TrainingActionCatalog.LessonForScene(scene);
        if (lesson != null) return lesson.ModelAction;
        var entry = TrainingActionCatalog.ForGame(scene) ?? TrainingActionCatalog.ForCoach(scene);
        if (entry != null)
        {
            // Game variants share the model calibration of their recorded coach action.
            scene = entry.Coach;
            var specific = TrainingActionCatalog.LessonForScene(scene);
            if (specific != null) return specific.ModelAction;
            var prescribed = TrainingActionCatalog.LessonForVariant(scene, variant);
            if (prescribed != null) return prescribed.ModelAction;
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

    internal static string ProtocolFor(string name) => name switch
    {
        "deadbug" => "P01", "deadbug_legs_only" => "P03",
        "birddog" => "P04", "birddog_arms_only" => "P05", "birddog_legs_only" => "P06",
        "lyingcat" => "P07", "sidebridge_left" => "P08", "sidebridge_right" => "P09",
        "crunch" => "P10", "hipthrust" => "P11", "spine_relax" => "P16",
        "curl_up_flat" => "P12",
        "dead_bug_legs_easy" => "P17",
        "side_bridge_straight_left" => "P18",
        "side_bridge_straight_right" => "P19",
        "side_leg_lift_left" => "P20",
        "side_leg_lift_right" => "P21",
        "curl_up_overhead" => "P22",
        _ => null
    };

    internal static string BaseAction(string name) => name switch
    {
        "deadbug_legs_only" => "deadbug",
        "birddog_arms_only" or "birddog_legs_only" => "birddog",
        _ => name
    };

    internal static bool UsesModel(Scene scene) => ActionForScene(scene.name) != null;

    internal static FiveImuVmcSession ForScene(Scene scene) =>
        instance != null && instance.trainingScene == scene && UsesModel(scene) ? instance : null;

    internal static bool DrivesAnimator(Animator target) => target != null && instance != null &&
        instance.applyingPose && instance.animator == target;

    internal static Dictionary<HumanBodyBones, Vector3> BirdDogCoachPose(Animator target) =>
        DrivesAnimator(target) && instance.birdDogPose.Count > 0 ? instance.birdDogPose : null;

    internal static float[] DeadBugTrackers(Animator target) =>
        DrivesAnimator(target) ? instance.deadBugTrackers : null;

    internal static bool IsReady(Scene scene) => !UsesModel(scene) ||
        (instance != null && instance.trainingScene == scene && instance.HasAppliedPose);

    internal static bool HasCalibration(Scene scene)
    {
        return instance != null && instance.trainingScene == scene && instance.lifetime != null;
    }

    internal static bool TryGetBridgeSample(Scene scene, out int calibration, out int sequence)
    {
        calibration = sequence = 0;
        if (!HasCalibration(scene) || instance.action != "hipthrust" || !instance.HasAppliedPose) return false;
        calibration = instance.calibrationSessionId;
        sequence = instance.newestFrame;
        return true;
    }

    internal static CoachCalibrationPanel BeginCoachPreparation(PracticeSessionController coach,
        CoachFlowPresentation guide, Action<bool> showUser, Action onComplete)
    {
        string required = ActionForScene(coach.gameObject.scene.name);
        return CoachCalibrationPanel.ShowGuided(coach, instance, required, guide, showUser, onComplete);
    }

    internal static void BeginGamePreparation(GameWorkoutScene game, GameFiveImuControls controls,
        TMPro.TMP_Text title, TMPro.TMP_Text hint)
    {
        Scene scene = game.gameObject.scene;
        string required = ActionForScene(scene.name);
        if (required != null && instance != null && instance.trainingScene == scene && !IsReady(scene))
            CoachCalibrationPanel.PrepareGame(game, instance, required, controls, title, hint);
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
        ReleasePoseTarget();
        sessionId = currentSession;
        prescriptionItemNumber = currentItemNumber;
        trainingScene = scene;
        receiver = null;
        motionSource = null;
        animator = null;
        skinTransfer = null;
        pending = null;
        if (required != null)
        {
            TryBindReceiver();
            StartCoroutine(ConnectScene(scene));
        }
    }

    private IEnumerator ConnectScene(Scene scene)
    {
        // Game bootstrap may install the patient receiver after this scene event.
        yield return null;
        if (trainingScene != scene) yield break;
        if (!TryBindReceiver())
            Debug.LogError("[Five IMU] Missing patient pose target in " + scene.name);
    }

    internal bool TryBindReceiver()
    {
        if (receiver != null) return true;
        foreach (var candidate in FindObjectsOfType<ExternalReceiver>(true))
        {
            if (candidate.gameObject.scene != trainingScene || candidate.Model == null) continue;
            var target = candidate.Model.GetComponent<Animator>();
            var server = candidate.GetComponent<uOscServer>();
            if (target == null || !target.isHuman || server == null) continue;

            try
            {
                skinTransfer = SmplVrmSkinTransfer.Create(target, candidate.RootPositionTransform);
            }
            catch (InvalidOperationException error)
            {
                Debug.LogError("[Five IMU] " + trainingScene.name + ": " + error.Message, candidate);
                continue;
            }

            receiver = candidate;
            animator = target;
            motionSource = receiver.GetComponent<AvatarMotionSource>();
            mappedBones.Clear();
            foreach (var bone in ModelBones)
                if (animator.GetBoneTransform(bone) != null) mappedBones.Add(bone);
            receiver.ConfigureCalibratedModelInput();
            server.UseLoopbackInput(Port);
            if (lifetime != null) BeginPoseApplication();
            return true;
        }
        return false;
    }

    internal void StartReceiving(Uri address, ClientWebSocket connection, Frame firstFrame,
        IEnumerable<Quaternion[]> hold, float? neutralWaist = null)
    {
        StopReceiving();
        BeginPoseApplication();
        action = firstFrame.actionState.action;
        waistRest = neutralWaist;
        // The first accepted frame is still in the start pose. A later scene bind may be mid-rep.
        if (firstFrame.layout == "wrists_shanks_waist" && firstFrame.trackerRotations?.Length == 20)
            trackerRest = (float[])firstFrame.trackerRotations.Clone();
        if (firstFrame.joints?.Length == JointCount * 4 && ValidRotations(firstFrame.joints))
            neutralPose = ExpertGrounding.Reference(hold, Rotations(firstFrame.joints, new Quaternion[JointCount]));
        startPose = firstFrame.actionState.startPose;
        calibrationSessionId = firstFrame.actionState.calibrationSessionId;
        CalibrationGeneration++;
        newestFrame = -1;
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
        if (frame?.actionState?.action != action || frame.model != ExpertModel ||
            frame.postprocessingEnabled || frame.protocolId != ProtocolFor(action) ||
            frame.actionState.startPose != startPose ||
            frame.actionState.calibrationSessionId != calibrationSessionId ||
            frame.frame <= newestFrame || frame.joints?.Length != JointCount * 4 ||
            frame.rootTranslation?.Length != 3) return;

        if (!ValidRotations(frame.joints)) return;
        if (Array.Exists(frame.rootTranslation, value => !IsFinite(value))) return;
        newestFrame = frame.frame;
        pending = frame;
        pendingAt = Time.realtimeSinceStartup;
    }

    internal static bool ValidRotations(float[] joints)
    {
        for (int i = 0; i < joints.Length; i += 4)
        {
            var rotation = new Quaternion(joints[i], joints[i + 1], joints[i + 2], joints[i + 3]);
            float length = Quaternion.Dot(rotation, rotation);
            if (!IsFinite(length) || length < 0.000001f) return false;
        }
        return true;
    }

    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

    private void LateUpdate()
    {
        if (pending == null || !applyingPose || receiver == null || receiver.Freeze ||
            (motionSource != null && motionSource.Freeze)) return;
        Frame frame = pending;
        pending = null;
        float time = Time.realtimeSinceStartup;
        if (time - pendingAt > FreshSeconds) return;
        birdDogPose.Clear();
        bool captureBirdDog = BaseAction(action) == "birddog" && TrainingActionCatalog.ForCoach(trainingScene.name) != null;
        Rotations(frame.joints, localRotations);
        neutralPose ??= (Quaternion[])localRotations.Clone();
        grounding ??= new ExpertGrounding(animator, skinTransfer, frame.protocolId, neutralPose, waistRest, trackerRest);
        grounding.Apply(localRotations, time - lastExpertPoseTime, WaistTilt.Tilt(frame), frame.trackerRotations);
        lastExpertPoseTime = time;
#if UNITY_ANDROID && !UNITY_EDITOR
        var training = AppBootstrap.Instance?.Training;
        if (training?.CurrentPlan != null)
        {
            grounding.CopyDisplayPose(livePose);
            training.PublishLivePose(calibrationSessionId, livePose);
        }
#endif
        if (captureBirdDog) AnatomicalMotionScoringEngine.CaptureRawPose(animator, birdDogPose);
        AppliedPoseVersion++;
        deadBugTrackers = BaseAction(action) == "deadbug" && frame.layout == "wrists_shanks_waist"
            ? frame.trackerRotations : null;
        receiver.ReportDirectModelFrame(time, mappedBones);
    }

    internal static Quaternion[] Rotations(float[] joints, Quaternion[] destination)
    {
        for (int i = 0; i < JointCount; i++)
        {
            int offset = i * 4;
            destination[i] = new Quaternion(joints[offset], joints[offset + 1],
                joints[offset + 2], joints[offset + 3]);
        }
        return destination;
    }

    private void BeginPoseApplication()
    {
        foreach (var ground in animator.GetComponentsInParent<AutoGroundRootFromAvatar>(true))
            ground.ResetGroundOffset(animator);
        animatorWasEnabled = animator.enabled;
        animator.enabled = false;
        receiver.SetDirectModelInput(true);
        applyingPose = true;
    }

    private void ReleasePoseTarget()
    {
        if (!applyingPose) return;
        applyingPose = false;
        grounding?.Dispose();
        grounding = null;
        deadBugTrackers = null;
        birdDogPose.Clear();
        skinTransfer.RestoreRoot();
        if (animator != null) animator.enabled = animatorWasEnabled;
        if (receiver != null) receiver.SetDirectModelInput(false);
        if (motionSource != null) motionSource.SetReceiverFrame(0, 0, 0, false);
    }

    internal void StopReceiving(bool endRecording = false)
    {
        var previousLifetime = lifetime;
        var previousSocket = modelSocket;
        lifetime = null;
        modelSocket = null;
        pending = null;
        ReleasePoseTarget();
        action = null;
        neutralPose = null;
        waistRest = null;
        trackerRest = null;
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
        if (instance == this) instance = null;
    }
}
