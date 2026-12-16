using System;
using MetaSpine.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Shared report for recorded, drum and wave games. All scores come from the settlement model.</summary>
public sealed class TrainingResultPanel : MonoBehaviour
{
    MetaSpineScreen screen;
    TMP_Text score, returnLabel, status;
    RectTransform dots;
    Image ring;
    Action onReturn;
    PrescriptionGameSets prescription;
    GameWorkoutScene game;
    FinalTrainingScore shown;
    string shownAction;
    bool preview;
    int lastTotal = -1, lastHits = -1;
    public TMP_Text ScoreLabel => score;
    public Button ReturnButton { get; private set; }
    public Button SkipRestButton { get; private set; }
    public Button CalibrationButton { get; private set; }

    public static TrainingResultPanel Create(TMP_FontAsset font, Action onReturn)
    {
        var view = GameScreens.Create("MS_Game_Result");
        view.name = "Training Quality Result";
        var panel = view.gameObject.AddComponent<TrainingResultPanel>();
        panel.onReturn = onReturn;
        panel.Bind(view);
        panel.Hide();
        return panel;
    }

    void Bind(MetaSpineScreen view)
    {
        screen = view;
        score = view.GetText("Txt_Score");
        ring = view.Find("Ring_Score").Find("Fill").GetComponent<Image>();
        dots = view.Get<RectTransform>("Bar_Dots");
        status = view.GetText("Txt_Status");
        ReturnButton = view.GetButton("Btn_Continue");
        SkipRestButton = view.GetButton("Btn_SkipRest");
        CalibrationButton = view.GetButton("Btn_Calibrate");
        returnLabel = ReturnButton.transform.Find("Content/Txt_Label").GetComponent<TMP_Text>();
        ReturnButton.onClick.AddListener(ReturnOrContinue);
        SkipRestButton.onClick.AddListener(() => {
            prescription ??= FindObjectOfType<PrescriptionGameSets>();
            if (prescription != null) prescription.SkipRest();
            else GameWorkoutSession.Instance.SkipRest();
        });
        CalibrationButton.onClick.AddListener(() => SpineRecovery.App.AppBootstrap.Instance?
            .GetComponent<SpineRecovery.App.AppShellUi>()?.CalibrateBeforeNextAction());
        foreach (var key in new[] { "Txt_Value1", "Txt_Value2", "Txt_Value3", "Txt_Status", "Txt_Sets", "Txt_Countdown" })
        {
            var label = view.GetText(key);
            label.fontSizeMax = label.fontSize;
            label.fontSizeMin = label.fontSize * .58f;
            label.enableAutoSizing = true;
        }
    }

    public void Show(string actionName, FinalTrainingScore s, bool preview = false)
    {
        Refresh(actionName, s, preview);
        gameObject.SetActive(true);
    }

    public void Hide() => gameObject.SetActive(false);

    public void Refresh(string actionName, FinalTrainingScore s, bool preview = false)
    {
        game ??= FindObjectOfType<GameWorkoutScene>();
        prescription ??= FindObjectOfType<PrescriptionGameSets>();
        shown = s;
        shownAction = game != null ? GameScreens.Title(game) : actionName;
        this.preview = preview;
        Draw();
    }

    void LateUpdate()
    {
        if (shown != null) Draw();
    }

    static string Unit(string value) => $"<size=28><color=#B8B2E0> {value}</color></size>";

    void Draw()
    {
        bool final = prescription?.Finished == true;
        var s = final ? prescription.TotalScore : shown;
        bool hold = s.Kind == FinalTrainingScore.Mode.TimedHold;
        bool valid = s.CanPublish && !preview;
        screen.SetText("Txt_ActionName", shownAction);
        score.text = preview ? "流程测试" : valid ? s.Score.ToString() : "数据不足";
        score.fontSize = valid ? 120 : 48;
        ring.fillAmount = valid ? Mathf.Clamp01(s.Score / 100f) : 0f;
        screen.SetActive("StartCap", ring.fillAmount > 0);
        screen.SetActive("EndCap", ring.fillAmount > 0);
        float angle = ring.fillAmount * 2 * Mathf.PI;
        screen.Get<RectTransform>("EndCap").anchoredPosition =
            new Vector2(Mathf.Sin(angle), Mathf.Cos(angle)) * 140f;
        screen.SetText("Txt_ScoreCaption", hold ? "保持成绩 / 100" : "HIT 成绩 / 100");
        screen.SetActive("Tile_Tertiary", hold);
        var primary = screen.Get<RectTransform>("Tile_Primary");
        primary.sizeDelta = new Vector2(primary.sizeDelta.x, hold ? 102 : 130);
        screen.SetText("Txt_Caption1", hold ? "合格保持" : "HIT 次数 / 总次数");
        screen.SetText("Txt_Caption2", hold ? "最长连续保持" : "HIT 成功率");
        string ratio = valid ? $"{s.CompletionRatio * 100:0.0}" + Unit("%") : "—";
        dots.gameObject.SetActive(!hold && valid);
        if (hold)
        {
            screen.SetText("Txt_Value1", valid ? $"{s.ValidHold:0.0}" + Unit($"/ {s.TargetHold:0.0} 秒") : "—");
            screen.SetText("Txt_Value2", valid ? $"{s.Longest:0.0}" + Unit("秒") : "—");
            screen.SetText("Txt_Value3", ratio);
        }
        else
        {
            screen.SetText("Txt_Value1", valid ? s.SuccessfulHits + Unit("/ " + s.ExpectedHits) : "—");
            screen.SetText("Txt_Value2", ratio);
            if (valid) DrawHits(s.SuccessfulHits, s.ExpectedHits);
        }
        DrawFooter(final, s.Finished || preview);
    }
    private void ReturnOrContinue()
    {
        var training=SpineRecovery.App.AppBootstrap.Instance?.Training;
        if(training?.IsV2Prescription==true)
        {
            prescription ??= FindObjectOfType<PrescriptionGameSets>();
            prescription?.Continue();
            return;
        }
        if(SpineFlowTrainingSession.HasMobileSession&&SpineFlowTrainingSession.TryReturnToMobile())return;
        Hide();if(GameWorkoutSession.Instance.IsRunning)GameWorkoutSession.Instance.Cancel();onReturn?.Invoke();
    }

    void DrawHits(int hits, int total)
    {
        if (lastHits == hits && lastTotal == total) return;
        lastHits = hits;
        lastTotal = total;
        // At large doses use proportional segments so the bar remains readable.
        int count = Mathf.Min(40, total);
        while (dots.childCount < count) Instantiate(dots.GetChild(0), dots, false);
        for (int i = 0; i < dots.childCount; i++)
        {
            var dot = dots.GetChild(i);
            dot.gameObject.SetActive(i < count);
            dot.GetComponent<Image>().color = (i + 1) * total <= hits * count
                ? MetaSpineTheme.Mint : MetaSpineTheme.WithAlpha(MetaSpineTheme.Lavender, .2f);
        }
    }

    void DrawFooter(bool final, bool finished)
    {
        var app = SpineRecovery.App.AppBootstrap.Instance;
        var shell = app?.GetComponent<SpineRecovery.App.AppShellUi>();
        bool calibrating = shell?.IsActionCalibrationPending == true;
        var session = GameWorkoutSession.Instance;
        bool prescribed = prescription != null;
        float remaining = prescribed ? prescription.RestRemaining : session.RestSecondsRemaining;
        bool resting = remaining > 0;
        int number = 1, total = 1;
        if (prescribed)
        {
            total = prescription.Sets;
            number = Mathf.Clamp(prescription.CompletedSets, 1, total);
            var ui = game?.GetComponent<GameScreens>();
            if (ui != null && ui.PrescribedTotal > 0)
            {
                number = ui.PrescribedRound;
                total = ui.PrescribedTotal;
                final &= number == total;
            }
        }
        else if (session.IsRunning && session.Plan?.actions is GameWorkoutAction[] actions &&
            session.ActionIndex >= 0 && session.ActionIndex < actions.Length)
        {
            total = actions[session.ActionIndex].sets;
            number = Mathf.Clamp(session.CompletedSets, 1, total);
        }

        screen.SetText("Txt_Report", final ? "本项训练报告" : "本组训练报告");
        screen.SetText("Txt_Sets", final ? $"{total} 组全部完成" : $"第 {number} / {total} 组");
        CalibrationButton.gameObject.SetActive(app?.Training.CanCalibrateBeforeNextAction == true);
        CalibrationButton.interactable = !calibrating && (!prescribed || prescription.CanContinue);
        SkipRestButton.gameObject.SetActive(resting);
        ReturnButton.interactable = prescribed ? prescription.CanContinue && !calibrating :
            !resting && (session.IsRunning || finished);

        int seconds = Mathf.CeilToInt(remaining);
        int countdown = prescribed ? Mathf.CeilToInt(prescription.AutoContinueRemaining) : 0;
        bool auto = prescribed && prescription.Finished && !resting && !calibrating && countdown > 0;
        screen.SetActive("Badge_Countdown", auto);
        screen.SetActive("Icon", auto);
        screen.SetText("Txt_Countdown", countdown.ToString());
        screen.SetActive("Icon_Clock", resting);
        screen.SetActive("Bar_Rest", resting);
        if (resting)
        {
            float length = prescribed ? prescription.RestSeconds : 30f;
            screen.SetProgress("Bar_Rest", 1f - remaining / Mathf.Max(1, length));
        }
        status.rectTransform.anchoredPosition = resting ? new Vector2(44,-2) : new Vector2(0,-23);
        status.text = resting ? $"已完成 {number} / {total} 组 · 休息 {seconds} 秒" :
            auto ? $"{countdown} 秒后自动继续" : prescribed && !prescription.Finished ? "正在准备下一组" : "";
        if (calibrating && !string.IsNullOrEmpty(shell.ActionCalibrationMessage))
            status.text = shell.ActionCalibrationMessage;
        returnLabel.text = resting ? "休息后进入下一组" :
            prescribed ? app.Training.GameContinueLabel :
            SpineFlowTrainingSession.HasMobileSession ? "返回手机" : "返回选择";
    }
}
