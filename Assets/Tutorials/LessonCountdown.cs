using MetaSpine.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

internal sealed class LessonCountdown
{
    const float Intro = 1.2f;
    readonly CanvasGroup overlay;
    readonly TMP_Text title;
    readonly RectTransform fill;
    float elapsed;
    int last;

    internal LessonCountdown(Canvas canvas, TMP_FontAsset font)
    {
        var shade = TutorialUI.Box(canvas.transform, "Your turn", Vector2.zero, Vector2.zero,
            new Color32(6, 8, 35, 202));
        shade.anchorMin = Vector2.zero;
        shade.anchorMax = Vector2.one;
        shade.GetComponent<Image>().raycastTarget = false;
        overlay = shade.gameObject.AddComponent<CanvasGroup>();
        overlay.blocksRaycasts = false;
        title = TutorialUI.Text(shade, font, "", new Vector2(0, 10), new Vector2(850, 260), 108);
        var line = TutorialUI.Box(shade, "Time", new Vector2(0, -121), new Vector2(320, 7),
            new Color(1,1,1,.2f));
        fill = TutorialUI.Box(line, "Remaining", Vector2.zero, Vector2.zero, MetaSpineTheme.Mint);
        fill.anchorMin = Vector2.zero;
        fill.anchorMax = Vector2.one;
        Reset();
    }

    internal void Reset()
    {
        overlay.gameObject.SetActive(false);
        elapsed = 0;
        last = -1;
    }

    // The lesson clock stays at its starting pose for the entire lead-in.
    internal bool Finished(float dt)
    {
        elapsed += dt;
        float t = elapsed - Intro;
        if (t >= 3f) { Reset(); return true; }
        int digit = t < 0 ? 0 : 3 - Mathf.FloorToInt(t);
        if (last != digit)
        {
            last = digit;
            overlay.gameObject.SetActive(true);
            title.text = digit == 0 ? "轮到你了" : digit.ToString();
            title.fontSize = digit == 0 ? 108 : 188;
            title.color = digit == 0 ? Color.white : MetaSpineTheme.Mint;
        }
        float age = t < 0 ? elapsed : Mathf.Repeat(t, 1f);
        title.transform.localScale = Vector3.one * Mathf.SmoothStep(t < 0 ? .88f : 1.13f, 1f, age / .22f);
        overlay.alpha = Mathf.Clamp01(Mathf.Min(elapsed, 3f-t) / .16f);
        fill.anchorMax = new Vector2(t < 0 ? elapsed / Intro : 1f - t / 3f, 1);
        return false;
    }
}
