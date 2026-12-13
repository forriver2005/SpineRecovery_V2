using TMPro;
using UnityEngine;
using UnityEngine.UI;

internal sealed class GameFiveImuControls : MonoBehaviour
{
    private GameWorkoutScene game;
    private Button prepare;
    private TMP_Text status, buttonLabel;
    private System.Action retry;
    private bool preparing;
    private float handoffDeadline;

    internal static void Attach(Button start, GameWorkoutScene game, bool belowGuide = false)
    {
        GamePreparationAutoStart.Attach(start, game);
        if (start == null || !game.UsesFiveImu) return;
        var font = start.GetComponentInChildren<TMP_Text>(true)?.font ?? game.font;
        var root = new GameObject("5IMU game setup", typeof(RectTransform));
        var rect = (RectTransform)root.transform;
        rect.SetParent(start.transform, false);
        rect.anchorMin = rect.anchorMax = new Vector2(.5f, belowGuide ? 0f : 1f);
        rect.anchoredPosition = new Vector2(0f, belowGuide ? -208f : 51f);
        rect.sizeDelta = new Vector2(256f, 78f);

        var controls = root.AddComponent<GameFiveImuControls>();
        controls.game = game;
        // Allow the inherited coach stream to bind to the new game avatar.
        controls.handoffDeadline = Time.realtimeSinceStartup + 2f;
        controls.status = Label(rect, "5IMU status", font, new Vector2(0f, 31f), new Vector2(360f, 46f));
        controls.status.enableAutoSizing = true;
        controls.status.fontSizeMin = 15f;
        controls.status.fontSizeMax = 20f;
        var hit = new GameObject("5IMU preparation button", typeof(RectTransform), typeof(Image), typeof(Button));
        var hitRect = (RectTransform)hit.transform;
        hitRect.SetParent(rect, false);
        hitRect.anchoredPosition = new Vector2(0f, -15f);
        hitRect.sizeDelta = new Vector2(172f, 42f);
        var face = hit.GetComponent<Image>();
        face.color = new Color(.82f, .92f, .99f);
        controls.prepare = hit.GetComponent<Button>();
        controls.prepare.targetGraphic = face;
        controls.prepare.onClick.AddListener(controls.Prepare);
        controls.buttonLabel = Label(hitRect, "5IMU preparation label", font, Vector2.zero, hitRect.sizeDelta);
        controls.Update();
    }

    private void Prepare()
    {
        if (retry != null) retry();
        else if (game.CanPrepareFiveImu && !game.FiveImuReady)
            FiveImuVmcSession.BeginGamePreparation(game, this, buttonLabel, status);
    }

    internal void SetRetry(System.Action action)
    {
        preparing = true;
        retry = action;
        prepare.interactable = action != null;
    }

    internal void FinishPreparation()
    {
        preparing = false;
        retry = null;
    }

    private void Update()
    {
        if (preparing) return;
        bool hasCalibration = FiveImuVmcSession.HasCalibration(game.gameObject.scene);
        status.text = game.FiveImuReady
            ? (game.PreparationAutoStart?.IsCounting == true
                ? $"{Mathf.CeilToInt(game.PreparationAutoStart.SecondsRemaining)} 秒后自动开始" : string.Empty) :
            hasCalibration ? "等待 5IMU 姿态数据" : "请跟随语音准备";
        if (game.PrescriptionSets != null && game.PreparationAutoStart?.IsCounting == true)
            status.text = $"第 {game.PrescriptionSets.CurrentSet}/{game.PrescriptionSets.Sets} 组 · {Mathf.CeilToInt(game.PreparationAutoStart.SecondsRemaining)} 秒后开始";
        prepare.gameObject.SetActive(!game.FiveImuReady &&
            (!hasCalibration || Time.realtimeSinceStartup >= handoffDeadline));
        buttonLabel.text = "开始准备";
        prepare.interactable = game.CanPrepareFiveImu;
    }

    private static TMP_Text Label(RectTransform parent, string name, TMP_FontAsset font,
        Vector2 position, Vector2 size)
    {
        var label = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TMP_Text>();
        label.rectTransform.SetParent(parent, false);
        label.rectTransform.anchoredPosition = position;
        label.rectTransform.sizeDelta = size;
        label.font = font;
        label.fontSize = 20f;
        label.color = new Color(.10f, .23f, .34f);
        label.alignment = TextAlignmentOptions.Center;
        label.raycastTarget = false;
        return label;
    }
}
