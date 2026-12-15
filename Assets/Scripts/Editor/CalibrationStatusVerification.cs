using System;
using System.Reflection;
using SpineRecovery.App;
using UnityEngine;
using UnityEngine.UI;
using System.Linq;

public static class CalibrationStatusVerification
{
    public static void Run()
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var root = new GameObject("Status fixture", typeof(RectTransform));
        root.SetActive(false);
        try
        {
            var ui = root.AddComponent<AppShellUi>();
            var type = typeof(AppShellUi);
            type.GetMethod("CreateTrainingMenuPanel", flags).Invoke(ui, new object[]{root.transform});
            var labels = (Text[])type.GetField("imuStates", flags).GetValue(ui);
            var names = (Text[])type.GetField("imuNames", flags).GetValue(ui);
            var batteries = (Text[])type.GetField("imuBatteries", flags).GetValue(ui);
            var total = (Text)type.GetField("imuSummary", flags).GetValue(ui);
            var display = (Text)type.GetField("trainingDisplayStatus", flags).GetValue(ui);
            var start = (Button)type.GetField("startTrainingButton", flags).GetValue(ui);
            void Show(bool glasses, params SlimeVrHapticTrackerSnapshot[] devices) =>
                type.GetMethod("RenderDevices", flags).Invoke(ui, new object[]{devices, glasses});
            void Check(bool ok) { if (!ok) throw new Exception("IMU status mismatch: " + total.text); }
            SlimeVrHapticTrackerSnapshot Live(string role) => new SlimeVrHapticTrackerSnapshot {
                bodyPosition="body:"+role, connected=true, batteryPercent=83 };
            Show(false, null);
            var disabledColor = start.image.color;
            Check(!start.interactable && display.text == "不在线");
            Check(labels.Length==5 && labels.All(t=>t.text=="不在线") && names.All(n=>n.color==labels[0].color));
            var gray=labels[0].color;
            Show(true, Live("waist"), Live("waist"), Live("head"), Live("right_hand"), null);
            Check(!start.interactable && total.text=="2 / 5 在线" && labels[4].text=="在线" && labels[1].text=="在线" &&
                labels[0].color==gray && labels[1].color!=gray && batteries[1].text.Contains("83%"));
            var all = new[] {Live("left_hand"), Live("right_hand"), Live("left_lower_leg"), Live("right_lower_leg"), Live("waist")};
            Show(false, all);
            Check(!start.interactable && total.text=="5 / 5 在线" && labels.All(t=>t.text=="在线"));
            Show(true, all);
            Check(start.interactable && display.text=="在线" && start.image.color.b > start.image.color.r + .3f);
            foreach (var device in all)
            {
                device.connected = false;
                Show(true, all);
                Check(!start.interactable && start.image.color == disabledColor && total.text=="4 / 5 在线");
                device.connected = true;
            }
            Show(true, new SlimeVrHapticTrackerSnapshot{bodyPosition="body:waist",connected=false,batteryPercent=99});
            Check(!start.interactable && total.text=="0 / 5 在线" && batteries.All(t=>t.text=="") && labels.All(t=>t.color==gray));
            Debug.Log("[CalibrationStatus] PASS empty, partial, duplicate, all online, disconnected");
        }
        finally { UnityEngine.Object.DestroyImmediate(root); }
    }
}
