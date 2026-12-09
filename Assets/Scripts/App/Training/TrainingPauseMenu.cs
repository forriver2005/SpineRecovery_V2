using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SpineRecovery.App
{
    // One pause flow for phone-launched coaches and every game adapter.
    public sealed class TrainingPauseMenu : MonoBehaviour
    {
        private GameWorkoutScene game;
        private TMP_FontAsset font;
        private GameObject root;
        private RectTransform card;
        private bool ownsPause, leaving;
        private float previousTimeScale;
        private bool previousAudioPause;
        private TrainingSessionService Training => AppBootstrap.Instance?.Training;
        private bool IsPaused => game == null ? MobileCoachControls.IsPaused :
            game.bridgeWave != null ? game.bridgeWave.State == BridgeWave.BridgeWaveFollowController.RunState.Paused :
            game.taikoNightAction != null ? TaikoNight.TaikoNightPracticeClock.IsPaused :
            game.taiko != null ? game.taiko.IsPaused : game.coach != null && game.coach.IsActionPaused;

        public static void Attach(GameWorkoutScene game)
        {
            var menu = game.gameObject.AddComponent<TrainingPauseMenu>();
            menu.game = game;
            menu.font = game.font;
        }

        public static void ShowCoach(DeadBugStartMenuController owner, TMP_FontAsset font)
        {
            var menu = owner.GetComponent<TrainingPauseMenu>() ?? owner.gameObject.AddComponent<TrainingPauseMenu>();
            menu.font = font;
            menu.ShowPause();
        }

        private void Update()
        {
            if (leaving || Training?.CurrentPlan == null) return;
            if (IsPaused && root == null) ShowPause();
            else if (!IsPaused && root != null) Close();
        }

        private void ShowPause()
        {
            if (leaving || Training?.CurrentPlan == null) return;
            if (root == null)
            {
                // Coach controls already own their clock. Games use several clocks,
                // so hold global time/audio here as well while the modal is open.
                if (game != null)
                {
                    previousTimeScale = Time.timeScale;
                    previousAudioPause = AudioListener.pause;
                    ownsPause = true;
                    Time.timeScale = 0;
                    AudioListener.pause = true;
                }
                root = TutorialUI.Canvas("训练暂停", 15000, new Vector2(1920, 1080)).gameObject;
                var shade = TutorialUI.Box(root.transform, "遮罩", Vector2.zero, Vector2.zero, new Color(.025f, .055f, .075f, .97f));
                shade.anchorMin = Vector2.zero; shade.anchorMax = Vector2.one;
                shade.offsetMin = shade.offsetMax = Vector2.zero;
            }
            Page("训练已暂停", "跳过动作将跳过本动作剩余的教练和游戏");
            Add("继续训练", 150, Resume);
            bool prescribed = Training.IsV2Prescription;
            if (game == null && prescribed) Add("跳过教练，进入游戏", 30, () => Leave(CoachModeNavigation.SkipCoachAndOpenGame));
            if (prescribed) Add("跳过动作", game == null ? -90 : 10, ShowSkip);
            Add("结束训练", -230, ShowEnd);
            CoachAvatarPicker.AddPauseButton(card, new Vector2(0, -350), new Vector2(660, 70));
        }

        private void Page(string title, string description)
        {
            if (card != null) { card.gameObject.SetActive(false); Destroy(card.gameObject); }
            card = TutorialUI.Box(root.transform, "暂停选项", Vector2.zero, new Vector2(1060, 880), TutorialUI.Panel);
            TutorialUI.Text(card, font, title, new Vector2(0, 335), new Vector2(960, 70), 48);
            TutorialUI.Text(card, font, description, new Vector2(0, 250), new Vector2(960, 85), 28);
        }

        private void Add(string text, float y, UnityEngine.Events.UnityAction action)
        {
            TutorialUI.Button(card, font, text, new Vector2(0, y), new Vector2(660, 94), action, 36);
        }

        private void ShowSkip()
        {
            Page("跳过当前动作？", Training.HasNextPrescriptionItem
                ? "跳过本动作剩余的教练和游戏，进入下一动作。"
                : "这是最后一个动作。跳过后将保存已有进度并结束训练。");
            Add("确认跳过动作", 65, () => Leave(Training.SkipCurrentAction));
            Add("取消", -75, ShowPause);
        }

        private void ShowEnd()
        {
            Page("结束训练", "保存已有训练进度，或放弃本次训练记录后退出。");
            Add("保存进度退出", 95, () => Leave(() => Training.EndTraining(true)));
            Add("不保存进度退出", -35, ShowDiscard);
            Add("取消", -200, ShowPause);
        }

        private void ShowDiscard()
        {
            Page("不保存进度退出？", "本次训练记录和已填写的动作问卷将被放弃。");
            Add("确认不保存并退出", 65, () => Leave(() => Training.EndTraining(false)));
            Add("取消", -75, ShowEnd);
        }

        private void Resume()
        {
            Close();
            if (!IsPaused) return;
            if (game == null) FindObjectOfType<MobileCoachControls>(true)?.SetPaused(false);
            else if (game.bridgeWave != null) game.bridgeWave.TogglePause();
            else if (game.taikoNightAction != null) game.taikoNightAction.TogglePause();
            else if (game.taiko != null) game.taiko.TogglePause();
            else game.coach.TogglePause();
        }

        private void Leave(System.Action action)
        {
            if (leaving) return;
            leaving = true;
            Close();
            action();
        }

        private void Close()
        {
            if (root != null) { root.SetActive(false); Destroy(root); root = null; card = null; }
            if (!ownsPause) return;
            ownsPause = false;
            Time.timeScale = previousTimeScale;
            AudioListener.pause = previousAudioPause;
        }

        private void OnDisable() => Close();
    }
}
