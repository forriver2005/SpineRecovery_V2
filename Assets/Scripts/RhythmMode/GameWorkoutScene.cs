using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Installed only in the three new visual games. The panel survives menu visibility changes.
public sealed class GameWorkoutScene : MonoBehaviour
{
    public string actionId;
    [Tooltip("Keep workout transitions within the three recorded-coach scenes.")]
    public bool useRecordedCoachAnimations;
    public string hipThrustSceneOverride;
    public bool hideWorkoutToggle;
    public DeadBugStartMenuController menu;
    public DeadBugGamingPoseScorer scorer;
    public CoachActionController coach;
    public HipThrustTaikoController taiko;
    public TaikoNight.TaikoNightActionRuntime taikoNightAction;
    public BridgeWave.BridgeWaveFollowController bridgeWave;
    public RhythmModeController rhythm;
    public DeadBugCountdownController countdown;
    public Canvas gameCanvas;
    public TMP_FontAsset font;
    public DeadBugStartMenuController Menu => menu;
    public DeadBugGamingPoseScorer Scorer => scorer;
    public FinalTrainingScore FinalScore => bridgeWave!=null?bridgeWave.FinalScore:taikoNightAction!=null?taikoNightAction.FinalScore:GetComponent<GameTrainingAssessment>()?.FinalScore;
    public bool IsPlaying { get; private set; }
    internal SpineRecovery.App.TrainingPauseMenu PauseMenu { get; set; }
    internal bool IsMenuPaused => PauseMenu != null && PauseMenu.OwnsPause;
    internal bool IsPaused => IsMenuPaused || IsPlaybackPaused;
    internal bool IsPlaybackPaused => bridgeWave != null
        ? bridgeWave.State == BridgeWave.BridgeWaveFollowController.RunState.Paused
        : taikoNightAction != null ? TaikoNight.TaikoNightPracticeClock.IsPaused
        : taiko != null ? taiko.IsPaused : coach != null && coach.IsActionPaused;
    public bool IsMenuVisible => taikoNightAction != null ? taikoNightAction.IsMenuVisible : menu.IsTrainingMenuVisible;
    public PrescriptionGameSets PrescriptionSets { get; internal set; }
    internal GamePreparationAutoStart PreparationAutoStart { get; set; }
    private MonoBehaviour lesson;
    private bool firstLessonHandled;
    internal MonoBehaviour Lesson
    {
        get => lesson;
        set
        {
            lesson = value;
            if (value != null) firstLessonHandled = true;
            if (taiko != null) taiko.LessonOwnsPreview = value != null;
        }
    }
    internal bool HasLesson => taikoNightAction != null ||
        RingExercise.ThreePhaseLesson.Key(gameObject.scene.name) != null ||
        RingTutorial.LimbLesson.Supports(gameObject.scene.name) ||
        BridgeWave.CurveLesson.Supports(gameObject.scene.name);

    // The same scene handles rest, retries and recalibration. Only a new action gets a new intro.
    internal bool TryOpenFirstSetLesson()
    {
        if (firstLessonHandled || !HasLesson || PrescriptionSets?.CompletedSets > 0) return false;
        var screens = GetComponent<MetaSpine.UI.GameScreens>();
        // Drum lessons clone the HUD. Wait for its Start even if the coach stream is already ready.
        if (screens == null || !screens.Ready) return false;
        // Bilateral prescriptions load a fresh scene for every set of each side.
        if (screens.PrescribedRound > 1) return false;
        OpenLesson();
        return Lesson != null;
    }

    internal void OpenLesson()
    {
        if (Lesson != null || (!IsMenuVisible && !IsPaused)) return;
        if (taikoNightAction != null && taikoNightAction.TryGetComponent<CrunchBloom.BloomGame>(out var bloom))
            CrunchBloom.BloomLesson.Open(this, bloom.lesson);
        else if (taikoNightAction != null) DrumLesson.Open(this);
        else if (RingExercise.ThreePhaseLesson.Key(gameObject.scene.name) != null) RingExercise.ThreePhaseLesson.Open(this);
        else if (BridgeWave.CurveLesson.Supports(gameObject.scene.name)) BridgeWave.CurveLesson.Open(this);
        else if (RingTutorial.LimbLesson.Supports(gameObject.scene.name)) RingTutorial.LimbLesson.Open(this);
    }
    internal bool CanAutoStartFromPreparation => Lesson == null && IsMenuVisible && !IsPlaying &&
        Time.timeScale > 0f && !AudioListener.pause && session != null && !session.IsRunning &&
        (panel == null || !panel.activeInHierarchy) &&
        GetComponent<GameTestMenu>()?.IsOpen != true &&
        taikoNightAction?.ResultPanel?.gameObject.activeInHierarchy != true &&
        CanStartTraining && menu.TrainingStartAllowed?.Invoke() != false;
    internal bool UsesFiveImu => usesFiveImu;
    internal bool FiveImuReady => !usesFiveImu || (FiveImuVmcSession.IsReady(gameObject.scene) &&
        GetComponent<CoachCalibrationPanel>()?.IsOpen != true);
    internal bool CanPrepareFiveImu => Lesson == null && UsesFiveImu && IsMenuVisible && !IsPlaying && !IsPaused &&
        (bridgeWave == null || bridgeWave.State == BridgeWave.BridgeWaveFollowController.RunState.Ready) &&
        GetComponent<CoachCalibrationPanel>()?.IsOpen != true;
    public bool CanStartTraining
    {
        get
        {
            if (IsPaused || !FiveImuReady || (PrescriptionSets != null && !PrescriptionSets.CanStart)) return false;
            if (bridgeWave != null) return bridgeWave.ReadyForTraining;
            if (taikoNightAction != null) return taikoNightAction.CanStartTraining;
            return scorer == null || (scorer.CanStartTraining && scorer.HasCurrentUserInput);
        }
    }
    public bool IsCalibrationBypassed => bridgeWave != null ? bridgeWave.IsFlowTest : scorer != null && scorer.IsCalibrationBypassed;
    public string ReadinessStatus => bridgeWave != null ? bridgeWave.input.Message : taikoNightAction != null ? taikoNightAction.CalibrationStatus : scorer != null && scorer.IsCalibrationBypassed ? "流程预览：已临时跳过校准" : scorer != null ? scorer.CalibrationInstruction : "请按提示完成姿势校准";
    private GameWorkoutSession session;
    private GameObject panel, uiRoot, workoutToggle;
    private TMP_Text summary, details, status;
    private Button start, stop;
    private ScrollRect scroll;
    private bool openedPanelForRest;
    private bool usesFiveImu, lastFiveImuReady;

    private void Awake()
    {
        usesFiveImu = FiveImuVmcSession.UsesModel(gameObject.scene);
        var training = SpineRecovery.App.AppBootstrap.Instance?.Training;
        if (taikoNightAction == null)
            foreach (var candidate in FindObjectsOfType<TaikoNight.TaikoNightActionRuntime>(true))
                if (candidate.gameObject.scene == gameObject.scene) { taikoNightAction = candidate; break; }
        if (training?.CurrentPlan == null && GameTestMenu.EnabledForBuild && System.Array.IndexOf(GameTestMenu.Scenes, gameObject.scene.name) >= 0)
            gameObject.AddComponent<GameTestMenu>().Initialize(this);
        if (bridgeWave == null)
        {
            var assessment = gameObject.AddComponent<GameTrainingAssessment>();
            assessment.Initialize(this);
        }
        PrescriptionGameSets.Attach(this);
        session = GameWorkoutSession.Instance;
        menu.TrainingStartAllowed = () => Lesson == null && !IsPaused && FiveImuReady &&
            session.AllowsStart(this) && (taiko == null || taiko.CanStart) &&
            (training?.AllowsPrescriptionGame(gameObject.scene.name) ?? true) &&
            (CanStartTraining || (training?.IsV2Prescription != true && !session.IsRunning && IsCalibrationBypassed));
        menu.TrainingStartBlockedReason = () =>
            !FiveImuReady ? "等待五路 IMU 姿态数据" :
            !session.AllowsStart(this) ? "请等待当前组结束" :
            training?.AllowsPrescriptionGame(gameObject.scene.name) == false ? "请先完成或跳过本动作教练训练" :
            taiko != null && !taiko.CanStart ? "游戏训练次数尚未就绪" :
            scorer != null && scorer.CanStartTraining && !scorer.HasCurrentUserInput ? "等待传感器动作数据，请检查连接" : ReadinessStatus;
        if (taikoNightAction != null)
        {
            menu.ExternalTrainingStart = taikoNightAction.StartFromMenu;
            taikoNightAction.Completed += OnCompleted;
        }
        menu.TrainingStarted += OnStarted;
        if (bridgeWave != null) bridgeWave.Completed += OnCompleted;
        else if (taiko != null) taiko.Completed += OnCompleted;
        else if (taikoNightAction == null) coach.ActionCompleted += OnCompleted;
    }

    private void Start()
    {
        BuildUI();
        if (SpineRecovery.App.AppBootstrap.Instance?.Training.CurrentPlan != null)
            SpineRecovery.App.TrainingPauseMenu.Attach(this);
        if (taikoNightAction == null &&
            FindObjectOfType<TaikoNight.TaikoNightBridgePresentation>() == null)
            GameFiveImuControls.Attach(bridgeWave != null ? bridgeWave.startButton : menu.TrainingStartButton,
                this, belowGuide: bridgeWave != null);
        session.Changed += Refresh;
        session.Attach(this);
        gameObject.AddComponent<MetaSpine.UI.GameScreens>();
    }

    private void OnDestroy()
    {
        SpineFlowTrainingSession.ReleaseFinalGameTraining(FinalScore);
        if (menu != null) { menu.TrainingStarted -= OnStarted; menu.TrainingStartAllowed = null; menu.TrainingStartBlockedReason = null; menu.ExternalTrainingStart = null; }
        if (bridgeWave != null) bridgeWave.Completed -= OnCompleted;
        else if (taiko != null) taiko.Completed -= OnCompleted;
        else if (taikoNightAction != null) taikoNightAction.Completed -= OnCompleted;
        else if (coach != null) coach.ActionCompleted -= OnCompleted;
        if (session != null) { session.Changed -= Refresh; session.Detach(this); }
        if (uiRoot != null) Destroy(uiRoot);
    }

    private void OnStarted()
    {
        firstLessonHandled = true;
        if (PrescriptionSets != null) PrescriptionSets.Started();
        else SpineFlowTrainingSession.BeginFinalGameTraining(FinalScore,actionId,menu.SelectedDifficultyKey,IsCalibrationBypassed);
        IsPlaying = true; session.OnSetStarted(this); Refresh();
    }
    private void OnCompleted()
    {
        IsPlaying = false; session.OnSetCompleted(this);
        int repetitions = bridgeWave != null ? bridgeWave.CompletedRepetitions :
            taiko != null ? taiko.CompletedDemonstrations :
            taikoNightAction != null ? taikoNightAction.CompletedRepetitions : coach != null ? coach.CompletedActionRepetitions : 0;
        if (PrescriptionSets != null) PrescriptionSets.Completed(repetitions);
        Refresh();
    }
    private void Update()
    {
        if (usesFiveImu)
        {
            bool ready = FiveImuReady;
            if (lastFiveImuReady != ready)
            {
                lastFiveImuReady = ready;
                if (bridgeWave == null && taikoNightAction == null) menu.RefreshCalibrationGate();
            }
        }
        if (bridgeWave != null && workoutToggle != null) workoutToggle.SetActive(!hideWorkoutToggle && IsMenuVisible &&
            SpineRecovery.App.AppBootstrap.Instance?.Training.IsV2Prescription != true);
        if (previousWorkoutOrder.HasValue && panel != null && !panel.activeSelf)
        {
            uiRoot.GetComponent<Canvas>().sortingOrder = previousWorkoutOrder.Value;
            previousWorkoutOrder = null;
        }
        if (session != null && session.RestSecondsRemaining > 0)
        {
            if (panel != null && !panel.activeSelf) { panel.SetActive(true); openedPanelForRest = true; }
        }
        else if (openedPanelForRest && panel != null)
        {
            panel.SetActive(false);
            openedPanelForRest = false;
        }
        if (IsPlaying && IsMenuVisible) { IsPlaying = false; Refresh(); }
    }

    public void PrepareMenu(string difficulty)
    {
        if (bridgeWave != null)
        {
            bridgeWave.skipCalibrationForFlowTest = false;
            bridgeWave.ReturnToSetup();
        }
        menu.ShowMenu();
        if (ActionThresholds.BaseKey(actionId) != null) menu.SelectWorkoutLevel(difficulty);
        else if (difficulty == "simple") menu.SelectSimpleDifficulty();
        else if (difficulty == "hard") menu.SelectHardDifficulty();
        else menu.SelectStandardDifficulty();
        if (taikoNightAction != null) taikoNightAction.SetWorkoutDifficulty(difficulty);
    }

    public bool PrepareDose(GameWorkoutAction action, out string error)
    {
        error = null;
        if(action.action=="birddog"||action.action=="deadbug" || (rhythm && rhythm.SingleLimb))
        {
            if(!coach.SetRepetitionDose(action.reps,out error))return false;
            if(action.reps>0&&menu.TimesText!=null)menu.TimesText.text=action.reps.ToString();
            return true;
        }
        if (bridgeWave != null) return bridgeWave.SetRepetitionDose(action.reps, out error);
        if (taikoNightAction != null) return taikoNightAction.SetRepetitionDose(action.reps, out error);
        if (taiko != null && GameWorkoutPlan.SupportsOptionalReps(action.action))
            return taiko.SetActionRepetitionCount(action.reps, out error);
        if (!GameWorkoutPlan.RequiresExactReps(action.action)) return true;
        if (taiko == null || taiko.PrescriptionDose == null) { error = "动作的处方次数入口缺失。"; return false; }
        // The session executor already iterates sets. Each loaded run must receive only this set's reps.
        return taiko.PrescriptionDose.SetDose(1, action.reps, action.holdSeconds, out error);
    }

    public void StopTraining()
    {
        PrescriptionSets?.CancelAttempt();
        SpineFlowTrainingSession.ReleaseFinalGameTraining(FinalScore);
        IsPlaying = false;
        if (bridgeWave != null) bridgeWave.ReturnToSetup();
        if (countdown != null) countdown.CancelCountdown();
        if (coach != null) coach.CancelTraining();
        if (scorer != null) scorer.CancelScoringSession();
        if (taiko != null) taiko.StopMode();
        if (rhythm != null) rhythm.StopRhythmMode();
        if (taikoNightAction != null) taikoNightAction.CancelTraining();
        menu.ShowMenu();
        Refresh();
    }

    private int? previousWorkoutOrder;

    public void OpenWorkoutPanelAbove(int sortingOrder)
    {
        var canvas = uiRoot.GetComponent<Canvas>();
        previousWorkoutOrder = canvas.sortingOrder;
        canvas.sortingOrder = sortingOrder;
        panel.SetActive(true);
        Refresh();
    }

    public void TogglePanel() { panel.SetActive(!panel.activeSelf); Refresh(); }

    private void BuildUI()
    {
        uiRoot = new GameObject("Workout UI", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        Canvas canvas = uiRoot.GetComponent<Canvas>();
        canvas.renderMode = gameCanvas.renderMode;
        canvas.worldCamera = gameCanvas.worldCamera;
        canvas.sortingOrder = 1100;
        canvas.planeDistance = gameCanvas.planeDistance;
        var scaler = uiRoot.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;
        if (canvas.renderMode == RenderMode.WorldSpace)
        {
            uiRoot.transform.SetParent(gameCanvas.transform.parent, false);
            uiRoot.transform.SetPositionAndRotation(gameCanvas.transform.position, gameCanvas.transform.rotation);
            uiRoot.transform.localScale = gameCanvas.transform.localScale;
            ((RectTransform)uiRoot.transform).sizeDelta = ((RectTransform)gameCanvas.transform).rect.size;
        }
        var app = SpineRecovery.App.AppBootstrap.Instance;
        var toggle = ButtonAt("动作串", uiRoot.transform, new Vector2(24, -24), new Vector2(210, 100), TogglePanel);
        workoutToggle = toggle.gameObject;
        MetaSpine.UI.GameScreens.StyleButton(toggle);
        toggle.gameObject.SetActive(!hideWorkoutToggle && app?.Training.IsV2Prescription != true);
        summary = toggle.GetComponentInChildren<TMP_Text>();
        summary.fontSize = 25;
        panel = Rect("Workout Panel", uiRoot.transform, new Vector2(24, -135), new Vector2(440, 650)).gameObject;
        panel.AddComponent<Image>().color = new Color(0.025f, 0.04f, 0.1f, 1f);
        Text("动作串", panel.transform, new Vector2(20, -15), new Vector2(350, 40), 30);
        ButtonAt("×", panel.transform, new Vector2(375, -10), new Vector2(50, 45), TogglePanel);
        status = Text("", panel.transform, new Vector2(20, -65), new Vector2(400, 65), 23);
        var viewport = Rect("列表", panel.transform, new Vector2(20, -140), new Vector2(390, 410));
        viewport.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, 0.01f);
        viewport.gameObject.AddComponent<RectMask2D>();
        scroll = viewport.gameObject.AddComponent<ScrollRect>();
        scroll.horizontal = false;
        scroll.viewport = viewport;
        details = Text("", viewport, Vector2.zero, new Vector2(385, 410), 24);
        details.alignment = TextAlignmentOptions.TopLeft;
        details.raycastTarget = true;
        scroll.content = details.rectTransform;
        var bar = Rect("滚动条", panel.transform, new Vector2(414, -140), new Vector2(8, 410));
        bar.gameObject.AddComponent<Image>().color = new Color(1, 1, 1, 0.1f);
        var handle = Rect("Handle", bar, Vector2.zero, new Vector2(8, 100));
        var handleImage = handle.gameObject.AddComponent<Image>();
        handleImage.color = new Color(0.5f, 0.8f, 0.9f);
        var scrollbar = bar.gameObject.AddComponent<Scrollbar>();
        scrollbar.handleRect = handle;
        scrollbar.targetGraphic = handleImage;
        scrollbar.direction = Scrollbar.Direction.BottomToTop;
        scroll.verticalScrollbar = scrollbar;
        scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
        start = ButtonAt("开始动作串", panel.transform, new Vector2(20, -575), new Vector2(190, 55), () =>
        {
            if (!session.StartPlan(out string error)) status.text = error;
            else panel.SetActive(false);
        });
        stop = ButtonAt("停止动作串", panel.transform, new Vector2(230, -575), new Vector2(190, 55), session.Cancel);
        panel.SetActive(false);
    }

    private void Refresh()
    {
        if (summary == null) return;
        var plan = session.Plan;
        string current = GameWorkoutPlan.ActionName(actionId);
        if (plan != null && !session.IsComplete) current = GameWorkoutPlan.ActionName(plan.actions[session.ActionIndex]);
        if (rhythm && rhythm.SingleLimb && !session.IsComplete)
            current = current.Split('·')[0].Trim();
        summary.text = $"动作串  >\n{(session.IsComplete ? "全部完成" : current)}";
        status.text = session.Status;
        if (taikoNightAction != null) taikoNightAction.SetGroupRest(session.RestSecondsRemaining);
        start.interactable = plan != null && !session.IsRunning && !IsPlaying;
        stop.interactable = session.IsRunning;
        if (plan == null) details.text = $"当前动作：{current}\n\n待完成：未设置\n\n已完成：无\n\n等待传入动作、难度及组数参数";
        else
        {
            var text = new StringBuilder();
            text.AppendLine("<color=#7FE4FF>当前动作</color>");
            if (session.IsComplete) text.AppendLine("全部完成");
            else text.AppendLine(Describe(plan.actions[session.ActionIndex]) + $"\n已完成 {session.CompletedSets} 组");
            text.AppendLine("\n<color=#FFE18A>待完成</color>");
            if (session.ActionIndex + 1 >= plan.actions.Length) text.AppendLine("无后续动作");
            for (int i = session.ActionIndex + 1; i < plan.actions.Length; i++) text.AppendLine($"{i + 1}. {Describe(plan.actions[i])}");
            text.AppendLine("\n<color=#94EDAE>已完成</color>");
            if (session.ActionIndex == 0) text.AppendLine("无");
            for (int i = 0; i < session.ActionIndex; i++) text.AppendLine($"已完成 {Describe(plan.actions[i])}");
            details.text = text.ToString();
        }
        details.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, Mathf.Max(410, details.GetPreferredValues(details.text, 385, 0).y + 20));
    }

    private static string Describe(GameWorkoutAction item) => $"{GameWorkoutPlan.ActionName(item)} · {GameWorkoutPlan.DifficultyName(item.difficulty)} · {item.sets} 组" + (item.reps > 0 && (GameWorkoutPlan.RequiresExactReps(item.action) || GameWorkoutPlan.SupportsOptionalReps(item.action)) ? $" × {item.reps} 次" : "");

    private static RectTransform Rect(string name, Transform parent, Vector2 position, Vector2 size)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        return rect;
    }

    private TMP_Text Text(string text, Transform parent, Vector2 position, Vector2 size, float fontSize)
    {
        var label = Rect("Label", parent, position, size).gameObject.AddComponent<TextMeshProUGUI>();
        label.font = font;
        label.text = text;
        label.fontSize = fontSize;
        label.color = Color.white;
        label.alignment = TextAlignmentOptions.MidlineLeft;
        label.raycastTarget = false;
        return label;
    }

    private Button ButtonAt(string text, Transform parent, Vector2 position, Vector2 size, UnityEngine.Events.UnityAction action)
    {
        var rect = Rect(text, parent, position, size);
        var image = rect.gameObject.AddComponent<Image>();
        image.color = new Color(0.08f, 0.22f, 0.34f, 0.96f);
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(action);
        var label = Text(text, rect, new Vector2(10, -5), size - new Vector2(20, 10), 25);
        label.alignment = TextAlignmentOptions.Center;
        return button;
    }
}
