using MetaSpine.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Events;

namespace BridgeWave
{
    // An isolated rehearsal: no workout StartTraining, set, judgement or publish calls.
    [DefaultExecutionOrder(500)]
    public sealed class CurveLesson : MonoBehaviour
    {
        internal enum Stage { Watch, Ready, Countdown, Try, Result }
        internal Stage Current { get; private set; }
        internal bool Completed { get; private set; }

        GameWorkoutScene owner;
        BridgeWaveTutorial guide;
        CurveLessonCoach coach;
        BridgeWaveGame wave;
        Transform art;
        Canvas canvas;
        LessonCountdown countdown;
        Camera view;
        RenderTexture target;
        Button retry, replay;
        TMP_Text cue, count;
        SideBridgePoseGeometry side;
        float clock, warningTime;
        bool reached, lowered, closed, suspended;
        bool Hip => owner.bridgeWave != null;
        bool Right => !Hip && owner.taiko.RuleScoring.sideBridge.RightSupport;

        internal static bool Supports(string scene) =>
            scene is "BridgeWave_StandardFollow" or "SideBridge_RingBridge_Dynamic"
                or "SideBridgeRight_RingBridge_Dynamic";

        internal static void Open(GameWorkoutScene game)
        {
            var lesson = game.gameObject.AddComponent<CurveLesson>();
            game.Lesson = lesson;
            lesson.owner = game;
            lesson.Build();
            lesson.Watch();
        }

        void Build()
        {
            art = Instantiate(Resources.Load<GameObject>("BridgeWaveTutorial")).transform;
            art.position = new Vector3(-1800,-1800,0);
            foreach (Transform child in art.GetComponentsInChildren<Transform>(true)) child.gameObject.layer = 29;
            guide = art.GetComponentInChildren<BridgeWaveTutorial>();
            wave = guide.game;
            wave.enabled = false;
            wave.viewOrigin = art.position;
            wave.PrepareTrack();
            wave.lesson = guide;
            view = new GameObject("Curve tutorial camera",typeof(Camera)).GetComponent<Camera>();
            view.transform.SetParent(art,false);
            view.transform.localPosition = Vector3.back * 10;
            view.orthographic = true;
            view.orthographicSize = 1.95f;
            view.aspect = 844f / 390;
            view.cullingMask = 1 << 29;
            view.clearFlags = CameraClearFlags.SolidColor;
            target = new RenderTexture(1688,780,16,RenderTextureFormat.ARGB32);
            view.targetTexture = target;
            canvas = TutorialUI.LessonCanvas(owner,"Curve practice");
            var bg = TutorialUI.Box(canvas.transform,"Backdrop",Vector2.zero,Vector2.zero,new Color32(13,15,49,255));
            bg.anchorMin = Vector2.zero;
            bg.anchorMax = Vector2.one;
            var raw = new GameObject("Guide",typeof(RectTransform),typeof(RawImage)).GetComponent<RawImage>();
            raw.transform.SetParent(canvas.transform,false);
            raw.rectTransform.sizeDelta = new Vector2(1688,780);
            raw.texture = target;
            raw.raycastTarget = false;
            coach = new CurveLessonCoach(owner, canvas.transform);
            ButtonAt("返回",-737,326,145,Close);
            var sideName = Hip ? "臀桥" : Right ? "右侧桥 · 右侧支撑" : "左侧桥 · 左侧支撑";
            Label(sideName,575,328,475,32);
            count = Label("",0,322,80,34);
            cue = Label("",0,-315,865,34);
            replay = ButtonAt("再看一次",-125,-218,220,Watch);
            retry = ButtonAt("我来试试",125,-218,220,Practice);
            retry.image.color = MetaSpineTheme.Primary;
            countdown = new LessonCountdown(canvas,owner.font);
        }

        TMP_Text Label(string text, float x, float y, float width, float size)
        {
            var label = TutorialUI.Text(canvas.transform, owner.font, text, new Vector2(x,y), new Vector2(width,72), size);
            label.enableWordWrapping = false;
            label.enableAutoSizing = true;
            label.fontSizeMin = size * .68f;
            label.fontSizeMax = size;
            return label;
        }

        Button ButtonAt(string label, float x, float y, float width, UnityAction action)
        {
            var b = TutorialUI.Button(canvas.transform,owner.font,label,new Vector2(x,y),new Vector2(width,74),action,28);
            GameScreens.StyleButton(b);
            b.image.pixelsPerUnitMultiplier = 3.5f;
            return b;
        }

        void Controls(bool show)
        {
            retry.gameObject.SetActive(show);
            replay.gameObject.SetActive(show);
        }

        void Watch()
        {
            countdown.Reset();
            Current = Stage.Watch;
            Completed = false;
            clock = warningTime = 0;
            guide.gameObject.SetActive(true);
            wave.ResetFeedback();
            cue.text = "";
            Controls(false);
            Advance(0);
        }

        // Capture on an isolated side-bridge scorer so a lesson cannot reset the workout.
        bool PrepareSide()
        {
            var transport = owner.taiko;
            var reference = art.gameObject.AddComponent<SideBridgePoseScoring>();
            reference.rightSupport = Right;
            reference.SetSupportSide(transport.RuleScoring.sideBridge.SupportSide);
            reference.Begin(owner.menu.SelectedDifficultyKey);
            var rig = transport.CoachAnimator;
            bool wasEnabled = rig.enabled;
            rig.enabled = true;
            var state = rig.GetCurrentAnimatorStateInfo(0);
            try
            {
                if (!reference.CaptureTargets(transport)) return false;
                side = reference.Geometry;
                return true;
            }
            finally
            {
                if (state.fullPathHash != 0)
                {
                    rig.Play(state.fullPathHash,0,state.normalizedTime);
                    rig.Update(0);
                }
                rig.enabled = wasEnabled;
                Destroy(reference);
            }
        }

        bool ReadHeight(out float height)
        {
            height = 0f;
            if (!owner.FiveImuReady) return false;
            if (Hip)
            {
                var input = owner.bridgeWave.input;
                if (!input.Valid) return false;
                height = Mathf.Clamp01(input.Height);
                return true;
            }
            if (!owner.scorer.HasCurrentUserInput || side == null ||
                !SideBridgePoseGeometry.TryMeasure(owner.scorer.UserAnimator, side.Side, out var pose) ||
                !side.IsSupport(pose)) return false;
            height = side.Progress(pose);
            return true;
        }

        void Practice()
        {
            if ((!Hip && (side == null && !PrepareSide())) || !ReadHeight(out _))
            {
                cue.text = !Hip && owner.scorer.HasCurrentUserInput
                    ? Right ? "请先用右侧支撑" : "请先用左侧支撑"
                    : "请返回完成传感器准备";
                return;
            }
            Current = Stage.Countdown;
            insideHold = 0;
            Completed = reached = lowered = false;
            clock = warningTime = 0f;
            guide.gameObject.SetActive(false);
            wave.ResetFeedback();
            wave.presentationTime = wave.height = 0;
            wave.RenderTrack();
            cue.text = "";
            Controls(false);
        }

        void Update()
        {
            if (closed) return;
            if (Input.GetKeyDown(KeyCode.Escape) || (!owner.IsMenuVisible && !owner.IsPaused))
            {
                Close();
                return;
            }
            if (!suspended && (Current == Stage.Watch || Current == Stage.Try || Current == Stage.Countdown))
                Advance(Time.unscaledDeltaTime);
        }

        internal void Advance(float dt)
        {
            if (Current == Stage.Countdown)
            {
                if (!ReadHeight(out _))
                {
                    countdown.Reset();
                    Current = Stage.Ready;
                    cue.text = "请检查姿势和传感器";
                    Controls(true);
                }
                else if (countdown.Finished(dt))
                {
                    Current = Stage.Try;
                    cue.text = "跟着轨道做动作";
                }
                return;
            }
            bool demo = Current == Stage.Watch;
            float limit = demo ? guide.Period : wave.Rep;
            clock = Mathf.Min(clock + dt, limit);
            bool valid = true;
            if (demo)
            {
                guide.Sample(clock);
                float t = wave.presentationTime;
                float curve = wave.Level(t);
                float wobble = wave.PhaseAt(t) == BridgeWaveGame.Phase.Hold ? .009f * Mathf.Sin(7.3f * t) : 0;
                wave.height = Mathf.Clamp01(curve + wobble + guide.offset);
            }
            else
            {
                wave.presentationTime = clock;
                valid = ReadHeight(out float level);
                wave.height = level;
                cue.text = valid ? "跟着轨道做动作" : "请检查姿势和传感器";
            }
            Draw(dt, valid);
            if (clock < limit) return;
            Current = demo ? Stage.Ready : Stage.Result;
            Completed = !demo && reached && lowered;
            cue.text = demo ? "准备跟练" : Completed ? "练习完成！" :
                !valid ? "请检查姿势和传感器" : !reached ? "再试一次，让光球到达金色平段" : "沿紫色下坡，慢慢放低";
            if (!demo)
            {
                StartCoroutine(TutorialUI.ReturnAfterResult(Close));
                return;
            }
            Controls(true);
            if (owner.FiveImuReady && (Hip ? owner.bridgeWave.input.Valid : owner.scorer.HasCurrentUserInput))
                Practice();
        }

        float insideHold;
        void Draw(float dt, bool valid)
        {
            float t = wave.presentationTime;
            float liftEnd = wave.restBefore + wave.liftTime;
            float lower = liftEnd + wave.holdTime;
            float end = lower + wave.lowerTime;
            bool demo = Current == Stage.Watch;
            bool onCurve = valid && Mathf.Abs(wave.height - wave.Level(t)) <= wave.tolerance;
            warningTime = onCurve ? 0f : warningTime + dt;
            SpriteAlpha.Set(guide.warning, warningTime >= .15f ? 1f : 0f);
            if (!demo)
            {
                if (t >= liftEnd && t < lower && onCurve) insideHold += dt;
                reached |= insideHold >= wave.holdTime * .5f;
                if (t >= end && reached && valid && wave.height <= wave.tolerance) lowered = true;
                wave.lessonInputValid = valid;
            }
            else wave.lessonInputValid = true;
            count.text = demo ? (t >= end ? "3" : "2") : (lowered ? "1" : "0");
            wave.RenderTrack();
        }

        void LateUpdate()
        {
            if (!closed) coach.Sample(wave);
        }

        void OnApplicationPause(bool paused) => suspended = paused;
        void OnDisable() => Close();
        internal void Close()
        {
            if (closed) return;
            closed = true;
            coach?.Restore();
            if (owner != null && owner.Lesson == this) owner.Lesson = null;
            if (canvas != null) { canvas.gameObject.SetActive(false); Destroy(canvas.gameObject); }
            if (view != null) view.targetTexture = null;
            if (art != null) { art.gameObject.SetActive(false); Destroy(art.gameObject); }
            if (target != null) { target.Release(); Destroy(target); }
            Destroy(this);
        }
    }
}
