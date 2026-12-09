using System;
using System.Reflection;
using SpineRecovery.App;
using UnityEngine;

public static class LiveTrainingProgressVerification
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static int checks;
    public static void Run()
    {
        TrackerRematchingVerification.Run();
        var host = new GameObject("Live progress fixture"); host.SetActive(false);
        try
        {
            var service = host.AddComponent<TrainingSessionService>();
            var plan = new TrainingPlan { sessionId = "live-fixture", accountId = "fixture", prescriptionOrderId = 1,
                prescriptionContractVersion = 2, feedbackGroupedByPrescriptionItem = true,
                actions = new[] { Step("side_bridge", true, 1), Step("side_bridge", false, 1),
                    Step("side_bridge_right", true, 1), Step("side_bridge_right", false, 1),
                    Step("side_bridge", true, 2), Step("side_bridge", false, 2),
                    Step("side_bridge_right", true, 2), Step("side_bridge_right", false, 2) } };
            Set(service, "<CurrentPlan>k__BackingField", plan);
            Set(service, "actionOffset", 3);
            var snapshot = service.CaptureLiveProgress();
            Check(snapshot.itemCount == 2 && snapshot.itemIndex == 0, "Bilateral stages count as one item");
            Check(snapshot.side == "right" && snapshot.mode == "game", "Right game identity");
            Check(snapshot.stepIndex == 3 && snapshot.stepCount == 8, "Stage sequence");
            Check(snapshot.state == "preparing" && snapshot.completedReps == 0, "Scene transition cannot borrow previous counters");
            Set(service, "actionOffset", 7);
            snapshot = service.CaptureLiveProgress();
            Check(snapshot.itemIndex == 1 && snapshot.prescriptionItemId == 2, "Repeated actions retain independent item identity");
            Set(service, "openingSurvey", true);
            Check(service.CaptureLiveProgress().state == "feedback", "Per-action questionnaire stage");
            Set(service, "liveBackground", true);
            Check(service.CaptureLiveProgress().state == "paused", "Background state");
            Set(service, "<CurrentResult>k__BackingField", new TrainingHistoryRecord { endReason = "USER_EXIT" });
            Check(service.CaptureLiveProgress().state == "stopped", "Interrupted sessions cannot show active");
            Debug.Log("LIVE_TRAINING_PROGRESS_PASS checks=" + checks);
        }
        finally { UnityEngine.Object.DestroyImmediate(host); }
    }
    static TrainingAction Step(string key, bool coach, long item) => new TrainingAction {
        actionId = key + (coach ? "_coach" : "_game"), actionName = "侧桥",
        arTaskType = coach ? "coach_training" : "game_training", sceneName = "fixture-not-active",
        prescriptionItemId = item, sets = 1, reps = coach ? 2 : 4
    };
    static void Set(object obj, string field, object value) => obj.GetType().GetField(field, Private).SetValue(obj, value);
    static void Check(bool value, string message) { if (!value) throw new Exception(message); checks++; }
}
