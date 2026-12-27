using MetaSpine.UI;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

internal static class CoachMenuView
{
    internal static RectTransform Pause(Transform parent, UnityAction resume, UnityAction recalibrate = null,
        UnityAction skip = null, UnityAction end = null, string hint = "")
    {
        var page = Object.Instantiate(Resources.Load<MetaSpineScreen>("CoachFlow/CoachPause"), parent, false);
        var card = (RectTransform)page.transform;
        var controller = Object.FindObjectOfType<SegmentedCoachController>(true);
        string context = CoachSetProgressUI.ActionTitle(parent.gameObject.scene.name) + " · 教练模式";
        if (controller != null && controller.HasStarted)
        {
            if (controller.TotalSets > 1)
                context += $" · 第 {Mathf.Min(controller.CompletedSets + 1, controller.TotalSets)} / {controller.TotalSets} 组";
            int total = controller.RepetitionsPerSet;
            context += $" · 第 {Mathf.Clamp(controller.CurrentRepeat + 1, 1, total)} / {total} 次";
        }
        page.SetText("Txt_Context", context);
        page.SetText("Txt_Hint", hint);

        // Free practice keeps the original return-to-library action. Only a
        // prescription can offer recalibration, skip and save/discard.
        bool free = end == null;
        if (free) page.SetText("Txt_Recalibrate", "返回动作库");
        float y = -215;
        void Bind(string key, UnityAction action, float x = 0)
        {
            var button = page.GetButton(key);
            button.gameObject.SetActive(action != null);
            if (action == null) return;
            button.name = button.GetComponentInChildren<TMP_Text>().text;
            button.onClick.AddListener(action);
            var rect = (RectTransform)button.transform;
            rect.anchoredPosition = new Vector2(x, y);
            if (x == 0)
            {
                rect.sizeDelta = new Vector2(606, rect.sizeDelta.y);
                y -= key == "Btn_Resume" ? 94 : 90;
            }
        }
        Bind("Btn_Resume", resume);
        Bind("Btn_Recalibrate", free ? CoachModeNavigation.OpenActionLibraryFromCoach : recalibrate);
        Bind("Btn_Skip", skip, -155);
        Bind("Btn_End", end, skip == null ? 0 : 155);

        float unused = (resume == null ? 94 : 0) + (!free && recalibrate == null ? 90 : 0) +
            (free ? 90 : 0) + (string.IsNullOrEmpty(hint) ? 54 : 0);
        if (unused > 0)
        {
            card.sizeDelta -= Vector2.up * unused;
            card.anchoredPosition = Vector2.zero;
        }

        var picker = page.GetButton("Btn_Switch");
        picker.name = "SwitchCoach";
        CoachAvatarPicker.Bind(picker);
        void Refresh()
        {
            page.SetText("Txt_CoachName", CoachAvatarPicker.SelectedName);
            page.SetText("Txt_Switch", "切换教练");
        }
        Refresh();
        picker.onClick.AddListener(Refresh);
        return card;
    }

    internal static void StyleDialog(RectTransform card)
    {
        card.localScale = Vector3.one * .8f;
        var image = card.GetComponent<Image>();
        image.color = Color.white;
        image.sprite = Resources.Load<Sprite>("CoachFlow/Art/Panel");
        image.pixelsPerUnitMultiplier = 1;
        card.sizeDelta += Vector2.one * 128;
    }

    internal static void StyleButton(Button button, bool primary, bool destructive)
    {
        var image = button.image;
        image.sprite = Resources.Load<Sprite>("CoachFlow/Art/" + (primary ? "Pill" : destructive ? "Exit" : "Secondary"));
        image.pixelsPerUnitMultiplier = image.sprite.rect.height / image.rectTransform.sizeDelta.y;
        image.color = primary ? MetaSpineTheme.Primary : Color.white;
        if (destructive) button.GetComponentInChildren<TMP_Text>().color = MetaSpineTheme.Orange;
    }

    internal static void Choices(GameObject menu, bool completed)
    {
        CoachHud.ConfigureCanvas(menu.GetComponent<CanvasScaler>());
        var page = menu.transform.Find("CoachChoices")?.GetComponent<MetaSpineScreen>();
        if (page == null)
        {
            page = Object.Instantiate(Resources.Load<MetaSpineScreen>("CoachFlow/CoachChoices"), menu.transform, false);
            page.name = "CoachChoices";
        }
        page.gameObject.SetActive(true);
        page.SetText("Txt_Action", CoachSetProgressUI.ActionTitle(menu.scene.name));
        page.SetText("Txt_State", completed ? "跟练完成" : "教练模式");
        ((RectTransform)page.transform).sizeDelta = new Vector2(720, completed ? 500 : 620);
        page.Get<RectTransform>("Txt_Action").anchoredPosition = Vector2.up * (completed ? 156 : 204);
        page.Get<RectTransform>("Txt_State").anchoredPosition = Vector2.up * (completed ? 87 : 135);
        page.Get<RectTransform>("Btn_Game").anchoredPosition = Vector2.up * (completed ? -23 : 18);
        page.Get<RectTransform>("Btn_Start").anchoredPosition = Vector2.up * (completed ? -127 : -86);
        foreach (string key in new[] { "Start", "Game", "Home", "ActionLibrary" })
        {
            var source = menu.transform.Find(key)?.GetComponent<Button>();
            var button = page.GetButton("Btn_" + key);
            bool visible = source != null && source.gameObject.activeSelf;
            button.gameObject.SetActive(visible);
            if (!visible) continue;
            button.onClick = source.onClick;
            button.interactable = source.interactable;
            if (completed) page.SetText("Txt_" + key, source.GetComponentInChildren<TMP_Text>(true).text);
            else page.SetText("Txt_" + key, key switch
            {
                "Start" => "开始跟练", "Game" => "进入游戏模式", "Home" => "返回主页", _ => "动作库"
            });
            source.gameObject.SetActive(false);
        }
    }
}
