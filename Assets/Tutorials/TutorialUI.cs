using TMPro;
using MetaSpine.UI;
using SpineRecovery.App;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

public static class TutorialUI
{
    public static System.Collections.IEnumerator ReturnAfterResult(System.Action close)
    {
        // A lesson opened from pause must finish even at timeScale zero.
        yield return new WaitForSecondsRealtime(3f);
        close();
    }

    public static Canvas LessonCanvas(GameWorkoutScene game, string name)
    {
        var canvas = Canvas(name, 15100, new Vector2(1688, 780));
        var training = game.GetComponent<GameTrainingMusic>();
        var clock = training == null ? System.Array.Find(Object.FindObjectsOfType<RhythmSongClock>(true),
            c => c.gameObject.scene == game.gameObject.scene) : null;
        var clip = training != null ? training.clip : clock?.Song;
        if (clip != null)
        {
            var music = canvas.gameObject.AddComponent<AudioSource>();
            music.clip = clip;
            music.volume = training != null ? training.volume : clock.MusicVolume;
            music.loop = true;
            music.ignoreListenerPause = true;
            music.Play();
        }
        return canvas;
    }

    public static readonly Color Panel = Color.Lerp(MetaSpineTheme.RenderBackground, MetaSpineTheme.GlassStrong, .55f);
    public static RectTransform Box(Transform parent, string name, Vector2 position, Vector2 size, Color color)
    {
        var image = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        image.transform.SetParent(parent, false);
        image.color = color;
        if (color == Panel && size.x > 0 && size.y > 0) QuestionnaireUi.Round(image, 32f);
        var rect = image.rectTransform;
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one * .5f;
        rect.anchoredPosition = position; rect.sizeDelta = size;
        return rect;
    }
    public static TMP_Text Text(Transform parent, TMP_FontAsset font, string value, Vector2 position, Vector2 size, float fontSize)
    {
        var text = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TMP_Text>();
        text.transform.SetParent(parent, false); text.font = font; text.text = value;
        text.fontSize = fontSize; text.alignment = TextAlignmentOptions.Center; text.raycastTarget = false;
        text.rectTransform.anchoredPosition = position; text.rectTransform.sizeDelta = size;
        return text;
    }
    public static Button Button(Transform parent, TMP_FontAsset font, string title, Vector2 position, Vector2 size, UnityAction click, float fontSize = 27)
    {
        var rect = Box(parent, title, position, size, MetaSpineTheme.Primary);
        QuestionnaireUi.Round(rect.GetComponent<Image>(), Mathf.Min(24f, size.y * .3f));
        var button = rect.gameObject.AddComponent<Button>(); button.targetGraphic = rect.GetComponent<Image>();
        button.onClick.AddListener(click); Text(rect, font, title, Vector2.zero, size - new Vector2(20, 8), fontSize);
        return button;
    }
    public static void ApplyTrainingButtonStyle(Image image)
    {
        image.type = Image.Type.Simple;
        image.overrideSprite = Resources.Load<Sprite>("ActionLibrary/CoachToolbarButton");
        image.color = Color.white;
    }

    public static Canvas Canvas(string name, int order, Vector2 resolution)
    {
        var root = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = root.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = order;
        var scaler = root.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = resolution; scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        return canvas;
    }
}
