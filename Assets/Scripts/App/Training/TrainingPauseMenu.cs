using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SpineRecovery.App
{
    // One pause flow for phone-launched coaches and every game adapter.
    public sealed partial class TrainingPauseMenu : MonoBehaviour
    {
        internal static readonly Vector2 LandscapeSize = new Vector2(1920, 1080);
        internal static readonly Vector2 DialogSize = new Vector2(1060, 880);
        private GameWorkoutScene game;
        private MobileCoachControls coach;
        private TMP_FontAsset font;
        private Canvas gameControls;
        private GameObject root;
        private RectTransform card;
        private CoachCalibrationPanel calibration;
        private bool calibrationRequired;
        internal bool OwnsPause { get; private set; }
        private bool leaving;
        private float previousTimeScale;
        private bool previousAudioPause;
        private TrainingSessionService Training => AppBootstrap.Instance?.Training;
        private bool IsPaused => game == null ? MobileCoachControls.IsPaused : game.IsPaused;

        public static void Attach(GameWorkoutScene game)
        {
            if (game.PauseMenu != null) return;
            var menu = game.gameObject.AddComponent<TrainingPauseMenu>();
            game.PauseMenu = menu;
            menu.game = game;
            menu.font = game.font;
            menu.BuildGameControls();
        }

        private void BuildGameControls()
        {
            // Above the preparation and report canvases, below scene loading and the pause modal.
            gameControls = TutorialUI.Canvas("游戏暂停入口", 4000, new Vector2(1920, 864));
            MetaSpine.UI.GameScreens.PauseButton(gameControls.transform, PauseGame);
        }

        internal void PauseGame()
        {
            if (game == null || root != null || leaving || Training?.CurrentPlan == null) return;
            if (CheckImus()) ShowPause();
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
            if (game != null && game.Lesson == null && root == null && Input.GetKeyDown(KeyCode.Escape)) PauseGame();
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
                    OwnsPause = true;
                    if (gameControls != null) gameControls.gameObject.SetActive(false);
                    // Countdown and preparation may have no running playback clock yet.
                    if (game.IsPlaying && !game.IsPlaybackPaused) ToggleGamePause();
                    Time.timeScale = 0;
                    AudioListener.pause = true;
                    game.GetComponent<CoachCalibrationPanel>()?.SetGuidancePaused(true);
                }
                root = TutorialUI.Canvas("训练暂停", 15000, game == null ? CoachHud.Resolution : LandscapeSize).gameObject;
                var shade = TutorialUI.Box(root.transform, "遮罩", Vector2.zero, Vector2.zero,
                    game == null ? CoachHud.PauseShade : new Color(.025f, .055f, .075f, .97f));
                shade.anchorMin = Vector2.zero; shade.anchorMax = Vector2.one;
                shade.offsetMin = shade.offsetMax = Vector2.zero;
            }
            if (imuInterrupted)
            {
                ShowImuStatus();
                return;
            }
            bool finished = game != null && game.PrescriptionSets?.Finished == true;
            bool canSkip = Training.IsV2Prescription && (!finished || Training.HasNextStepInItem);
            if (game != null)
            {
                ShowGameCard(canSkip, !finished && FiveImuVmcSession.UsesModel(gameObject.scene));
                return;
            }
            reconnectButton = null;
            if (card != null) RemovePanel(card.gameObject);
            card = CoachMenuView.Pause(root.transform, calibrationRequired ? null : Resume,
                FiveImuVmcSession.UsesModel(gameObject.scene) ? Recalibrate : null,
                canSkip ? ShowSkip : null, ShowEnd, calibrationRequired ? "请完成当前动作校准后继续训练" :
                    canSkip ? $"跳过动作将跳过本动作剩余的{RemainingModes}" : "");
        }

        private void ShowGameCard(bool canSkip, bool canCalibrate)
        {
            reconnectButton = null;
            if (card != null) RemovePanel(card.gameObject);
            var template = Resources.Load<MetaSpine.UI.MetaSpineScreen>("MetaSpineGame/MS_PauseMenu");
            root.transform.GetChild(0).GetComponent<Image>().color = MetaSpine.UI.MetaSpineTheme.Dim;
            card = Instantiate((RectTransform)template.Find("Card"), root.transform);
            var page = card.gameObject.AddComponent<MetaSpine.UI.MetaSpineScreen>();
            var sets = game.PrescriptionSets;
            string actionName = MetaSpine.UI.GameScreens.Title(game).Split('·')[0].Trim();
            page.SetText("Txt_Context", actionName + " · 游戏模式" +
                (sets == null ? "" : $" · 第 {sets.CurrentSet} / {sets.Sets} 组"));
            page.SetText("Txt_Hint", calibrationRequired ? "请完成当前动作校准后继续训练" :
                canSkip ? $"跳过动作将跳过本动作剩余的{RemainingModes}" : "");
            void Bind(string key, bool show, UnityEngine.Events.UnityAction action)
            {
                var button = page.GetButton(key);
                button.name = button.GetComponentInChildren<TMP_Text>().text;
                button.gameObject.SetActive(show);
                button.onClick.AddListener(action);
            }
            Bind("Btn_Resume", !calibrationRequired, Resume);
            Bind("Btn_Recalibrate", canCalibrate, Recalibrate);
            page.SetActive("Btn_Tutorial",game.HasLesson);
            page.OnClick("Btn_Tutorial",game.OpenLesson);
            if (canCalibrate != game.HasLesson)
            {
                var single = page.Get<RectTransform>(canCalibrate ? "Btn_Recalibrate" : "Btn_Tutorial");
                single.sizeDelta = new Vector2(608,76);
                single.anchoredPosition = new Vector2(56,-260);
            }
            Bind("Btn_SkipAction", canSkip, ShowSkip);
            Bind("Btn_EndTraining", true, ShowEnd);
            if (!canSkip)
            {
                var end = page.Get<RectTransform>("Btn_EndTraining");
                end.sizeDelta = new Vector2(608,76);
                end.anchoredPosition = new Vector2(56,-350);
            }
            var picker = page.GetButton("Btn_SwitchCoach");
            picker.name = "SwitchCoach";
            CoachAvatarPicker.Bind(picker);
            var label = picker.GetComponentInChildren<TMP_Text>();
            void RefreshCoach()
            {
                page.SetText("Txt_CoachName", label.text.Replace("切换教练 · ", ""));
                label.text = "切换教练";
            }
            RefreshCoach();
            picker.onClick.AddListener(RefreshCoach);
        }

        private void Recalibrate()
        {
            if (!IsPaused || leaving || calibration != null || !CheckImus()) return;
            // Reuse the interrupted preparation instead of opening a second sensor session.
            var guided = game != null ? game.GetComponent<CoachCalibrationPanel>() : MobileCoachControls.PausedOwner?.Preparation;
            if (guided != null && guided.IsOpen && !calibrationRequired)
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
            var retryButton = DialogButton("重新校准", new Vector2(0, -155),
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
            card = TutorialUI.Box(root.transform, "暂停选项", Vector2.zero, DialogSize, TutorialUI.Panel);
            if (game == null) CoachMenuView.StyleDialog(card);
            TutorialUI.Text(card, font, title, new Vector2(0, 335), new Vector2(960, 70), 48);
            return TutorialUI.Text(card, font, description, new Vector2(0, 250), new Vector2(960, 85), 28);
        }

        private void Add(string text, float y, UnityEngine.Events.UnityAction action)
        {
            DialogButton(text, new Vector2(0, y), new Vector2(660, 94), action, 36);
        }

        private Button DialogButton(string text, Vector2 position, Vector2 size,
            UnityEngine.Events.UnityAction action, float fontSize)
        {
            var button = TutorialUI.Button(card, font, text, position, size, action, fontSize);
            if (game == null)
                CoachMenuView.StyleButton(button, text is "重新校准" or "确认跳过动作" or "保存进度退出",
                    text is "结束训练" or "不保存进度退出" or "确认不保存并退出");
            return button;
        }

        private string RemainingModes => TrainingActionCatalog.LessonForScene(gameObject.scene.name) ==
            TrainingActionCatalog.SpineRelax ? "教练和自主跟练" : "教练和游戏";

        private void ShowSkip()
        {
            Page("跳过当前动作？", Training.HasNextPrescriptionItem
                ? $"跳过本动作剩余的{RemainingModes}，进入下一动作。"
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
            if (game == null) MobileCoachControls.PausedOwner?.SetPaused(false);
            else
            {
                if (game.IsPlaybackPaused) ToggleGamePause();
                game.GetComponent<CoachCalibrationPanel>()?.SetGuidancePaused(false);
            }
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
            if (!OwnsPause) return;
            OwnsPause = false;
            Time.timeScale = previousTimeScale;
            AudioListener.pause = previousAudioPause;
            if (gameControls != null) gameControls.gameObject.SetActive(!leaving && isActiveAndEnabled);
        }

        private void OnEnable()
        {
            if (gameControls != null && !leaving) gameControls.gameObject.SetActive(true);
        }

        private void OnDisable()
        {
            Close();
            if (gameControls != null) gameControls.gameObject.SetActive(false);
        }

        private void OnDestroy()
        {
            if (gameControls != null) RemovePanel(gameControls.gameObject);
        }
    }
}
