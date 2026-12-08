using TMPro;
using UnityEngine;
using UnityEngine.UI;

internal sealed class GameFiveImuControls : MonoBehaviour
{
    private GameWorkoutScene game;
    private Button recalibrate;
    private TMP_Text status, buttonLabel;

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
        controls.status = Label(rect, "5IMU status", font, new Vector2(0f, 23f), new Vector2(256f, 30f));
        var hit = new GameObject("5IMU calibration button", typeof(RectTransform), typeof(Image), typeof(Button));
        var hitRect = (RectTransform)hit.transform;
        hitRect.SetParent(rect, false);
        hitRect.anchoredPosition = new Vector2(0f, -15f);
        hitRect.sizeDelta = new Vector2(172f, 42f);
        var face = hit.GetComponent<Image>();
        face.color = new Color(.82f, .92f, .99f);
        controls.recalibrate = hit.GetComponent<Button>();
        controls.recalibrate.targetGraphic = face;
        controls.recalibrate.onClick.AddListener(game.OpenFiveImuCalibration);
        controls.buttonLabel = Label(hitRect, "5IMU calibration label", font, Vector2.zero, hitRect.sizeDelta);
        controls.Update();
    }

    private void Update()
    {
        bool hasCalibration = FiveImuVmcSession.HasCalibration(game.gameObject.scene);
        status.text = game.FiveImuReady
            ? (game.PreparationAutoStart?.IsCounting == true
                ? $"{Mathf.CeilToInt(game.PreparationAutoStart.SecondsRemaining)} 秒后自动开始" : string.Empty) :
            hasCalibration ? "等待 5IMU 姿态数据" : "请完成 5IMU 校准";
        if (game.PrescriptionSets != null && game.PreparationAutoStart?.IsCounting == true)
            status.text = $"第 {game.PrescriptionSets.CurrentSet}/{game.PrescriptionSets.Sets} 组 · {Mathf.CeilToInt(game.PreparationAutoStart.SecondsRemaining)} 秒后开始";
        buttonLabel.text = hasCalibration ? "重新校准 5IMU" : "校准 5IMU";
        recalibrate.interactable = game.CanOpenFiveImuCalibration;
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
