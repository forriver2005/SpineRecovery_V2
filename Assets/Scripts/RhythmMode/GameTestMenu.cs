using System;
using System.Net;
using System.Net.Sockets;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>In-game action navigation. Switching deliberately cancels the current set.</summary>
public sealed class GameTestMenu : MonoBehaviour
{
    public static readonly string[] Scenes = {
        "BirdDog_RingSkinC_Recorded", "DeadBug_RingSkinC_Recorded",
        "HipThrust_RingBridge_Hold30", "SideBridge_RingBridge_Dynamic", "SideBridge_RingBridge_Hold30",
        "SideBridgeRight_RingBridge_Dynamic", "SideBridgeRight_RingBridge_Hold30", "CrunchPractice_TaikoNight", "Crunch_RingBridge_Hold30",
        "LyingCatPractice_TaikoNight", "LyingCat_RingBridge_Hold30", "BridgeWave_StandardFollow",
        "BirdDog_RingStar_Hold", "DeadBug_RingStar_Hold",
        "BirdDog_RingC_ThreePhaseHold", "DeadBug_RingC_ThreePhaseHold",
        "BirdDogArmsOnly_RingSkinC_Recorded",
        "BirdDogArmsOnly_RingStar_Hold",
        "BirdDogLegsOnly_RingSkinC_Recorded",
        "BirdDogLegsOnly_RingStar_Hold",
        "DeadBugLegsOnly_RingSkinC_Recorded",
        "DeadBugLegsOnly_RingStar_Hold",
        "Crunch_Bloom"
    };
    public static readonly string[] Titles = {
        "鸟狗式 · 往复", "死虫式 · 往复",
        "臀桥 · 保持", "左侧桥 · 动态", "左侧桥 · 保持",
        "右侧桥 · 动态", "右侧桥 · 保持", "卷腹 · 往复", "卷腹 · 保持",
        "卧位猫式 · 往复", "卧位猫式 · 保持", "臀桥 · 曲线",
        "鸟狗式 · 星轨保持", "死虫式 · 星轨保持",
        "鸟狗式 · 三段保持", "死虫式 · 三段保持",
        "鸟狗只动手 · 星轨动态",
        "鸟狗只动手 · 星轨保持",
        "鸟狗只动腿 · 星轨动态",
        "鸟狗只动腿 · 星轨保持",
        "死虫只动腿 · 星轨动态",
        "死虫只动腿 · 星轨保持",
        "卷腹 · 花开花合"
    };
    public static bool EnabledForBuild
    {
        get => true;
    }
    public GameObject Panel => panel;
    internal bool IsOpen => opened || loading || IsPaused;
    public Button[] GameButtons { get; private set; }
    public bool IsPaused => entry != null && entry.IsPaused;
    GameWorkoutScene entry;
    GameObject root, panel, menuToggle, skipCalibration;
    RectTransform safeArea;
    Button resume, coachPicker;
    TMP_Text heading, connection;
    bool opened, loading;
    bool ownsPause;
    float previousTimeScale;
    bool previousAudioPause;
    float nextConnectionRefresh;
    string addresses;

    public void Initialize(GameWorkoutScene value)
    {
        entry = value;
        var calibration = entry.scorer!=null?entry.scorer.GetComponent<SupineGameCalibration>():null;
        if (calibration != null) calibration.skipCalibrationForPreview = false;
    }
    void Start()
    {
        root = new GameObject("Test Game Navigation", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = root.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 3000;
        var scaler = root.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080); scaler.matchWidthOrHeight = 1;
        safeArea = Box("Safe Area", root.transform, Vector2.zero, Vector2.zero, Color.clear);
        safeArea.GetComponent<Image>().raycastTarget = false;
        menuToggle = MakeButton("动作选择", safeArea, new Vector2(-160, -70), new Vector2(250, 76), Open).gameObject;
        var toggleRect = (RectTransform)menuToggle.transform; toggleRect.anchorMin = toggleRect.anchorMax = new Vector2(1, 1);
        skipCalibration = MakeButton("跳过校准，直接开始", safeArea, new Vector2(-210, 65), new Vector2(380, 80), StartWithoutCalibration).gameObject;
        var skipRect = (RectTransform)skipCalibration.transform;
        skipRect.anchorMin = skipRect.anchorMax = new Vector2(1, 0);
        var shade = Box("Action Selection", root.transform, Vector2.zero, Vector2.zero, new Color(.025f, .025f, .09f, .94f));
        shade.anchorMin = Vector2.zero; shade.anchorMax = Vector2.one; shade.offsetMin = shade.offsetMax = Vector2.zero;
        panel = shade.gameObject;
        var card = Box("Card", shade, Vector2.zero, new Vector2(1660, 900), new Color(.12f, .105f, .25f));
        heading = Label("已暂停 · 选择动作", card, new Vector2(0, 340), new Vector2(1160, 75), 46);
        coachPicker = CoachAvatarPicker.AddPauseButton(card, new Vector2(580, 340), new Vector2(390, 66));
        Label("切换动作将结束当前训练，并进入所选游戏的开始界面", card, new Vector2(0, 266), new Vector2(1180, 60), 27);
        GameButtons = new Button[Scenes.Length];
        for (int i = 0; i < Scenes.Length; i++) {
            int index = i;
            GameButtons[i] = MakeButton(Titles[i] + (Scenes[i] == gameObject.scene.name ? "  · 当前" : ""), card,
                new Vector2((i%4-1.5f)*390, (Scenes.Length>16?184:150) - i / 4 * (Scenes.Length>16?79:120)), new Vector2(370, Scenes.Length>16?70:96), () => SelectGame(index));
            GameButtons[i].name = "Select " + Scenes[i];
            var caption=GameButtons[i].GetComponentInChildren<TMP_Text>();caption.enableAutoSizing=true;caption.fontSizeMin=23;caption.fontSizeMax=32;caption.enableWordWrapping=false;
        }
        connection = Label("", card, new Vector2(0, -280), new Vector2(1180, 66), 24);
        connection.color = new Color(.68f, .81f, .92f);
        resume = MakeButton("继续训练", card, new Vector2(-297, -380), new Vector2(560, 80), Close);
        MakeButton("返回开始界面", card, new Vector2(297, -380), new Vector2(560, 80), ReturnToMenu);
        addresses = LocalAddresses();
        panel.SetActive(false);
    }
    void Update()
    {
        if (root == null || entry == null) return;
        Rect area = Screen.safeArea;
        safeArea.anchorMin = new Vector2(area.xMin / Screen.width, area.yMin / Screen.height);
        safeArea.anchorMax = new Vector2(area.xMax / Screen.width, area.yMax / Screen.height);
        safeArea.offsetMin = safeArea.offsetMax = Vector2.zero;
        if (entry.Lesson == null && Input.GetKeyDown(KeyCode.Escape)) { if (panel.activeSelf) Close(); else Open(); }
        SynchronizePause();
        bool visible = opened || IsPaused;
        panel.SetActive(visible);
        bool showMenuControls = entry.IsMenuVisible && !visible;
        menuToggle.SetActive(showMenuControls);
        skipCalibration.SetActive(showMenuControls && entry.bridgeWave == null &&
            entry.taikoNightAction == null && entry.scorer != null && !entry.scorer.CanStartTraining);
        if (!visible) return;
        coachPicker.gameObject.SetActive(IsPaused && !loading);
        heading.text = loading ? "正在切换动作…" : IsPaused ? "已暂停 · 选择动作" : "选择测试动作";
        resume.GetComponentInChildren<TMP_Text>().text = IsPaused ? "继续训练" : "关闭";
        if (Time.unscaledTime >= nextConnectionRefresh) {
            nextConnectionRefresh = Time.unscaledTime + .5f;
            var motion = FindObjectOfType<AvatarMotionSource>();
            connection.text = (motion != null && motion.HasFreshFrame ? "已收到动作数据" : "等待动作数据") +
                "  ·  本机 " + addresses + ":39539";
        }
    }
    public void Open()
    {
        if (loading) return;
        if (!entry.IsMenuVisible && !IsPaused) TogglePause();
        // Countdown cannot be paused by the transport; return to a clean menu.
        if (!entry.IsMenuVisible && !IsPaused) entry.StopTraining();
        opened = true;
        SynchronizePause();
    }
    void StartWithoutCalibration()
    {
        var calibration = entry.scorer.GetComponent<SupineGameCalibration>();
        if (calibration == null) return;
        calibration.skipCalibrationForPreview = true;
        entry.scorer.BeginCalibration();
        if (!GameWorkoutSession.Instance.IsRunning) entry.menu.StartTraining();
    }
    public void Close() { if (loading) return; opened = false; if (IsPaused) TogglePause(); SynchronizePause(); }
    void TogglePause() { if(entry.bridgeWave!=null)entry.bridgeWave.TogglePause();else if(entry.taikoNightAction!=null)entry.taikoNightAction.TogglePause();else if (entry.taiko != null) entry.taiko.TogglePause(); else entry.coach.TogglePause(); }
    public void ReturnToMenu()
    {
        if (loading) return;
        GameWorkoutSession.Instance.Cancel();
        entry.StopTraining(); opened = false; RestorePause();
    }
    public void SelectGame(int index)
    {
        if (loading || index < 0 || index >= Scenes.Length) return;
        if (!Application.CanStreamedLevelBeLoaded(Scenes[index])) {
            connection.text = "此动作未包含在当前安装包中"; nextConnectionRefresh = Time.unscaledTime + 5; return;
        }
        loading = true;
        foreach (var button in GameButtons) button.interactable = false;
        GameWorkoutSession.Instance.Cancel();
        entry.StopTraining();
        RestorePause();
        foreach (var haptics in FindObjectsOfType<CoachHapticFeedbackController>()) haptics.StopAllHaptics();
        Time.timeScale = 1;
        SceneManager.LoadSceneAsync(Scenes[index], LoadSceneMode.Single);
    }
    void OnApplicationPause(bool paused) { if (paused && entry != null && !entry.IsMenuVisible && !IsPaused) Open(); }
    void OnDestroy() { RestorePause(); if (root != null) Destroy(root); }
    void SynchronizePause()
    {
        if (!IsPaused) { RestorePause(); return; }
        if (ownsPause) return;
        previousTimeScale = Time.timeScale; previousAudioPause = AudioListener.pause;
        ownsPause = true; Time.timeScale = 0; AudioListener.pause = true;
    }
    void RestorePause()
    {
        if (!ownsPause) return;
        Time.timeScale = previousTimeScale; AudioListener.pause = previousAudioPause; ownsPause = false;
    }
    static string LocalAddresses()
    {
        try {
            var values = Array.FindAll(Dns.GetHostAddresses(Dns.GetHostName()), a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a));
            return values.Length > 0 ? string.Join(" / ", Array.ConvertAll(values, a => a.ToString())) : "未连接局域网";
        } catch { return "未连接局域网"; }
    }
    RectTransform Box(string name, Transform parent, Vector2 position, Vector2 size, Color color)
    {
        var image = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        image.transform.SetParent(parent, false); image.color = color;
        var rect = image.rectTransform; rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
        rect.anchoredPosition = position; rect.sizeDelta = size; return rect;
    }
    TMP_Text Label(string value, Transform parent, Vector2 position, Vector2 size, float fontSize)
    {
        var text = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TMP_Text>();
        text.transform.SetParent(parent, false); text.font = entry.font; text.text = value; text.fontSize = fontSize;
        text.alignment = TextAlignmentOptions.Center; text.raycastTarget = false;
        text.rectTransform.anchoredPosition = position; text.rectTransform.sizeDelta = size; return text;
    }
    Button MakeButton(string title, Transform parent, Vector2 position, Vector2 size, UnityEngine.Events.UnityAction action)
    {
        var rect = Box(title, parent, position, size, Color.white);
        var button = rect.gameObject.AddComponent<Button>(); button.targetGraphic = rect.GetComponent<Image>(); button.onClick.AddListener(action);
        TutorialUI.ApplyTrainingButtonStyle(button.image);
        Label(title, rect, Vector2.zero, size - new Vector2(24, 12), 32); return button;
    }
}
