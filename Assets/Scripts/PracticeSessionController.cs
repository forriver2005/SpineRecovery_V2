using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

[DefaultExecutionOrder(20000)]
public class PracticeSessionController : MonoBehaviour
{
    public enum CoachOrientationMode
    {
        FollowUser = 0,
        AlignUserToCoach = 1
    }

    private const float DirectionLockDeadZoneDegrees = 0.25f;
    public const float DefaultMaximumLyingPlaneAlignmentOffset = 0.1f;
    private static readonly HumanBodyBones[] LyingPlaneReferenceBones =
    {
        HumanBodyBones.Hips,
        HumanBodyBones.Spine,
        HumanBodyBones.Chest,
        HumanBodyBones.UpperChest
    };

    // Practice mode drives the SEGMENTED coach (fixed playback phases with
    // parallel quality observation), not the gaming/demo CoachActionController.
    [SerializeField] private SegmentedCoachController coachActionController;
    [SerializeField] private MotionRecorder motionRecorder;

    [Header("Difficulty Selection")]
    [Tooltip("Legacy threshold panel retained only as a serialized settings source. " +
        "The panel stays disabled while coach mode uses the white relaxed preset.")]
    [SerializeField] private DifficultySelectionUI difficultySelectionUI;
    [SerializeField] private DifficultySettings difficultySettings;
    [SerializeField] private DifficultyLevel defaultDifficulty = DifficultyLevel.Relaxed;
    [SerializeField] private PoseScorer poseScorer;
    [SerializeField] private DeadBugStartMenuController presentationController;

    [Header("Play Button Integration")]
    [Tooltip("场景中的播放按钮（可选）- 如果配置，会自动添加点击事件")]
    [SerializeField] private Button scenePlayButton;

    [Header("Coach Mode Introduction")]
    [Tooltip("Serializes the coach, user-model and ready-countdown voice prompts.")]
    [SerializeField] private VoicePromptManager voicePromptManager;
    [Header("Coach lesson preview")]
    [SerializeField] [Min(0.1f)] private float demonstrationPreviewSeconds = 30f;
    [Tooltip("The world-space Coach label that follows the coach avatar's visibility.")]
    [SerializeField] private GameObject coachLabel;

    [Header("Avatar Direction")]
    [Tooltip("A: coach follows the user's display heading. B: user display aligns to the authored coach view.")]
    [SerializeField] private CoachOrientationMode orientationMode =
        CoachOrientationMode.FollowUser;
    [SerializeField] private float coachFollowRotationSpeed = 5f;
    [SerializeField] private TMP_FontAsset orientationFont;
    [Tooltip("Keep the user avatar's rendered direction aligned with the coach " +
        "inside their shared camera-facing presentation space, independent of " +
        "the tracked person's room heading.")]
    [SerializeField] private bool alignUserDirectionToCoachOnStart = true;
    [Tooltip("Wait until the tracked user's torso is in the horizontal exercise " +
        "preparation pose before changing the rendered avatar direction. This " +
        "prevents a standing user from being forced into the coach's lying pose.")]
    [SerializeField] private bool requirePreparationPoseBeforeDirectionLock = true;
    [Tooltip("Largest torso tilt away from horizontal that still counts as a " +
        "ready Dead Bug or Bird Dog preparation pose.")]
    [Range(5f, 60f)]
    [SerializeField] private float preparationMaximumTorsoTiltDegrees = 45f;
    [Tooltip("Minimum overhead hand reach for Dead Bug, measured in torso lengths.")]
    [Min(0f)]
    [SerializeField] private float preparationMinimumHandReachRatio = 0.1f;
    [Tooltip("Minimum downward hand/knee reach for Bird Dog, measured in torso lengths.")]
    [Min(0f)]
    [SerializeField] private float preparationMinimumSupportDropRatio = 0.1f;
    [Tooltip("How long the relaxed preparation pose must remain detected before " +
        "direction alignment is captured.")]
    [Min(0f)]
    [SerializeField] private float preparationPoseHoldSeconds = 0.3f;
    [Tooltip("Brief pose-tracking dropouts shorter than this do not discard the " +
        "accumulated preparation confirmation.")]
    [Min(0f)]
    [SerializeField] private float preparationPoseGraceSeconds = 0.15f;
    [Tooltip("The VMC receiver that drives the user avatar. It is resolved " +
        "automatically from MotionRecorder when left empty.")]
    [SerializeField] private AvatarMotionSource userTrackerReceiver;
    [Tooltip("Maximum time without Humanoid bone packets before Tracker data " +
        "is considered unavailable. Direction lock never runs without it.")]
    [Min(0f)]
    [SerializeField] private float trackerDataTimeoutSeconds = 0.35f;
    [Tooltip("Maximum one-time vertical correction applied to the coach after " +
        "both lying torso planes are measured. This keeps different avatar rigs " +
        "on the same visible floor without affecting the standing introduction.")]
    [Min(0f)]
    [SerializeField] private float maximumLyingPlaneAlignmentOffset =
        DefaultMaximumLyingPlaneAlignmentOffset;

    [Header("Completion Controls")]
    [Tooltip("Wait for the tracked user's torso to become upright before moving " +
        "the four completion controls into the current headset view.")]
    [SerializeField] private bool requireUprightPoseForCompletionControls = true;
    [Tooltip("Largest torso tilt away from gravity-up that still counts as " +
        "upright for completion interaction.")]
    [Range(5f, 60f)]
    [SerializeField] private float completionMaximumTorsoTiltDegrees = 35f;
    [Tooltip("How long the user's torso must remain upright before the controls " +
        "are recentered.")]
    [Min(0f)]
    [SerializeField] private float completionUprightHoldSeconds = 0.4f;

    // 是否已经配置过难度
    private DisplayYawRestore displayYawRestore;
    private DisplayYawRestore userDisplayYawRestore;
    private float coachDisplayYaw;
    private float initialCoachDisplayYaw;
    private bool initialCoachViewPending;
    private Animator initialViewCoach;
    private float preparationCoachScale = 1f;
    private float userDisplayYaw;
    private bool aligningInitialUserYaw;
    private enum FollowHeadingAxis { None, Upright, Headward }
    private FollowHeadingAxis followHeadingAxis;
    private FollowHeadingAxis pendingFollowAxis;
    private float pendingFollowYaw;
    private float pendingFollowSeconds;
    private float acceptedFollowYaw;
    private bool hasFollowTarget;
    private bool difficultyConfigured;
    private string coachingDifficultyKey = "simple";
    private bool practiceRunning;
    private Transform avatarDirectionReference;
    private bool preparationDirectionAlignmentActive;
    private bool hasAlignedDuringPreparation;
    private bool hasLockedUserRotation;
    private float preparationPoseReadySeconds;
    private float preparationPoseMissSeconds;
    private float secondsSinceFreshTrackerBones = float.PositiveInfinity;
    private bool waitingForCompletionUprightPose;
    private float completionUprightReadySeconds;
    private float completionWaitElapsed;
    private Quaternion lockedUserRotationInReference = Quaternion.identity;
    private float lockedCoachVerticalAlignmentOffset;
    private Transform directionLockedUserRoot;
    private Transform directionLockedUserOriginalParent;
    private Quaternion userLocalRotationBeforeDirectionLock = Quaternion.identity;
    private bool hasUserRotationBeforeDirectionLock;
    private Transform authoredCoachRoot;
    private Quaternion authoredCoachLocalRotation = Quaternion.identity;
    private bool hasAuthoredCoachRotation;
    private GameObject orientationSelectionRoot;
    private bool trainingPlaybackStarted;
    private bool coachResultFinalized;
    private float introductionWaitElapsed;
    private int introductionGeneration;
    private bool introductionVoiceFinished;
    private bool introductionDemonstrationFinished;
    private bool lessonCountdownStarted;
    private CoachFlowPresentation flowPresentation;
    private CoachCalibrationPanel preparationCalibration;
    private Renderer[] introductionCoachRenderers = System.Array.Empty<Renderer>();
    private Renderer[] introductionUserRenderers = System.Array.Empty<Renderer>();
    private readonly Dictionary<Renderer, bool> introductionRendererStates =
        new Dictionary<Renderer, bool>();
    private bool introductionCoachLabelStateCaptured;
    private bool introductionCoachLabelWasActive;
    private Transform authoredScaleUserRoot;
    private Vector3 authoredUserLocalScale;
    private bool hasAuthoredUserLocalScale;
    private Canvas coachOverlayCanvas;
    private RectTransform coachOverlayRect;
    private TMP_Text coachOverlayText;
    private bool coachOverlayVisibleRequested;
    private Renderer[] coachOverlayRenderers;
    private Camera coachOverlayCamera;

    public bool IsLyingOverheadPresentationReady =>
        SupportsLyingDirectionPresentation() &&
        IsCoachLyingPresentationReady() &&
        ShouldUseLyingOverheadPresentation(
            practiceRunning,
            hasLockedUserRotation,
            coachActionController != null,
            coachActionController != null
                ? coachActionController.CurrentSegmentKind
                : TrainingSegmentKind.Preparation);

    /// <summary>
    /// The lying presentation is a camera composition choice, not a readiness
    /// gate. Start it with the coach introduction/playback so recorded Dead Bug
    /// and Bird Dog demonstrations already have the mild top-down view.
    /// User pose detection and A/B display-direction alignment remain separate.
    /// </summary>
    public bool IsLyingOverheadPresentationActive
    {
        get
        {
            if (!SupportsLyingDirectionPresentation() ||
                !practiceRunning ||
                motionRecorder == null ||
                motionRecorder.CoachAnimator == null)
            {
                return false;
            }

            return !trainingPlaybackStarted ||
                coachActionController == null ||
                coachActionController.CurrentSegmentKind != TrainingSegmentKind.Finish;
        }
    }
    public Transform LyingPresentationAnchor =>
        motionRecorder != null && motionRecorder.CoachAnimator != null
            ? motionRecorder.CoachAnimator.transform
            : null;
    public float LyingCoachVerticalAlignmentOffset =>
        hasLockedUserRotation
            ? lockedCoachVerticalAlignmentOffset
            : 0f;

    public static bool ShouldUseLyingOverheadPresentation(
        bool isPracticeRunning,
        bool hasLockedReadyUserDirection,
        bool hasCoachPlayback,
        TrainingSegmentKind currentSegmentKind)
    {
        return isPracticeRunning &&
            hasLockedReadyUserDirection &&
            hasCoachPlayback &&
            currentSegmentKind != TrainingSegmentKind.Finish;
    }

    private void Awake()
    {
        // 自动查找组件
        if (difficultySelectionUI == null)
        {
            difficultySelectionUI = FindObjectOfType<DifficultySelectionUI>(true);
        }

        if (poseScorer == null)
        {
            poseScorer = FindObjectOfType<PoseScorer>();
        }

        if (difficultySettings == null && difficultySelectionUI != null)
        {
            difficultySettings = difficultySelectionUI.Settings;
        }

        displayYawRestore = gameObject.AddComponent<DisplayYawRestore>();
        userDisplayYawRestore = gameObject.AddComponent<DisplayYawRestore>();
        ApplyDefaultDifficulty();
        SpineFlowTrainingSession.MobileSessionAccepted += ApplyPlannedTrainingVolume;
        CoachEventBus.CoachSessionCompleted += HandleCoachTimelineCompleted;
        CoachEventBus.CoachHardStopRequested += HandleLessonHardStop;
        ApplyPlannedTrainingVolume();
        DisableLegacyDifficultySelectionPanel();

        ResolvePresentationController();
        ResolveVoicePromptManager();
        ResolveCoachLabel();
        EnsureCoachOverlayLabel();
        EnsureCoachFlowPresentation();
        ResolveUserTrackerReceiver();
        CaptureAuthoredUserScale();
        CaptureAuthoredCoachRotation();
        DisableTrackerRootScaleSynchronization();

        if (coachActionController != null)
        {
            coachActionController.OnAllComplete += HandlePracticeCompleted;
        }

        // 如果配置了场景播放按钮，绑定点击事件
        if (scenePlayButton != null)
        {
            scenePlayButton.onClick.AddListener(OnScenePlayButtonClicked);
        }
    }

    private void Start()
    {
        string scene = gameObject.scene.name;
        bool tutorial = CoachModeNavigation.ConsumeTutorial(scene, out string difficulty);
        if (!tutorial && !IsCurrentCoachScene(scene)) return;
        orientationMode = CoachOrientationMode.FollowUser;
        if (tutorial) SetCoachingDifficultyKey(difficulty);
        StartPractice();
    }

    public static bool IsCurrentCoachScene(string scene)
    {
        if (scene.StartsWith("male", System.StringComparison.Ordinal)) scene = scene.Substring(4);
        return scene == "DeadBugPractice" || scene == "BirdDogPractice" ||
            scene == "HipThrustPractice" || scene == "SideBridgePractice" ||
            scene == "SideBridgeOppositePractice" ||
            scene == "CatCamelPractice" || scene == "CurlUpPractice";
    }

    private void OnDestroy()
    {
        SpineFlowTrainingSession.MobileSessionAccepted -= ApplyPlannedTrainingVolume;
        CoachEventBus.CoachSessionCompleted -= HandleCoachTimelineCompleted;
        CoachEventBus.CoachHardStopRequested -= HandleLessonHardStop;
        CancelPracticeIntroduction(false);
        ResetUserDirectionLock();
        DestroyOrientationSelection();

        if (coachActionController != null)
        {
            coachActionController.OnAllComplete -= HandlePracticeCompleted;
        }

        if (scenePlayButton != null)
        {
            scenePlayButton.onClick.RemoveListener(OnScenePlayButtonClicked);
        }
    }

#if UNITY_EDITOR
    private void Update()
    {
        // Fast local loop for the VMC simulator. Production/XR keeps the normal
        // Play -> difficulty selection -> automatic training flow.
        if (Input.GetKeyDown(KeyCode.F8) && !practiceRunning)
        {
            StartPracticeDirectly();
        }
        else if (Input.GetKeyDown(KeyCode.F7) && practiceRunning)
        {
            poseScorer?.BeginEditorGuidanceCheckpoint();
        }
        else if (Input.GetKeyDown(KeyCode.F9) && practiceRunning)
        {
            StopPractice();
        }
    }
#endif

    private void LateUpdate()
    {
        if (MobileCoachControls.IsPaused)
        {
            if (practiceRunning) ApplyDisplayOrientation(0f);
            return;
        }
        PreserveAuthoredUserScale();
        UpdateUserTrackerFreshness(Time.unscaledDeltaTime);
        UpdateCompletionPostureGate(Time.unscaledDeltaTime);
        ResolvePresentationController();
        presentationController?.UpdatePracticeCompletionGate(Time.unscaledDeltaTime);
        UpdateCoachOverlayLabel();

        if (!practiceRunning)
        {
            return;
        }

        ApplyDisplayOrientation(Time.unscaledDeltaTime);
    }

    private void ApplyDisplayOrientation(float deltaTime)
    {
        if (motionRecorder == null || motionRecorder.UserAnimator == null ||
            motionRecorder.CoachAnimator == null || displayYawRestore == null) return;
        Animator user = motionRecorder.UserAnimator;
        Animator coach = motionRecorder.CoachAnimator;
        // Sample the source pose, never the display correction from a previous call.
        displayYawRestore.Restore();
        userDisplayYawRestore.Restore();
        if (avatarDirectionReference == null)
            avatarDirectionReference = FindSharedDisplayReference(user.transform, coach.transform);
        // Use the presentation floor, independent of the camera's tilt.
        Vector3 up = avatarDirectionReference != null ? avatarDirectionReference.up : ResolveWorldUp();
        if (aligningInitialUserYaw && initialViewCoach != CoachAvatarVisual.VisibleAnimator(coach))
            initialCoachViewPending = true;
        if (initialCoachViewPending && !InitializeCoachView(coach, up)) return;
        bool allowPreparationZoom = !trainingPlaybackStarted && deltaTime > 0f;
        bool showCorrection = flowPresentation != null && flowPresentation.ShouldMagnifyPreparationCorrection;
        preparationCoachScale = allowPreparationZoom
            ? Mathf.MoveTowards(preparationCoachScale, showCorrection ? 1.38f : 1f, 2.4f * deltaTime)
            : 1f;
        if (preparationCoachScale > 1f)
        {
            if (userDisplayYaw != 0f)
                userDisplayYawRestore.Apply(user.transform, up, userDisplayYaw);
            displayYawRestore.ApplyScale(coach.transform, preparationCoachScale, up, coachDisplayYaw);
            return;
        }
        if (orientationMode == CoachOrientationMode.FollowUser)
        {
            if (deltaTime > 0f)
            {
                bool fresh = aligningInitialUserYaw
                    ? FiveImuVmcSession.IsReady(gameObject.scene)
                    : (poseScorer != null ? poseScorer.HasFreshGuidanceInput : HasFreshUserTrackerData());
                if (fresh && TryGetFollowHeadings(user, coach, up, out Vector3 userDirection,
                        out Vector3 coachDirection, out FollowHeadingAxis axis) &&
                    TryCalculateYawAlignmentDegrees(coachDirection, userDirection, up, out float targetYaw))
                {
                    if (aligningInitialUserYaw)
                        AlignInitialUserYaw(initialCoachDisplayYaw - targetYaw, deltaTime);
                    else
                        UpdateFollowYaw(axis, Mathf.DeltaAngle(0f, targetYaw + userDisplayYaw), deltaTime);
                }
                else
                    ResetFollowHeadingAcquisition();
            }
            if (userDisplayYaw != 0f)
                userDisplayYawRestore.Apply(user.transform, up, userDisplayYaw);
            displayYawRestore.Apply(coach.transform, up, coachDisplayYaw);
            return;
        }

        ResolveAvatarDirectionReference(user, coach);
        if (avatarDirectionReference == null) return;
        if (!TryGetComparableHeadings(user, coach, avatarDirectionReference.up,
                out Vector3 userHeading, out Vector3 coachHeading)) return;
        if (!TryCalculateYawAlignmentDegrees(coachHeading, userHeading,
                avatarDirectionReference.up, out float coachToUser)) return;
        displayYawRestore.Apply(user.transform, avatarDirectionReference.up, -coachToUser);
    }

    private bool InitializeCoachView(Animator coach, Vector3 up)
    {
        // Capture once from the exercise pose, before a tracker heading can move it.
        coach.GetComponent<CoachAvatarVisual>()?.SyncPose();
        Animator visibleCoach = CoachAvatarVisual.VisibleAnimator(coach);
        if (CoachAvatarPicker.UsesReplacement && visibleCoach == coach) return false;
        if (Camera.main == null || !TryGetFollowTorsoDirection(coach, out Vector3 torso) ||
            SelectFollowHeadingAxis(torso, torso, up, FollowHeadingAxis.None) != FollowHeadingAxis.Headward ||
            !CoachingActionLibrary.TryGetPracticeViewDirection(visibleCoach, gameObject.scene.name, up,
                out Vector3 viewDirection)) return false;
        Vector3 toCamera = Camera.main.transform.position -
            coach.GetBoneTransform(HumanBodyBones.Hips).position;
        if (!TryCalculateYawAlignmentDegrees(viewDirection, toCamera, up, out initialCoachDisplayYaw))
            return false;
        coachDisplayYaw = initialCoachDisplayYaw;
        initialViewCoach = visibleCoach;
        initialCoachViewPending = false;
        return true;
    }

    private void CaptureAuthoredCoachRotation()
    {
        authoredCoachRoot = motionRecorder != null && motionRecorder.CoachAnimator != null
            ? motionRecorder.CoachAnimator.transform
            : null;
        if (authoredCoachRoot == null)
        {
            return;
        }

        authoredCoachLocalRotation = authoredCoachRoot.localRotation;
        hasAuthoredCoachRotation = true;
    }

    private void RestoreAuthoredCoachRotation()
    {
        if (hasAuthoredCoachRotation && authoredCoachRoot != null)
        {
            authoredCoachRoot.localRotation = authoredCoachLocalRotation;
        }
    }

    private void FollowUserDisplayDirection(float deltaTime)
    {
        if (motionRecorder == null || motionRecorder.UserAnimator == null ||
            motionRecorder.CoachAnimator == null)
        {
            return;
        }

        ResolveAvatarDirectionReference(
            motionRecorder.UserAnimator,
            motionRecorder.CoachAnimator);
        if (avatarDirectionReference == null ||
            !TryGetComparableHeadings(
                motionRecorder.UserAnimator, motionRecorder.CoachAnimator,
                avatarDirectionReference.up, out Vector3 userHeading, out Vector3 coachHeading))
        {
            return;
        }

        Vector3 userInReference = avatarDirectionReference.InverseTransformDirection(userHeading);
        Vector3 coachInReference = avatarDirectionReference.InverseTransformDirection(coachHeading);
        if (!TryCalculateYawAlignmentDegrees(
                coachInReference,
                userInReference,
                Vector3.up,
                out float correctionDegrees))
        {
            return;
        }

        Transform coachRoot = motionRecorder.CoachAnimator.transform;
        Quaternion target = Quaternion.AngleAxis(
            correctionDegrees,
            avatarDirectionReference.up) * coachRoot.rotation;
        float smooth = 1f - Mathf.Exp(-Mathf.Max(0.1f, coachFollowRotationSpeed) *
            Mathf.Max(0f, deltaTime));
        coachRoot.rotation = Quaternion.Slerp(coachRoot.rotation, target, smooth);
    }

    private void CaptureAuthoredUserScale()
    {
        Animator userAnimator = motionRecorder != null
            ? motionRecorder.UserAnimator
            : null;
        if (userAnimator == null)
        {
            return;
        }

        authoredScaleUserRoot = userAnimator.transform;
        authoredUserLocalScale = authoredScaleUserRoot.localScale;
        hasAuthoredUserLocalScale = true;
    }

    private void PreserveAuthoredUserScale()
    {
        DisableTrackerRootScaleSynchronization();
        if (!hasAuthoredUserLocalScale || authoredScaleUserRoot == null)
        {
            CaptureAuthoredUserScale();
        }

        if (hasAuthoredUserLocalScale && authoredScaleUserRoot != null)
        {
            authoredScaleUserRoot.localScale = authoredUserLocalScale;
        }
    }

    private void DisableTrackerRootScaleSynchronization()
    {
        if (userTrackerReceiver == null)
        {
            ResolveUserTrackerReceiver();
        }

        if (userTrackerReceiver == null)
        {
            return;
        }

        userTrackerReceiver.RootScaleOffsetSynchronize = false;
        userTrackerReceiver.SyncCalibrationModeWithScaleOffsetSynchronize = false;
    }

    /// <summary>
    /// 场景播放按钮点击事件
    /// </summary>
    private void OnScenePlayButtonClicked()
    {
        if (!difficultyConfigured)
        {
            // 第一次点击：显示难度选择界面
            ApplyDefaultDifficulty();
            StartPractice();
        }
        else
        {
            // 已配置难度，直接开始练习
            StartPractice();
        }
    }

    /// <summary>
    /// 显示难度选择界面
    /// </summary>
    private void ApplyDefaultDifficulty()
    {
        string prescribed = SpineRecovery.App.AppBootstrap.Instance?.Training.CurrentPrescriptionDifficulty;
        if (prescribed != null)
            defaultDifficulty = prescribed == "simple" ? DifficultyLevel.Relaxed : prescribed == "hard" ? DifficultyLevel.Strict : DifficultyLevel.Medium;
        DifficultyConfig config = difficultySettings != null
            ? difficultySettings.GetConfig(defaultDifficulty)
            : DifficultySettings.CreateBuiltInConfig(defaultDifficulty);
        coachingDifficultyKey = defaultDifficulty == DifficultyLevel.Strict ? "hard" :
            defaultDifficulty == DifficultyLevel.Medium ? "standard" : "simple";
        if (poseScorer != null)
        {
            poseScorer.SetCoachingDifficultyKey(coachingDifficultyKey);
            poseScorer.SetStabilityDifficulty(config);
            poseScorer.SetScoringDifficulty(config);
        }

        DifficultySettings.CurrentDifficulty = defaultDifficulty;
        difficultyConfigured = true;
        Debug.Log(
            $"PracticeSessionController: coach mode uses the fixed " +
            $"{DifficultySettings.GetDifficultyName(defaultDifficulty)} threshold preset.",
            this);
    }

    public void SetCoachingDifficultyKey(string key)
    {
        string prescribed = SpineRecovery.App.AppBootstrap.Instance?.Training.CurrentPrescriptionDifficulty;
        coachingDifficultyKey = prescribed ?? (string.IsNullOrEmpty(key) ? "standard" : key);
        if (poseScorer == null) poseScorer = FindObjectOfType<PoseScorer>(true);
        if (poseScorer != null) poseScorer.SetCoachingDifficultyKey(coachingDifficultyKey);
    }

    /// <summary>
    /// 难度确认后的回调 - 应用难度设置并开始练习
    /// </summary>
    private void OnDifficultyConfirmed()
    {
        if (difficultySelectionUI != null && poseScorer != null)
        {
            // 获取用户选择的难度配置
            DifficultyConfig stabilityConfig = difficultySelectionUI.GetStabilityConfig();
            DifficultyConfig scoringConfig = difficultySelectionUI.GetScoringConfig();

            // 应用到PoseScorer
            poseScorer.SetStabilityDifficulty(stabilityConfig);
            poseScorer.SetScoringDifficulty(scoringConfig);

            Debug.Log($"PracticeSessionController: 难度已应用 - " +
                      $"稳定性={DifficultySettings.GetDifficultyName(difficultySelectionUI.GetSelectedStabilityLevel())}, " +
                      $"评分={DifficultySettings.GetDifficultyName(difficultySelectionUI.GetSelectedScoringLevel())}");
        }

        // 标记已配置难度
        difficultyConfigured = true;

        // Difficulty selection only configures the session. The user starts the
        // coach demonstration explicitly with the Play button.
    }

    /// <summary>
    /// 开始练习（可被外部UI按钮调用）
    /// </summary>
    public void StartPractice()
    {
        if (SpineRecovery.App.AppBootstrap.Instance?.Training.AllowsPrescriptionCoach(gameObject.scene.name) == false)
            return;
        if (!difficultyConfigured)
        {
            // 还没配置难度，显示难度选择界面
            ApplyDefaultDifficulty();
            StartPracticeDirectly();
        }
        else
        {
            // 已配置难度，直接开始练习
            StartPracticeDirectly();
        }
    }

    /// <summary>
    /// 直接开始练习（不显示难度选择界面）
    /// </summary>
    private void StartPracticeDirectly()
    {
        SpineFlowTrainingSession.RefreshMobileLaunchFromIntent();
        if (this == null) return;
        if (practiceRunning)
        {
            return;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (PlayerPrefs.GetInt("FiveImuCoachCalibrationDebug") != 0 &&
            FiveImuVmcSession.RequireCalibration(this, StartPracticeDirectly)) return;
#endif

        DestroyOrientationSelection();

        if (motionRecorder == null || coachActionController == null)
        {
            Debug.LogError("PracticeSessionController references are missing.");
            return;
        }

        if (authoredCoachRoot == null)
        {
            CaptureAuthoredCoachRotation();
        }

        ResolvePresentationController();
        presentationController?.BeginPracticePlaybackPresentation();
        ResolveVoicePromptManager();

        CancelCompletionPostureGate();
        practiceRunning = true;
        trainingPlaybackStarted = false;
        coachResultFinalized = false;
        Debug.Log(
            "PracticeSessionController: starting coach-mode introduction.",
            this);
        ResetUserDirectionLock();
        initialCoachViewPending = orientationMode == CoachOrientationMode.FollowUser;
        aligningInitialUserYaw = orientationMode == CoachOrientationMode.FollowUser &&
            FiveImuVmcSession.UsesModel(gameObject.scene);
        if (!FiveImuVmcSession.IsReady(gameObject.scene))
            CoachCalibrationPanel.WarmUpModel();
        ApplyPlannedTrainingVolume();
        Debug.Log(
            $"PracticeSessionController: using {(SpineFlowTrainingSession.HasMobileSession ? "mobile" : "scene")} " +
            $"coach volume {coachActionController.TotalSets} sets x " +
            $"{coachActionController.RepetitionsPerSet} reps.",
            this);

        if (PracticeSceneController.ConsumeSkipLessonOnNextLoad())
        {
            // "再学一次" keeps the preparation/countdown and starts the
            // four-repetition coach timeline without replaying the separate
            // coach-only lesson preview.
            BeginLessonCountdown();
        }
        else
        {
            BeginPracticeIntroduction();
        }
    }

    private void ApplyPlannedTrainingVolume()
    {
        if (coachActionController == null || coachActionController.HasStarted)
        {
            return;
        }

        var volume = SpineFlowTrainingSession.GetPlannedTrainingVolume("coach", 1, 4);
        coachActionController.SetTrainingVolume(volume.sets, volume.repetitionsPerSet);
        coachActionController.SetPrescribedHoldSeconds(-1);
    }

    private void BeginPracticeIntroduction()
    {
        int generation = ++introductionGeneration;
        introductionWaitElapsed = 0f;
        introductionVoiceFinished = false;
        introductionDemonstrationFinished = false;
        lessonCountdownStarted = false;
        CaptureIntroductionRendererStates();
        FindObjectOfType<CoachSetProgressUI>()?.ShowLessonStage("动作讲解");
        flowPresentation?.ShowLessonStage(true);
        // During the lesson the coach is the only avatar on screen. The
        // tracked-user model returns for formal patient playback.
        ShowCoachIntroductionStage();

        bool demonstrationStarted = coachActionController != null &&
            coachActionController.PlayDemonstrationPreview(
                demonstrationPreviewSeconds,
                () =>
                {
                    if (generation != introductionGeneration || !practiceRunning)
                    {
                        return;
                    }

                    introductionDemonstrationFinished = true;
                    TryFinishSynchronizedIntroduction(generation);
                },
                () => voicePromptManager?.PlayLessonSecondPart());
        if (!demonstrationStarted)
        {
            introductionDemonstrationFinished = true;
        }

        if (voicePromptManager != null)
        {
            voicePromptManager.StopAll();
            if (voicePromptManager.PlayPracticeIntroduction(
                ShowCoachIntroductionStage,
                ShowCoachIntroductionStage,
                ShowCoachIntroductionStage,
                () =>
                {
                    if (generation != introductionGeneration || !practiceRunning)
                    {
                        return;
                    }

                    introductionVoiceFinished = true;
                    TryFinishSynchronizedIntroduction(generation);
                }))
            {
                TryFinishSynchronizedIntroduction(generation);
                return;
            }
        }

        Debug.LogWarning(
            "PracticeSessionController could not start the voice introduction; " +
            "formal playback will begin with both avatars visible.",
            this);
        introductionVoiceFinished = true;
        TryFinishSynchronizedIntroduction(generation);
    }

    private void TryFinishSynchronizedIntroduction(int generation)
    {
        if (generation != introductionGeneration || !practiceRunning ||
            trainingPlaybackStarted || lessonCountdownStarted ||
            !introductionVoiceFinished || !introductionDemonstrationFinished)
        {
            return;
        }

        BeginLessonCountdown();
    }

    private void BeginLessonCountdown()
    {
        if (!practiceRunning || trainingPlaybackStarted || lessonCountdownStarted) return;
        lessonCountdownStarted = true;
        flowPresentation?.ShowLessonStage(false);
        coachActionController.CancelDemonstrationPreview();
        FindObjectOfType<CoachSetProgressUI>()?.ShowLessonStage("准备跟练");
        if (!FiveImuVmcSession.IsReady(gameObject.scene))
        {
            CaptureIntroductionRendererStates();
            ShowCoachIntroductionStage();
            preparationCalibration = FiveImuVmcSession.BeginCoachPreparation(this, flowPresentation,
                showUser =>
                {
                    if (showUser) ShowBothIntroductionStage();
                    else ShowCoachIntroductionStage();
                }, () =>
                {
                    preparationCalibration = null;
                    BeginFormalPracticePlayback();
                });
            return;
        }

        RestoreIntroductionRendererStates();
        if (voicePromptManager != null) voicePromptManager.PlayLessonCountdown(BeginFormalPracticePlayback);
        else BeginFormalPracticePlayback();
    }

    /// <summary>
    /// Skips the demonstration and advances to the shared preparation stage.
    /// </summary>
    public void SkipPracticeIntroduction()
    {
        if (!practiceRunning || trainingPlaybackStarted || lessonCountdownStarted)
        {
            return;
        }

        introductionGeneration++;
        introductionVoiceFinished = true;
        introductionDemonstrationFinished = true;
        voicePromptManager?.CancelPracticeIntroduction();
        voicePromptManager?.StopAll();
        BeginLessonCountdown();
    }

    private void BeginFormalPracticePlayback()
    {
        if (!practiceRunning || trainingPlaybackStarted)
        {
            return;
        }

        RestoreIntroductionRendererStates();
        flowPresentation?.ShowLessonStage(false);
        // The coach name remains visible during formal training, as in the
        // authored coach-mode scene. Introduction stages may hide it briefly.
        ResolveCoachLabel();
        if (coachLabel != null)
        {
            coachLabel.SetActive(true);
        }
        SetCoachOverlayVisible(true);
        trainingPlaybackStarted = true;
        Debug.Log(
            "PracticeSessionController: introduction complete; starting formal training.",
            this);
        SpineFlowTrainingSession.BeginCoachTraining();
        if (poseScorer != null)
        {
            poseScorer.BeginTrainingMeasurement();
        }

        // The coach backend must validate and accept the action before a
        // replay session exists. ReplayRecorder then captures frame zero in
        // LateUpdate, after this frame's Animator/tracking evaluation.
        if (!coachActionController.TryPlayAction1(out string actionStartError))
        {
            practiceRunning = false;
            trainingPlaybackStarted = false;
            poseScorer?.StopTrainingMeasurement();
            SpineFlowTrainingSession.EndCoachTraining(
                poseScorer != null ? poseScorer.SessionScores : null,
                poseScorer != null ? poseScorer.MaximumUserMotionDegrees : 0f,
                poseScorer != null ? poseScorer.MaximumCoachMotionDegrees : 0f,
                coachActionController != null
                    ? coachActionController.CompletedRepetitions
                    : 0,
                CoachTimelineStatus.Interrupted,
                CoachEndReason.TechnicalError);
            coachResultFinalized = true;
            Debug.LogError(
                $"Practice action failed to start; replay was not created: {actionStartError}",
                this);
            return;
        }

        if (!motionRecorder.TryBeginRecording(out string recordingError))
        {
            coachActionController.StopTimeline(
                CoachTimelineStatus.Interrupted,
                CoachEndReason.TechnicalError);
            poseScorer?.StopTrainingMeasurement();
            coachActionController.ReturnIdle();
            Debug.LogError(
                $"Practice recording failed to start: {recordingError}",
                this);
            return;
        }

    }

    private void CaptureIntroductionRendererStates()
    {
        RestoreIntroductionRendererStates();

        Animator coachAnimator = motionRecorder != null
            ? motionRecorder.CoachAnimator
            : null;
        Animator userAnimator = motionRecorder != null
            ? motionRecorder.UserAnimator
            : null;
        introductionCoachRenderers = GetAvatarRenderers(coachAnimator);
        introductionUserRenderers = GetAvatarRenderers(userAnimator);

        RememberRendererStates(introductionCoachRenderers);
        RememberRendererStates(introductionUserRenderers);
        ResolveCoachLabel();
        if (coachLabel != null)
        {
            introductionCoachLabelWasActive = coachLabel.activeSelf;
            introductionCoachLabelStateCaptured = true;
        }
    }

    private static Renderer[] GetAvatarRenderers(Animator animator)
    {
        return animator != null
            ? animator.GetComponentsInChildren<Renderer>(true)
            : System.Array.Empty<Renderer>();
    }

    private void RememberRendererStates(Renderer[] renderers)
    {
        foreach (Renderer avatarRenderer in renderers)
        {
            if (avatarRenderer != null &&
                !introductionRendererStates.ContainsKey(avatarRenderer))
            {
                introductionRendererStates.Add(
                    avatarRenderer,
                    avatarRenderer.enabled);
            }
        }
    }

    private void ShowCoachIntroductionStage()
    {
        SetIntroductionAvatarVisible(introductionCoachRenderers, true);
        SetIntroductionAvatarVisible(introductionUserRenderers, false);
        SetIntroductionCoachLabelVisible(true);
    }

    private void ShowUserIntroductionStage()
    {
        SetIntroductionAvatarVisible(introductionCoachRenderers, false);
        SetIntroductionAvatarVisible(introductionUserRenderers, true);
        SetIntroductionCoachLabelVisible(false);
    }

    private void ShowBothIntroductionStage()
    {
        SetIntroductionAvatarVisible(introductionCoachRenderers, true);
        SetIntroductionAvatarVisible(introductionUserRenderers, true);
        SetIntroductionCoachLabelVisible(true);
    }

    private void SetIntroductionCoachLabelVisible(bool visible)
    {
        if (coachLabel != null && introductionCoachLabelStateCaptured)
        {
            coachLabel.SetActive(visible && introductionCoachLabelWasActive);
        }

        SetCoachOverlayVisible(visible && introductionCoachLabelWasActive);
    }

    private void EnsureCoachOverlayLabel()
    {
        if (coachOverlayText != null)
        {
            return;
        }

        GameObject canvasObject = new GameObject(
            "CoachLabelOverlay",
            typeof(Canvas),
            typeof(CanvasScaler),
            typeof(GraphicRaycaster));
        coachOverlayCanvas = canvasObject.GetComponent<Canvas>();
        coachOverlayCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        coachOverlayCanvas.sortingOrder = 1000;

        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        GameObject textObject = new GameObject(
            "CoachLabelText",
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(TextMeshProUGUI));
        textObject.transform.SetParent(canvasObject.transform, false);
        coachOverlayRect = textObject.GetComponent<RectTransform>();
        coachOverlayRect.sizeDelta = new Vector2(260f, 76f);
        coachOverlayRect.pivot = new Vector2(0.5f, 0f);

        coachOverlayText = textObject.GetComponent<TextMeshProUGUI>();
        coachOverlayText.text = "Coach";
        coachOverlayText.font = Resources.Load<TMP_FontAsset>(
            "Fonts & Materials/LiberationSans SDF");
        coachOverlayText.fontSize = 42f;
        coachOverlayText.fontStyle = FontStyles.Normal;
        coachOverlayText.alignment = TextAlignmentOptions.Center;
        coachOverlayText.color = Color.white;
        coachOverlayText.raycastTarget = false;
        SetCoachOverlayVisible(false);

        // The authored world-space label is kept for scene compatibility, but
        // its mesh is hidden so the stable screen-space label is the only one.
        if (coachLabel != null)
        {
            TMP_Text worldText = coachLabel.GetComponent<TMP_Text>();
            if (worldText != null)
            {
                worldText.enabled = false;
            }

            MeshRenderer worldRenderer = coachLabel.GetComponent<MeshRenderer>();
            if (worldRenderer != null)
            {
                worldRenderer.enabled = false;
            }
        }
    }

    private void SetCoachOverlayVisible(bool visible)
    {
        coachOverlayVisibleRequested = visible;
        if (coachOverlayText != null)
        {
            coachOverlayText.gameObject.SetActive(visible);
        }
    }

    private void UpdateCoachOverlayLabel()
    {
        if (coachOverlayText == null ||
            !coachOverlayVisibleRequested ||
            motionRecorder == null ||
            motionRecorder.CoachAnimator == null)
        {
            return;
        }

        if (coachOverlayCamera == null) coachOverlayCamera = Camera.main;
        if (coachOverlayRenderers == null)
        {
            coachOverlayRenderers = motionRecorder.CoachAnimator
                .GetComponentsInChildren<Renderer>(true);
        }
        Renderer[] renderers = coachOverlayRenderers;
        if (coachOverlayCamera == null || renderers.Length == 0)
        {
            return;
        }

        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++)
        {
            bounds.Encapsulate(renderers[i].bounds);
        }

        Vector3 worldTop = bounds.center + Vector3.up * bounds.extents.y;
        Vector3 screenPoint = coachOverlayCamera.WorldToScreenPoint(worldTop);
        if (screenPoint.z <= 0f)
        {
            return;
        }

        if (!coachOverlayText.gameObject.activeSelf)
        {
            coachOverlayText.gameObject.SetActive(true);
        }

        RectTransform canvasRect = coachOverlayCanvas.transform as RectTransform;
        if (canvasRect != null &&
            RectTransformUtility.ScreenPointToLocalPointInRectangle(
                canvasRect,
                screenPoint,
                null,
                out Vector2 localPoint))
        {
            Vector2 labelPosition = localPoint + Vector2.up * 18f;
            float halfCanvasWidth = canvasRect.rect.width * 0.5f;
            float halfCanvasHeight = canvasRect.rect.height * 0.5f;
            float halfLabelWidth = coachOverlayRect.rect.width * 0.5f;
            labelPosition.x = Mathf.Clamp(
                labelPosition.x,
                -halfCanvasWidth + halfLabelWidth + 12f,
                halfCanvasWidth - halfLabelWidth - 12f);
            labelPosition.y = Mathf.Clamp(
                labelPosition.y,
                -halfCanvasHeight + 12f,
                halfCanvasHeight - coachOverlayRect.rect.height - 12f);
            coachOverlayRect.anchoredPosition = labelPosition;
        }
    }

    private void SetIntroductionAvatarVisible(
        Renderer[] renderers,
        bool visible)
    {
        foreach (Renderer avatarRenderer in renderers)
        {
            if (avatarRenderer == null ||
                !introductionRendererStates.TryGetValue(
                    avatarRenderer,
                    out bool wasEnabled))
            {
                continue;
            }

            avatarRenderer.enabled = visible && wasEnabled;
        }
    }

    private void RestoreIntroductionRendererStates()
    {
        foreach (KeyValuePair<Renderer, bool> rendererState in
            introductionRendererStates)
        {
            if (rendererState.Key != null)
            {
                rendererState.Key.enabled = rendererState.Value;
            }
        }

        introductionRendererStates.Clear();
        introductionCoachRenderers = System.Array.Empty<Renderer>();
        introductionUserRenderers = System.Array.Empty<Renderer>();

        if (coachLabel != null && introductionCoachLabelStateCaptured)
        {
            coachLabel.SetActive(introductionCoachLabelWasActive);
        }

        SetCoachOverlayVisible(false);

        introductionCoachLabelStateCaptured = false;
        introductionCoachLabelWasActive = false;
    }

    private void CancelPracticeIntroduction(bool restoreCoachPose = true)
    {
        introductionGeneration++;
        introductionVoiceFinished = false;
        introductionDemonstrationFinished = false;
        lessonCountdownStarted = false;
        if (preparationCalibration != null)
        {
            preparationCalibration.CloseGuidance();
            preparationCalibration = null;
        }
        if (voicePromptManager != null) voicePromptManager.CancelPracticeIntroduction();
        // Scene teardown can destroy the Animator/controller before this component.
        if (restoreCoachPose && coachActionController != null) coachActionController.CancelDemonstrationPreview();
        if (flowPresentation != null) flowPresentation.ShowLessonStage(false);
        RestoreIntroductionRendererStates();
    }

    internal void SetPreparationPaused(bool paused)
    {
        if (preparationCalibration != null)
            preparationCalibration.SetGuidancePaused(paused);
    }

    private void EnsureCoachFlowPresentation()
    {
        flowPresentation = GetComponent<CoachFlowPresentation>();
        if (flowPresentation == null)
        {
            flowPresentation = gameObject.AddComponent<CoachFlowPresentation>();
        }
        flowPresentation.Initialize(this, coachActionController);
    }

    private void AlignUserDirectionToCoach()
    {
        if (orientationMode != CoachOrientationMode.AlignUserToCoach)
        {
            return;
        }

        preparationDirectionAlignmentActive = true;
        preparationPoseReadySeconds = 0f;
        preparationPoseMissSeconds = 0f;
    }

    private void HandleDirectionLockSegmentStarted(
        PracticeSegmentPlaybackInfo segment)
    {
        if (!practiceRunning ||
            orientationMode != CoachOrientationMode.AlignUserToCoach)
        {
            return;
        }

        if (segment.segmentKind == TrainingSegmentKind.Preparation)
        {
            // Preparation can be entered again between sets. Keep the first
            // stable display-space lock for the whole session so the avatars
            // never flip when the tracked person shifts on the floor.
            if (!hasLockedUserRotation)
            {
                AlignUserDirectionToCoach();
            }
            return;
        }

        if (!preparationDirectionAlignmentActive)
        {
            return;
        }

        bool alignmentSucceededAtSegmentStart =
            hasLockedUserRotation || TryLockReadyUserDirection(0f, true);
        preparationDirectionAlignmentActive =
            !alignmentSucceededAtSegmentStart;
        if (hasLockedUserRotation)
        {
            EnforceLockedUserRotation();
        }

        if (!alignmentSucceededAtSegmentStart && !hasAlignedDuringPreparation)
        {
            Debug.LogWarning(
                "PracticeSessionController did not detect the relaxed exercise " +
                "preparation pose before the formal action started and will " +
                "keep monitoring until the user is ready.",
                this);
        }
    }

    private void HandleDirectionLockSegmentHold(SegmentHoldInfo segment)
    {
        if (practiceRunning &&
            orientationMode == CoachOrientationMode.AlignUserToCoach &&
            segment.segmentKind == TrainingSegmentKind.Preparation)
        {
            AlignUserDirectionToCoach();
        }
    }

    private bool TryLockReadyUserDirection(float deltaTime, bool reportResult)
    {
        if (motionRecorder == null || motionRecorder.UserAnimator == null)
        {
            return false;
        }

        bool alignmentSucceeded = ApplyUserDirectionLock(reportResult);
        if (alignmentSucceeded)
        {
            Debug.Log(
                "PracticeSessionController aligned and locked the user " +
                "display direction to the coach.",
                this);
        }

        return alignmentSucceeded;
    }

    private bool IsUserInRelaxedDirectionLockPose(Animator userAnimator)
    {
        bool isDeadBug = coachActionController != null &&
            coachActionController.UsesDeadBugPreparationPose;
        if (isDeadBug)
        {
            return PoseScorer.TryCapturePreparationPose(
                    userAnimator,
                    ResolveWorldUp(),
                    out DeadBugPreparationPoseGeometry deadBugPose) &&
                PoseScorer.MeetsRelaxedDeadBugDirectionLockPose(
                    deadBugPose,
                    preparationMaximumTorsoTiltDegrees,
                    preparationMinimumHandReachRatio);
        }

        return PoseScorer.TryCapturePreparationPose(
                userAnimator,
                ResolveWorldUp(),
                out DeadBugPreparationPoseGeometry birdDogPose) &&
            PoseScorer.MeetsRelaxedBirdDogPreparationPose(
                birdDogPose,
                Mathf.Min(preparationMaximumTorsoTiltDegrees, 35f),
                preparationMinimumSupportDropRatio);
    }

    private bool SupportsLyingDirectionPresentation()
    {
        string sceneName = gameObject.scene.name;
        return sceneName.IndexOf(
                   "DeadBug",
                   System.StringComparison.OrdinalIgnoreCase) >= 0 ||
            sceneName.IndexOf(
                "BirdDog",
                System.StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private bool IsCoachLyingPresentationReady()
    {
        Animator coachAnimator = motionRecorder != null
            ? motionRecorder.CoachAnimator
            : null;
        return coachAnimator != null &&
            TryGetBodyHeadwardDirection(
                coachAnimator,
                out Vector3 coachHeadward) &&
            IsHorizontalPreparationPose(
                coachHeadward,
                ResolveWorldUp(),
                preparationMaximumTorsoTiltDegrees);
    }

    private void UpdateDirectionPreparationReadiness(
        bool poseReady,
        float deltaTime)
    {
        float safeDeltaTime = Mathf.Max(0f, deltaTime);
        if (poseReady)
        {
            preparationPoseReadySeconds += safeDeltaTime;
            preparationPoseMissSeconds = 0f;
            return;
        }

        preparationPoseMissSeconds += safeDeltaTime;
        if (preparationPoseMissSeconds + Mathf.Epsilon >=
            Mathf.Max(0f, preparationPoseGraceSeconds))
        {
            preparationPoseReadySeconds = 0f;
        }
    }

    private bool ApplyUserDirectionLock(bool reportResult)
    {
        if (motionRecorder == null)
        {
            return false;
        }

        Animator userAnimator = motionRecorder.UserAnimator;
        Animator coachAnimator = motionRecorder.CoachAnimator;
        if (userAnimator == null || coachAnimator == null)
        {
            return false;
        }

        ResolveAvatarDirectionReference(userAnimator, coachAnimator);
        if (avatarDirectionReference == null ||
            !TryGetComparableHeadings(
                userAnimator, coachAnimator, avatarDirectionReference.up,
                out Vector3 userHeadwardWorld, out Vector3 coachHeadwardWorld))
        {
            if (reportResult)
            {
                Debug.LogWarning(
                    "PracticeSessionController could not lock the user display " +
                    "direction because a reliable avatar heading is " +
                    "unavailable.",
                    this);
            }

            return false;
        }

        Vector3 userHeadwardInReference =
            avatarDirectionReference.InverseTransformDirection(
                userHeadwardWorld);
        Vector3 coachHeadwardInReference =
            avatarDirectionReference.InverseTransformDirection(
                coachHeadwardWorld);
        if (!TryCalculateYawAlignmentDegrees(
                userHeadwardInReference,
                coachHeadwardInReference,
                Vector3.up,
                out float yawCorrectionDegrees))
        {
            if (reportResult)
            {
                Debug.LogWarning(
                    "PracticeSessionController could not lock the user display " +
                    "direction because the available avatar heading is not " +
                    "horizontal enough to resolve.",
                    this);
            }

            return false;
        }

        Transform userRoot = userAnimator.transform;
        CaptureUserRotationBeforeDirectionLock(userRoot);
        userRoot.rotation = Quaternion.AngleAxis(
            Mathf.Abs(yawCorrectionDegrees) > DirectionLockDeadZoneDegrees
                ? yawCorrectionDegrees
                : 0f,
            avatarDirectionReference.up) * userRoot.rotation;

        Quaternion referenceRotation = avatarDirectionReference.rotation;
        lockedUserRotationInReference =
            Quaternion.Inverse(referenceRotation) *
            userRoot.rotation;
        lockedCoachVerticalAlignmentOffset =
            TryGetLyingBodyPlaneHeightInReference(
                userAnimator,
                avatarDirectionReference,
                out float userPlaneHeight) &&
            TryGetLyingBodyPlaneHeightInReference(
                coachAnimator,
                avatarDirectionReference,
                out float coachPlaneHeight)
                ? CalculateCoachVerticalAlignmentOffset(
                    userPlaneHeight,
                    coachPlaneHeight,
                    maximumLyingPlaneAlignmentOffset)
                : 0f;
        hasLockedUserRotation = true;
        hasAlignedDuringPreparation = true;
        preparationDirectionAlignmentActive = false;

        if (reportResult)
        {
            Debug.Log(
                "PracticeSessionController aligned the user's horizontal " +
                "display direction to the coach and captured a stable " +
                "display-space rotation lock. Coach lying-plane correction: " +
                $"{lockedCoachVerticalAlignmentOffset:F3} m.",
                this);
        }

        return true;
    }

    private bool AlignUserDisplayYawToCoach()
    {
        if (motionRecorder == null ||
            motionRecorder.UserAnimator == null ||
            motionRecorder.CoachAnimator == null)
        {
            return false;
        }

        Animator userAnimator = motionRecorder.UserAnimator;
        Animator coachAnimator = motionRecorder.CoachAnimator;
        Transform userRoot = userAnimator.transform;
        Transform coachRoot = coachAnimator.transform;
        ResolveAvatarDirectionReference(userAnimator, coachAnimator);
        if (avatarDirectionReference == null)
        {
            return false;
        }

        Vector3 userForwardInReference =
            avatarDirectionReference.InverseTransformDirection(userRoot.forward);
        Vector3 coachForwardInReference =
            avatarDirectionReference.InverseTransformDirection(coachRoot.forward);
        if (!TryCalculateYawAlignmentDegrees(
                userForwardInReference,
                coachForwardInReference,
                Vector3.up,
                out float correctionDegrees))
        {
            return false;
        }

        CaptureUserRotationBeforeDirectionLock(userRoot);
        if (Mathf.Abs(correctionDegrees) > DirectionLockDeadZoneDegrees)
        {
            userRoot.rotation = Quaternion.AngleAxis(
                correctionDegrees,
                avatarDirectionReference.up) * userRoot.rotation;
        }

        return true;
    }

    private static bool TryGetBodyFacingDirection(
        Animator animator,
        Vector3 worldUp,
        out Vector3 facing)
    {
        facing = Vector3.zero;
        if (animator == null || worldUp.sqrMagnitude < 0.0001f)
        {
            return false;
        }

        Transform head = animator.GetBoneTransform(HumanBodyBones.Head);
        Transform chest = animator.GetBoneTransform(HumanBodyBones.UpperChest) ??
            animator.GetBoneTransform(HumanBodyBones.Chest) ??
            animator.GetBoneTransform(HumanBodyBones.Spine);
        Transform leftShoulder =
            animator.GetBoneTransform(HumanBodyBones.LeftShoulder) ??
            animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        Transform rightShoulder =
            animator.GetBoneTransform(HumanBodyBones.RightShoulder) ??
            animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
        Transform leftHip = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
        Transform rightHip = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
        if (chest == null)
        {
            return false;
        }

        Vector3 lateral = Vector3.zero;
        if (leftShoulder != null && rightShoulder != null)
        {
            lateral = rightShoulder.position - leftShoulder.position;
        }
        if (leftHip != null && rightHip != null)
        {
            Vector3 hipLateral = rightHip.position - leftHip.position;
            lateral = lateral.sqrMagnitude > 0.0001f
                ? lateral + hipLateral
                : hipLateral;
        }

        Vector3 safeUp = worldUp.normalized;
        if (head != null)
        {
            Vector3 headForward = Vector3.ProjectOnPlane(
                head.forward,
                safeUp);
            if (headForward.sqrMagnitude > 0.0001f)
            {
                facing = headForward.normalized;
                return true;
            }
        }

        Vector3 chestForward = Vector3.ProjectOnPlane(chest.forward, safeUp);
        if (chestForward.sqrMagnitude > 0.0001f)
        {
            facing = chestForward.normalized;
            return true;
        }

        lateral = Vector3.ProjectOnPlane(lateral, safeUp);
        if (lateral.sqrMagnitude < 0.0001f)
        {
            lateral = Vector3.ProjectOnPlane(chest.right, safeUp);
        }
        if (lateral.sqrMagnitude < 0.0001f)
        {
            return false;
        }

        Vector3 candidate = Vector3.Cross(lateral.normalized, safeUp);
        facing = candidate.normalized;
        return facing.sqrMagnitude > 0.0001f;
    }

    // Compare the same anatomical axis on both avatars. A lying torso axis
    // must never be compared with the other avatar's upright facing axis.
    private static bool TryGetComparableHeadings(Animator user, Animator coach,
        Vector3 up, out Vector3 userHeading, out Vector3 coachHeading)
    {
        userHeading = Vector3.zero;
        coachHeading = Vector3.zero;
        if (TryGetBodyHeadwardDirection(user, out Vector3 u) &&
            TryGetBodyHeadwardDirection(coach, out Vector3 c))
        {
            Vector3 pu = Vector3.ProjectOnPlane(u, up);
            Vector3 pc = Vector3.ProjectOnPlane(c, up);
            if (u.sqrMagnitude > 0.0001f && c.sqrMagnitude > 0.0001f &&
                pu.sqrMagnitude / u.sqrMagnitude > 0.55f &&
                pc.sqrMagnitude / c.sqrMagnitude > 0.55f)
            {
                userHeading = pu.normalized;
                coachHeading = pc.normalized;
                return true;
            }
        }
        return TryGetBodyFacingDirection(user, up, out userHeading) &&
            TryGetBodyFacingDirection(coach, up, out coachHeading);
    }

    private bool TryGetFollowHeadings(Animator user, Animator coach, Vector3 up,
        out Vector3 userHeading, out Vector3 coachHeading, out FollowHeadingAxis axis)
    {
        userHeading = coachHeading = Vector3.zero;
        axis = FollowHeadingAxis.None;
        if (up.sqrMagnitude < .0001f) return false;
        up.Normalize();
        if (!TryGetFollowTorsoDirection(user, out Vector3 u) ||
            !TryGetFollowTorsoDirection(coach, out Vector3 c)) return false;
        axis = SelectFollowHeadingAxis(u, c, up, followHeadingAxis);
        if (axis == FollowHeadingAxis.Headward)
        {
            userHeading = Vector3.ProjectOnPlane(u, up).normalized;
            coachHeading = Vector3.ProjectOnPlane(c, up).normalized;
            return true;
        }
        return axis == FollowHeadingAxis.Upright &&
            TryGetPelvisFacing(user, up, out userHeading) &&
            TryGetPelvisFacing(coach, up, out coachHeading);
    }

    private static bool TryGetFollowTorsoDirection(Animator animator, out Vector3 direction)
    {
        direction = Vector3.zero;
        if (animator == null) return false;
        Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
        Transform chest = animator.GetBoneTransform(HumanBodyBones.UpperChest) ??
            animator.GetBoneTransform(HumanBodyBones.Chest);
        if (hips == null || chest == null) return false;
        // The ten-tracker setup has no head tracker. Use the trunk, not Head.forward
        // or distal limbs; hip-joint positions are unaffected by knee/arm motion.
        direction = chest.position - hips.position;
        return direction.sqrMagnitude >= .0001f;
    }

    private static FollowHeadingAxis SelectFollowHeadingAxis(Vector3 userTorso,
        Vector3 coachTorso, Vector3 up, FollowHeadingAxis previous)
    {
        if (userTorso.sqrMagnitude < .0001f || coachTorso.sqrMagnitude < .0001f ||
            up.sqrMagnitude < .0001f) return FollowHeadingAxis.None;
        up.Normalize();
        float userVertical = Vector3.Dot(userTorso.normalized, up);
        float coachVertical = Vector3.Dot(coachTorso.normalized, up);
        float userHorizontal = Mathf.Clamp01(1f - userVertical * userVertical);
        float coachHorizontal = Mathf.Clamp01(1f - coachVertical * coachVertical);
        // Lying/prone/sideways: compare the head-end axis on BOTH bodies.
        // Retain it during bridge lifts and curl-ups until projection degenerates.
        float headwardThreshold = previous == FollowHeadingAxis.Headward ? .40f : .60f;
        if (Mathf.Min(userHorizontal, coachHorizontal) >= headwardThreshold)
            return FollowHeadingAxis.Headward;
        // Only two upright bodies may use the pelvis axis. Never fall back to it
        // for a standing/lying mismatch, or for a side bridge's near-vertical hips.
        float uprightThreshold = previous == FollowHeadingAxis.Upright ? .35f : .20f;
        if (userVertical > 0f && coachVertical > 0f &&
            Mathf.Max(userHorizontal, coachHorizontal) <= uprightThreshold)
            return FollowHeadingAxis.Upright;
        return FollowHeadingAxis.None;
    }

    private void AlignInitialUserYaw(float targetYaw, float deltaTime)
    {
        float dt = Mathf.Clamp(deltaTime, 0f, .1f);
        float smooth = 1f - Mathf.Exp(-Mathf.Max(.1f, coachFollowRotationSpeed) * dt);
        float error = Mathf.Abs(Mathf.DeltaAngle(userDisplayYaw, targetYaw));
        userDisplayYaw = Mathf.MoveTowardsAngle(userDisplayYaw, targetYaw, Mathf.Min(error * smooth, 180f * dt));
        if (Mathf.Abs(Mathf.DeltaAngle(userDisplayYaw, targetYaw)) > 1f) return;

        // Keep this visual offset for the session so later turns start from the authored view.
        userDisplayYaw = targetYaw;
        aligningInitialUserYaw = false;
    }

    private void UpdateFollowYaw(FollowHeadingAxis axis, float targetYaw, float deltaTime)
    {
        float dt = Mathf.Clamp(deltaTime, 0f, .1f);
        // One confirmation covers acquisition, axis changes and isolated large
        // packet jumps. Normal continuous turns need no additional waiting.
        if (pendingFollowAxis != axis || Mathf.Abs(Mathf.DeltaAngle(pendingFollowYaw, targetYaw)) > 12f)
        {
            pendingFollowAxis = axis;
            pendingFollowYaw = targetYaw;
            pendingFollowSeconds = 0f;
        }
        pendingFollowSeconds += dt;
        bool needsConfirmation = !hasFollowTarget || axis != followHeadingAxis ||
            Mathf.Abs(Mathf.DeltaAngle(acceptedFollowYaw, targetYaw)) > 45f;
        if (needsConfirmation && pendingFollowSeconds < .2f) return;

        hasFollowTarget = true;
        followHeadingAxis = axis;
        acceptedFollowYaw = targetYaw;
        float error = Mathf.DeltaAngle(coachDisplayYaw, targetYaw);
        // Subtract the dead zone instead of stopping abruptly at its boundary.
        float correction = Mathf.Sign(error) * Mathf.Max(0f, Mathf.Abs(error) - 1.5f);
        float smooth = 1f - Mathf.Exp(-Mathf.Max(.1f, coachFollowRotationSpeed) * dt);
        coachDisplayYaw = Mathf.DeltaAngle(0f,
            coachDisplayYaw + Mathf.Clamp(correction * smooth, -60f * dt, 60f * dt));
    }

    private void ResetFollowHeadingAcquisition()
    {
        hasFollowTarget = false;
        pendingFollowAxis = FollowHeadingAxis.None;
        pendingFollowSeconds = 0f;
    }

    private static bool TryGetPelvisFacing(Animator animator, Vector3 up, out Vector3 heading)
    {
        heading = Vector3.zero;
        if (animator == null) return false;
        Transform left = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
        Transform right = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
        if (left == null || right == null) return false;
        Vector3 lateral = right.position - left.position;
        Vector3 projected = Vector3.ProjectOnPlane(lateral, up);
        if (lateral.sqrMagnitude < .0001f || projected.sqrMagnitude / lateral.sqrMagnitude < .35f)
            return false;
        heading = Vector3.Cross(projected.normalized, up).normalized;
        return true;
    }

    private static bool TryGetStableAvatarHeading(
        Animator animator,
        Vector3 worldUp,
        out Vector3 heading)
    {
        heading = Vector3.zero;
        if (animator == null || worldUp.sqrMagnitude < 0.0001f)
        {
            return false;
        }

        if (TryGetBodyHeadwardDirection(animator, out Vector3 headward))
        {
            Vector3 safeUp = worldUp.normalized;
            Vector3 horizontalHeadward = Vector3.ProjectOnPlane(
                headward,
                safeUp);
            float headwardLengthSquared = headward.sqrMagnitude;
            if (headwardLengthSquared > 0.0001f &&
                horizontalHeadward.sqrMagnitude / headwardLengthSquared > 0.55f)
            {
                heading = horizontalHeadward.normalized;
                return true;
            }
        }

        return TryGetBodyFacingDirection(animator, worldUp, out heading);
    }

    private Transform ResolveAvatarDirectionReference(
        Animator userAnimator,
        Animator coachAnimator)
    {
        if (avatarDirectionReference != null)
        {
            return avatarDirectionReference;
        }

        avatarDirectionReference = FindSharedDisplayReference(
            userAnimator != null ? userAnimator.transform : null,
            coachAnimator != null ? coachAnimator.transform : null);
        if (avatarDirectionReference == null)
        {
            Camera activeCamera = Camera.main;
            avatarDirectionReference =
                activeCamera != null ? activeCamera.transform : null;
        }

        return avatarDirectionReference;
    }

    private bool EnforceLockedUserRotation()
    {
        if (!hasLockedUserRotation ||
            avatarDirectionReference == null ||
            motionRecorder == null ||
            motionRecorder.UserAnimator == null)
        {
            return false;
        }

        Transform userRoot = motionRecorder.UserAnimator.transform;
        userRoot.rotation =
            avatarDirectionReference.rotation *
            lockedUserRotationInReference;

        return true;
    }

    public static float CalculateYawAlignmentDegrees(
        Vector3 userBodyRight,
        Vector3 coachBodyRight)
    {
        return CalculateYawAlignmentDegrees(
            userBodyRight,
            coachBodyRight,
            Vector3.up);
    }

    public static float CalculateYawAlignmentDegrees(
        Vector3 userBodyRight,
        Vector3 coachBodyRight,
        Vector3 worldUp)
    {
        return TryCalculateYawAlignmentDegrees(
            userBodyRight,
            coachBodyRight,
            worldUp,
            out float correctionDegrees)
                ? correctionDegrees
                : 0f;
    }

    public static bool TryCalculateYawAlignmentDegrees(
        Vector3 userDirection,
        Vector3 coachDirection,
        Vector3 rotationAxis,
        out float correctionDegrees)
    {
        correctionDegrees = 0f;
        Vector3 safeUp = rotationAxis.sqrMagnitude > 0.0001f
            ? rotationAxis.normalized
            : Vector3.up;
        Vector3 horizontalUserRight =
            Vector3.ProjectOnPlane(userDirection, safeUp);
        Vector3 horizontalCoachRight =
            Vector3.ProjectOnPlane(coachDirection, safeUp);
        if (horizontalUserRight.sqrMagnitude < 0.0001f ||
            horizontalCoachRight.sqrMagnitude < 0.0001f)
        {
            return false;
        }

        correctionDegrees = Vector3.SignedAngle(
            horizontalUserRight.normalized,
            horizontalCoachRight.normalized,
            safeUp);
        return true;
    }

    public static float CalculateCoachVerticalAlignmentOffset(
        float userPlaneHeight,
        float coachPlaneHeight,
        float maximumAbsoluteOffset)
    {
        float safeMaximum = Mathf.Max(0f, maximumAbsoluteOffset);
        return Mathf.Clamp(
            userPlaneHeight - coachPlaneHeight,
            -safeMaximum,
            safeMaximum);
    }

    private static bool TryGetLyingBodyPlaneHeightInReference(
        Animator animator,
        Transform reference,
        out float planeHeight)
    {
        planeHeight = 0f;
        if (animator == null || reference == null)
        {
            return false;
        }

        int measuredBoneCount = 0;
        foreach (HumanBodyBones bone in LyingPlaneReferenceBones)
        {
            Transform boneTransform = animator.GetBoneTransform(bone);
            if (boneTransform == null)
            {
                continue;
            }

            planeHeight += reference
                .InverseTransformPoint(boneTransform.position)
                .y;
            measuredBoneCount++;
        }

        if (measuredBoneCount == 0)
        {
            planeHeight = 0f;
            return false;
        }

        planeHeight /= measuredBoneCount;
        return true;
    }

    public static float CalculateStableYawCorrectionDegrees(
        Vector3 userBodyRight,
        Vector3 lockedCoachBodyRight,
        Vector3 worldUp)
    {
        float correction = CalculateYawAlignmentDegrees(
            userBodyRight,
            lockedCoachBodyRight,
            worldUp);
        return Mathf.Abs(correction) > DirectionLockDeadZoneDegrees
            ? correction
            : 0f;
    }

    public static float CalculateDisplaySpaceYawCorrectionDegrees(
        Vector3 userWorldRight,
        Vector3 lockedCoachRightInDisplaySpace,
        Quaternion displayRotation)
    {
        Vector3 userRightInDisplaySpace =
            Quaternion.Inverse(displayRotation) * userWorldRight;
        return CalculateStableYawCorrectionDegrees(
            userRightInDisplaySpace,
            lockedCoachRightInDisplaySpace,
            Vector3.up);
    }

    public static bool IsHorizontalPreparationPose(
        Vector3 bodyHeadward,
        Vector3 worldUp,
        float maximumTiltFromHorizontalDegrees)
    {
        if (bodyHeadward.sqrMagnitude < 0.0001f ||
            worldUp.sqrMagnitude < 0.0001f)
        {
            return false;
        }

        float verticalAlignment = Mathf.Abs(Vector3.Dot(
            bodyHeadward.normalized,
            worldUp.normalized));
        float tiltFromHorizontalDegrees =
            Mathf.Asin(Mathf.Clamp01(verticalAlignment)) * Mathf.Rad2Deg;
        return tiltFromHorizontalDegrees <=
            Mathf.Clamp(maximumTiltFromHorizontalDegrees, 0f, 90f);
    }

    public static bool IsUprightCompletionPose(
        Vector3 bodyHeadward,
        Vector3 worldUp,
        float maximumTiltFromUprightDegrees)
    {
        if (bodyHeadward.sqrMagnitude < 0.0001f ||
            worldUp.sqrMagnitude < 0.0001f)
        {
            return false;
        }

        float verticalAlignment = Mathf.Clamp(Vector3.Dot(
            bodyHeadward.normalized,
            worldUp.normalized), -1f, 1f);
        float tiltFromUprightDegrees =
            Mathf.Acos(verticalAlignment) * Mathf.Rad2Deg;
        return tiltFromUprightDegrees <=
            Mathf.Clamp(maximumTiltFromUprightDegrees, 0f, 90f);
    }

    public static float UpdatePreparationPoseReadySeconds(
        float previousReadySeconds,
        bool poseReady,
        float deltaTime)
    {
        return poseReady
            ? Mathf.Max(0f, previousReadySeconds) + Mathf.Max(0f, deltaTime)
            : 0f;
    }

    private static Vector3 ResolveWorldUp()
    {
        return Physics.gravity.sqrMagnitude > 0.0001f
            ? -Physics.gravity.normalized
            : Vector3.up;
    }

    private static bool TryGetBodyHeadwardDirection(
        Animator animator,
        out Vector3 bodyHeadward)
    {
        bodyHeadward = Vector3.zero;
        if (animator == null)
        {
            return false;
        }

        Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
        Transform torso = animator.GetBoneTransform(HumanBodyBones.UpperChest) ??
            animator.GetBoneTransform(HumanBodyBones.Chest) ??
            animator.GetBoneTransform(HumanBodyBones.Head);
        if (hips == null || torso == null)
        {
            return false;
        }

        bodyHeadward = torso.position - hips.position;
        return bodyHeadward.sqrMagnitude >= 0.0001f;
    }

    private static bool TryGetAnatomicalFrameInReference(
        Animator animator,
        Transform displayReference,
        out Quaternion frame)
    {
        frame = Quaternion.identity;
        if (animator == null || displayReference == null)
        {
            return false;
        }

        Transform left =
            animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
        Transform right =
            animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
        Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
        Transform torso = animator.GetBoneTransform(HumanBodyBones.UpperChest) ??
            animator.GetBoneTransform(HumanBodyBones.Chest) ??
            animator.GetBoneTransform(HumanBodyBones.Head);
        if (left == null || right == null || hips == null || torso == null)
        {
            return false;
        }

        Vector3 bodyRightInReference =
            displayReference.InverseTransformDirection(
                right.position - left.position);
        Vector3 bodyHeadwardInReference =
            displayReference.InverseTransformDirection(
                torso.position - hips.position);
        return TryBuildAnatomicalFrame(
            bodyRightInReference,
            bodyHeadwardInReference,
            out frame);
    }

    public static bool TryBuildAnatomicalFrame(
        Vector3 bodyRight,
        Vector3 bodyHeadward,
        out Quaternion frame)
    {
        frame = Quaternion.identity;
        if (bodyRight.sqrMagnitude < 0.0001f ||
            bodyHeadward.sqrMagnitude < 0.0001f)
        {
            return false;
        }

        Vector3 normalizedRight = bodyRight.normalized;
        Vector3 orthogonalHeadward =
            Vector3.ProjectOnPlane(bodyHeadward, normalizedRight);
        if (orthogonalHeadward.sqrMagnitude < 0.0001f)
        {
            return false;
        }

        orthogonalHeadward.Normalize();
        Vector3 bodyForward =
            Vector3.Cross(normalizedRight, orthogonalHeadward);
        if (bodyForward.sqrMagnitude < 0.0001f)
        {
            return false;
        }

        frame = Quaternion.LookRotation(
            bodyForward.normalized,
            orthogonalHeadward);
        return true;
    }

    private static Transform FindSharedDisplayReference(
        Transform userRoot,
        Transform coachRoot)
    {
        for (Transform userAncestor = userRoot != null
                 ? userRoot.parent
                 : null;
             userAncestor != null;
             userAncestor = userAncestor.parent)
        {
            for (Transform coachAncestor = coachRoot != null
                     ? coachRoot.parent
                     : null;
                 coachAncestor != null;
                 coachAncestor = coachAncestor.parent)
            {
                if (userAncestor == coachAncestor)
                {
                    return userAncestor;
                }
            }
        }

        return null;
    }

    public void SkipToPrescriptionGame()
    {
        StopForTrainingNavigation();
        SpineFlowTrainingSession.SkipPrescriptionCoach();
    }

    public void StopForTrainingNavigation()
    {
        // Finalize measured progress before stopping the timeline, without the
        // interrupted-session navigation used by an ordinary early exit.
        coachResultFinalized = true;
        SpineFlowTrainingSession.EndCoachTraining(
            poseScorer != null ? poseScorer.SessionScores : null,
            poseScorer != null ? poseScorer.MaximumUserMotionDegrees : 0f,
            poseScorer != null ? poseScorer.MaximumCoachMotionDegrees : 0f,
            coachActionController != null ? coachActionController.CompletedRepetitions : 0,
            CoachTimelineStatus.EndedEarly, CoachEndReason.UserEnded);
        StopPractice();
    }

    public void StopPractice()
    {
        bool shouldFinalize = trainingPlaybackStarted && !coachResultFinalized;
        practiceRunning = false;
        CancelPracticeIntroduction();
        CancelCompletionPostureGate();
        ResetUserDirectionLock();
        if (shouldFinalize)
        {
            coachActionController?.StopTimeline(
                CoachTimelineStatus.EndedEarly,
                CoachEndReason.UserEnded);
        }
        trainingPlaybackStarted = false;

        if (shouldFinalize && coachResultFinalized)
        {
            coachActionController?.ReturnIdle();
            return;
        }

        poseScorer?.StopTrainingMeasurement();
        if (shouldFinalize)
        {
            SpineFlowTrainingSession.EndCoachTraining(
                poseScorer != null ? poseScorer.SessionScores : null,
                poseScorer != null ? poseScorer.MaximumUserMotionDegrees : 0f,
                poseScorer != null ? poseScorer.MaximumCoachMotionDegrees : 0f,
                coachActionController != null
                    ? coachActionController.CompletedRepetitions
                    : 0,
                CoachTimelineStatus.EndedEarly,
                CoachEndReason.UserEnded);
            coachResultFinalized = true;
        }
        if (motionRecorder != null)
        {
            motionRecorder.FinishAndSave(false);
        }

        if (coachActionController != null)
        {
            coachActionController.ReturnIdle();
        }
    }

    private void HandlePracticeCompleted()
    {
        practiceRunning = false;
        trainingPlaybackStarted = false;
        ResetUserDirectionLock();
        preparationDirectionAlignmentActive = false;
        BeginCompletionPostureGate();
        if (motionRecorder != null)
        {
            motionRecorder.RequestFinish();
        }

        // Score finalization must precede the checkpoint regardless of event subscription order.
        poseScorer?.SealTrainingMeasurement();
        SpineFlowTrainingSession.CompleteCoachTraining(
            poseScorer != null ? poseScorer.SessionScores : null,
            poseScorer != null ? poseScorer.MaximumUserMotionDegrees : 0f,
            poseScorer != null ? poseScorer.MaximumCoachMotionDegrees : 0f,
            coachActionController != null
                ? coachActionController.CompletedRepetitions
                : 0);
        coachResultFinalized = true;
    }

    private void HandleLessonHardStop(CoachEndReason reason)
    {
        if (practiceRunning && !trainingPlaybackStarted) StopPractice();
    }

    private void HandleCoachTimelineCompleted(
        CoachTimelineStatus status,
        CoachEndReason reason)
    {
        if (status == CoachTimelineStatus.Completed ||
            !trainingPlaybackStarted ||
            coachResultFinalized)
        {
            return;
        }

        FindObjectOfType<MobileCoachControls>(true)?.SetPaused(false);
        practiceRunning = false;
        trainingPlaybackStarted = false;
        ResetUserDirectionLock();
        poseScorer?.StopTrainingMeasurement();
        SpineFlowTrainingSession.EndCoachTraining(
            poseScorer != null ? poseScorer.SessionScores : null,
            poseScorer != null ? poseScorer.MaximumUserMotionDegrees : 0f,
            poseScorer != null ? poseScorer.MaximumCoachMotionDegrees : 0f,
            coachActionController != null
                ? coachActionController.CompletedRepetitions
                : 0,
            status,
            reason);
        coachResultFinalized = true;
        motionRecorder?.FinishAndSave(false);
        Debug.LogWarning(
            $"PracticeSessionController: coach timeline stopped; status={status}, reason={reason}.",
            this);
#if UNITY_ANDROID && !UNITY_EDITOR
        if (SpineFlowTrainingSession.HasMobileSession)
        {
            SpineFlowTrainingSession.TryReturnToMobile();
        }
#endif
    }

    private void BeginCompletionPostureGate()
    {
        ResolvePresentationController();
        presentationController?.BeginPracticeCompletionPostureGate();
        completionUprightReadySeconds = 0f;
        completionWaitElapsed = 0f;

        if (!requireUprightPoseForCompletionControls)
        {
            waitingForCompletionUprightPose = false;
            ResetUserDirectionLock();
            presentationController?.NotifyPracticeCompletionUserUpright();
            return;
        }

        waitingForCompletionUprightPose = true;
    }

    private void UpdateCompletionPostureGate(float deltaTime)
    {
        if (!waitingForCompletionUprightPose)
        {
            return;
        }

        completionWaitElapsed += deltaTime;
        float timeout = poseScorer != null ? poseScorer.ProgressionTimeoutSeconds
            : PoseScorer.DefaultProgressionTimeoutSeconds;
        if (completionWaitElapsed >= timeout)
        {
            waitingForCompletionUprightPose = false;
            ResetUserDirectionLock();
            ResolvePresentationController();
            presentationController?.NotifyPracticeCompletionUserUpright();
            Debug.Log("[CoachFlow] Completion posture wait expired; releasing controls without requiring standing.", this);
            return;
        }

        Animator userAnimator = motionRecorder != null
            ? motionRecorder.UserAnimator
            : null;
        bool upright =
            TryGetBodyHeadwardDirection(userAnimator, out Vector3 bodyHeadward) &&
            IsUprightCompletionPose(
                bodyHeadward,
                ResolveWorldUp(),
                completionMaximumTorsoTiltDegrees);
        completionUprightReadySeconds = UpdatePreparationPoseReadySeconds(
            completionUprightReadySeconds,
            upright,
            deltaTime);
        if (!upright || completionUprightReadySeconds + Mathf.Epsilon <
            Mathf.Max(0f, completionUprightHoldSeconds))
        {
            return;
        }

        waitingForCompletionUprightPose = false;
        ResetUserDirectionLock();
        ResolvePresentationController();
        presentationController?.NotifyPracticeCompletionUserUpright();
        Debug.Log(
            "PracticeSessionController detected a stable upright user and " +
            "released the completion controls into the current headset view.",
            this);
    }

    private void CancelCompletionPostureGate()
    {
        waitingForCompletionUprightPose = false;
        completionUprightReadySeconds = 0f;
        completionWaitElapsed = 0f;
    }

    private void UpdateUserTrackerFreshness(float deltaTime)
    {
        ResolveUserTrackerReceiver();
        if (!IsTrackerReceiverOperational(userTrackerReceiver))
        {
            secondsSinceFreshTrackerBones = float.PositiveInfinity;
            return;
        }

        if (userTrackerReceiver.LastBonePacketCounterInFrame > 0)
        {
            secondsSinceFreshTrackerBones = 0f;
            return;
        }

        if (!float.IsPositiveInfinity(secondsSinceFreshTrackerBones))
        {
            secondsSinceFreshTrackerBones += Mathf.Max(0f, deltaTime);
        }
    }

    private bool HasFreshUserTrackerData()
    {
        ResolveUserTrackerReceiver();
        return IsFreshTrackerBoneData(
            IsTrackerReceiverOperational(userTrackerReceiver),
            userTrackerReceiver != null
                ? userTrackerReceiver.LastBonePacketCounterInFrame
                : 0,
            secondsSinceFreshTrackerBones,
            trackerDataTimeoutSeconds);
    }

    public static bool IsFreshTrackerBoneData(
        bool receiverOperational,
        int bonePacketsInLatestFrame,
        float secondsSinceFreshBones,
        float timeoutSeconds)
    {
        return receiverOperational &&
            (bonePacketsInLatestFrame > 0 ||
             Mathf.Max(0f, secondsSinceFreshBones) <=
                  Mathf.Max(0f, timeoutSeconds));
    }

    public static bool CanUseUserPoseForDirectionLock(
        bool hasFreshTrackerTelemetry,
        bool exercisePreparationPoseReady)
    {
        // Some Android receiver paths update Humanoid bones without updating
        // the per-frame packet counter. A recognized live preparation pose is
        // sufficient evidence that the displayed rig can be aligned.
        return hasFreshTrackerTelemetry || exercisePreparationPoseReady;
    }

    private static bool IsTrackerReceiverOperational(
        AvatarMotionSource receiver)
    {
        return receiver != null &&
            receiver.isActiveAndEnabled &&
            !receiver.Freeze &&
            receiver.GetAvailable() > 0;
    }

    private void ResolveUserTrackerReceiver()
    {
        Animator userAnimator = motionRecorder != null
            ? motionRecorder.UserAnimator
            : null;
        if (userTrackerReceiver != null &&
            userTrackerReceiver.gameObject.scene == gameObject.scene &&
            ReceiverDrivesAnimator(userTrackerReceiver, userAnimator))
        {
            return;
        }

        userTrackerReceiver = null;
        if (userAnimator == null)
        {
            return;
        }

        foreach (AvatarMotionSource candidate in
            FindObjectsOfType<AvatarMotionSource>(true))
        {
            if (candidate.gameObject.scene == gameObject.scene &&
                ReceiverDrivesAnimator(candidate, userAnimator))
            {
                userTrackerReceiver = candidate;
                return;
            }
        }
    }

    private static bool ReceiverDrivesAnimator(
        AvatarMotionSource receiver,
        Animator animator)
    {
        if (receiver == null || animator == null)
        {
            return false;
        }

        GameObject model = receiver.Model;
        return model != null &&
            (model == animator.gameObject ||
             animator.transform.IsChildOf(model.transform));
    }

    private void ResolvePresentationController()
    {
        if (presentationController != null)
        {
            return;
        }

        DeadBugStartMenuController[] candidates =
            FindObjectsOfType<DeadBugStartMenuController>(true);
        foreach (DeadBugStartMenuController candidate in candidates)
        {
            if (candidate.gameObject.scene == gameObject.scene)
            {
                presentationController = candidate;
                return;
            }
        }
    }

    private void ResolveVoicePromptManager()
    {
        if (voicePromptManager != null)
        {
            return;
        }

        VoicePromptManager[] candidates =
            FindObjectsOfType<VoicePromptManager>(true);
        foreach (VoicePromptManager candidate in candidates)
        {
            if (candidate.gameObject.scene == gameObject.scene)
            {
                voicePromptManager = candidate;
                return;
            }
        }
    }

    private void ResolveCoachLabel()
    {
        if (coachLabel != null)
        {
            return;
        }

        Animator coachAnimator = motionRecorder != null
            ? motionRecorder.CoachAnimator
            : null;
        if (coachAnimator == null)
        {
            return;
        }

        foreach (Transform candidate in
            coachAnimator.GetComponentsInChildren<Transform>(true))
        {
            if (candidate.name == "CoachLabel")
            {
                coachLabel = candidate.gameObject;
                return;
            }
        }
    }

    private void CaptureUserRotationBeforeDirectionLock(Transform userRoot)
    {
        if (hasUserRotationBeforeDirectionLock || userRoot == null)
        {
            return;
        }

        directionLockedUserRoot = userRoot;
        directionLockedUserOriginalParent = userRoot.parent;
        userLocalRotationBeforeDirectionLock = userRoot.localRotation;
        hasUserRotationBeforeDirectionLock = true;
    }

    private void RestoreUserRotationBeforeDirectionLock()
    {
        if (!hasUserRotationBeforeDirectionLock ||
            directionLockedUserRoot == null)
        {
            ClearCapturedUserRotation();
            return;
        }

        // The practice avatar hierarchy is authored once and remains stable.
        // Only restore when it is still the same hierarchy, avoiding a write to
        // a replacement model loaded by a motion source during the session.
        if (directionLockedUserRoot.parent ==
            directionLockedUserOriginalParent)
        {
            directionLockedUserRoot.localRotation =
                userLocalRotationBeforeDirectionLock;
        }

        ClearCapturedUserRotation();
    }

    private void ClearCapturedUserRotation()
    {
        directionLockedUserRoot = null;
        directionLockedUserOriginalParent = null;
        userLocalRotationBeforeDirectionLock = Quaternion.identity;
        hasUserRotationBeforeDirectionLock = false;
    }

    private void ResetUserDirectionLock()
    {
        displayYawRestore?.Restore();
        userDisplayYawRestore?.Restore();
        coachDisplayYaw = 0f;
        initialCoachDisplayYaw = 0f;
        initialCoachViewPending = false;
        initialViewCoach = null;
        userDisplayYaw = 0f;
        aligningInitialUserYaw = false;
        followHeadingAxis = FollowHeadingAxis.None;
        ResetFollowHeadingAcquisition();
        RestoreUserRotationBeforeDirectionLock();
        RestoreAuthoredCoachRotation();
        preparationDirectionAlignmentActive = false;
        hasAlignedDuringPreparation = false;
        hasLockedUserRotation = false;
        preparationPoseReadySeconds = 0f;
        preparationPoseMissSeconds = 0f;
        secondsSinceFreshTrackerBones = float.PositiveInfinity;
        lockedUserRotationInReference = Quaternion.identity;
        lockedCoachVerticalAlignmentOffset = 0f;
        avatarDirectionReference = null;
    }

    private void ShowOrientationSelection(Transform parent)
    {
        if (orientationSelectionRoot != null)
        {
            return;
        }

        orientationMode = CoachOrientationMode.FollowUser;
        orientationSelectionRoot = new GameObject("CoachOrientationSelection");
        RectTransform selectionRect = orientationSelectionRoot.AddComponent<RectTransform>();
        selectionRect.SetParent(parent, false);
        selectionRect.anchorMin = Vector2.zero;
        selectionRect.anchorMax = Vector2.one;
        selectionRect.offsetMin = Vector2.zero;
        selectionRect.offsetMax = Vector2.zero;

        GameObject panelObject = new GameObject("Panel");
        panelObject.transform.SetParent(orientationSelectionRoot.transform, false);
        RectTransform panel = panelObject.AddComponent<RectTransform>();
        panel.anchorMin = new Vector2(0.5f, 0f);
        panel.anchorMax = new Vector2(0.5f, 0f);
        panel.pivot = new Vector2(0.5f, 0.5f);
        panel.anchoredPosition = new Vector2(0f, 100f);
        panel.sizeDelta = new Vector2(900f, 160f);
        Image panelImage = panelObject.AddComponent<Image>();
        panelImage.color = new Color(0.04f, 0.06f, 0.09f, 0.96f);

        TMP_Text title = CreateOrientationText(
            panelObject.transform,
            "教练朝向（默认 A）",
            new Vector2(0f, 52f),
            new Vector2(800f, 40f),
            26f);
        title.alignment = TextAlignmentOptions.Center;
        CreateOrientationButton(
            panelObject.transform,
            "A  教练跟随我的方向",
            new Vector2(-210f, 0f),
            () => SelectOrientation(CoachOrientationMode.FollowUser));
        CreateOrientationButton(
            panelObject.transform,
            "B  我跟随教练的方向",
            new Vector2(210f, 0f),
            () => SelectOrientation(CoachOrientationMode.AlignUserToCoach));
        TMP_Text hint = CreateOrientationText(
            panelObject.transform,
            "A 教练持续跟随你转向 · B 你的显示模型对齐教练",
            new Vector2(0f, -55f),
            new Vector2(850f, 36f),
            22f);
        hint.alignment = TextAlignmentOptions.Center;
        SelectOrientation(CoachOrientationMode.FollowUser);
    }

    private TMP_Text CreateOrientationText(
        Transform parent,
        string text,
        Vector2 position,
        Vector2 size,
        float fontSize)
    {
        GameObject textObject = new GameObject("Text");
        textObject.transform.SetParent(parent, false);
        RectTransform rect = textObject.AddComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        TMP_Text label = textObject.AddComponent<TextMeshProUGUI>();
        label.text = text;
        label.font = ResolveOrientationFont();
        label.fontSize = fontSize;
        label.color = Color.white;
        label.alignment = TextAlignmentOptions.MidlineLeft;
        return label;
    }

    private TMP_FontAsset ResolveOrientationFont()
    {
        if (orientationFont != null)
        {
            return orientationFont;
        }

        foreach (TMP_Text existingText in FindObjectsOfType<TMP_Text>(true))
        {
            if (existingText.font != null &&
                existingText.font.name.IndexOf("SourceHan", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                orientationFont = existingText.font;
                return orientationFont;
            }
        }

        foreach (TMP_FontAsset loadedFont in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
        {
            if (loadedFont != null &&
                loadedFont.name.IndexOf("SourceHan", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                orientationFont = loadedFont;
                return orientationFont;
            }
        }

        return TMP_Settings.defaultFontAsset;
    }

    private void CreateOrientationButton(
        Transform parent,
        string text,
        Vector2 position,
        UnityEngine.Events.UnityAction action)
    {
        GameObject buttonObject = new GameObject(text);
        buttonObject.transform.SetParent(parent, false);
        RectTransform rect = buttonObject.AddComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = new Vector2(390f, 60f);
        Image image = buttonObject.AddComponent<Image>();
        image.color = new Color(0.15f, 0.55f, 0.72f, 1f);
        Button button = buttonObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(action);
        TMP_Text label = CreateOrientationText(
            buttonObject.transform,
            text,
            Vector2.zero,
            rect.sizeDelta,
            26f);
        label.alignment = TextAlignmentOptions.Center;
    }

    private void SelectOrientation(CoachOrientationMode mode)
    {
        RestoreUserRotationBeforeDirectionLock();
        RestoreAuthoredCoachRotation();
        orientationMode = mode;
        ResetUserDirectionLock();
        if (orientationSelectionRoot != null)
        {
            Button[] buttons = orientationSelectionRoot.GetComponentsInChildren<Button>();
            for (int i = 0; i < buttons.Length; i++)
                buttons[i].image.color = i == (int)mode
                    ? new Color(0.08f, 0.55f, 0.65f, 1f)
                    : new Color(0.23f, 0.28f, 0.33f, 1f);
        }
    }

    private void DestroyOrientationSelection()
    {
        if (orientationSelectionRoot != null)
        {
            Destroy(orientationSelectionRoot);
            orientationSelectionRoot = null;
        }

    }

    public void ShowOrientationSelectionForStart(Transform parent)
    {
        if (!practiceRunning)
        {
            ShowOrientationSelection(parent);
        }
    }

    private void DisableLegacyDifficultySelectionPanel()
    {
        if (difficultySelectionUI == null)
        {
            return;
        }

        Canvas[] selectionCanvases =
            difficultySelectionUI.GetComponentsInParent<Canvas>(true);
        foreach (Canvas selectionCanvas in selectionCanvases)
        {
            selectionCanvas.enabled = false;
        }

        difficultySelectionUI?.Hide();
    }

    /// <summary>
    /// 重置难度配置状态（用于重新选择难度）
    /// </summary>
    public void ResetDifficultyConfiguration()
    {
        ApplyDefaultDifficulty();
        DisableLegacyDifficultySelectionPanel();
    }

    public DifficultyLevel DefaultDifficulty => defaultDifficulty;
    public bool IsDifficultyConfigured => difficultyConfigured;
    public bool IsIntroductionPlaying =>
        practiceRunning && !trainingPlaybackStarted;
    public bool HasTrainingPlaybackStarted => trainingPlaybackStarted;
}

// Restore before normal Update and animation/receiver processing. The display transform is
// applied again only after those systems and pose observation have run.
[DefaultExecutionOrder(-32000)]
public class DisplayYawRestore : MonoBehaviour
{
    private Transform root;
    private Quaternion rawLocalRotation;
    private Vector3 rawLocalScale;
    private bool scaleOverridden;

    public void Apply(Transform target, Vector3 up, float yaw)
    {
        Restore();
        root = target;
        rawLocalRotation = root.localRotation;
        root.rotation = Quaternion.AngleAxis(yaw, up) * root.rotation;
    }

    public void ApplyScale(Transform target, float scale, Vector3 up, float yaw)
    {
        Restore();
        root = target;
        rawLocalRotation = root.localRotation;
        rawLocalScale = root.localScale;
        scaleOverridden = true;
        root.rotation = Quaternion.AngleAxis(yaw, up) * root.rotation;
        root.localScale = rawLocalScale * scale;
    }

    public void Restore()
    {
        if (root != null)
        {
            root.localRotation = rawLocalRotation;
            if (scaleOverridden) root.localScale = rawLocalScale;
        }
        scaleOverridden = false;
        root = null;
    }

    private void Update() { Restore(); }
    private void OnDisable() { Restore(); }
}
