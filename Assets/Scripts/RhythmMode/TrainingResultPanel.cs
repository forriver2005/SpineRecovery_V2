using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>One settlement layout for all games; only the metrics vary by task type.</summary>
public sealed class TrainingResultPanel : MonoBehaviour
{
    CanvasScaler scaler;
    TMP_FontAsset font;
    TMP_Text title,score,scoreCaption,quality,holdTime,followingTime,repetitions,workoutStatus,returnLabel;
    Action onReturn;
    PrescriptionGameSets prescription;
    string shownAction;
    public TMP_Text ScoreLabel => score;
    public Button ReturnButton { get; private set; }
    public Button SkipRestButton { get; private set; }
    public Button CalibrationButton { get; private set; }

    public static TrainingResultPanel Create(TMP_FontAsset font,Action onReturn)
    {
        var root=new GameObject("Training Quality Result",typeof(RectTransform),typeof(Canvas),typeof(CanvasScaler),typeof(GraphicRaycaster));
        var panel=root.AddComponent<TrainingResultPanel>();panel.font=font;panel.onReturn=onReturn;panel.Build();root.SetActive(false);return panel;
    }
    void Build()
    {
        var canvas=GetComponent<Canvas>();canvas.renderMode=RenderMode.ScreenSpaceOverlay;canvas.sortingOrder=2500;
        scaler=GetComponent<CanvasScaler>();scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;scaler.referenceResolution=new Vector2(1920,1080);scaler.screenMatchMode=CanvasScaler.ScreenMatchMode.Expand;
        var bg=Box("Background",Vector2.zero,new Vector2(1920,1080),new Color(.045f,.04f,.14f));
        bg.anchorMin=Vector2.zero;bg.anchorMax=Vector2.one;bg.sizeDelta=Vector2.zero;
        Box("Card",Vector2.zero,new Vector2(1660,920),new Color(.12f,.10f,.25f));
        title=Label("本组训练报告",new Vector2(0,375),new Vector2(1500,70),48);title.color=new Color(.94f,.89f,1);
        score=Label("—",new Vector2(-540,65),new Vector2(480,200),150);score.color=new Color(1,.82f,.39f);
        scoreCaption=Label("总成绩 / 100",new Vector2(-540,-70),new Vector2(480,65),32);
        quality=Metric("动作质量",230);holdTime=Metric("合格保持时长",80);followingTime=Metric("合格跟随时长",-70);repetitions=Metric("合格次数",-220);
        var buttonRect=Box("Return",new Vector2(0,-390),new Vector2(360,68),new Color(.40f,.31f,.67f));
        ReturnButton=buttonRect.gameObject.AddComponent<Button>();ReturnButton.targetGraphic=buttonRect.GetComponent<Image>();
        ReturnButton.onClick.AddListener(ReturnOrContinue);
        var training=SpineRecovery.App.AppBootstrap.Instance?.Training;
        bool prescribed=training?.IsV2Prescription==true;
        returnLabel=Label(prescribed?training.GameContinueLabel:"返回选择",new Vector2(0,-390),new Vector2(350,65),30);
        workoutStatus=Label("",new Vector2(0,-318),new Vector2(1450,42),26);
        var skip=Box("Skip rest",new Vector2(520,-390),new Vector2(280,68),new Color(.25f,.32f,.45f));
        SkipRestButton=skip.gameObject.AddComponent<Button>();SkipRestButton.targetGraphic=skip.GetComponent<Image>();
        var skipLabel=Label("跳过休息",new Vector2(520,-390),new Vector2(270,65),28);
        skipLabel.transform.SetParent(skip,false);skipLabel.rectTransform.anchoredPosition=Vector2.zero;
        SkipRestButton.onClick.AddListener(()=>
        {
            prescription ??= FindObjectOfType<PrescriptionGameSets>();
            if(prescription!=null) prescription.SkipRest();
            else GameWorkoutSession.Instance.SkipRest();
        });
        skip.gameObject.SetActive(false);
        var calibration=Box("Calibrate before next action",new Vector2(-520,-390),new Vector2(460,68),new Color(.25f,.32f,.45f));
        CalibrationButton=calibration.gameObject.AddComponent<Button>();CalibrationButton.targetGraphic=calibration.GetComponent<Image>();
        var calibrationLabel=Label("校准后继续下一动作",new Vector2(-520,-390),new Vector2(450,65),28);
        calibrationLabel.transform.SetParent(calibration,false);calibrationLabel.rectTransform.anchoredPosition=Vector2.zero;
        CalibrationButton.onClick.AddListener(()=>SpineRecovery.App.AppBootstrap.Instance?.GetComponent<SpineRecovery.App.AppShellUi>()?.CalibrateBeforeNextAction());
        calibration.gameObject.SetActive(false);
    }
    public void Show(string actionName,FinalTrainingScore s,bool preview=false)
    {
        Refresh(actionName,s,preview);gameObject.SetActive(true);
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
    public void Hide()=>gameObject.SetActive(false);
    public void Refresh(string actionName,FinalTrainingScore s,bool preview=false)
    {
        shownAction=actionName;
        prescription ??= FindObjectOfType<PrescriptionGameSets>();
        if(prescription != null && prescription.Finished) s=prescription.TotalScore;
        bool available=s.CanPublish&&!preview,hold=s.Kind==FinalTrainingScore.Mode.TimedHold;
        ReturnButton.interactable=s.Finished||preview;
        var training=SpineRecovery.App.AppBootstrap.Instance?.Training;
        returnLabel.text=training?.IsV2Prescription==true?training.GameContinueLabel:
            SpineFlowTrainingSession.HasMobileSession?"返回手机":"返回选择";
        title.text=actionName+(prescription?.Finished==true?" · 本项训练报告":" · 本组训练报告");
        score.text=preview?"流程测试":available?s.Score.ToString():"数据不足";score.fontSize=available?150:60;
        scoreCaption.text=preview?"本次未记录训练成绩":hold?"保持达标率 / 100":s.AllJudgementsHit?"全部 HIT · 综合成绩 / 100":"往复总成绩 / 100";
        if(hold)
        {
            quality.text=$"合格保持   {s.ValidHold:0.0} / {s.TargetHold:0.0} 秒";
            holdTime.text=$"最长连续保持   {s.Longest:0.0} 秒";
            followingTime.text=$"连续目标完成   {s.ContinuousCompleted} / {s.Planned} 次";
            repetitions.text=$"有效数据覆盖   {s.Coverage*100:0.0}%";
        }
        else
        {
            quality.text=$"到位 / 目标保持   {s.TargetQuality:0.0} / 100　（80%）";
            holdTime.text=$"往复过程   {s.ProcessQuality:0.0} / 100　（5%）";
            followingTime.text=$"回位表现   {s.ReturnQuality:0.0} / 100　（15%）";
            repetitions.text=$"完整往返   {s.Complete} / {s.Planned} 次　·　数据覆盖 {s.Coverage*100:0.0}%";
        }
    }
    void LateUpdate()
    {
        prescription ??= FindObjectOfType<PrescriptionGameSets>();
        var app=SpineRecovery.App.AppBootstrap.Instance;
        var shell=app?.GetComponent<SpineRecovery.App.AppShellUi>();
        bool calibrating=shell?.IsActionCalibrationPending==true;
        CalibrationButton.gameObject.SetActive(app?.Training.CanCalibrateBeforeNextAction==true);
        CalibrationButton.interactable=!calibrating && (prescription==null || prescription.CanContinue);
        SkipRestButton.gameObject.SetActive(prescription != null
            ? prescription.RestRemaining > 0 : GameWorkoutSession.Instance.RestSecondsRemaining > 0);
        if(prescription != null)
        {
            if(prescription.Finished) Refresh(shownAction,prescription.TotalScore);
            ReturnButton.interactable=prescription.CanContinue && !calibrating;
            int seconds=Mathf.CeilToInt(prescription.RestRemaining);
            workoutStatus.text=seconds>0?$"已完成 {prescription.CompletedSets} / {prescription.Sets} 组 · 休息 {seconds} 秒":
                prescription.Finished?"本项训练完成":"正在准备下一组";
            if(!prescription.Finished) returnLabel.text="休息后进入下一组";
            else if(seconds>0) returnLabel.text=$"休息 {seconds} 秒后继续";
            if(CalibrationButton.gameObject.activeSelf && !string.IsNullOrEmpty(shell?.ActionCalibrationMessage))
                workoutStatus.text=shell.ActionCalibrationMessage;
            return;
        }
        var session=GameWorkoutSession.Instance;
        ReturnButton.interactable=session.RestSecondsRemaining<=0 && (session.IsRunning || ReturnButton.interactable);
        workoutStatus.text=session.IsRunning&&session.RestSecondsRemaining>0?$"组间休息 · {session.RestSecondsRemaining} 秒后准备下一组":"";
    }
    TMP_Text Metric(string name,float y)
    {
        Box(name,new Vector2(250,y),new Vector2(970,125),new Color(.19f,.16f,.34f));
        var text=Label(name,new Vector2(250,y),new Vector2(910,110),34);text.alignment=TextAlignmentOptions.MidlineLeft;return text;
    }
    RectTransform Box(string name,Vector2 position,Vector2 size,Color color)
    {
        var rect=new GameObject(name,typeof(RectTransform),typeof(Image)).GetComponent<RectTransform>();rect.SetParent(transform,false);
        rect.anchorMin=rect.anchorMax=new Vector2(.5f,.5f);rect.sizeDelta=size;rect.anchoredPosition=position;rect.GetComponent<Image>().color=color;return rect;
    }
    TMP_Text Label(string text,Vector2 position,Vector2 size,float fontSize)
    {
        var rect=new GameObject("Result Label",typeof(RectTransform)).GetComponent<RectTransform>();rect.SetParent(transform,false);
        rect.anchorMin=rect.anchorMax=new Vector2(.5f,.5f);rect.sizeDelta=size;rect.anchoredPosition=position;
        var label=rect.gameObject.AddComponent<TextMeshProUGUI>();label.font=font;label.text=text;label.fontSize=fontSize;
        label.color=new Color(.90f,.86f,.97f);label.alignment=TextAlignmentOptions.Center;label.enableWordWrapping=true;label.raycastTarget=false;return label;
    }
}
