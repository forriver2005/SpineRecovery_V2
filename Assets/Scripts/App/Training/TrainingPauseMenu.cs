using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SpineRecovery.App
{
    // One pause flow for phone-launched coaches and every game adapter.
    public sealed partial class TrainingPauseMenu : MonoBehaviour
    {
        private GameWorkoutScene game;
        private MobileCoachControls coach;
        private TMP_FontAsset font;
        private GameObject root;
        private RectTransform card;
        private CoachCalibrationPanel calibration;
        private bool calibrationRequired;
        private bool ownsPause, leaving;
        private float previousTimeScale;
        private bool previousAudioPause;
        private TrainingSessionService Training => AppBootstrap.Instance?.Training;
        // Some game adapters cannot toggle their own pause during countdown or a pose hold.
        private bool IsPaused => game == null ? MobileCoachControls.IsPaused : game.IsPaused || (imuInterrupted && ownsPause);

        public static void Attach(GameWorkoutScene game)
        {
            var menu = game.gameObject.AddComponent<TrainingPauseMenu>();
            menu.game = game;
            menu.font = game.font;
        }

        internal static TrainingPauseMenu AttachCoach(MobileCoachControls controls, TMP_FontAsset font)
        {
            var menu = controls.GetComponent<TrainingPauseMenu>() ?? controls.gameObject.AddComponent<TrainingPauseMenu>();
            menu.coach = controls;
            if (font != null) menu.font = font;
            return menu;
        }

        public static void ShowCoach(DeadBugStartMenuController owner, TMP_FontAsset font)
        {
            // The start menu is inactive during playback. Keep lifecycle callbacks on the pause owner.
            var controls = MobileCoachControls.PausedOwner ?? owner.GetComponent<MobileCoachControls>();
            if (controls != null) AttachCoach(controls, font).ShowPause();
        }

        private void Update()
        {
            if (leaving || Training?.CurrentPlan == null) return;
            if (Time.unscaledTime >= nextImuCheck) CheckImus();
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
            if (imuInterrupted)
            {
                ShowImuStatus();
                return;
            }
            bool prescribed = Training.IsV2Prescription;
            Page("训练已暂停", calibrationRequired ? "请完成当前动作校准后继续训练" :
                prescribed ? "跳过动作将跳过本动作剩余的教练和游戏" : "");
            float y = 145;
            if (!calibrationRequired)
            {
                Add("继续训练", y, Resume);
                y -= 115;
            }
            if (FiveImuVmcSession.UsesModel(gameObject.scene))
            {
                Add("重新校准", y, Recalibrate);
                y -= 115;
            }
            if (prescribed)
            {
                Add("跳过动作", y, ShowSkip);
                y -= 115;
            }
            Add("结束训练", y, ShowEnd);
            CoachAvatarPicker.AddPauseButton(card, new Vector2(0, y - 110), new Vector2(660, 70));
        }

        private void Recalibrate()
        {
            if (!IsPaused || leaving || calibration != null || !CheckImus()) return;
            // A coach paused during the original preparation already owns the calibration flow.
            var guided = MobileCoachControls.PausedOwner?.Preparation;
            if (game == null && guided != null && guided.IsOpen)
            {
                guided.RestartOnResume();
                Resume();
                return;
            }
            var scene = gameObject.scene;
            var source = FiveImuVmcSession.ForScene(scene);
            Page("动作校准", "训练已暂停，校准成功后会从当前位置继续");
            Add("返回暂停菜单", -285, ReturnToPause);
            if (source == null)
            {
                TutorialUI.Text(card, font, "动作传感器尚未就绪，请返回后重试", Vector2.zero, new Vector2(940, 100), 34);
                return;
            }
            var title = TutorialUI.Text(card, font, "", new Vector2(0, 132), new Vector2(940, 70), 42);
            var hint = TutorialUI.Text(card, font, "", Vector2.zero, new Vector2(940, 158), 34);
            System.Action retry = null;
            var retryButton = TutorialUI.Button(card, font, "重新校准", new Vector2(0, -155),
                new Vector2(660, 94), () => retry?.Invoke(), 36);
            // Starting an exercise calibration invalidates the previous model session.
            calibrationRequired = true;
            if (game == null) MobileCoachControls.PausedOwner.SetCalibrationInput(true);
            calibration = CoachCalibrationPanel.Prepare(card, source, FiveImuVmcSession.ActionForScene(scene.name),
                title, hint, action =>
                {
                    retry = action;
                    retryButton.gameObject.SetActive(action != null);
                }, () =>
                {
                    if (!CheckImus()) return;
                    calibration = null;
                    imuInterrupted = false;
                    calibrationRequired = false;
                    ResumePlayback();
                }, whilePaused: true);
        }

        private void CancelCalibration()
        {
            if (calibration == null) return;
            calibration.CloseGuidance();
            calibration = null;
            if (game == null) MobileCoachControls.PausedOwner?.SetCalibrationInput(false);
        }

        private void ReturnToPause()
        {
            CancelCalibration();
            ShowPause();
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused && calibration != null) ReturnToPause();
        }

        private static void RemovePanel(GameObject panel)
        {
            panel.SetActive(false);
            if (Application.isPlaying) Destroy(panel);
            else DestroyImmediate(panel);
        }

        private TMP_Text Page(string title, string description)
        {
            reconnectButton = null;
            if (card != null) RemovePanel(card.gameObject);
            card = TutorialUI.Box(root.transform, "暂停选项", Vector2.zero, new Vector2(1060, 880), TutorialUI.Panel);
            TutorialUI.Text(card, font, title, new Vector2(0, 335), new Vector2(960, 70), 48);
            return TutorialUI.Text(card, font, description, new Vector2(0, 250), new Vector2(960, 85), 28);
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
            if (calibrationRequired || !CheckImus()) return;
            ResumePlayback();
        }

        private void ResumePlayback()
        {
            Close();
            if (!IsPaused) return;
            if (game == null) MobileCoachControls.PausedOwner.SetPaused(false);
            else ToggleGamePause();
        }

        private void ToggleGamePause()
        {
            if (game.bridgeWave != null) game.bridgeWave.TogglePause();
            else if (game.taikoNightAction != null) game.taikoNightAction.TogglePause();
            else if (game.taiko != null) game.taiko.TogglePause();
            else game.coach?.TogglePause();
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
            CancelCalibration();
            if (root != null) { RemovePanel(root); root = null; card = null; }
            if (!ownsPause) return;
            ownsPause = false;
            Time.timeScale = previousTimeScale;
            AudioListener.pause = previousAudioPause;
        }

        private void OnDisable() => Close();
    }
}
