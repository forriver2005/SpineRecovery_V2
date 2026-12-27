using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Runtime presentation shared by the six formal Practice scenes. It keeps
/// patient-facing lesson controls and hold countdown visuals out of the
/// serialized scene variants so the same behavior cannot drift by gender.
/// </summary>
public sealed class CoachFlowPresentation : MonoBehaviour
{
    internal const string ChineseFontResourcePath =
        "CoachFlow/SourceHanSansSC-Heavy SDF";
    private static readonly Vector2 ToolbarButtonSize = new Vector2(198f, 78f);
    private static readonly Dictionary<string, string> TechniqueCards =
        new Dictionary<string, string>
        {
            { "deadbug", "死虫式在仰卧位训练躯干抗伸展控制和对侧肢体协调。腹部轻收，保持腰背稳定；缓慢伸展对侧手臂和腿，回位时避免骨盆晃动。主要由腹横肌、腹直肌等躯干稳定肌群控制，并要求髋部协调发力。" },
            { "birddog", "鸟狗式在四点支撑位训练躯干抗旋转能力、髋部控制和对侧肩髋协调。腹部收紧，脊柱保持中立；缓慢伸展对侧手臂和腿，避免塌腰或骨盆旋转。动作中由臀大肌、背部伸肌及肩胛稳定肌群共同参与。" },
            { "hipthrust", "臀桥训练髋关节伸展和臀大肌发力，同时练习躯干稳定。双脚稳定压地，腹部轻收，由臀部抬起骨盆；避免用腰椎过度后仰代替髋伸展。回落时保持控制，主要感受臀大肌和腘绳肌的协同发力。" },
            { "catcamel", "双手双膝撑地，腰部自然放松。慢慢向上拱腰。保持，呼吸。慢慢回到起始姿势。" },
            { "sidebridge", "侧桥训练躯干抗侧屈能力和髋部侧向稳定。保持肩部、躯干和骨盆成线，由支撑侧躯干抬起骨盆并受控回落。主要训练腹斜肌、腹横肌、腰方肌和竖脊肌，同时要求髋部外侧稳定。" },
            { "curlup", "改良卷腹强调上背部小幅离地，用于训练腹直肌和腹部抗伸展控制，同时减少腰椎屈曲和颈部代偿。保持颈部放松，收紧腹部后抬起肩胛下角，再缓慢回落，避免用手拉颈部。" }
        };

    private PracticeSessionController session;
    private SegmentedCoachController coach;
    private Canvas canvas;
    private CoachHud hud;
    private GameObject lessonRoot;
    private GameObject lessonCard;
    private TMP_Text lessonTitle;
    private TMP_Text lessonText;
    private Button skipButton;
    private TMP_Text lessonButtonLabel;
    private System.Action retryPreparation;
    private GameObject dimRoot;
    private GameObject countdownRoot;
    private TMP_Text countdownText;
    private bool lessonVisible;
    private int lastCountdown = -1;
    private bool initialized;
    private float nextPauseLayoutAt;
    private AudioSource correctionVoice;
    private string correctionCaption, previousPreparationText;
    private bool zoomCorrectionWithoutHighlight;
    private AvatarBodyPartHighlighter correctionHighlighter;
    private readonly List<BodyPart> correctionParts = new List<BodyPart>(5);

    public void Initialize(PracticeSessionController owner, SegmentedCoachController controller)
    {
        session = owner;
        coach = controller;
        EnsureVisuals();
    }

    private void Start()
    {
        if (session == null) session = FindObjectOfType<PracticeSessionController>(true);
        if (coach == null) coach = FindObjectOfType<SegmentedCoachController>(true);
        EnsureVisuals();
    }

    private void Update()
    {
        if (!initialized || coach == null)
        {
            return;
        }

        if (hud == null && Time.unscaledTime >= nextPauseLayoutAt)
        {
            PositionAuthoredPauseButtons();
            nextPauseLayoutAt = Time.unscaledTime + 0.5f;
        }

        bool showHold = coach.HasStarted && !coach.IsComplete &&
            !coach.IsPreparingRepetition &&
            coach.IsHoldingAtSegment &&
            coach.CurrentSegmentKind == TrainingSegmentKind.CoreAction &&
            coach.CurrentHoldRemaining > 0f;
        if (!showHold)
        {
            dimRoot?.SetActive(false);
            countdownRoot?.SetActive(false);
            lastCountdown = -1;
            return;
        }

        dimRoot?.SetActive(true);
        countdownRoot?.SetActive(true);
        float remaining = coach.CurrentHoldRemaining;
        // Self-practice keeps the full hold window for the patient. Show the
        // visual 3/2/1 only in its final three seconds so each number owns a
        // stable one-second interval.
        if (remaining > 3f)
        {
            dimRoot?.SetActive(false);
            countdownRoot?.SetActive(false);
            lastCountdown = -1;
            return;
        }
        int count = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(0.01f, remaining)), 1, 3);
        if (count != lastCountdown)
        {
            lastCountdown = count;
            if (countdownText != null) countdownText.text = count.ToString();
            FindObjectOfType<VoicePromptManager>(true)?.PlayGuidanceBeat();
        }
    }

    public void ShowLessonStage(bool visible)
    {
        HidePreparationCorrection();
        if (lessonRoot == null || canvas == null)
        {
            initialized = false;
        }
        EnsureVisuals();
        lessonVisible = visible;
        lessonRoot?.SetActive(visible);
        retryPreparation = null;
        if (!visible)
        {
            dimRoot?.SetActive(false);
            countdownRoot?.SetActive(false);
            lastCountdown = -1;
            return;
        }

        string action = VoicePromptManager.GetPracticeActionKey();
        skipButton.gameObject.SetActive(true);
        lessonButtonLabel.text = "跳过讲解";
        if (lessonTitle != null) lessonTitle.text = "动作介绍";
        if (lessonText != null)
        {
            var lesson = TrainingActionCatalog.LessonForScene(gameObject.scene.name);
            lessonText.text = lesson != null ? lesson.Introduction :
                coach?.Lesson?.IsCat == true ? "保持双手双膝支撑。跟随教练先下腰，经过中立位后向上拱腰，再回到中立位。这样为一次。" :
                TechniqueCards.TryGetValue(action ?? string.Empty, out string tips)
                ? tips
                : "请按教练示范完成动作，保持呼吸自然并在舒适范围内控制幅度。";
        }
    }

    internal void ShowUnavailableLesson(string name)
    {
        ShowPreparationStage(out var title, out var message);
        title.text = name;
        message.text = "本动作的示范数据暂不可用，未开始训练。";
        bool inPlan = SpineRecovery.App.AppBootstrap.Instance?.Training.CurrentPlan != null;
        ShowPreparationRetry(() =>
        {
            if (inPlan) FindObjectOfType<MobileCoachControls>(true)?.SetPaused(true);
            else SceneLoadingOverlay.Load("ActionLibrary");
        });
        lessonButtonLabel.text = inPlan ? "训练选项" : "返回动作库";
    }

    internal void ShowPreparationStage(out TMP_Text title, out TMP_Text message)
    {
        EnsureVisuals();
        if (hud != null) hud.ShowStage("准备跟练");
        lessonVisible = true;
        lessonRoot.SetActive(true);
        ShowPreparationRetry(null);
        title = lessonTitle;
        message = lessonText;
    }

    internal void ShowPreparationRetry(System.Action retry)
    {
        retryPreparation = retry;
        skipButton.gameObject.SetActive(retry != null);
        if (retry != null) lessonButtonLabel.text = "重新准备";
    }

    internal void SetPreparationVisible(bool visible)
    {
        if (!visible) HidePreparationCorrection();
        if (lessonRoot != null) lessonRoot.SetActive(visible && (hud == null || !hud.userTag.activeSelf));
    }

    internal void SetPaused(bool paused)
    {
        if (hud == null) return;
        canvas.enabled = !paused;
        if (!paused) hud.RefreshCoach();
    }

    internal void SetPreparationUserVisible(bool visible)
    {
        if (hud == null) return;
        // The ready prompt shares the left card with the instructions. Move
        // it into the header as soon as the live learner becomes visible.
        hud.lesson.SetActive(!visible);
        hud.introStage.text = visible ? "准备好了" : "准备跟练";
        hud.userTag.SetActive(visible);
    }

    internal void ShowPreparationCorrection(string cue, PoseGuidanceRegionMask spokenRegions,
        PoseGuidanceRegionMask highlightedRegions, AudioSource voice, bool zoomWithoutHighlight)
    {
        string side = spokenRegions switch
        {
            PoseGuidanceRegionMask.LeftArm or PoseGuidanceRegionMask.LeftLeg => "左",
            PoseGuidanceRegionMask.RightArm or PoseGuidanceRegionMask.RightLeg => "右",
            _ => null
        };
        string caption = cue switch
        {
            "feedback_side_left_support" => "左肘放在肩下，前臂朝胸前贴垫。",
            "feedback_side_right_support" => "右肘放在肩下，前臂朝胸前贴垫。",
            "feedback_side_left_top" => "左手贴在左大腿外侧。",
            "feedback_side_right_top" => "右手贴在右大腿外侧。",
            "feedback_side_left_shank" => "左小腿向后折，放到垫上。",
            "feedback_side_right_shank" => "右小腿向后折，放到垫上。",
            "feedback_side_both_shanks" => "双膝弯曲，两条小腿向后折。",
            "feedback_side_left_torso" => "向左侧卧，肩和髋上下对齐。",
            "feedback_side_right_torso" => "向右侧卧，肩和髋上下对齐。",
            "feedback_tabletop_arms" => side == null ? "双臂向上伸，手腕在肩膀上方。" : $"{side}臂向上伸，手腕在{side}肩上方。",
            "feedback_tabletop_shanks" => side == null ? "双膝弯曲，小腿放平。" : $"弯着{side}膝，{side}小腿放平。",
            "feedback_quadruped_arms" => side == null ? "双手放在肩下，掌心贴垫。" : $"{side}手放在{side}肩下，掌心贴垫。",
            "feedback_quadruped_shanks" => side == null ? "双膝放在髋下，小腿向后贴垫。" : $"{side}膝放在{side}髋下，{side}小腿向后贴垫。",
            "feedback_bridge_arms" => side == null ? "手臂放在身体两侧，掌心贴垫。" : $"{side}臂放在身体{side}侧，掌心贴垫。",
            "feedback_crunch_arms" => side == null ? "双手轻放头后，手肘向外打开。" : $"{side}手轻放头后，{side}肘向外打开。",
            "feedback_supine_shanks" => side == null ? "双膝弯曲，双脚踩稳垫子。" : $"弯起{side}膝，{side}脚掌踩稳垫子。",
            "feedback_quadruped_torso" => "双手双膝撑地，背部自然放平。",
            "feedback_supine_torso" => "仰卧放松，背部和臀部贴稳垫子。",
            "feedback_steady_arms" => side == null ? "稳住前臂，手腕先别动。" : $"稳住{side}前臂，{side}手腕先别动。",
            "feedback_steady_shanks" => side == null ? "稳住小腿，脚先别动。" : $"稳住{side}小腿，{side}脚先别动。",
            "feedback_steady_waist" => "稳住腰背，自然呼吸。",
            "retry" => "对照教练调整姿势，我们再来一次。",
            _ => null
        };
        if (caption == null) return;

        correctionVoice = voice;
        correctionCaption = caption;
        zoomCorrectionWithoutHighlight = zoomWithoutHighlight;
        previousPreparationText = lessonText.text;
        lessonText.text = caption;

        if ((highlightedRegions & PoseGuidanceRegionMask.LeftArm) != 0) correctionParts.Add(BodyPart.LeftArm);
        if ((highlightedRegions & PoseGuidanceRegionMask.RightArm) != 0) correctionParts.Add(BodyPart.RightArm);
        if ((highlightedRegions & PoseGuidanceRegionMask.LeftLeg) != 0) correctionParts.Add(BodyPart.LeftLeg);
        if ((highlightedRegions & PoseGuidanceRegionMask.RightLeg) != 0) correctionParts.Add(BodyPart.RightLeg);
        if ((highlightedRegions & PoseGuidanceRegionMask.Torso) != 0) correctionParts.Add(BodyPart.Torso);
        RefreshCorrectionHighlight(true);
    }

    private void RefreshCorrectionHighlight(bool partsChanged)
    {
        if (correctionParts.Count == 0 || coach == null || coach.CoachAnimator == null) return;
        Animator animator = CoachAvatarVisual.VisibleAnimator(coach.CoachAnimator);
        if (correctionHighlighter == null || correctionHighlighter.TargetAnimator != animator)
        {
            if (correctionHighlighter != null) correctionHighlighter.Hide();
            correctionHighlighter = animator.GetComponent<AvatarBodyPartHighlighter>();
            if (correctionHighlighter == null)
                correctionHighlighter = animator.gameObject.AddComponent<AvatarBodyPartHighlighter>();
            correctionHighlighter.ConfigurePreparationSegments(animator);
            partsChanged = true;
        }
        if (partsChanged) correctionHighlighter.Show(correctionParts);
    }

    internal void HidePreparationCorrection()
    {
        if (correctionCaption == null) return;
        if (lessonText != null && lessonText.text == correctionCaption)
            lessonText.text = previousPreparationText;
        correctionCaption = null;
        correctionVoice = null;
        zoomCorrectionWithoutHighlight = false;
        correctionParts.Clear();
        if (correctionHighlighter != null) correctionHighlighter.Hide();
    }

    private void LateUpdate()
    {
        if (correctionCaption == null) return;
        if (correctionVoice == null || !correctionVoice.isPlaying)
            HidePreparationCorrection();
        else RefreshCorrectionHighlight(false);
    }

    internal bool ShouldMagnifyPreparationCorrection => correctionVoice != null && correctionVoice.isPlaying &&
        (zoomCorrectionWithoutHighlight || (correctionHighlighter != null && correctionHighlighter.VisibleParts.Count > 0));

    private void EnsureVisuals()
    {
        if (initialized && lessonRoot != null && canvas != null) return;
        if (PracticeSessionController.IsCurrentCoachScene(gameObject.scene.name))
        {
            hud = Instantiate(Resources.Load<CoachHud>("CoachFlow/CoachHud"));
            canvas = hud.GetComponent<Canvas>();
            lessonRoot = hud.lesson;
            lessonTitle = hud.title;
            lessonText = hud.instructions;
            skipButton = hud.skip;
            lessonButtonLabel = hud.skipLabel;
            dimRoot = hud.dim;
            countdownRoot = hud.countdown;
            countdownText = hud.countdownText;
            hud.SetAction(CoachSetProgressUI.ActionTitle(gameObject.scene.name));
            FindObjectOfType<CoachSetProgressUI>(true)?.Bind(hud);
            skipButton.onClick.AddListener(SkipOrRetry);
            initialized = true;
            return;
        }
        // Existing Practice scenes contain several world-space canvases whose
        // cameras and activation state differ by scene. Use a dedicated
        // screen-space canvas so the lesson card and skip control always land
        // in the player's GameView.
        var canvasObject = new GameObject("CoachFlowCanvas", typeof(Canvas),
            typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;
        canvasObject.GetComponent<CanvasScaler>().uiScaleMode =
            CanvasScaler.ScaleMode.ScaleWithScreenSize;
        canvasObject.GetComponent<CanvasScaler>().referenceResolution =
            new Vector2(1920f, 1080f);

        lessonRoot = new GameObject("CoachLessonPresentation", typeof(RectTransform));
        lessonRoot.transform.SetParent(canvas.transform, false);
        var lessonRect = lessonRoot.GetComponent<RectTransform>();
        lessonRect.anchorMin = Vector2.zero;
        lessonRect.anchorMax = Vector2.one;
        lessonRect.offsetMin = Vector2.zero;
        lessonRect.offsetMax = Vector2.zero;

        lessonCard = CreatePanel("TechniqueCard", lessonRoot.transform,
            new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
            new Vector2(500f, 0f), new Vector2(820f, 640f),
            Color.clear);
        // Keep the lesson prose directly on the scene background. The old
        // opaque card made the left side feel clipped and reduced the usable
        // reading width on the headset view.
        lessonCard.GetComponent<Image>().color = Color.clear;
        lessonTitle = CreateText("TechniqueTitle", lessonCard.transform,
            new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(18f, -86f), new Vector2(-18f, -18f), 42f,
            Color.white, TextAlignmentOptions.Center);
        lessonText = CreateText("TechniqueText", lessonCard.transform,
            new Vector2(0f, 0f), new Vector2(1f, 1f),
            new Vector2(38f, 34f), new Vector2(-38f, -104f), 46f,
            new Color(0.87f, 0.96f, 1f), TextAlignmentOptions.Left);

        GameObject buttonObject = CreatePanel("SkipLessonButton", lessonRoot.transform,
            new Vector2(1f, 1f), new Vector2(1f, 1f),
            new Vector2(-258f, -40f), ToolbarButtonSize, Color.white);
        RectTransform skipRect = buttonObject.GetComponent<RectTransform>();
        skipRect.pivot = new Vector2(1f, 1f);
        skipRect.anchoredPosition = new Vector2(-258f, -40f);
        skipButton = buttonObject.AddComponent<Button>();
        Image skipBackground = buttonObject.GetComponent<Image>();
        skipBackground.sprite = Resources.Load<Sprite>("ActionLibrary/CoachToolbarButton");
        skipBackground.raycastTarget = true;
        skipButton.targetGraphic = skipBackground;
        skipButton.onClick.AddListener(SkipOrRetry);
        lessonButtonLabel = CreateText("SkipLabel", buttonObject.transform,
            Vector2.zero, Vector2.one, new Vector2(4f, 2f), new Vector2(-4f, -2f),
            32f, Color.white, TextAlignmentOptions.Center);

        dimRoot = CreatePanel("CoachHoldDim", canvas.transform,
            Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero,
            new Color(0f, 0f, 0f, 0.42f));
        dimRoot.transform.SetAsFirstSibling();

        countdownRoot = new GameObject("CoachHoldCountdown", typeof(RectTransform));
        countdownRoot.transform.SetParent(canvas.transform, false);
        var countRect = countdownRoot.GetComponent<RectTransform>();
        countRect.anchorMin = new Vector2(0.5f, 0.5f);
        countRect.anchorMax = new Vector2(0.5f, 0.5f);
        countRect.sizeDelta = new Vector2(360f, 260f);
        countdownText = CreateText("CountdownText", countdownRoot.transform,
            Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, 150f,
            Color.white, TextAlignmentOptions.Center);
        TMP_FontAsset sceneFont = Resources.Load<TMP_FontAsset>(ChineseFontResourcePath) ??
            FindChineseSceneFont();
        if (sceneFont != null)
        {
            lessonTitle.font = sceneFont;
            lessonText.font = sceneFont;
            countdownText.font = sceneFont;
            lessonButtonLabel.font = sceneFont;
        }
        lessonText.enableWordWrapping = true;
        lessonText.fontStyle = FontStyles.Normal;
        lessonText.lineSpacing = 12f;
        PositionAuthoredPauseButtons();
        initialized = true;
        lessonRoot.SetActive(false);
        dimRoot.SetActive(false);
        countdownRoot.SetActive(false);
    }

    private void SkipOrRetry()
    {
        if (retryPreparation != null) retryPreparation();
        else session?.SkipPracticeIntroduction();
    }

    private static TMP_FontAsset FindChineseSceneFont()
    {
        TMP_Text[] texts = FindObjectsOfType<TMP_Text>(true);
        TMP_FontAsset fallback = null;
        foreach (TMP_Text text in texts)
        {
            TMP_FontAsset font = text != null ? text.font : null;
            if (font == null) continue;
            if (font.name.IndexOf("SourceHan", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                font.name.IndexOf("Noto", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return font;
            }
            if (fallback == null &&
                font.name.IndexOf("Liberation", System.StringComparison.OrdinalIgnoreCase) < 0)
            {
                fallback = font;
            }
        }
        return fallback;
    }

    private static void PositionAuthoredPauseButtons()
    {
        Button[] buttons = FindObjectsOfType<Button>(true);
        foreach (Button button in buttons)
        {
            if (button == null || button.gameObject.name != "Pause" &&
                button.gameObject.name != "MobilePause")
            {
                continue;
            }

            RectTransform rect = button.GetComponent<RectTransform>();
            if (rect == null) continue;
            rect.anchorMin = new Vector2(1f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(1f, 1f);
            rect.anchoredPosition = new Vector2(-40f, -40f);
            rect.sizeDelta = ToolbarButtonSize;

            TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
            {
                label.fontSize = 36f;
            }
        }
    }

    private static GameObject CreatePanel(string name, Transform parent,
        Vector2 anchorMin, Vector2 anchorMax, Vector2 position, Vector2 size, Color color)
    {
        var objectRoot = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        objectRoot.transform.SetParent(parent, false);
        var rect = objectRoot.GetComponent<RectTransform>();
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        var image = objectRoot.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return objectRoot;
    }

    private static TMP_Text CreateText(string name, Transform parent,
        Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax,
        float fontSize, Color color, TextAlignmentOptions alignment)
    {
        var objectRoot = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer),
            typeof(TextMeshProUGUI));
        objectRoot.transform.SetParent(parent, false);
        var rect = objectRoot.GetComponent<RectTransform>();
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.offsetMin = offsetMin;
        rect.offsetMax = offsetMax;
        var text = objectRoot.GetComponent<TextMeshProUGUI>();
        text.fontSize = fontSize;
        text.color = color;
        text.alignment = alignment;
        text.fontStyle = FontStyles.Bold;
        text.raycastTarget = false;
        return text;
    }

}
