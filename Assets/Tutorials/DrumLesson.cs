using MetaSpine.UI;
using TaikoNight;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

[DefaultExecutionOrder(500)]
public sealed class DrumLesson : MonoBehaviour
{
    const int LessonLayer = 29;
    GameWorkoutScene owner;
    TaikoNightActionRuntime game;
    TaikoNightChart chart;
    Canvas canvas;
    MetaSpineScreen hud;
    TMP_Text step, instruction;
    GameObject art;
    Camera view;
    RenderTexture target;
    Vector3 phases;
    string[] labels;
    float clock;
    bool hit, finished, closed, previewWasEnabled;
    HumanPoseHandler poseHandler;
    HumanPose savedPose;

    internal static void Open(GameWorkoutScene game)
    {
        var lesson = game.gameObject.AddComponent<DrumLesson>();
        game.Lesson = lesson;
        lesson.owner = game;
        lesson.game = game.taikoNightAction;
        try { lesson.Build(); }
        catch { lesson.Close(); throw; }
    }

    void Build()
    {
        phases = game.PhaseSeconds;
        labels = game.actionKind == TaikoNightActionKind.Crunch
            ? new[] { "卷起", "保持", "回落" } : new[] { "拱背", "保持", "还原" };
        var rig = game.recorder.CoachAnimator;
        previewWasEnabled = game.CoachCamera.enabled;
        poseHandler = new HumanPoseHandler(rig.avatar, rig.transform);
        poseHandler.GetHumanPose(ref savedPose);

        // Keep notes, hold feedback and hits independent of any paused round.
        art = Instantiate(game.taikoRoot);
        foreach (var child in art.GetComponentsInChildren<Transform>(true))
            child.gameObject.layer = LessonLayer;
        chart = art.GetComponentInChildren<TaikoNightChart>(true);
        chart.UsePlayerJudgements();
        chart.SetActionNotes(phases.x, phases.x + phases.y);
        view = new GameObject("Drum lesson camera", typeof(Camera)).GetComponent<Camera>();
        view.transform.SetParent(art.transform, false);
        view.CopyFrom(game.presentationCamera);
        var source = game.presentationCamera.transform;
        view.transform.SetPositionAndRotation(source.position, source.rotation);
        view.cullingMask = 1 << LessonLayer;
        target = new RenderTexture(1920, 864, 24, RenderTextureFormat.ARGB32);
        target.Create();
        view.targetTexture = target;
        view.aspect = (float)target.width / target.height;
        view.orthographicSize = Mathf.Max(1.95f, 4.22f / view.aspect);

        canvas = TutorialUI.LessonCanvas(owner, "Drum lesson");
        canvas.GetComponent<CanvasScaler>().referenceResolution = new Vector2(1920,864);
        var bg = TutorialUI.Box(canvas.transform, "Backdrop", Vector2.zero, Vector2.zero, new Color32(9,10,38,255));
        bg.anchorMin = Vector2.zero;
        bg.anchorMax = Vector2.one;
        var raw = new GameObject("Drum", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
        raw.transform.SetParent(canvas.transform, false);
        raw.rectTransform.sizeDelta = new Vector2(1920,864);
        raw.texture = target;
        raw.raycastTarget = false;
        hud = owner.GetComponent<GameScreens>().CreateDrumLessonHud(canvas.transform);
        hud.SetText("Txt_ActionName", GameScreens.Title(owner) + " · 示范");
        hud.SetText("Txt_SetInfo", "玩法教程");
        step = TutorialUI.Text(canvas.transform, owner.font, "", new Vector2(-692, 59),
            new Vector2(290, 60), 38);
        instruction = TutorialUI.Text(canvas.transform, owner.font, "", new Vector2(-692, -43),
            new Vector2(300, 128), 32);
        var back = TutorialUI.Button(canvas.transform, owner.font, "返回", new Vector2(-838,357),
            new Vector2(158,76), Close, 30);
        GameScreens.StyleButton(back);
        Advance(0);
    }

    void Update()
    {
        if (Input.GetKeyDown(KeyCode.Escape) || (!owner.IsMenuVisible && !owner.IsPaused))
        {
            Close();
            return;
        }
        Advance(Time.unscaledDeltaTime);
    }

    void LateUpdate()
    {
        if (!closed) game.CoachCamera.enabled = true;
    }

    void Advance(float delta)
    {
        if (finished || closed) return;
        float lower = phases.x + phases.y;
        float end = lower + phases.z;
        clock = Mathf.Min(clock + delta, end);
        int stage = clock < phases.x ? 0 : clock < lower ? 1 : 2;
        float remaining = (stage == 0 ? phases.x : stage == 1 ? lower : end) - clock;
        float progress = Mathf.Clamp01(1 - remaining / phases[stage]);
        float extension = (float)HipThrustPhaseTimeline.ConsumedHoldExtension(
            clock, phases.x, lower, TaikoNightChart.AddedHoldSeconds);
        game.LessonRecording.SampleSegment(stage == 2 ? 2 : 1,
            stage == 2 ? clock - lower : clock - extension);

        chart.SetMeasuredHold(stage == 1 ? progress : 0f);
        if (!hit && stage == 2)
        {
            chart.ShowPlayerHit(true);
            hit = true;
        }
        chart.SetPlayerTime(clock);
        finished = clock >= end;
        step.text = finished ? "示范完成" : $"{stage + 1} / 3    {labels[stage]}";
        step.color = stage == 0 ? new Color32(255,154,184,255) :
            stage == 1 ? new Color32(255,215,109,255) : new Color32(124,211,255,255);
        instruction.text = finished ? "完成一轮" : stage == 0 ? $"粉色音符到鼓心\n{labels[0]}到位" :
            stage == 1 ? "稳住动作\n等金色光环填满" : $"蓝色音符到鼓心\n慢慢{labels[2]}";
        GameScreens.DrawPhase(hud, true, stage, progress, labels, labels[stage],
            finished ? "完成一轮" : $"剩余 {remaining:0.0} 秒", finished ? "示范完成" : "跟随教练示范");
        if (finished) StartCoroutine(TutorialUI.ReturnAfterResult(Close));
    }

    void OnDisable() => Close();

    void Close()
    {
        if (closed) return;
        closed = true;
        if (owner && owner.Lesson == this) owner.Lesson = null;
        if (game && game.CoachCamera) game.CoachCamera.enabled = previewWasEnabled;
        if (poseHandler != null)
        {
            if (game && game.recorder && game.recorder.CoachAnimator)
                poseHandler.SetHumanPose(ref savedPose);
            poseHandler.Dispose();
        }
        if (canvas) { canvas.gameObject.SetActive(false); Destroy(canvas.gameObject); }
        if (view) view.targetTexture = null;
        if (art) Destroy(art);
        if (target) { target.Release(); Destroy(target); }
        Destroy(this);
    }
}
