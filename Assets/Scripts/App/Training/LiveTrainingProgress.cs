using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SpineRecovery.App
{
    [Serializable]
    public sealed class LiveTrainingProgress
    {
        public string sessionId, actionId, actionName, sceneName, mode, side, state;
        public long sequence, prescriptionItemId;
        public int imuOnline = -1;
        public int itemIndex, itemCount, stepIndex, stepCount, setIndex, setCount;
        public int completedReps, targetReps, holdRemaining, elapsedSeconds;
        public bool itemCompleted, oneSetPerStep;
    }

    public sealed partial class TrainingSessionService
    {
        private bool liveSession, liveBackground;
        private float nextLiveSample, liveStartedAt;
        private long liveSequence;
        private LiveTrainingProgress lastLiveProgress;
        private float terminalRetryUntil;
        private string terminalAccount;

        private void BeginLiveProgress()
        {
            liveSession = true;
            liveStartedAt = Time.realtimeSinceStartup;
            liveSequence = 0;
            nextLiveSample = 0;
            terminalRetryUntil = 0;
            lastLiveProgress = null;
            PublishCurrentLiveProgress();
        }

        private void PublishCurrentLiveProgress()
        {
            if (!liveSession || CurrentPlan == null) return;
            lastLiveProgress = CaptureLiveProgress();
            PublishLiveProgress(CurrentPlan.accountId, lastLiveProgress);
        }

        private void LateUpdate()
        {
            if (Time.realtimeSinceStartup < nextLiveSample) return;
            nextLiveSample = Time.realtimeSinceStartup + 1f;
            if (liveSession && CurrentPlan != null)
            {
                lastLiveProgress = CaptureLiveProgress();
                PublishLiveProgress(CurrentPlan.accountId, lastLiveProgress);
            }
            else if (lastLiveProgress != null && Time.realtimeSinceStartup < terminalRetryUntil)
                PublishLiveProgress(terminalAccount, lastLiveProgress);
        }

        internal void PublishLivePose(int calibration, float[] values)
        {
            var value = lastLiveProgress;
            if (!liveSession || liveBackground || value == null || CurrentPlan == null ||
                value.sessionId != CurrentPlan.sessionId || value.sceneName != SceneManager.GetActiveScene().name ||
                value.state == "paused" || value.state == "feedback") return;
            NativeMobileService.Call("publishLivePose", value.sessionId, value.itemIndex, value.stepIndex,
                calibration, values);
        }

        private void OnApplicationPause(bool paused)
        {
            liveBackground = paused;
            nextLiveSample = 0;
            if (liveSession && CurrentPlan != null)
                PublishLiveProgress(CurrentPlan.accountId, CaptureLiveProgress());
        }

        private void OnApplicationQuit() { if (liveSession) EndLiveProgress(); }

        private void EndLiveProgress()
        {
            if (!liveSession || CurrentPlan == null) return;
            lastLiveProgress = CaptureLiveProgress();
            lastLiveProgress.state = CurrentResult?.FinishedTraining == true ? "completed" : "stopped";
            terminalAccount = CurrentPlan.accountId;
            terminalRetryUntil = Time.realtimeSinceStartup + 30f;
            liveSession = false;
            PublishLiveProgress(terminalAccount, lastLiveProgress);
        }

        private void PublishLiveProgress(string account, LiveTrainingProgress value)
        {
            value.sequence = ++liveSequence;
            if (liveSession && EmbeddedSlimeVrBridge.TryReadState(out var sensors, imuOnly: true))
            {
                value.imuOnline = 0;
                for (int i = 0; i < EmbeddedSlimeVrBridge.ImuRoles.Length; i++)
                    if (EmbeddedSlimeVrBridge.ConnectedImu(sensors?.trackers, i) != null) value.imuOnline++;
            }
            NativeMobileService.Call("publishTrainingProgress", account, JsonUtility.ToJson(value));
        }

        public LiveTrainingProgress CaptureLiveProgress()
        {
            var steps = CurrentPlan.actions;
            var step = steps[Mathf.Clamp(actionOffset, 0, steps.Length - 1)];
            var actionKey = TrainingActionCatalog.Find(step.actionId)?.Key ?? step.actionId;
            var value = new LiveTrainingProgress {
                sessionId = CurrentPlan.sessionId, prescriptionItemId = step.prescriptionItemId,
                actionId = step.actionId, actionName = string.IsNullOrEmpty(step.actionName) ? GameWorkoutPlan.ActionName(step.actionId) : step.actionName,
                sceneName = step.sceneName, mode = step.arTaskType == "coach_training" ? "coach" : "game",
                side = actionKey.Contains("right") ? "right" : actionKey.Contains("side_bridge") ? "left" : "none",
                itemIndex = IsV2Prescription ? CurrentItemIndex : 0, itemCount = FeedbackActionCount,
                stepIndex = actionOffset, stepCount = steps.Length, setCount = Mathf.Max(1, step.sets),
                targetReps = Mathf.Max(1, step.reps), state = "preparing",
                elapsedSeconds = Mathf.FloorToInt(Time.realtimeSinceStartup - liveStartedAt)
            };
            var scene = SceneManager.GetActiveScene();
            // During transitions, never attach the previous action's counters to the next item.
            if (scene.name == step.sceneName) LiveTrainingSceneProgress.Read(value);
            if (SpineFlowTrainingSession.CurrentPrescriptionGameCompleted && value.mode == "game")
            {
                value.setIndex = value.setCount - 1;
                value.completedReps = value.targetReps; value.state = "resting";
                value.itemCompleted = !HasNextStepInItem;
            }
            if (value.mode == "game" && value.state == "preparing")
            {
                // Some players retain the last result until their next countdown ends.
                value.completedReps = 0;
                value.holdRemaining = 0;
            }
            if (IsV2Prescription && value.mode == "game" && value.side != "none" && step.sets == 1)
                ApplyBilateralRound(value, steps, actionKey);
            if (value.mode == "coach" && SpineFlowTrainingSession.CurrentPrescriptionCoachReady)
                value.state = "resting";
            if (value.mode == "game" && Time.timeScale <= 0 && AudioListener.pause) value.state = "paused";
            if (openingSurvey) value.state = "feedback";
            if (!string.IsNullOrEmpty(CurrentResult?.endReason) && !CurrentResult.ReachedEnd) value.state = "stopped";
            if (liveBackground && value.state != "stopped") value.state = "paused";
            value.completedReps = Mathf.Clamp(value.completedReps, 0, value.targetReps);
            value.setIndex = Mathf.Clamp(value.setIndex, 0, value.setCount - 1);
            return value;
        }

        private static void ApplyBilateralRound(LiveTrainingProgress value, TrainingAction[] steps, string actionKey)
        {
            // Count only this side within this item, even when the prescription repeats it.
            int round = 0, rounds = 0;
            for (int i = 0; i < steps.Length; i++)
            {
                var candidate = steps[i];
                if (candidate.prescriptionItemId != value.prescriptionItemId ||
                    candidate.arTaskType != "game_training" || TrainingActionCatalog.Find(candidate.actionId)?.Key != actionKey) continue;
                if (i < value.stepIndex) round++;
                rounds++;
            }
            if (rounds <= 1) return;
            value.setIndex = round;
            value.setCount = rounds;
            value.oneSetPerStep = true;
        }
    }

    internal static class LiveTrainingSceneProgress
    {
        public static void Read(LiveTrainingProgress value)
        {
            if (value.mode == "coach")
            {
                var controller = UnityEngine.Object.FindObjectOfType<SegmentedCoachController>();
                if (controller == null) return;
                value.setIndex = controller.CurrentSetIndex;
                value.completedReps = controller.CompletedRepetitions % value.targetReps;
                value.holdRemaining = controller.IsHoldingAtSegment ? Mathf.CeilToInt(controller.CurrentHoldRemaining) : 0;
                value.state = controller.IsComplete ? "resting" : controller.IsPaused ? "paused" : controller.HasStarted ? "training" : "preparing";
                if (controller.IsComplete) value.completedReps = value.targetReps;
                if (controller.Lesson?.IsCat == false)
                {
                    int cycles = UnityEngine.Object.FindObjectOfType<PoseScorer>()?.CompletedLessonCycles ?? 0;
                    value.completedReps = cycles - value.setIndex * value.targetReps;
                }
                return;
            }
            if (value.sceneName == "AppShell" && AppBootstrap.Instance?.Training.IsRelaxFollow == true)
            {
                UnityEngine.Object.FindObjectOfType<RelaxPosePreview>()?.ReadProgress(value);
                return;
            }
            var prescribed = UnityEngine.Object.FindObjectOfType<PrescriptionGameSets>();
            if (prescribed != null)
            {
                // The player can stop before the set is committed in LateUpdate.
                if (prescribed.IsSettling || prescribed.RestRemaining > 0)
                {
                    value.setIndex = prescribed.IsSettling ? prescribed.CompletedSets : prescribed.CompletedSets - 1;
                    value.completedReps = value.targetReps;
                    value.state = Time.timeScale <= 0 || AudioListener.pause ? "paused" : "resting";
                    return;
                }
                value.setIndex = prescribed.CurrentSet - 1;
            }
            var workout = UnityEngine.Object.FindObjectOfType<GameWorkoutSession>();
            if (workout != null && workout.IsRunning) {
                value.setIndex = workout.CompletedSets;
                if (workout.RestSecondsRemaining > 0) { value.state = "resting"; return; }
            }
            var wave = UnityEngine.Object.FindObjectOfType<BridgeWave.BridgeWaveFollowController>();
            if (wave != null) {
                value.completedReps = wave.Session == null ? 0 : wave.CompletedRepetitions;
                value.state = wave.State == BridgeWave.BridgeWaveFollowController.RunState.Paused ? "paused" :
                    wave.State == BridgeWave.BridgeWaveFollowController.RunState.Playing ? "training" :
                    wave.State == BridgeWave.BridgeWaveFollowController.RunState.Finished ? "resting" : "preparing";
                return;
            }
            var night = UnityEngine.Object.FindObjectOfType<TaikoNight.TaikoNightActionRuntime>();
            if (night != null) {
                value.completedReps = night.CompletedRepetitions;
                value.state = TaikoNight.TaikoNightPracticeClock.IsPaused ? "paused" : night.IsRunning ? "training" : night.IsResultVisible ? "resting" : "preparing";
                return;
            }
            var transport = UnityEngine.Object.FindObjectOfType<HipThrustTaikoController>();
            if (transport != null) {
                value.completedReps = transport.LiveCompletedRepetitions;
                value.holdRemaining = transport.LiveHoldRemaining;
                value.state = transport.IsPaused ? "paused" : transport.IsRunning ? "training" : "preparing";
                return;
            }
            var game = prescribed != null ? prescribed.Game : UnityEngine.Object.FindObjectOfType<GameWorkoutScene>();
            if (game != null && game.rhythm != null && game.coach != null)
            {
                var action = game.coach;
                value.completedReps = action.CompletedActionRepetitions;
                value.state = action.IsActionPaused ? "paused" : action.IsPlayingAction ? "training" : "preparing";
                return;
            }
            var coach = UnityEngine.Object.FindObjectOfType<SegmentedCoachController>();
            if (coach != null) {
                value.completedReps = coach.IsComplete ? value.targetReps : coach.CompletedRepetitions;
                value.state = coach.IsPaused ? "paused" : coach.IsComplete ? "resting" : coach.HasStarted ? "training" : "preparing";
            }
        }
    }
}
