using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public sealed class CoachAvatarPicker : MonoBehaviour
{
    private const string PreferenceKey = "Training.CoachAppearance";
    private const int BoxerIndex = 3;
    private static readonly string[] ModelFiles =
        { "CoachAvatars/Coach06_Rain", "CoachAvatars/Coach07_Snow",
          "CoachAvatars/Coach09_FemaleAthlete", "CoachAvatars/Coach10_Boxer" };
    public static IReadOnlyList<string> ModelPaths => ModelFiles;
    private static readonly string[] Labels = { "Rain", "Snow", "Female Athlete", "Boxer" };
    internal static string SelectedName => Labels[Selection];
    internal static int Selection
    {
        get
        {
            // Keep existing avatar indices. The retired original used index 4.
            int saved = PlayerPrefs.GetInt(PreferenceKey, BoxerIndex);
            return saved >= 0 && saved < ModelFiles.Length ? saved : BoxerIndex;
        }
    }
    private static event Action SelectionChanged;

    private Button button;
    private Text label;
    private TMP_Text trainingLabel;
    private bool practiceStyle;
    private CoachAvatarVisual[] displays;
    private GameWorkoutScene game;
    private Coroutine loading;
    private int current = -1;
    private GameObject[] loadedModels;

    internal static void Bind(Button button)
    {
        var picker = button.gameObject.AddComponent<CoachAvatarPicker>();
        picker.button = button;
        picker.label = button.GetComponentInChildren<Text>();
        picker.trainingLabel = button.GetComponentInChildren<TMP_Text>();
        picker.ConnectButton();
    }

    internal static Button AddPauseButton(Transform parent, Vector2 position, Vector2 size, bool practiceStyle = false)
    {
        var font = Resources.Load<TMP_FontAsset>("CoachFlow/SourceHanSansSC-Heavy SDF");
        var control = TutorialUI.Button(parent, font, "切换教练", position, size, Cycle, 32f);
        control.name = "SwitchCoach";
        var picker = control.gameObject.AddComponent<CoachAvatarPicker>();
        picker.practiceStyle = practiceStyle;
        picker.trainingLabel = control.GetComponentInChildren<TMP_Text>();
        picker.trainingLabel.enableAutoSizing = true;
        picker.trainingLabel.fontSizeMin = 22f;
        picker.trainingLabel.fontSizeMax = 32f;
        picker.trainingLabel.enableWordWrapping = false;
        if (practiceStyle)
        {
            control.image.sprite = Resources.Load<Sprite>("ActionLibrary/SwitchCoachButton");
            control.image.color = Color.white;
            picker.trainingLabel.fontSizeMax = 44f;
            RectTransform labelRect = picker.trainingLabel.rectTransform;
            labelRect.anchorMin = new Vector2(.27f, .08f);
            labelRect.anchorMax = new Vector2(.93f, .92f);
            labelRect.offsetMin = labelRect.offsetMax = Vector2.zero;
        }
        else
        {
            TutorialUI.ApplyTrainingButtonStyle(control.image);
        }
        picker.Refresh();
        return control;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Install()
    {
        SceneManager.sceneLoaded -= InstallInScene;
        SceneManager.sceneLoaded += InstallInScene;
    }

    private static void InstallInScene(Scene scene, LoadSceneMode mode)
    {
        if (scene.name == "AppShell" || scene.name == "PlayBack") return;
        var animators = new HashSet<Animator>();
        void Add(Animator animator)
        {
            if (animator != null && animator.isHuman && animator.gameObject.scene == scene)
                animators.Add(animator);
        }

        foreach (var recorder in FindObjectsOfType<MotionRecorder>(true)) Add(recorder.CoachAnimator);
        foreach (var coach in FindObjectsOfType<SegmentedCoachController>(true)) Add(coach.CoachAnimator);
        foreach (var scorer in FindObjectsOfType<DeadBugGamingPoseScorer>(true)) Add(scorer.CoachAnimator);
        foreach (var game in FindObjectsOfType<HipThrustTaikoController>(true))
        {
            Add(game.CoachAnimator);
            Add(game.PreviewAnimator);
        }
        foreach (var preview in FindObjectsOfType<RingSkinCCoachView>(true)) Add(preview.previewAnimator);
        foreach (var preview in FindObjectsOfType<BridgeWave.BridgeWaveCoachPreview>(true)) Add(preview.animator);
        foreach (var guide in FindObjectsOfType<GamingGuideController>(true)) Add(guide.GuideModelAnimator);
        if (animators.Count == 0) return;
        foreach (var preview in FindObjectsOfType<ActionPreviewCard>(true)) Add(preview.PreviewAnimator);

        var host = new GameObject("CoachAppearance");
        SceneManager.MoveGameObjectToScene(host, scene);
        var picker = host.AddComponent<CoachAvatarPicker>();
        var displays = new List<CoachAvatarVisual>(animators.Count);
        foreach (var animator in animators)
        {
            var display = animator.gameObject.AddComponent<CoachAvatarVisual>();
            display.Initialize(animator);
            displays.Add(display);
        }
        picker.displays = displays.ToArray();
        picker.loadedModels = new GameObject[ModelFiles.Length];
        picker.Refresh();

        foreach (var game in FindObjectsOfType<GameWorkoutScene>(true))
        {
            if (game.gameObject.scene != scene || game.GetComponent<GameTestMenu>() != null ||
                SpineRecovery.App.AppBootstrap.Instance?.Training.CurrentPlan != null) continue;
            var canvas = TutorialUI.Canvas("CoachAppearanceGamePause", 2450, new Vector2(1920f, 1080f));
            canvas.transform.SetParent(host.transform, false);
            picker.game = game;
            picker.button = AddPauseButton(canvas.transform, new Vector2(580f, 350f), new Vector2(390f, 70f));
            picker.button.gameObject.SetActive(false);
            break;
        }
    }

    private void LateUpdate()
    {
        if (game != null) button.gameObject.SetActive(game.IsPaused);
    }

    private void ConnectButton()
    {
        button.onClick.AddListener(Cycle);
        Refresh();
    }

    private void OnEnable()
    {
        SelectionChanged += Refresh;
        Refresh();
    }

    private void OnDisable() => SelectionChanged -= Refresh;

    private static void Cycle()
    {
        PlayerPrefs.SetInt(PreferenceKey, (Selection + 1) % ModelFiles.Length);
        PlayerPrefs.Save();
        SelectionChanged?.Invoke();
    }

    private void Refresh()
    {
        string caption = "切换教练 · " + Labels[Selection];
        if (label != null) label.text = caption;
        if (trainingLabel != null)
            trainingLabel.text = practiceStyle ? $"切换教练\n<size=62%>{Labels[Selection]}</size>" : caption;
        if (displays != null && loading == null && current != Selection)
            loading = StartCoroutine(LoadSelection());
    }

    private IEnumerator LoadSelection()
    {
        // Defer work until the next frame so the requested name renders before loading.
        yield return null;
        while (true)
        {
            int next = Selection;
            if (current != next)
            {
                if (loadedModels[next] == null) yield return LoadModel(next);
                if (Selection != next) continue;
                if (loadedModels[next] == null) break;
                foreach (var display in displays) display.SetModel(loadedModels[next]);
                current = next;
            }

            // The picker advances one model at a time. Warm the next one without
            // scanning the entire scene for unused assets between switches.
            int upcoming = (current + 1) % ModelFiles.Length;
            if (loadedModels[upcoming] == null) yield return LoadModel(upcoming);
            if (current == Selection) break;
        }
        loading = null;
    }

    private IEnumerator LoadModel(int index)
    {
        ResourceRequest request = Resources.LoadAsync<GameObject>(ModelFiles[index]);
        yield return request;
        loadedModels[index] = request.asset as GameObject;
        if (loadedModels[index] == null) Debug.LogError("Missing coach appearance " + ModelFiles[index]);
    }
}
