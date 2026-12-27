using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace MetaSpine.UI
{
    [DefaultExecutionOrder(9000)]
    internal sealed class GameScreens : MonoBehaviour
    {
        GameWorkoutScene game;
        internal bool Ready => hud != null;
        internal int PrescribedTotal => prescribedTotal;
        internal int PrescribedRound => prescribedRound;
        MetaSpineScreen start, hud;
        Button originalStart;
        TMP_Text startLabel, status, preparation;
        string title;
        int prescribedRound, prescribedTotal;
        readonly List<(Button source, Button skin)> controls = new List<(Button, Button)>();

        internal static MetaSpineScreen Create(string name)
        {
            return Instantiate(Resources.Load<MetaSpineScreen>("MetaSpineGame/" + name));
        }

        internal static string Title(GameWorkoutScene owner)
        {
            string scene = owner.gameObject.scene.name;
            int index = System.Array.IndexOf(GameTestMenu.Scenes, scene);
            if (index >= 0) return GameTestMenu.Titles[index];
            return scene.EndsWith("Hold30") ? "右侧桥 · 保持" : "右侧桥 · 动态";
        }

        void Start()
        {
            game = GetComponent<GameWorkoutScene>();
            var training = SpineRecovery.App.AppBootstrap.Instance?.Training;
            if (training?.IsV2Prescription == true)
            {
                // Bilateral prescriptions expand each side into single-set scenes.
                var progress = training.CaptureLiveProgress();
                if (progress.oneSetPerStep && progress.sceneName == gameObject.scene.name)
                {
                    prescribedRound = progress.setIndex + 1;
                    prescribedTotal = progress.setCount;
                }
            }
            title = Title(game);
            var selection = FindObjectOfType<TaikoNight.TaikoNightSelection>(true);
            originalStart = selection != null ? selection.StartControl :
                game.bridgeWave != null ? game.bridgeWave.startButton : game.menu.TrainingStartButton;
            start = Create("MS_Game_Start");
            start.GetComponent<Canvas>().sortingOrder = selection != null ? 2202 : 1001;
            start.Get<Image>("Background").raycastTarget = true;
            var parts = title.Split('·');
            string action = parts[0].Trim();
            start.SetText("Txt_ActionName", action);
            string english = action switch {
                "鸟狗只动手" or "鸟狗只动腿" => "BIRD DOG",
                "死虫只动腿" => "DEAD BUG",
                "鸟狗式" => "BIRD DOG", "死虫式" => "DEAD BUG", "臀桥" => "HIP THRUST",
                "卷腹" => "CRUNCH", "卧位猫式" => "LYING CAT", _ => "SIDE BRIDGE"
            };
            start.SetText("Txt_Subtitle", english + " · " + parts[1].Trim());
            var parent = originalStart.transform.parent;
            Conceal(parent);
            Conceal(parent.parent.Find("HipThrustTitlePanel"));
            startLabel = originalStart.GetComponentInChildren<TMP_Text>(true);
            var setup = originalStart.transform.Find("5IMU game setup");
            preparation = setup?.Find("5IMU status")?.GetComponent<TMP_Text>();
            status = start.GetText("Txt_Status");
            status.enableAutoSizing = true;
            status.fontSizeMin = 14;
            status.fontSizeMax = 21;
            Bind(originalStart, start.GetButton("Btn_Start"));
            // End an active training session through the pause menu's confirmation.
            parent.Find("Return")?.gameObject.SetActive(false);
            start.SetActive("Btn_Home", false);
            var message = start.Find("Message");
            var guide = message.gameObject.AddComponent<Button>();
            guide.targetGraphic = message.Find("Fill").GetComponent<Image>();
            guide.targetGraphic.raycastTarget = true;
            Bind(parent.Find("guide").GetComponent<Button>(), guide);
            start.SetActive("Btn_Tutorial",game.HasLesson);
            start.OnClick("Btn_Tutorial",game.OpenLesson);
            BindAuxiliary(setup?.Find("5IMU preparation button"), "开始准备", 0, -381);
            if (game.bridgeWave != null)
                BindAuxiliary(game.bridgeWave.calibrationButton.transform, "躺姿校准", 380, -381);
            if (selection != null)
                foreach (Button button in parent.GetComponentsInChildren<Button>(true))
                    if (button.name.StartsWith("动作串")) BindAuxiliary(button.transform, "动作串", -800, 360);
            BuildHud();
        }

        void BindAuxiliary(Transform source, string caption, float x, float y)
        {
            if (source == null) return;
            var control = Instantiate(hudTemplate.GetButton("Btn_Home"), start.transform);
            control.name = source.name + " Face";
            var rect = (RectTransform)control.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one * .5f;
            rect.anchoredPosition = new Vector2(x,y);
            rect.sizeDelta = new Vector2(230,64);
            control.GetComponentInChildren<TMP_Text>().text = caption;
            control.transform.Find("Content/Icon").gameObject.SetActive(caption == "返回");
            Bind(source.GetComponent<Button>(), control);
        }

        MetaSpineScreen hudTemplate => Resources.Load<MetaSpineScreen>("MetaSpineGame/MS_Game_Ring");

        void Bind(Button source, Button face)
        {
            controls.Add((source, face));
            face.onClick.AddListener(() => {
                if (source != null && source.isActiveAndEnabled && source.IsInteractable())
                    source.onClick.Invoke();
            });
        }

        string Sets(bool completed = false)
        {
            var sets = game.PrescriptionSets;
            if (prescribedTotal > 0)
            {
                start.SetText("Txt_Goal", $"{prescribedTotal} 组");
                return $"第 {prescribedRound} / {prescribedTotal} 组";
            }
            int index = sets?.CurrentSet ?? 1;
            int total = sets?.Sets ?? Mathf.Max(1,game.taiko?.PrescriptionDose?.Sets ?? 1);
            var session = GameWorkoutSession.Instance;
            if (sets == null && session.IsRunning && session.Plan?.actions is GameWorkoutAction[] actions &&
                session.ActionIndex >= 0 && session.ActionIndex < actions.Length)
            {
                total = actions[session.ActionIndex].sets;
                index = Mathf.Min(total,session.CompletedSets+1);
            }
            if (completed) index = Mathf.Max(1, sets?.CompletedSets ?? session.CompletedSets);
            start.SetText("Txt_Goal", $"{total} 组");
            return $"第 {index} / {total} 组";
        }

        void LateUpdate()
        {
            bool menu = game.IsMenuVisible && originalStart.gameObject.activeInHierarchy;
            start.gameObject.SetActive(menu);
            if (menu)
            {
                start.SetText("Txt_Sets", Sets());
                var timer = game.PreparationAutoStart;
                bool counting = timer != null && timer.IsCounting;
                start.SetText("Txt_Seconds", Mathf.CeilToInt(timer != null ? timer.SecondsRemaining : GamePreparationAutoStart.DelaySeconds).ToString());
                start.SetText("Txt_SecondsCaption", counting ? "秒后开始" : "准备后倒计时");
                status.text = counting || originalStart.IsInteractable() ? "准备好了吗？先做个深呼吸，我们慢慢开始。" :
                    preparation != null && !string.IsNullOrEmpty(preparation.text) ? preparation.text : startLabel.text;
            }
            hud.gameObject.SetActive(!menu && game.IsPlaying);
            if (hud.gameObject.activeSelf)
            {
                hud.SetText("Txt_SetInfo", Sets());
                UpdateHud();
            }
            foreach (var pair in controls)
            {
                bool visible = pair.source != null && pair.source.isActiveAndEnabled;
                pair.skin.gameObject.SetActive(visible);
                pair.skin.interactable = visible && pair.source.IsInteractable();
            }
        }

        internal static void Conceal(Transform node)
        {
            if (node == null) return;
            foreach (var graphic in node.GetComponentsInChildren<Graphic>(true))
                graphic.enabled = false;
        }

        HipThrustRingBridgeView bridge;
        RingSkinCCoachView ring;
        TaikoNight.TaikoNightCoachCard drum;
        bool threePhases;

        void BuildHud()
        {
            ring = FindObjectOfType<RingSkinCCoachView>(true);
            bridge = FindObjectOfType<HipThrustRingBridgeView>(true);
            drum = FindObjectOfType<TaikoNight.TaikoNightCoachCard>(true);
            threePhases = ring == null;
            hud = Create(threePhases ? "MS_Game_Hold" : "MS_Game_Ring");
            hud.SetText("Txt_ActionName", title);
            hud.SetActive("StatsCard", false);
            hud.SetActive("Btn_Home", false);
            hud.SetActive("Btn_Pause", false);
            SizePauseButton(hud.GetButton("Btn_Pause"));
            FitText("Txt_Remaining", 15);
            FitText("Txt_ActionName", 18);
            FitText("Txt_Hint", 14);
            FitText("Txt_SetInfo", 14);
            foreach (string key in new[] { "Txt_CurrentStreak", "Txt_DemoCount", "Txt_ValidTime", "Txt_StreakCount" })
                FitText(key, 14);
            var chip = hud.Find("Chip_Phase").GetComponentInChildren<TMP_Text>();
            chip.enableAutoSizing = true;
            chip.fontSizeMin = 13;
            chip.fontSizeMax = 28;
            chip.enableWordWrapping = false;
            var phaseChip = hud.Get<RectTransform>("Chip_Phase");
            phaseChip.anchoredPosition -= new Vector2(50, 0);
            phaseChip.sizeDelta += new Vector2(42, 0);
            chip.rectTransform.sizeDelta += new Vector2(32, 0);
            chip.rectTransform.anchoredPosition += Vector2.right * 5;
            var raw = hud.Get<RawImage>("Raw_CoachRender");
            var aspect = raw.gameObject.AddComponent<AspectRatioFitter>();
            aspect.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            if (ring != null) ring.AttachHud(this);
            if (bridge != null) bridge.AttachHud(this);
            if (drum != null) drum.AttachHud(this);
            if (game.bridgeWave != null)
            {
                Conceal(game.bridgeWave.coachPreview.trainingPanel.transform);
                Preview(game.bridgeWave.coachPreview.gameImage.texture);
            }
            BindNavigation();
            var test = game.GetComponent<GameTestMenu>();
            if (test != null && test.Panel != null)
            {
                var pane = test.Panel.transform.Find("Card").GetComponent<Image>();
                pane.sprite = Resources.Load<MetaSpineScreen>("MetaSpineGame/MS_PauseMenu")
                    .Find("Card").Find("Fill").GetComponent<Image>().sprite;
                pane.type = Image.Type.Sliced;
                pane.color = MetaSpineTheme.GlassStrong;
                test.Panel.GetComponent<Image>().color = MetaSpineTheme.Dim;
                foreach (var button in test.Panel.transform.parent.GetComponentsInChildren<Button>(true))
                    StyleButton(button);
            }
        }

        internal static void StyleButton(Button button)
        {
            var template = Resources.Load<MetaSpineScreen>("MetaSpineGame/MS_Game_Ring");
            var fill = template.GetButton("Btn_Home").image;
            button.image.sprite = fill.sprite;
            button.image.type = Image.Type.Sliced;
            button.image.color = button.name == "继续训练" ? MetaSpineTheme.Primary : new Color32(84, 73, 161, 232);
            var label = button.GetComponentInChildren<TMP_Text>(true);
            if (label != null) label.color = MetaSpineTheme.Text;
        }

        void BindNavigation()
        {
            foreach (var button in FindObjectsOfType<Button>(true))
            {
                if (button.gameObject.scene != gameObject.scene) continue;
                string owner = button.transform.parent?.name;
                if (owner != "RingBridge Display" &&
                    owner != "Taiko Night Bridge HUD" && owner != "游戏暂停入口" &&
                    !(owner == "HUD" && game.bridgeWave != null) &&
                    !(game.taikoNightAction != null && button.name is "暂停" or "返回菜单")) continue;
                bool back = button.name is "返回菜单" or "Return setup" or "Return to Menu";
                if (!back && button.name != "Pause" && button.name != "暂停") continue;
                var face = hud.GetButton(back ? "Btn_Home" : "Btn_Pause");
                if (back) face.GetComponentInChildren<TMP_Text>().text = game.bridgeWave != null ? "返回设置" : "返回菜单";
                if (!back && game.PauseMenu != null) continue;
                Bind(button, face);
                Conceal(button.transform);
            }
        }

        static void SizePauseButton(Button button)
        {
            // Uniformly scale the prefab's icon, border and hit area together.
            var rect = (RectTransform)button.transform;
            rect.localScale = Vector3.one * (96f / rect.sizeDelta.x);
        }

        internal static Button PauseButton(Transform parent, UnityEngine.Events.UnityAction click)
        {
            var template = Resources.Load<MetaSpineScreen>("MetaSpineGame/MS_Game_Ring");
            var button = Instantiate(template.GetButton("Btn_Pause"), parent);
            button.name = "暂停";
            SizePauseButton(button);
            button.onClick.AddListener(click);
            return button;
        }

        void FitText(string node, float min)
        {
            TMP_Text label = hud.GetText(node);
            if (label == null) return;
            label.fontSizeMax = label.fontSize;
            label.fontSizeMin = min;
            label.enableAutoSizing = true;
            label.enableWordWrapping = false;
        }

        internal void Preview(Texture texture)
        {
            if (texture == null) return;
            hud.SetRenderTexture("Raw_CoachRender", texture);
            hud.Get<AspectRatioFitter>("Raw_CoachRender").aspectRatio = (float)texture.width / texture.height;
        }

        internal void Phase(int stage, float progress, string[] labels, string caption, string timing, string hint = "")
            => DrawPhase(hud, threePhases, stage, progress, labels, caption, timing, hint);

        internal MetaSpineScreen CreateDrumLessonHud(Transform parent)
        {
            var copy = Instantiate(hud, parent, false);
            var rect = (RectTransform)copy.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            rect.localScale = Vector3.one;
            copy.SetActive("Btn_Pause", false);
            copy.SetActive("Btn_Home", false);
            copy.gameObject.SetActive(true);
            return copy;
        }

        internal static void DrawPhase(MetaSpineScreen hud, bool threePhases, int stage, float progress,
            string[] labels, string caption, string timing, string hint)
        {
            int last = labels.Length - 1;
            var color = stage < 0 ? TrainingPhase.Prepare : stage == 0 ? TrainingPhase.Extend :
                stage == last ? TrainingPhase.Return : TrainingPhase.Hold;
            hud.SetPhase(threePhases ? "Tab_Lift" : "Tab_Extend", TrainingPhase.Extend, stage == 0, labels[0]);
            hud.SetPhase(threePhases ? "Tab_Lower" : "Tab_Return", TrainingPhase.Return, stage == last, labels[last]);
            if (threePhases) hud.SetPhase("Tab_Hold", TrainingPhase.Hold, stage == 1, labels[1]);
            hud.SetPhase("Chip_Phase", color, true, caption);
            hud.SetPhase("Bar_Phase", color);
            hud.SetProgress("Bar_Phase", progress);
            hud.SetText("Txt_Remaining", timing);
            hud.SetText("Txt_Hint", hint);
        }

        internal void Metrics(string target, string valid, string continuous, string qualified, string demo)
        {
            hud.SetActive("StatsCard", true);
            hud.SetText("Txt_SetInfo", target);
            hud.SetText("Txt_ValidTime", valid);
            hud.SetText("Txt_CurrentStreak", continuous);
            hud.SetText("Txt_StreakCount", qualified);
            hud.SetText("Txt_DemoCount", demo);
        }

        void UpdateHud()
        {
            if (game.bridgeWave != null) game.bridgeWave.coachPreview.DrawHud(this);
            else if (drum != null) drum.DrawHud(this);
            else if (bridge != null) bridge.DrawHud(this);
            else if (ring != null) ring.DrawHud(this);
        }

        void OnDestroy()
        {
            if (start != null) Destroy(start.gameObject);
            if (hud != null) Destroy(hud.gameObject);
        }
    }
}
