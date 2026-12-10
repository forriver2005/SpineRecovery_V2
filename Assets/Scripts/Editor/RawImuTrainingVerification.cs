using System;
using System.Reflection;
using SpineRecovery.App;
using UnityEditor;
using UnityEngine;

// In-memory fixtures only: never read or write patient/session configuration.
public static class RawImuTrainingVerification
{
    public static void Run()
    {
        var host = new GameObject("IMU action boundary fixture");
        host.SetActive(false);
        var instanceField = typeof(SpineFlowTrainingSession).GetField("instance", BindingFlags.Static | BindingFlags.NonPublic);
        var original = instanceField.GetValue(null);
        try
        {
            var runtime = host.AddComponent<SpineFlowTrainingSession>();
            instanceField.SetValue(null, runtime);
            Set(runtime, "prescriptionGameCompleted", true);
            var service = host.AddComponent<TrainingSessionService>();
            Set(service, "<CurrentPlan>k__BackingField", new TrainingPlan {
                sessionId = "imu-fixture", accountId = "fixture", prescriptionOrderId = 1,
                prescriptionContractVersion = 2, feedbackGroupedByPrescriptionItem = true,
                actions = new[] { Step(1), Step(1), Step(2), Step(2) }
            });
            Check(!service.CaptureLiveProgress().itemCompleted, "First side/set must keep the same action recording open");
            Set(service, "actionOffset", 1);
            var end = service.CaptureLiveProgress();
            Check(end.itemCompleted && end.itemIndex == 0, "Final side/set seals the first item");
            Set(service, "actionOffset", 2);
            var next = service.CaptureLiveProgress();
            Check(!next.itemCompleted && next.itemIndex == 1, "Repeated action belongs to a distinct prescription item");
            Set(runtime, "prescriptionGameCompleted", false);
            Set(service, "actionOffset", 3);
            Check(!service.CaptureLiveProgress().itemCompleted, "Unfinished final step cannot be marked complete");
            Set(service, "<CurrentResult>k__BackingField", new TrainingHistoryRecord { endReason = "USER_EXIT" });
            Check(service.CaptureLiveProgress().state == "stopped", "Early exit remains interrupted");
            Debug.Log("RAW_IMU_TRAINING_PASS checks=5");
        }
        finally
        {
            instanceField.SetValue(null, original);
            UnityEngine.Object.DestroyImmediate(host);
        }
    }
    private static TrainingAction Step(long item) => new TrainingAction {
        actionId = "side_bridge_game", actionName = "侧桥", arTaskType = "game_training",
        sceneName = "fixture-not-active", prescriptionItemId = item, sets = 1, reps = 4
    };
    private static void Set(object obj, string name, object value) =>
        obj.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(obj, value);
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
}
