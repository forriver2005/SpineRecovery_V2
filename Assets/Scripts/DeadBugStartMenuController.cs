using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

public class DeadBugStartMenuController : MonoBehaviour
{
    public const float PracticeControlTopY = 350f;
    public const float PracticeControlVerticalSpacing = 175f;
    public event Action TrainingStarted;
    public Func<bool> TrainingStartAllowed { get; set; }
    public Func<string> TrainingStartBlockedReason { get; set; }
    public Func<bool> ExternalTrainingStart { get; set; }
    internal bool UsesCustomStartMenu { private get; set; }
    public bool IsFlowTestCalibrationBypassed => poseScorer != null && poseScorer.IsFlowTestCalibrationBypassed;
    private string thresholdLevel;
    public string SelectedDifficultyKey => thresholdLevel ?? (selectedDifficulty == Difficulty.Simple ? "simple" : selectedDifficulty == Difficulty.Hard ? "hard" : "standard");
    public Button TrainingStartButton => startButton;
    public bool IsTrainingMenuVisible => menuRoot != null && menuRoot.activeSelf;

    private enum Difficulty
    {
        Simple,
        Standard,
        Hard
    }

    [Header("Menu")]
    [SerializeField] private GameObject menuRoot;
    [SerializeField] private GameObject endMenuRoot;
    [SerializeField] private Button startButton;
    [Tooltip("Only hide the start menu when Start Training is clicked. Use this in Practice so its existing threshold-selection flow remains in control.")]
    [SerializeField] private bool hideMenuOnlyOnStart;
    [Tooltip("Model animators whose renderers stay hidden while the start menu is visible.")]
    [SerializeField] private Animator[] modelsHiddenWhileMenuVisible;
    [SerializeField] private GameObject gamingCanvasRoot;
    [SerializeField] private Button simpleDifficultyButton;
    [SerializeField] private Button standardDifficultyButton;
    [SerializeField] private Button hardDifficultyButton;
    [SerializeField] private Sprite selectedDifficultySprite;
    [SerializeField] private Sprite unselectedDifficultySprite;
    [SerializeField] private TMP_Text timesText;
    [SerializeField] private int simpleTimes = 4;
    [SerializeField] private int standardTimes = 8;
    [SerializeField] private int hardTimes = 12;
    [Header("Modal Layering")]
    [Tooltip("World-space content to hide while the start or completion menu is open. This keeps the menu as the visual top layer even when models are closer to the camera.")]
    [SerializeField] private GameObject[] occludedWorldRoots;
    [Tooltip("Hide every other scene Canvas and Renderer while a Practice confirmation/completion menu is visible.")]
    [SerializeField] private bool hideAllPracticeVisualsWhileMenuVisible = true;
    [Tooltip("Canvases that must remain visible for menu interaction, such as the gaze cursor.")]
    [SerializeField] private Canvas[] canvasesVisibleWhileMenuOpen;

    [Header("Training")]
    [SerializeField] private CoachActionController coachActionController;
    [SerializeField] private SegmentedCoachController practiceCoachController;
    [SerializeField] private PracticeSessionController practiceSessionController;
    [SerializeField] private DeadBugGamingPoseScorer poseScorer;
    [SerializeField] private DeadBugGamingSideFeedback sideFeedback;
    [SerializeField] private GameObject actionMenu;
    [Tooltip("The Practice control panel. It is resolved by name in legacy scenes when not assigned.")]
    [SerializeField] private GameObject practiceActionMenu;
    [SerializeField] private DeadBugCountdownController countdownController;
    [SerializeField] private RhythmSongClock rhythmSongClock;

    [Header("Difficulty Actions")]
    [SerializeField] private string simpleActionStateName = "basic1";
    [SerializeField] private string standardActionStateName = "Deadbug1";
    [SerializeField] private string hardActionStateName = "basic3";
    [SerializeField] private Difficulty defaultDifficulty = Difficulty.Standard;

    private Difficulty selectedDifficulty;
    private ScorePopup pendingPracticeScorePopup;
    private VoicePromptManager completionVoicePromptManager;
    private bool practiceCompletionGateActive;
    private bool practiceCompletionPresentationReady;
    private bool practiceCompletionUserUpright;
    private bool practiceCompletionChoicesVisible;
    private float practiceCompletionWaitElapsed;
    private PoseScorer practicePoseScorer;
    private readonly Dictionary<GameObject, bool> occludedRootActiveStates =
        new Dictionary<GameObject, bool>();
    private readonly Dictionary<Renderer, bool> menuHiddenRendererStates = new Dictionary<Renderer, bool>();
    private readonly Dictionary<Renderer, bool> modalHiddenRendererStates =
        new Dictionary<Renderer, bool>();
    private readonly Dictionary<Canvas, bool> modalHiddenCanvasStates =
        new Dictionary<Canvas, bool>();
    private TMP_Text calibrationStatusText;
    private string originalStartButtonText;
    private bool originalStartButtonTextActive;
    private bool calibrationStatusCached;
    private Button pauseCoachPicker;
    private Canvas practicePause;
    private GameObject gameVersionPicker;
    private readonly List<GameObject> controlsHiddenByGamePicker = new List<GameObject>();

    private bool IsPracticeCoachMode =>
        hideMenuOnlyOnStart || practiceCoachController != null;

    private void Awake()
    {
        ResolvePracticeCoachController();
        ResolvePracticeSessionController();
        if (UsesCustomStartMenu)
            SetPracticeActionMenuCanvasVisible(false);
        else
            ConfigurePracticeActionMenu();
        if (!UsesCustomStartMenu && practiceCoachController != null)
        {
            practiceCoachController.OnAllComplete += ShowEndMenu;
        }

        // Current lessons start automatically. The host is the active PracticeSession,
        // so it must never be used as a menu root or hidden during playback.
        if (PracticeSessionController.IsCurrentCoachScene(gameObject.scene.name))
        {
            SetPracticeActionMenuCanvasVisible(false);
            SelectDifficulty(defaultDifficulty);
            return;
        }

        if (menuRoot == null)
        {
            menuRoot = gameObject;
        }

        ResolveTimesText();
        ResolveGamingCanvasRoot();
        ResolveEndMenuRoot();
        SpineFlowTrainingSession.PracticeStartConfirmationReset +=
            HandlePracticeStartConfirmationReset;
        SpineFlowTrainingSession.MobileSessionAccepted += RefreshTrainingVolumeText;
        InitializePresentation(SpineFlowTrainingSession.ShouldShowPracticeStartConfirmation);

        if (endMenuRoot != null)
        {
            endMenuRoot.SetActive(false);
        }

        if (actionMenu == null)
        {
            actionMenu = gamingCanvasRoot;
        }

        if (actionMenu != null)
        {
            actionMenu.SetActive(false);
        }

        if (countdownController == null)
        {
            countdownController = FindObjectOfType<DeadBugCountdownController>(true);
        }

        if (rhythmSongClock == null)
        {
            rhythmSongClock = FindObjectOfType<RhythmSongClock>(true);
        }

        if (coachActionController == null)
        {
            coachActionController = FindObjectOfType<CoachActionController>();
        }

        if (!UsesCustomStartMenu && coachActionController != null)
        {
            coachActionController.ActionCompleted += ShowEndMenu;
        }

        if (sideFeedback == null)
        {
            sideFeedback = FindObjectOfType<DeadBugGamingSideFeedback>();
        }

        if (startButton == null)
        {
            startButton = FindStartButton();
        }

        if (startButton != null)
        {
            startButton.onClick.AddListener(StartTraining);
        }
        else
        {
            Debug.LogWarning("DeadBugStartMenuController needs a Start Button reference.", this);
        }

        if (poseScorer == null)
        {
            poseScorer = FindObjectOfType<DeadBugGamingPoseScorer>(true);
        }

        if (poseScorer != null)
        {
            poseScorer.CalibrationStateChanged += HandleCalibrationStateChanged;
            poseScorer.CalibrationProgressChanged += HandleCalibrationProgressChanged;
            CacheCalibrationStatusText();
            ApplyCalibrationGate();
        }

        ResolveDifficultyButtons();
        // Some games reuse a coach scene. Only a free coach lesson owns a difficulty picker.
        if (IsPracticeCoachMode && !CoachModeNavigation.TryGetCoachSceneForGame(gameObject.scene.name, out _) &&
            SpineRecovery.App.AppBootstrap.Instance?.Training.IsV2Prescription != true)
        {
            RegisterDifficultyButton(simpleDifficultyButton, Difficulty.Simple);
            RegisterDifficultyButton(standardDifficultyButton, Difficulty.Standard);
            RegisterDifficultyButton(hardDifficultyButton, Difficulty.Hard);
        }
        else
        {
            if (simpleDifficultyButton != null) simpleDifficultyButton.gameObject.SetActive(false);
            if (standardDifficultyButton != null) standardDifficultyButton.gameObject.SetActive(false);
            if (hardDifficultyButton != null) hardDifficultyButton.gameObject.SetActive(false);
        }
        SelectDifficulty(defaultDifficulty);
    }

    private void ConfigurePracticeStartPresentation()
    {
        if (!IsPracticeCoachMode) return;
        if (PracticeSessionController.IsCurrentCoachScene(gameObject.scene.name)) return;
        string key = VoicePromptManager.GetPracticeActionKey();
        string title = key == "deadbug" ? "死虫式" : key == "birddog" ? "鸟狗式" :
            key == "hipthrust" ? "臀桥" : key == "catcamel" ? "卧位猫式" :
            key == "sidebridge" ? "侧桥" : key == "curlup" ? "卷腹" : null;
        // The recorded Practice route is a normal patient-facing lesson; do not expose
        // production metadata such as the recording source in the UI.
        if (title != null && menuRoot != null)
        {
            Transform info = menuRoot.transform.Find("BackGroundPanel/DBUI");
            if (info != null)
            {
                Image bakedInfo = info.GetComponent<Image>();
                if (bakedInfo != null) bakedInfo.enabled = false;
                GameObject titleObject = new GameObject("CoachActionTitle", typeof(RectTransform));
                RectTransform rect = titleObject.GetComponent<RectTransform>();
                rect.SetParent(info, false);
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = Vector2.zero;
                rect.offsetMax = Vector2.zero;
                TMP_Text label = titleObject.AddComponent<TextMeshProUGUI>();
                label.font = timesText != null ? timesText.font : TMP_Settings.defaultFontAsset;
                label.text = title + "\n<size=20>先观看讲解与完整示范，再跟随教练练习。</size>";
                label.fontSize = 42f;
                label.color = new Color(0.1f, 0.16f, 0.22f);
                label.alignment = TextAlignmentOptions.Center;
                label.raycastTarget = false;
            }
        }
    }

    private void ResolveGamingCanvasRoot()
    {
        if (gamingCanvasRoot == null || gamingCanvasRoot.name != "GamingCanvas")
        {
            Transform[] sceneTransforms = FindObjectsOfType<Transform>(true);
            foreach (Transform sceneTransform in sceneTransforms)
            {
                if (sceneTransform.name == "GamingCanvas")
                {
                    gamingCanvasRoot = sceneTransform.gameObject;
                    break;
                }
            }
        }
    }

    private void ResolveEndMenuRoot()
    {
        if (endMenuRoot != null)
        {
            return;
        }

        Transform[] sceneTransforms = FindObjectsOfType<Transform>(true);
        foreach (Transform sceneTransform in sceneTransforms)
        {
            if (sceneTransform.name == "EndMenuCanvas")
            {
                endMenuRoot = sceneTransform.gameObject;
                break;
            }
        }
    }

    private void ResolvePracticeActionMenu()
    {
        if (practiceActionMenu != null)
        {
            return;
        }

        Transform[] sceneTransforms = FindObjectsOfType<Transform>(true);
        foreach (Transform sceneTransform in sceneTransforms)
        {
            if (sceneTransform.gameObject.scene == gameObject.scene &&
                sceneTransform.name == "ActionMenu")
            {
                practiceActionMenu = sceneTransform.gameObject;
                break;
            }
        }
    }

    private void ConfigurePracticeActionMenu()
    {
        if (!IsPracticeCoachMode)
        {
            return;
        }

        ResolvePracticeActionMenu();
        if (practiceActionMenu == null)
        {
            return;
        }

        CloseGameVersionPicker();
        if (practiceActionMenu.transform.Find("ActionLibrary") == null)
        {
            Transform start = practiceActionMenu.transform.Find("Start");
            SceneSwitcher switcher = practiceActionMenu.GetComponent<SceneSwitcher>();
            if (start != null && switcher != null)
            {
                GameObject libraryButton = Instantiate(start.gameObject, practiceActionMenu.transform);
                libraryButton.name = "ActionLibrary";
                Button button = libraryButton.GetComponent<Button>();
                button.onClick = new Button.ButtonClickedEvent();
                button.onClick.AddListener(switcher.LoadActionLibraryScene);
                Image image = libraryButton.GetComponent<Image>();
                Sprite librarySprite = Resources.Load<Sprite>(
                    "ActionLibrary/ActionLibraryButton");
                if (image != null && librarySprite != null)
                {
                    image.sprite = librarySprite;
                }
                TMP_Text label = libraryButton.GetComponentInChildren<TMP_Text>(true);
                if (label != null) label.text = "动作库";
            }
        }

        foreach (Transform child in practiceActionMenu.transform)
        {
            if (child.name == "Pause" || child.name == "Back" || child.name == "PlayBack")
            {
                child.gameObject.SetActive(false);
                continue;
            }

            int columnIndex;
            switch (child.name)
            {
                case "Start":
                    columnIndex = 0;
                    break;
                case "Game":
                    if (!CoachModeNavigation.IsSupportedCoachScene(gameObject.scene.name))
                    {
                        child.gameObject.SetActive(false);
                        continue;
                    }
                    columnIndex = 1;
                    break;
                case "Home":
                    columnIndex = 2;
                    break;
                case "ActionLibrary":
                    columnIndex = 3;
                    break;
                default:
                    continue;
            }

            child.gameObject.SetActive(true);
            if (columnIndex > 1 && !CoachModeNavigation.IsSupportedCoachScene(gameObject.scene.name))
                columnIndex--;
            if (child is RectTransform rectTransform)
            {
                rectTransform.sizeDelta = new Vector2(380f, 140f);
                rectTransform.anchoredPosition = new Vector2(
                    0f,
                    PracticeControlTopY -
                    columnIndex * PracticeControlVerticalSpacing);

                TMP_Text buttonText =
                    child.GetComponentInChildren<TMP_Text>(true);
                if (buttonText != null)
                {
                    buttonText.fontSize = 48f;
                }
            }
        }
    }

    private void OnDestroy()
    {
        CancelPendingPracticeCompletion();
        RestoreOccludedWorldRoots();
        RestoreModelsHiddenByMenu();
        RestoreSceneVisualsHiddenByMenu();
        SpineFlowTrainingSession.PracticeStartConfirmationReset -=
            HandlePracticeStartConfirmationReset;
        SpineFlowTrainingSession.MobileSessionAccepted -= RefreshTrainingVolumeText;

        if (coachActionController != null)
        {
            coachActionController.ActionCompleted -= ShowEndMenu;
        }

        if (practiceCoachController != null)
        {
            practiceCoachController.OnAllComplete -= ShowEndMenu;
        }

        if (startButton != null)
        {
            startButton.onClick.RemoveListener(StartTraining);
        }

        if (poseScorer != null)
        {
            poseScorer.CalibrationStateChanged -= HandleCalibrationStateChanged;
            poseScorer.CalibrationProgressChanged -= HandleCalibrationProgressChanged;
        }

        UnregisterDifficultyButton(simpleDifficultyButton, Difficulty.Simple);
        UnregisterDifficultyButton(standardDifficultyButton, Difficulty.Standard);
        UnregisterDifficultyButton(hardDifficultyButton, Difficulty.Hard);
    }

    private void Start()
    {
        ConfigurePracticeStartPresentation();
        if (!IsPracticeCoachMode &&
            GamingGuideNavigation.ConsumeCalibrationRestart(gameObject.scene.name))
        {
            StartCoroutine(RestartCalibrationAfterGuide());
        }
    }

    // The practice controller drives completion on the lesson clock.
    public void UpdatePracticeCompletionGate(float deltaTime)
    {
        // The final score popup and a spoken completion cue can finish in
        // either order. Prefer their natural completion, with a bounded wait
        // so a missing callback or upright pose cannot hide the controls.
        if (!practiceCompletionGateActive || MobileCoachControls.IsPaused) return;
        practiceCompletionWaitElapsed += Mathf.Max(0f, deltaTime);
        float timeout = practicePoseScorer != null ? practicePoseScorer.ProgressionTimeoutSeconds
            : PoseScorer.DefaultProgressionTimeoutSeconds;
        if (practiceCompletionWaitElapsed >= timeout &&
            (!practiceCompletionPresentationReady || !practiceCompletionUserUpright ||
             !IsPracticeCompletionVoiceFinished()))
        {
            ScorePopup pending = pendingPracticeScorePopup;
            CancelPendingPracticeCompletion();
            pending?.HideImmediately();
            ResolveCompletionVoicePromptManager();
            completionVoicePromptManager?.StopAll();
            practiceCompletionPresentationReady = true;
            practiceCompletionUserUpright = true;
            Debug.Log("[CoachFlow] Completion presentation deadline reached; showing controls.", this);
        }
        if (practiceCompletionPresentationReady && practiceCompletionUserUpright)
        {
            TryShowGatedPracticeCompletionControls();
        }
    }

    private IEnumerator RestartCalibrationAfterGuide()
    {
        // Let the returned scene finish enabling its avatar and VMC receiver
        // before collecting the first standing calibration sample.
        yield return null;

        if (poseScorer == null)
        {
            poseScorer = FindObjectOfType<DeadBugGamingPoseScorer>(true);
        }

        if (poseScorer == null)
        {
            Debug.LogError(
                "Cannot restart standing calibration after the gaming guide: " +
                "DeadBugGamingPoseScorer was not found.",
                this);
            yield break;
        }

        poseScorer.BeginCalibration();
        ApplyCalibrationGate();
    }

    private void InitializePresentation(bool shouldShowPracticeStartConfirmation)
    {
        if (UsesCustomStartMenu)
        {
            menuRoot.SetActive(false);
            return;
        }

        if (!IsPracticeCoachMode || shouldShowPracticeStartConfirmation)
        {
            ShowMenu();
            return;
        }

        // Returning from Replay, Game, or another scene keeps the one-time
        // mobile confirmation acknowledged. Re-enter the same controls-only
        // state that follows that confirmation instead of revealing the
        // avatars underneath the four Practice controls.
        ShowPracticeSelectionControlsOnly();
    }

    public void StartTraining()
    {
        if (TrainingStartAllowed != null && !TrainingStartAllowed())
        {
            ShowCalibrationStatus(TrainingStartBlockedReason?.Invoke() ?? "请先完成校准并连接传感器");
            return;
        }

        // Recorded-action games reuse a practice menu, but own their start and
        // readiness checks. Dispatch before the copied practice/calibration flow.
        if (ExternalTrainingStart != null)
        {
            if (!ExternalTrainingStart()) return;
            TrainingStarted?.Invoke();
            if (startButton != null) startButton.interactable = false;
            if (menuRoot != null) menuRoot.SetActive(false);
            return;
        }

        // Game scenes copied from practice can still carry the old coach components.
        if (ExternalTrainingStart != null)
        {
            if (!ExternalTrainingStart()) return;
            TrainingStarted?.Invoke();
            if (startButton != null) startButton.interactable = false;
            if (menuRoot != null) menuRoot.SetActive(false);
            return;
        }

        if (IsPracticeCoachMode && practiceSessionController != null)
        {
            SpineFlowTrainingSession.AcknowledgePracticeStartConfirmation();
            practiceSessionController.StartPractice();
            return;
        }

        if (!IsPracticeCoachMode && poseScorer != null && !poseScorer.CanStartTraining)
        {
            ApplyCalibrationGate();
            if (!poseScorer.IsCalibrating)
            {
                poseScorer.BeginCalibration();
            }
            return;
        }

        string selectedActionStateName = GetSelectedActionStateName();
        TrainingStarted?.Invoke();
        if (IsPracticeCoachMode)
        {
            SpineFlowTrainingSession.AcknowledgePracticeStartConfirmation();
        }

        if (!IsPracticeCoachMode)
        {
            SpineFlowTrainingSession.BeginGameTraining(
                selectedDifficulty.ToString().ToLowerInvariant());
        }

        if (startButton != null)
        {
            startButton.interactable = false;
        }

        if (rhythmSongClock != null)
        {
            rhythmSongClock.StartMusicImmediately();
        }

        if (endMenuRoot != null)
        {
            endMenuRoot.SetActive(false);
        }

        if (menuRoot != null)
        {
            menuRoot.SetActive(false);
        }

        if (hideMenuOnlyOnStart)
        {
            // Confirmation only opens the control phase. Keep the avatars and
            // all non-control presentation hidden until Play actually starts
            // the segmented coach sequence.
            ShowPracticeSelectionControlsOnly();
            return;
        }

        RestoreModelsHiddenByMenu();
        RestoreSceneVisualsHiddenByMenu();
        RestoreOccludedWorldRoots();
        DisableRetiredDifficultySelectionCanvas();

        if (gamingCanvasRoot != null)
        {
            gamingCanvasRoot.SetActive(true);
        }

        if (sideFeedback != null)
        {
            sideFeedback.HideUserModelForTraining();
        }

        if (actionMenu != null)
        {
            actionMenu.SetActive(true);
        }

        if (countdownController != null)
        {
            countdownController.BeginCountdown(selectedActionStateName);
        }
        else if (coachActionController != null)
        {
            coachActionController.PlayAction(selectedActionStateName);
        }
    }

    public void ShowMenu()
    {
        if (menuRoot == null || UsesCustomStartMenu) return;
        RefreshTrainingVolumeText();
        menuRoot.SetActive(true);

        HideWorldContentForMenu();
        if (IsPracticeCoachMode)
        {
            SetPracticeActionMenuCanvasVisible(false);
        }

        if (gamingCanvasRoot != null)
        {
            gamingCanvasRoot.SetActive(false);
        }

        if (sideFeedback != null)
        {
            sideFeedback.RestoreUserModelVisibility();
        }

        if (startButton != null)
        {
            startButton.interactable =
                IsPracticeCoachMode || poseScorer == null || poseScorer.CanStartTraining;
        }
        ApplyCalibrationGate();
    }

    private void HideWorldContentForMenu()
    {
        if (IsPracticeCoachMode)
        {
            SetPracticeToolbarVisible(false);
            HideOccludedWorldRoots();
            HideSceneVisualsExceptMenus();
            return;
        }

        HideModelsBehindMenu();
    }

    private void HandlePracticeStartConfirmationReset()
    {
        if (IsPracticeCoachMode)
        {
            ShowMenu();
        }
    }

    private void HideSceneVisualsExceptMenus()
    {
        if (!hideAllPracticeVisualsWhileMenuVisible)
        {
            return;
        }

        foreach (Renderer sceneRenderer in FindObjectsOfType<Renderer>(true))
        {
            if (sceneRenderer == null ||
                sceneRenderer.gameObject.scene != gameObject.scene ||
                IsPartOfMenu(sceneRenderer.transform) ||
                modalHiddenRendererStates.ContainsKey(sceneRenderer))
            {
                continue;
            }

            modalHiddenRendererStates.Add(sceneRenderer, sceneRenderer.enabled);
            sceneRenderer.enabled = false;
        }

        foreach (Canvas sceneCanvas in FindObjectsOfType<Canvas>(true))
        {
            if (sceneCanvas == null ||
                sceneCanvas.gameObject.scene != gameObject.scene ||
                IsPartOfMenu(sceneCanvas.transform) ||
                IsCanvasAllowedWhileMenuOpen(sceneCanvas) ||
                modalHiddenCanvasStates.ContainsKey(sceneCanvas))
            {
                continue;
            }

            modalHiddenCanvasStates.Add(sceneCanvas, sceneCanvas.enabled);
            sceneCanvas.enabled = false;
        }
    }

    private bool IsPartOfMenu(Transform candidate)
    {
        return IsTransformUnderRoot(candidate, menuRoot) ||
            IsTransformUnderRoot(candidate, endMenuRoot);
    }

    private static bool IsTransformUnderRoot(Transform candidate, GameObject root)
    {
        if (candidate == null || root == null)
        {
            return false;
        }

        Transform rootTransform = root.transform;
        return candidate == rootTransform || candidate.IsChildOf(rootTransform);
    }

    private bool IsCanvasAllowedWhileMenuOpen(Canvas candidate)
    {
        if (canvasesVisibleWhileMenuOpen != null)
        {
            foreach (Canvas allowedCanvas in canvasesVisibleWhileMenuOpen)
            {
                if (candidate == allowedCanvas)
                {
                    return true;
                }
            }
        }

        // Keep legacy scenes usable before their explicit gaze-canvas reference
        // is serialized.
        return candidate.name == "GazedotCanvas";
    }

    private void RestoreSceneVisualsHiddenByMenu()
    {
        foreach (KeyValuePair<Renderer, bool> rendererState in modalHiddenRendererStates)
        {
            if (rendererState.Key != null)
            {
                rendererState.Key.enabled = rendererState.Value;
            }
        }

        modalHiddenRendererStates.Clear();

        foreach (KeyValuePair<Canvas, bool> canvasState in modalHiddenCanvasStates)
        {
            if (canvasState.Key != null)
            {
                canvasState.Key.enabled = canvasState.Value;
            }
        }

        modalHiddenCanvasStates.Clear();
    }

    private void HideModelsBehindMenu()
    {
        if (modelsHiddenWhileMenuVisible == null)
        {
            return;
        }

        Renderer[] sceneRenderers = FindObjectsOfType<Renderer>(true);
        foreach (Animator modelAnimator in modelsHiddenWhileMenuVisible)
        {
            if (modelAnimator == null)
            {
                continue;
            }

            foreach (Renderer modelRenderer in sceneRenderers)
            {
                if (!RendererBelongsToAnimator(modelRenderer, modelAnimator))
                {
                    continue;
                }

                if (!menuHiddenRendererStates.ContainsKey(modelRenderer))
                {
                    menuHiddenRendererStates.Add(modelRenderer, modelRenderer.enabled);
                }

                modelRenderer.enabled = false;
            }
        }
    }

    private static bool RendererBelongsToAnimator(Renderer modelRenderer, Animator modelAnimator)
    {
        if (modelRenderer == null || modelAnimator == null)
        {
            return false;
        }

        Transform animatorRoot = modelAnimator.transform;
        Transform rendererTransform = modelRenderer.transform;
        if (rendererTransform == animatorRoot || rendererTransform.IsChildOf(animatorRoot))
        {
            return true;
        }

        Animator ownerAnimator = modelRenderer.GetComponentInParent<Animator>();
        if (ownerAnimator == modelAnimator)
        {
            return true;
        }

        SkinnedMeshRenderer skinnedRenderer = modelRenderer as SkinnedMeshRenderer;
        if (skinnedRenderer == null)
        {
            return false;
        }

        Transform rootBone = skinnedRenderer.rootBone;
        if (rootBone != null &&
            (rootBone == animatorRoot || rootBone.IsChildOf(animatorRoot)))
        {
            return true;
        }

        Transform[] bones = skinnedRenderer.bones;
        foreach (Transform bone in bones)
        {
            if (bone != null && (bone == animatorRoot || bone.IsChildOf(animatorRoot)))
            {
                return true;
            }
        }

        return false;
    }

    private void RestoreModelsHiddenByMenu()
    {
        foreach (KeyValuePair<Renderer, bool> rendererState in menuHiddenRendererStates)
        {
            if (rendererState.Key != null)
            {
                rendererState.Key.enabled = rendererState.Value;
            }
        }

        menuHiddenRendererStates.Clear();
    }

    private void ShowPracticeSelectionControlsOnly()
    {
        if (UsesCustomStartMenu) return;
        practiceCompletionChoicesVisible = false;
        RestorePracticeActionMenuChoices();
        if (menuRoot != null)
        {
            menuRoot.SetActive(false);
        }

        if (endMenuRoot != null)
        {
            endMenuRoot.SetActive(false);
        }

        // This method can run either immediately after the confirmation menu
        // or on a fresh Practice scene load. Establish the complete modal
        // state here so both paths hide the same non-control presentation.
        HideWorldContentForMenu();
        SetPracticeActionMenuCanvasVisible(true);
        if (practiceActionMenu != null && PracticeSessionController.IsCurrentCoachScene(gameObject.scene.name))
            CoachMenuView.Choices(practiceActionMenu, false);
    }

    public void ShowPracticeControlsAfterNavigation()
    {
        if (IsPracticeCoachMode)
        {
            ShowPracticeSelectionControlsOnly();
        }
    }

    public void BeginPracticePlaybackPresentation()
    {
        if (UsesCustomStartMenu) return;
        practiceCompletionChoicesVisible = false;
        if (menuRoot != null)
        {
            menuRoot.SetActive(false);
        }

        if (endMenuRoot != null)
        {
            endMenuRoot.SetActive(false);
        }

        ResetPracticeCompletionGate();
        RestorePracticeActionMenuChoices();
        RestoreModelsHiddenByMenu();
        RestoreSceneVisualsHiddenByMenu();
        RestoreOccludedWorldRoots();
        DisableRetiredDifficultySelectionCanvas();

        // Keep the GameObject and SegmentedCoachController alive. Only the
        // world-space Canvas is hidden so it cannot overlap the two avatars or
        // receive gaze interaction during formal playback.
        SetPracticeActionMenuCanvasVisible(false);
        SetPracticeToolbarVisible(true);
    }

    /// <summary>
    /// Shows the action menu while
    /// the lesson is paused. Button listeners are rebound here because the
    /// authored scene listeners belong to the start/completion flows.
    /// </summary>
    public bool ShowPracticePauseControls()
    {
        if (UsesCustomStartMenu || !IsPracticeCoachMode)
        {
            return false;
        }

        if (SpineRecovery.App.AppBootstrap.Instance?.Training.CurrentPlan != null)
        {
            SpineRecovery.App.TrainingPauseMenu.ShowCoach(this, practiceActionMenu?.GetComponentInChildren<TMP_Text>(true)?.font);
            return true;
        }

        if (PracticeSessionController.IsCurrentCoachScene(gameObject.scene.name))
        {
            practicePause = TutorialUI.Canvas("教练暂停", 15000, CoachHud.Resolution);
            var shade = TutorialUI.Box(practicePause.transform, "遮罩", Vector2.zero, Vector2.zero,
                CoachHud.PauseShade);
            shade.anchorMin = Vector2.zero;
            shade.anchorMax = Vector2.one;
            CoachMenuView.Pause(practicePause.transform, ResumePracticeFromPause);
            return true;
        }

        ResolvePracticeActionMenu();
        if (practiceActionMenu == null)
        {
            return false;
        }

        HideOccludedWorldRoots();
        HideSceneVisualsExceptMenus();
        ConfigurePracticeActionMenu();
        ConfigurePauseButton("Start", ResumePracticeFromPause);
        ConfigurePauseButton("ActionLibrary", CoachModeNavigation.OpenActionLibraryFromCoach);
        foreach (Transform child in practiceActionMenu.transform)
        {
            bool visible = child.name == "Start" || child.name == "ActionLibrary";
            child.gameObject.SetActive(visible);
            if (!visible) continue;
            Image background = child.GetComponent<Image>();
            if (background != null) background.overrideSprite = null;
            TMP_Text label = child.GetComponentInChildren<TMP_Text>(true);
            if (label != null) label.gameObject.SetActive(false);
        }
        Image startImage = practiceActionMenu.transform.Find("Start")?.GetComponent<Image>();
        if (startImage != null)
        {
            startImage.overrideSprite = Resources.Load<Sprite>("ActionLibrary/ContinueButton");
        }
        if (pauseCoachPicker == null)
        {
            pauseCoachPicker = CoachAvatarPicker.AddPauseButton(practiceActionMenu.transform,
                Vector2.zero, Vector2.zero, practiceStyle: true);
        }
        LayoutPauseButtons();
        pauseCoachPicker.gameObject.SetActive(true);

        SetPracticeActionMenuCanvasVisible(true);
        return true;
    }

    public void HidePracticePauseControls()
    {
        if (practicePause != null)
        {
            practicePause.gameObject.SetActive(false);
            Destroy(practicePause.gameObject);
            practicePause = null;
        }
        if (IsPracticeCoachMode)
        {
            BeginPracticePlaybackPresentation();
        }
    }

    public void HidePracticeToolbarForActionLibrary()
    {
        if (!IsPracticeCoachMode) return;
        SetPracticeActionMenuCanvasVisible(false);
        SetPracticeToolbarVisible(false);
    }

    private void ResumePracticeFromPause()
    {
        MobileCoachControls controls = FindObjectOfType<MobileCoachControls>(true);
        if (controls != null)
        {
            controls.SetPaused(false);
        }
    }

    private void ConfigurePauseButton(
        string objectName,
        UnityAction action)
    {
        Transform buttonTransform = practiceActionMenu.transform.Find(objectName);
        if (buttonTransform == null)
        {
            return;
        }

        Button button = buttonTransform.GetComponent<Button>();
        if (button != null)
        {
            button.onClick = new Button.ButtonClickedEvent();
            button.onClick.AddListener(action);
            button.interactable = true;
        }
    }

    private void LayoutPauseButtons()
    {
        string[] names = { "Start", "ActionLibrary", "SwitchCoach" };
        for (int i = 0; i < names.Length; i++)
        {
            RectTransform rect = practiceActionMenu.transform.Find(names[i]) as RectTransform;
            if (rect == null) continue;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = new Vector2(0f, ((names.Length - 1) * .5f - i) * PracticeControlVerticalSpacing);
            rect.sizeDelta = new Vector2(380f, 140f);
        }
    }

    private void OpenGameFromCoachMenu()
    {
        if (SpineRecovery.App.AppBootstrap.Instance?.Training.IsPrescribedTraining == true)
        {
            CoachModeNavigation.OpenGameFromCoach();
            return;
        }

        ShowGameVersionPicker();
    }

    private void ShowGameVersionPicker()
    {
        if (gameVersionPicker != null) return;
        var games = new List<(string Scene, string Title)>(
            CoachModeNavigation.GetGameVersionsForCoach(gameObject.scene.name));
        if (games.Count == 0) return;

        TMP_FontAsset font = practiceActionMenu.transform.Find("Game")
            ?.GetComponentInChildren<TMP_Text>(true)?.font;
        foreach (Transform control in practiceActionMenu.transform)
        {
            if (!control.gameObject.activeSelf) continue;
            controlsHiddenByGamePicker.Add(control.gameObject);
            control.gameObject.SetActive(false);
        }

        var shade = TutorialUI.Box(practiceActionMenu.transform, "Game Version Picker",
            Vector2.zero, Vector2.zero, Color.black);
        shade.anchorMin = Vector2.zero;
        shade.anchorMax = Vector2.one;
        shade.offsetMin = shade.offsetMax = Vector2.zero;
        gameVersionPicker = shade.gameObject;

        int rows = (games.Count + 1) / 2;
        float halfHeight = rows == 1 ? 226f : 286f;
        var card = TutorialUI.Box(shade, "Card", Vector2.zero, new Vector2(1010f, halfHeight * 2f), Color.clear);
        TutorialUI.Text(card, font, "选择游戏模式", new Vector2(0f, halfHeight - 72f),
            new Vector2(910f, 66f), 46f).fontStyle = FontStyles.Bold;

        for (int i = 0; i < games.Count; i++)
        {
            var game = games[i];
            float x = (i % 2 - .5f) * 460f;
            float y = halfHeight - 206f - (i / 2) * 124f;
            var button = TutorialUI.Button(card, font, game.Title, new Vector2(x, y),
                new Vector2(432f, 112f), () =>
                {
                    CloseGameVersionPicker();
                    CoachModeNavigation.OpenSelectedGameFromCoach(game.Scene);
                }, 34f);
            TutorialUI.ApplyTrainingButtonStyle(button.image);
        }

        var cancel = TutorialUI.Button(card, font, "取消", new Vector2(0f, -halfHeight + 65f),
            new Vector2(240f, 72f), CloseGameVersionPicker, 28f);
        TutorialUI.ApplyTrainingButtonStyle(cancel.image);
    }

    private void CloseGameVersionPicker()
    {
        if (gameVersionPicker == null) return;
        gameVersionPicker.SetActive(false);
        Destroy(gameVersionPicker);
        gameVersionPicker = null;
        foreach (GameObject control in controlsHiddenByGamePicker)
            control.SetActive(true);
        controlsHiddenByGamePicker.Clear();
    }

    private void SetPracticeToolbarVisible(bool visible)
    {
        foreach (MobileCoachControls controls in FindObjectsOfType<MobileCoachControls>(true))
        {
            if (controls.gameObject.scene != gameObject.scene) continue;
            controls.gameObject.SetActive(visible);
            Transform pause = controls.transform.Find("MobilePause");
            if (pause != null) pause.gameObject.SetActive(visible);
            foreach (Canvas canvas in controls.GetComponentsInChildren<Canvas>(true))
                canvas.enabled = visible;
        }
    }

    private void DisableRetiredDifficultySelectionCanvas()
    {
        foreach (Canvas sceneCanvas in FindObjectsOfType<Canvas>(true))
        {
            if (sceneCanvas == null ||
                sceneCanvas.gameObject.scene != gameObject.scene ||
                sceneCanvas.name != "DifficultySelectionCanvas")
            {
                continue;
            }

            sceneCanvas.enabled = false;
            sceneCanvas.gameObject.SetActive(false);
        }
    }

    private void ShowEndMenu()
    {
        if (UsesCustomStartMenu) return;
        // The playback timeline has already ended. Quality data is summarized
        // after the session and never delays the completion controls.
        if (IsPracticeCoachMode)
        {
            // Prescribed lessons advance from PracticeSessionController after the checkpoint.
            if (SpineRecovery.App.AppBootstrap.Instance?.Training.IsPrescribedTraining == true ||
                practiceCompletionChoicesVisible)
            {
                return;
            }

            BeginPracticeCompletionPostureGate();
            MarkPracticeCompletionPresentationReady();
            return;
        }

        if (endMenuRoot == null)
        {
            ResolveEndMenuRoot();
        }

        if (endMenuRoot == null)
        {
            Debug.LogWarning("DeadBugStartMenuController could not find EndMenuCanvas.", this);
            return;
        }

        if (gamingCanvasRoot != null)
        {
            gamingCanvasRoot.SetActive(false);
        }

        HideWorldContentForMenu();

        Transform startMenuTransform = menuRoot != null ? menuRoot.transform : transform;
        Transform endMenuTransform = endMenuRoot.transform;
        endMenuTransform.position = startMenuTransform.position;
        endMenuTransform.rotation = startMenuTransform.rotation;
        endMenuTransform.localScale = startMenuTransform.localScale;

        Quaternion childRotation = IsPracticeCoachMode
            ? Quaternion.identity
            : Quaternion.Euler(0f, 180f, 0f);
        for (int childIndex = 0; childIndex < endMenuTransform.childCount; childIndex++)
        {
            endMenuTransform.GetChild(childIndex).localRotation = childRotation;
        }
        Canvas startCanvas = startMenuTransform.GetComponent<Canvas>();
        Canvas endCanvas = endMenuTransform.GetComponent<Canvas>();
        if (startCanvas != null && endCanvas != null)
        {
            endCanvas.renderMode = startCanvas.renderMode;
            endCanvas.worldCamera = startCanvas.worldCamera;
            endCanvas.planeDistance = startCanvas.planeDistance;
            endCanvas.sortingLayerID = startCanvas.sortingLayerID;
            endCanvas.sortingOrder = startCanvas.sortingOrder;
        }

        endMenuRoot.SetActive(true);

    }

    private void HandleFinalPracticeScoreFinished()
    {
        CancelPendingPracticeCompletion();
        MarkPracticeCompletionPresentationReady();
    }

    private void CancelPendingPracticeCompletion()
    {
        if (pendingPracticeScorePopup == null)
        {
            return;
        }

        pendingPracticeScorePopup.DisplayFinished -=
            HandleFinalPracticeScoreFinished;
        pendingPracticeScorePopup = null;
    }

    public bool ShowPracticeCompletionControls()
    {
        if (UsesCustomStartMenu || SpineRecovery.App.AppBootstrap.Instance?.Training.IsPrescribedTraining == true)
            return false;
        ResolvePracticeActionMenu();
        if (practiceActionMenu == null)
        {
            Debug.LogWarning(
                "DeadBugStartMenuController could not find the Practice ActionMenu.",
                this);
            return false;
        }

        if (practiceCompletionChoicesVisible)
        {
            return true;
        }

        // Completion returns to the same controls-only presentation used after
        // the start confirmation. This also clears stale score/feedback UI.
        HideWorldContentForMenu();

        if (endMenuRoot != null)
        {
            endMenuRoot.SetActive(false);
        }

        practiceActionMenu.SetActive(true);
        SetPracticeActionMenuCanvasVisible(true);
        ConfigurePracticeCompletionChoices();
        if (PracticeSessionController.IsCurrentCoachScene(gameObject.scene.name))
            CoachMenuView.Choices(practiceActionMenu, true);
        ResetPracticeCompletionGate();
        practiceCompletionChoicesVisible = true;

        return true;
    }

    private void ConfigurePracticeCompletionChoices()
    {
        ResolvePracticeActionMenu();
        if (practiceActionMenu == null) return;

        ConfigurePracticeActionMenu();
        foreach (Transform child in practiceActionMenu.transform)
        {
            // Completion presents only the two patient decisions. Transient
            // controls and unrelated navigation must not compete with the
            // learn-again / game choices.
            bool transient = child.name == "Pause" ||
                child.name == "Back" ||
                child.name == "PlayAction1Button" ||
                child.name == "ReturnIdle";
            if (transient)
            {
                child.gameObject.SetActive(false);
                continue;
            }

            bool replay = child.name == "Start";
            bool game = child.name == "Game";
            child.gameObject.SetActive(replay || game);

            if (!replay && !game) continue;
            if (child is RectTransform choiceRect)
            {
                choiceRect.sizeDelta = new Vector2(640f, 130f);
                choiceRect.anchoredPosition = new Vector2(0f, game ? 95f : -95f);
            }

            Image background = child.GetComponent<Image>();
            if (background != null)
            {
                TutorialUI.ApplyTrainingButtonStyle(background);
            }
            TMP_Text label = child.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
            {
                ShowPracticeButtonLabel(label, replay
                    ? "还需要学习，再来一次教练模式"
                    : IsGameUnavailableForCurrentPractice()
                        ? "我已学会，进入游戏模式（尚未开放）"
                        : "我已学会，进入游戏模式");
                Button choice = child.GetComponent<Button>();
                if (choice != null && game)
                {
                    bool available = !IsGameUnavailableForCurrentPractice();
                    choice.onClick = new Button.ButtonClickedEvent();
                    if (available)
                    {
                        choice.onClick.AddListener(OpenGameFromCoachMenu);
                    }
                    choice.interactable = available;
                }
            }
        }
    }

    private static void ShowPracticeButtonLabel(TMP_Text label, string title)
    {
        label.gameObject.SetActive(true);
        label.enabled = true;
        label.color = Color.white;
        label.alignment = TextAlignmentOptions.Center;
        label.rectTransform.anchorMin = Vector2.zero;
        label.rectTransform.anchorMax = Vector2.one;
        label.rectTransform.offsetMin = new Vector2(20f, 10f);
        label.rectTransform.offsetMax = new Vector2(-20f, -10f);
        label.text = title;
        label.enableAutoSizing = true;
        label.fontSizeMin = 20f;
        label.fontSizeMax = 48f;
    }

    private bool IsGameUnavailableForCurrentPractice()
    {
        return !CoachModeNavigation.IsSupportedCoachScene(gameObject.scene.name);
    }

    private void RestorePracticeActionMenuChoices()
    {
        if (pauseCoachPicker != null) pauseCoachPicker.gameObject.SetActive(false);
        ResolvePracticeActionMenu();
        if (practiceActionMenu == null) return;

        Transform start = practiceActionMenu.transform.Find("Start");
        Transform game = practiceActionMenu.transform.Find("Game");
        if (start != null)
        {
            Image image = start.GetComponent<Image>();
            if (image != null) image.overrideSprite = null;
            TMP_Text label = start.GetComponentInChildren<TMP_Text>(true);
            if (label != null) label.text = "Start";
            Button button = start.GetComponent<Button>();
            if (button != null && practiceSessionController != null)
            {
                button.onClick = new Button.ButtonClickedEvent();
                button.onClick.AddListener(practiceSessionController.StartPractice);
            }
        }
        if (game != null)
        {
            Image image = game.GetComponent<Image>();
            if (image != null) image.overrideSprite = null;
            TMP_Text label = game.GetComponentInChildren<TMP_Text>(true);
            if (label != null) label.text = "Game";
            Button button = game.GetComponent<Button>();
            if (button != null)
            {
                bool available = CoachModeNavigation.IsSupportedCoachScene(gameObject.scene.name);
                button.onClick = new Button.ButtonClickedEvent();
                if (available)
                {
                    button.onClick.AddListener(OpenGameFromCoachMenu);
                }
                button.interactable = available;
            }
        }
        ConfigurePracticeButton("Home", ReturnToMobileHome);
        ConfigurePracticeButton("ActionLibrary", LoadPracticeActionLibrary);
        ConfigurePracticeActionMenu();
    }

    private void ConfigurePracticeButton(
        string objectName,
        UnityAction action)
    {
        Transform buttonTransform = practiceActionMenu.transform.Find(objectName);
        if (buttonTransform == null)
        {
            return;
        }

        Button button = buttonTransform.GetComponent<Button>();
        if (button != null)
        {
            button.onClick = new Button.ButtonClickedEvent();
            button.onClick.AddListener(action);
        }
    }

    private void ReturnToMobileHome()
    {
        practiceSessionController?.StopPractice();
        FindObjectOfType<SceneSwitcher>(true)?.ReturnToMobileApp();
    }

    private void LoadPracticeActionLibrary()
    {
        FindObjectOfType<SceneSwitcher>(true)?.LoadActionLibraryScene();
    }

    public void BeginPracticeCompletionPostureGate()
    {
        if (UsesCustomStartMenu) return;
        if (!IsPracticeCoachMode || practiceCompletionGateActive || practiceCompletionChoicesVisible)
        {
            return;
        }

        practiceCompletionGateActive = true;
        practiceCompletionWaitElapsed = 0f;
        if (practicePoseScorer == null)
        {
            foreach (PoseScorer candidate in FindObjectsOfType<PoseScorer>(true))
            {
                if (candidate.gameObject.scene != gameObject.scene) continue;
                practicePoseScorer = candidate;
                break;
            }
        }
        practiceCompletionPresentationReady = false;
        practiceCompletionUserUpright = false;
        SetPracticeActionMenuCanvasVisible(false);
    }

    public bool NotifyPracticeCompletionUserUpright()
    {
        if (!practiceCompletionGateActive)
        {
            return false;
        }

        practiceCompletionUserUpright = true;
        return TryShowGatedPracticeCompletionControls();
    }

    private void MarkPracticeCompletionPresentationReady()
    {
        BeginPracticeCompletionPostureGate();
        practiceCompletionPresentationReady = true;
        TryShowGatedPracticeCompletionControls();
    }

    private bool TryShowGatedPracticeCompletionControls()
    {
        return practiceCompletionGateActive &&
            practiceCompletionPresentationReady &&
            ShowPracticeCompletionControls();
    }

    private bool IsPracticeCompletionVoiceFinished()
    {
        ResolveCompletionVoicePromptManager();
        return completionVoicePromptManager == null ||
            !completionVoicePromptManager.IsBusy;
    }

    private void ResolveCompletionVoicePromptManager()
    {
        if (completionVoicePromptManager != null &&
            completionVoicePromptManager.gameObject.scene == gameObject.scene)
        {
            return;
        }

        completionVoicePromptManager = null;
        foreach (VoicePromptManager candidate in
            FindObjectsOfType<VoicePromptManager>(true))
        {
            if (candidate.gameObject.scene == gameObject.scene)
            {
                completionVoicePromptManager = candidate;
                return;
            }
        }
    }

    private void ResetPracticeCompletionGate()
    {
        practiceCompletionGateActive = false;
        practiceCompletionPresentationReady = false;
        practiceCompletionUserUpright = false;
        practiceCompletionWaitElapsed = 0f;
    }

    public bool IsPracticeCompletionPostureGateActive =>
        practiceCompletionGateActive;

    private void SetPracticeActionMenuCanvasVisible(bool visible)
    {
        if (!visible) CloseGameVersionPicker();
        ResolvePracticeActionMenu();
        if (practiceActionMenu == null)
        {
            return;
        }

        if (UsesCustomStartMenu)
        {
            practiceActionMenu.SetActive(false);
            return;
        }

        practiceActionMenu.SetActive(true);
        Canvas[] actionCanvases =
            practiceActionMenu.GetComponentsInChildren<Canvas>(true);
        foreach (Canvas actionCanvas in actionCanvases)
        {
            actionCanvas.enabled = visible;
        }
    }

    public void SelectSimpleDifficulty()
    {
        SelectDifficulty(Difficulty.Simple);
    }

    public void SelectStandardDifficulty()
    {
        SelectDifficulty(Difficulty.Standard);
    }

    public void SelectHardDifficulty()
    {
        SelectDifficulty(Difficulty.Hard);
    }

    internal void SelectWorkoutLevel(string id)
    {
        SelectDifficulty(id == "simple" ? Difficulty.Simple : id == "hard" ? Difficulty.Hard : Difficulty.Standard, id);
    }

    private void SelectDifficulty(Difficulty difficulty, string workoutLevel = null)
    {
        string prescribed = SpineRecovery.App.AppBootstrap.Instance?.Training.CurrentPrescriptionDifficulty;
        thresholdLevel = prescribed ?? workoutLevel;
        if (thresholdLevel == "simple" || thresholdLevel == "standard" || thresholdLevel == "hard")
            thresholdLevel = null;
        if (prescribed != null)
            difficulty = prescribed == "simple" ? Difficulty.Simple : prescribed == "hard" ? Difficulty.Hard : Difficulty.Standard;
        selectedDifficulty = difficulty;

        string difficultyKey = SelectedDifficultyKey;
        if (practiceSessionController != null)
        {
            practiceSessionController.SetCoachingDifficultyKey(difficultyKey);
        }

        if (coachActionController != null)
        {
            coachActionController.SetActionStateName(GetSelectedActionStateName());
            coachActionController.SetTrainingDifficulty(GetCoachTrainingDifficulty(difficulty));
            coachActionController.SetThresholdLevel(thresholdLevel);
        }

        SetButtonSelected(simpleDifficultyButton, difficulty == Difficulty.Simple);
        SetButtonSelected(standardDifficultyButton, difficulty == Difficulty.Standard);
        SetButtonSelected(hardDifficultyButton, difficulty == Difficulty.Hard);
        UpdateTimesText();
    }

    private string GetSelectedActionStateName()
    {
        if (!IsPracticeCoachMode) return standardActionStateName;
        switch (selectedDifficulty)
        {
            case Difficulty.Simple:
                return simpleActionStateName;
            case Difficulty.Hard:
                return hardActionStateName;
            case Difficulty.Standard:
            default:
                return standardActionStateName;
        }
    }

    private CoachActionController.TrainingDifficulty GetCoachTrainingDifficulty(Difficulty difficulty)
    {
        switch (difficulty)
        {
            case Difficulty.Simple:
                return CoachActionController.TrainingDifficulty.Simple;
            case Difficulty.Hard:
                return CoachActionController.TrainingDifficulty.Hard;
            case Difficulty.Standard:
            default:
                return CoachActionController.TrainingDifficulty.Standard;
        }
    }

    // Alternate game menus use the same authored buttons without serialized references.
    internal static void HideGameDifficultyButtons(GameObject root)
    {
        if (root == null) return;
        foreach (var button in root.GetComponentsInChildren<Button>(true))
        {
            if (button.name == "Simple" || button.name == "Standard" || button.name == "Hard")
                button.gameObject.SetActive(false);
        }
    }

    private void ResolveDifficultyButtons()
    {
        Button[] buttons = GetComponentsInChildren<Button>(true);
        foreach (Button button in buttons)
        {
            string buttonName = button.name.Trim();
            if (simpleDifficultyButton == null && buttonName.Contains("Simple"))
            {
                simpleDifficultyButton = button;
            }
            else if (standardDifficultyButton == null &&
                (buttonName.Contains("Standard") || buttonName.Contains("Idle") || buttonName.Contains("Normal")))
            {
                standardDifficultyButton = button;
            }
            else if (hardDifficultyButton == null && buttonName.Contains("Hard"))
            {
                hardDifficultyButton = button;
            }
        }
    }

    private void RegisterDifficultyButton(Button button, Difficulty difficulty)
    {
        if (button == null)
        {
            return;
        }

        switch (difficulty)
        {
            case Difficulty.Simple:
                button.onClick.AddListener(SelectSimpleDifficulty);
                break;
            case Difficulty.Standard:
                button.onClick.AddListener(SelectStandardDifficulty);
                break;
            case Difficulty.Hard:
                button.onClick.AddListener(SelectHardDifficulty);
                break;
        }
    }

    private void UnregisterDifficultyButton(Button button, Difficulty difficulty)
    {
        if (button == null)
        {
            return;
        }

        switch (difficulty)
        {
            case Difficulty.Simple:
                button.onClick.RemoveListener(SelectSimpleDifficulty);
                break;
            case Difficulty.Standard:
                button.onClick.RemoveListener(SelectStandardDifficulty);
                break;
            case Difficulty.Hard:
                button.onClick.RemoveListener(SelectHardDifficulty);
                break;
        }
    }

    private void SetButtonSelected(Button button, bool selected)
    {
        if (button == null)
        {
            return;
        }

        if (selectedDifficultySprite != null)
        {
            Image buttonImage = button.targetGraphic as Image;
            if (buttonImage == null)
            {
                buttonImage = button.GetComponent<Image>();
            }

            if (buttonImage != null)
            {
                Sprite targetSprite = selected ? selectedDifficultySprite : unselectedDifficultySprite;
                if (targetSprite != null)
                {
                    buttonImage.sprite = targetSprite;
                }
            }

            // The selected state is represented by its blue sprite, so keep all
            // buttons interactable and avoid Unity's disabled-color tint.
            button.interactable = true;
        }
        else
        {
            button.interactable = !selected;
        }
    }

    private void UpdateTimesText()
    {
        RefreshTrainingVolumeText();
    }

    private void ResolvePracticeCoachController()
    {
        if (practiceCoachController == null)
        {
            practiceCoachController = FindObjectOfType<SegmentedCoachController>(true);
        }
    }

    private void ResolvePracticeSessionController()
    {
        if (practiceSessionController == null)
        {
            practiceSessionController = FindObjectOfType<PracticeSessionController>(true);
        }
    }

    private void ResolveTimesText()
    {
        if (timesText != null)
        {
            return;
        }

        Transform searchRoot = menuRoot != null ? menuRoot.transform : transform;
        foreach (Transform candidate in
                 searchRoot.GetComponentsInChildren<Transform>(true))
        {
            if (candidate.name != "Times")
            {
                continue;
            }

            timesText = candidate.GetComponentInChildren<TMP_Text>(true);
            break;
        }
    }

    private void RefreshTrainingVolumeText()
    {
        SpineFlowTrainingSession.RefreshMobileLaunchFromIntent();
        if (this == null) return;
        ResolvePracticeCoachController();
        ResolveTimesText();
        if (timesText == null)
        {
            return;
        }

        int fallbackSets = IsPracticeCoachMode && practiceCoachController != null
            ? practiceCoachController.TotalSets
            : 1;
        int fallbackRepetitions =
            IsPracticeCoachMode && practiceCoachController != null
                ? practiceCoachController.RepetitionsPerSet
                : GetSelectedFallbackRepetitions();
        SpineFlowTrainingVolume volume =
            SpineFlowTrainingSession.GetPlannedTrainingVolume(
                IsPracticeCoachMode ? "coach" : "game",
                fallbackSets,
                fallbackRepetitions);

        // The practice card is labeled "组数". Show sets for both phone and
        // standalone practice; the game card keeps its repetition meaning.
        timesText.text = IsPracticeCoachMode || SpineRecovery.App.AppBootstrap.Instance?.Training.IsV2Prescription == true
            ? volume.sets.ToString()
            : volume.repetitionsPerSet.ToString();
    }

    private int GetSelectedFallbackRepetitions()
    {
        if (!IsPracticeCoachMode) return Mathf.Max(1, standardTimes);
        switch (selectedDifficulty)
        {
            case Difficulty.Simple:
                return Mathf.Max(1, simpleTimes);
            case Difficulty.Hard:
                return Mathf.Max(1, hardTimes);
            case Difficulty.Standard:
            default:
                return Mathf.Max(1, standardTimes);
        }
    }

    public TMP_Text TimesText => timesText;

    private void HideOccludedWorldRoots()
    {
        ResolvePracticeVisualRoot();
        if (occludedWorldRoots == null)
        {
            return;
        }

        foreach (GameObject worldRoot in occludedWorldRoots)
        {
            if (worldRoot == null || occludedRootActiveStates.ContainsKey(worldRoot))
            {
                continue;
            }

            occludedRootActiveStates.Add(worldRoot, worldRoot.activeSelf);
            worldRoot.SetActive(false);
        }
    }

    private void ResolvePracticeVisualRoot()
    {
        if (!IsPracticeCoachMode)
        {
            return;
        }

        Transform[] sceneTransforms = FindObjectsOfType<Transform>(true);
        foreach (Transform sceneTransform in sceneTransforms)
        {
            if (sceneTransform.gameObject.scene != gameObject.scene ||
                sceneTransform.name != "FollowViewRoot")
            {
                continue;
            }

            GameObject visualRoot = sceneTransform.gameObject;
            if (occludedWorldRoots != null)
            {
                foreach (GameObject configuredRoot in occludedWorldRoots)
                {
                    if (configuredRoot == visualRoot)
                    {
                        return;
                    }
                }
            }

            int configuredCount =
                occludedWorldRoots != null ? occludedWorldRoots.Length : 0;
            GameObject[] expandedRoots = new GameObject[configuredCount + 1];
            if (configuredCount > 0)
            {
                System.Array.Copy(
                    occludedWorldRoots,
                    expandedRoots,
                    configuredCount);
            }

            expandedRoots[configuredCount] = visualRoot;
            occludedWorldRoots = expandedRoots;
            return;
        }
    }

    private void RestoreOccludedWorldRoots()
    {
        foreach (KeyValuePair<GameObject, bool> rootState in occludedRootActiveStates)
        {
            if (rootState.Key != null)
            {
                rootState.Key.SetActive(rootState.Value);
            }
        }

        occludedRootActiveStates.Clear();
    }

    private void HandleCalibrationStateChanged(bool isCalibrated)
    {
        if (IsPracticeCoachMode)
        {
            return;
        }

        ApplyCalibrationGate();
        if (isCalibrated)
        {
            RestoreStartButtonText();
        }
    }

    private void HandleCalibrationProgressChanged(float progress, string message)
    {
        if (IsPracticeCoachMode)
        {
            return;
        }

        if (poseScorer != null && poseScorer.CanStartTraining)
        {
            RestoreStartButtonText();
            ApplyCalibrationGate();
            return;
        }

        if (startButton != null)
        {
            startButton.interactable = false;
        }

        string status = string.IsNullOrEmpty(message)
            ? (poseScorer != null && poseScorer.GetComponent<SupineGameCalibration>() != null
                ? poseScorer.CalibrationInstruction : "请自然站立")
            : message;
        ShowCalibrationStatus(status);
    }

    internal void RefreshCalibrationGate() => ApplyCalibrationGate();

    private void ApplyCalibrationGate()
    {
        if (IsPracticeCoachMode || startButton == null || poseScorer == null)
        {
            return;
        }

        bool ready = poseScorer.CanStartTraining;
        startButton.interactable = ready;
        if (ready)
        {
            if (TrainingStartAllowed != null && !TrainingStartAllowed() && TrainingStartBlockedReason != null)
            {
                startButton.interactable = false;
                ShowCalibrationStatus(TrainingStartBlockedReason());
            }
            else RestoreStartButtonText();
        }
        else if (!poseScorer.IsCalibrating)
        {
            ShowCalibrationStatus(poseScorer.CalibrationInstruction);
        }
    }

    private void CacheCalibrationStatusText()
    {
        if (calibrationStatusCached || startButton == null)
        {
            return;
        }

        calibrationStatusText = startButton.GetComponentInChildren<TMP_Text>(true);
        if (calibrationStatusText == null)
        {
            return;
        }

        originalStartButtonText = calibrationStatusText.text;
        originalStartButtonTextActive = calibrationStatusText.gameObject.activeSelf;
        calibrationStatusText.enableAutoSizing = true;
        calibrationStatusText.fontSizeMin = 12f;
        calibrationStatusText.fontSizeMax = 24f;
        calibrationStatusText.raycastTarget = false;
        calibrationStatusCached = true;
    }

    private void ShowCalibrationStatus(string message)
    {
        CacheCalibrationStatusText();
        if (calibrationStatusText == null)
        {
            return;
        }

        calibrationStatusText.text = message;
        calibrationStatusText.gameObject.SetActive(true);
    }

    private void RestoreStartButtonText()
    {
        if (!calibrationStatusCached || calibrationStatusText == null)
        {
            return;
        }

        calibrationStatusText.text = originalStartButtonText;
        calibrationStatusText.gameObject.SetActive(originalStartButtonTextActive);
    }

    private Button FindStartButton()
    {
        Button[] buttons = GetComponentsInChildren<Button>(true);
        foreach (Button button in buttons)
        {
            string buttonName = button.name.Trim();
            if (buttonName.Contains("Start") ||
                buttonName.Contains("\u5f00\u59cb") ||
                buttonName.Contains("Practice") ||
                buttonName.Contains("Training"))
            {
                return button;
            }
        }

        return null;
    }
}
