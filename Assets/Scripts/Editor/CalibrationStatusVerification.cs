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
            type.GetMethod("CreateTrackingCalibrationPanel", flags).Invoke(ui, new object[]{root.transform});
            var labels = (Text[])type.GetField("imuStates", flags).GetValue(ui);
            var names = (Text[])type.GetField("imuNames", flags).GetValue(ui);
            var batteries = (Text[])type.GetField("imuBatteries", flags).GetValue(ui);
            var total = (Text)type.GetField("imuSummary", flags).GetValue(ui);
            void Show(params SlimeVrHapticTrackerSnapshot[] devices) =>
                type.GetMethod("RenderCalibrationImus", flags).Invoke(ui, new object[]{devices});
            void Check(bool ok) { if (!ok) throw new Exception("IMU status mismatch: " + total.text); }
            SlimeVrHapticTrackerSnapshot Live(string role) => new SlimeVrHapticTrackerSnapshot {
                bodyPosition="body:"+role, connected=true, batteryPercent=83 };
            Show(null);
            Check(labels.Length==5 && labels.All(t=>t.text=="不在线") && names.All(n=>n.color==labels[0].color));
            var gray=labels[0].color;
            Show(Live("waist"), Live("waist"), Live("head"), Live("right_hand"), null);
            Check(total.text=="2 / 5 在线" && labels[4].text=="在线" && labels[1].text=="在线" &&
                labels[0].color==gray && labels[1].color!=gray && batteries[1].text.Contains("83%"));
            Show(Live("left_hand"),Live("right_hand"),Live("left_lower_leg"),Live("right_lower_leg"),Live("waist"));
            Check(total.text=="5 / 5 在线" && labels.All(t=>t.text=="在线"));
            Show(new SlimeVrHapticTrackerSnapshot{bodyPosition="body:waist",connected=false,batteryPercent=99});
            Check(total.text=="0 / 5 在线" && batteries.All(t=>t.text=="") && labels.All(t=>t.color==gray));
            Debug.Log("[CalibrationStatus] PASS empty, partial, duplicate, all online, disconnected");
        }
        finally { UnityEngine.Object.DestroyImmediate(root); }
    }
}
