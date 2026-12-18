using MetaSpine.UI;
using UnityEngine;

namespace RingTutorial
{
    // Both recorded actions open with the same contralateral pair.
    [DefaultExecutionOrder(145)]
    public sealed class LimbLesson : MonoBehaviour
    {
        internal enum Round { Watch, Ready, Try, Result }
        internal Round Current { get; private set; }
        internal float Clock { get; private set; }
        internal bool Hit { get; private set; }
        internal bool Completed { get; private set; }
        const float Contact = 5.6f, Release = 7.6f, HoldSeconds = 3.5f, Window = .30f;
        readonly RhythmMovementRange reference = new RhythmMovementRange();
        GameWorkoutScene game;
        LessonBoard board;
        Animator preview;
        AnimatorStateInfo original;
        AnimatorCullingMode originalCulling;
        bool wasEnabled, hold, interrupted, hand, leg, background;
        float speed, breakTime;
        string up;

        internal static bool Supports(string scene) =>
            scene is "BirdDog_RingSkinC_Recorded" or "DeadBug_RingSkinC_Recorded"
                or "BirdDog_RingStar_Hold" or "DeadBug_RingStar_Hold";

        internal static void Open(GameWorkoutScene owner)
        {
            if (!Supports(owner.gameObject.scene.name) || owner.Lesson != null ||
                (!owner.IsMenuVisible && !owner.IsPaused)) return;
            var lesson = owner.gameObject.AddComponent<LimbLesson>();
            owner.Lesson = lesson;
            lesson.game = owner;
            lesson.Begin();
        }

        void Begin()
        {
            string scene = game.gameObject.scene.name;
            hold = scene.EndsWith("_RingStar_Hold");
            action = scene.StartsWith("BirdDog") ? "birddog" : "deadbug";
            var ring = hold ? null : FindObjectOfType<RingSkinCCoachView>(true);
            preview = hold ? game.taiko.PreviewAnimator : ring.previewAnimator;
            wasEnabled = preview.enabled;
            speed = preview.speed;
            originalCulling = preview.cullingMode;
            preview.enabled = true;
            preview.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            original = preview.GetCurrentAnimatorStateInfo(0);
            preview.speed = 0;
            var texture = hold ? FindObjectOfType<HipThrustRingBridgeView>(true).coachPreview : ring.previewCamera.targetTexture;
            board = new LessonBoard(game, GameScreens.Title(game), texture, Close);
            Watch();
        }

        int side, successes;
        string action;
        float handAt, footAt;
        const float PlayContact = 3.45f;
        const float ReturnDuration = 2f;
        float PlayDuration => hold ? HoldSeconds : .56f;
        float PlayReturn => PlayContact + PlayDuration;
        RhythmBodyTarget Hand => side == 0 ? RhythmBodyTarget.LeftHand : RhythmBodyTarget.RightHand;
        RhythmBodyTarget Foot => side == 0 ? RhythmBodyTarget.RightFoot : RhythmBodyTarget.LeftFoot;

        void Watch()
        {
            board.countdown.Reset();
            Current = Round.Watch;
            up = action + "_1_up";
            Clock = 0;
            Hit = Completed = false;
            board.ShowDemo();
            Demo();
        }

        bool Fresh => game.scorer.HasCurrentUserInput && game.FiveImuReady;

        internal void Practice()
        {
            successes = 0;
            Completed = false;
            BeginSide(0);
        }

        void BeginSide(int index)
        {
            side = index;
            up = action + (side == 0 ? "_1_up" : "_2_up");
            Clock = breakTime = 0;
            handAt = footAt = -1f;
            Hit = interrupted = hand = leg = false;
            board.StartPractice(hold);
            Current = Round.Ready;
            if (Fresh && side != 0) StartPair();
            PlayPair();
        }

        void StartPair()
        {
            var coach = game.scorer.CoachAnimator;
            bool enabledBefore = coach.enabled;
            coach.enabled = true;
            try { reference.Begin(game.scorer, up); }
            finally { coach.enabled = enabledBefore; }
            Clock = 0;
            Current = Round.Try;
        }

        void Update()
        {
            if (viewClosed) return;
            if (Input.GetKeyDown(KeyCode.Escape) || (!game.IsMenuVisible && !game.IsPaused))
            {
                Close();
                return;
            }
            if (!background && Current != Round.Result) Advance(Time.unscaledDeltaTime);
        }

        internal void Advance(float seconds)
        {
            if (Current != Round.Ready) Clock += seconds;
            if (Current == Round.Watch)
            {
                Demo();
                if (Clock >= Release + PlayDuration + ReturnDuration) Practice();
                return;
            }
            if (Current == Round.Ready)
            {
                if (!Fresh) board.countdown.Reset();
                else if (side != 0 || board.countdown.Finished(seconds)) StartPair();
                PlayPair();
                return;
            }
            if (Current != Round.Try) return;
            float elapsed = Clock - PlayContact;
            if (elapsed >= 0 && Clock < PlayReturn)
            {
                bool fresh = Fresh;
                hand = fresh && Check(Hand);
                leg = fresh && Check(Foot);
                if (hold || elapsed <= Window)
                {
                    if (hand && handAt < 0) handAt = Clock;
                    if (leg && footAt < 0) footAt = Clock;
                    if (elapsed <= Window && hand && leg) Hit = true;
                }
                if (hold && Hit)
                {
                    breakTime = hand && leg ? 0 : breakTime + seconds;
                    if (breakTime >= .15f || !fresh) interrupted = true;
                }
            }
            PlayPair();
            if (Clock < PlayReturn + ReturnDuration) return;
            if (Hit && !interrupted) successes |= 1 << side;
            if (side == 0) { BeginSide(1); return; }
            Current = Round.Result;
            Completed = successes == 3;
            board.ShowResult(successes switch {
                3 => "两侧都完成了！",
                1 => "再练一次右手和左腿",
                2 => "再练一次左手和右腿",
                _ => "注意手脚同时到位"
            });
            StartCoroutine(TutorialUI.ReturnAfterResult(Close));
        }

        bool Check(RhythmBodyTarget target) =>
            RhythmPoseJudge.MeetsEndpoint(game.scorer, reference, target, game.menu.SelectedDifficultyKey, out _);

        void Demo()
        {
            float flight = Mathf.Clamp01(1f + (Clock - Contact) / 2.6f);
            float sinceReturn = Clock - Release - PlayDuration;
            Pose(flight, sinceReturn);
            board.Demo(Clock, flight, Clock - Contact, Clock - Release, sinceReturn,
                Clock - (Contact + .78f), hold);
        }

        void Pose(float flight, float sinceReturn)
        {
            float pose = sinceReturn < 0 ? flight : 1f - Mathf.Clamp01(sinceReturn / ReturnDuration);
            preview.Play(up, 0, pose);
            preview.Update(0);
        }

        void PlayPair()
        {
            bool waiting = Current == Round.Ready;
            float t = waiting ? 0 : Clock;
            float elapsed = t - PlayContact;
            float flight = Mathf.Clamp01(1f + elapsed / 2.6f);
            Pose(flight,t - PlayReturn);
            string prompt;
            if (waiting) prompt = Fresh ? "" : "请先连接传感器，完成准备";
            else if (!Fresh) prompt = "请检查传感器连接";
            else if (t >= PlayReturn) prompt = side == 0 ? "慢慢收回，准备换边" : "跟着教练收回";
            else if (elapsed < -1f) prompt = side == 0 ? "左手和右腿一起伸展" : "右手和左腿一起伸展";
            else if (elapsed < 0) prompt = "碰环时，手脚同时到位";
            else if (hold && !hand) prompt = side == 0 ? "左手再伸到位" : "右手再伸到位";
            else if (hold && !leg) prompt = side == 0 ? "右腿再伸到位" : "左腿再伸到位";
            else if (hold) prompt = "稳住，等拖尾走完";
            else prompt = Hit ? "动作到位" : "跟着教练收回";

            // Show the pair immediately, including during the short handover.
            board.PlayPair(side,Clock,Mathf.Max(.09f,flight),elapsed,PlayDuration,hand,leg,
                handAt < 0 ? -1 : t - handAt, footAt < 0 ? -1 : t - footAt, prompt);
        }

        bool viewClosed;
        void OnApplicationPause(bool paused) { background = paused; }
        void OnDisable() => Close();
        internal void Close()
        {
            if (viewClosed) return;
            viewClosed = true;
            if (game != null && game.Lesson == this) game.Lesson = null;
            if (preview != null)
            {
                if (original.fullPathHash != 0 && preview.isActiveAndEnabled)
                {
                    preview.Play(original.fullPathHash, 0, original.normalizedTime);
                    preview.Update(0);
                }
                preview.speed = speed;
                preview.cullingMode = originalCulling;
                preview.enabled = wasEnabled;
            }
            board?.Dispose();
            Destroy(this);
        }
    }
}
