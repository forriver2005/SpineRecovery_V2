using System.Collections;
using TMPro;
using MetaSpine.UI;
using SpineRecovery.App;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public sealed class SceneLoadingOverlay : MonoBehaviour
{
    private static SceneLoadingOverlay instance;
    private AsyncOperation operation;
    private TMP_Text progressLabel;
    private Image progressFill;

    public static void Load(string sceneName, LoadSceneMode mode = LoadSceneMode.Single)
    {
        if (instance != null) return;
        GameObject host = new GameObject("SceneLoadingOverlay");
        DontDestroyOnLoad(host);
        instance = host.AddComponent<SceneLoadingOverlay>();
        instance.BuildUi();
        instance.StartCoroutine(instance.LoadRoutine(sceneName, mode));
    }

    private void BuildUi()
    {
        Canvas canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 5000;
        var scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1080, 1080);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        gameObject.AddComponent<GraphicRaycaster>();

        GameObject panel = new GameObject("Panel", typeof(RectTransform), typeof(Image));
        panel.transform.SetParent(transform, false);
        Image panelImage = panel.GetComponent<Image>();
        panelImage.color = MetaSpineTheme.RenderBackground;
        RectTransform panelRect = panel.GetComponent<RectTransform>();
        panelRect.anchorMin = Vector2.zero;
        panelRect.anchorMax = Vector2.one;
        panelRect.offsetMin = panelRect.offsetMax = Vector2.zero;

        TMP_FontAsset font = Resources.Load<TMP_FontAsset>("CoachFlow/SourceHanSansSC-Heavy SDF");
        var card = QuestionnaireUi.Rounded(panel.transform, "LoadingCard", MetaSpineTheme.GlassStrong, 44);
        card.rectTransform.sizeDelta = new Vector2(840, 374);
        var outline = QuestionnaireUi.Ring(panel.transform, "Outline", MetaSpineTheme.Stroke, 44, 2);
        outline.rectTransform.sizeDelta = card.rectTransform.sizeDelta;
        TMP_Text title = CreateText(card.transform, font, "正在加载", 44, new Vector2(0, 89));
        title.alignment = TextAlignmentOptions.Center;
        TMP_Text detail = CreateText(card.transform, font, "正在准备训练场景", 27, new Vector2(0, 21));
        detail.color = MetaSpineTheme.TextSoft;
        detail.alignment = TextAlignmentOptions.Center;

        GameObject bar = new GameObject("ProgressBar", typeof(RectTransform), typeof(Image));
        bar.transform.SetParent(card.transform, false);
        Image background = bar.GetComponent<Image>();
        background.color = MetaSpineTheme.Stroke;
        QuestionnaireUi.Round(background, 9);
        RectTransform barRect = bar.GetComponent<RectTransform>();
        barRect.anchorMin = barRect.anchorMax = new Vector2(0.5f, 0.5f);
        barRect.sizeDelta = new Vector2(620, 18);
        barRect.anchoredPosition = new Vector2(0, -55);

        GameObject fill = new GameObject("Fill", typeof(RectTransform), typeof(Image));
        fill.transform.SetParent(bar.transform, false);
        progressFill = fill.GetComponent<Image>();
        progressFill.color = MetaSpineTheme.Lavender;
        QuestionnaireUi.Round(progressFill, 9);
        RectTransform fillRect = fill.GetComponent<RectTransform>();
        fillRect.anchorMin = new Vector2(0, 0);
        fillRect.anchorMax = new Vector2(0, 1);
        fillRect.pivot = new Vector2(0, 0.5f);
        fillRect.sizeDelta = new Vector2(0, 0);

        progressLabel = CreateText(card.transform, font, "0%", 25, new Vector2(0, -112));
        progressLabel.color = MetaSpineTheme.Lavender;
        progressLabel.alignment = TextAlignmentOptions.Center;
    }

    private TMP_Text CreateText(Transform parent, TMP_FontAsset font, string value, float size, Vector2 position)
    {
        GameObject textObject = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
        textObject.transform.SetParent(parent, false);
        RectTransform rect = textObject.GetComponent<RectTransform>();
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(900, 70);
        rect.anchoredPosition = position;
        TMP_Text text = textObject.GetComponent<TMP_Text>();
        text.font = font;
        text.text = value;
        text.fontSize = size;
        text.color = MetaSpineTheme.Text;
        text.raycastTarget = false;
        return text;
    }

    private IEnumerator LoadRoutine(string sceneName, LoadSceneMode mode)
    {
        operation = SceneManager.LoadSceneAsync(sceneName, mode);
        if (operation == null)
        {
            Destroy(gameObject);
            instance = null;
            yield break;
        }

        operation.allowSceneActivation = false;
        while (operation.progress < 0.9f)
        {
            UpdateProgress(operation.progress / 0.9f);
            yield return null;
        }

        UpdateProgress(1f);
        yield return null;
        operation.allowSceneActivation = true;
        while (!operation.isDone) yield return null;
        Destroy(gameObject);
        instance = null;
    }

    private void UpdateProgress(float value)
    {
        value = Mathf.Clamp01(value);
        if (progressFill != null) progressFill.rectTransform.anchorMax = new Vector2(value, 1);
        if (progressLabel != null) progressLabel.text = Mathf.RoundToInt(value * 100f) + "%";
    }
}
