using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using static SpineRecovery.App.TrainingHistoryRecord;

namespace SpineRecovery.App
{
    public sealed partial class TrainingSessionService : MonoBehaviour
    {
        [Serializable]
        private sealed class SavedSession
        {
            public TrainingPlan plan;
            public TrainingHistoryRecord result;
            public int actionOffset;
        }

        private bool WasItemSkipped(int index)
        {
            if (!IsV2Prescription || string.IsNullOrEmpty(CurrentResult?.resultJson)) return false;
            var result = JsonUtility.FromJson<ResultState>(CurrentResult.resultJson);
            return Array.Exists(result.actionResults ?? Array.Empty<StepState>(), step =>
                step.prescriptionItemId == PrescriptionItems[index].prescriptionItemId &&
                step.trainingMode == "game" && step.prescriptionModeSkipped);
        }

        private int actionOffset;
        private bool openingSurvey;
        // Pending questionnaires from the former left/right pair format keep
        // their original indices. New prescriptions always use grouped stages.
        private bool LegacyBilateralPairs => !CurrentPlan.feedbackGroupedByPrescriptionItem && CurrentPlan.actions.GroupBy(a => a.prescriptionItemId).Any(g =>
            g.Count() > 2 && g.ElementAt(1).arTaskType == "game_training" && g.Skip(2).Any(a => a.arTaskType == "coach_training"));
        private TrainingAction[] PrescriptionItems => LegacyBilateralPairs
            ? CurrentPlan.actions.Where((a, index) => index % 2 == 0).ToArray()
            : CurrentPlan.actions.GroupBy(a => a.prescriptionItemId).Select(g => g.First()).ToArray();
        private TrainingAction CurrentStep => CurrentPlan.actions[actionOffset];
        private int CurrentItemIndex => LegacyBilateralPairs ? actionOffset / 2 :
            Array.FindIndex(PrescriptionItems, a => a.prescriptionItemId == CurrentStep.prescriptionItemId);
        public int FeedbackActionCount => IsV2Prescription ? PrescriptionItems.Length : 1;
        public bool IsSkipFeedback => CurrentResult?.skipFeedbackPending == true;
        public bool HasMoreActionFeedback => Enumerable.Range(0, FeedbackActionCount).Any(index =>
            index != FeedbackActionIndex && WasItemCompleted(index) &&
            !Array.Exists(CurrentResult?.actionFeedbacks ?? Array.Empty<ActionTrainingFeedback>(), row => row.actionIndex == index));
        private bool WasItemCompleted(int index)
        {
            if (!IsV2Prescription) return CurrentResult?.completed == true;
            if (WasItemSkipped(index) || string.IsNullOrEmpty(CurrentResult?.resultJson)) return false;
            long item = PrescriptionItems[index].prescriptionItemId;
            var rows = JsonUtility.FromJson<ResultState>(CurrentResult.resultJson)?.actionResults ?? Array.Empty<StepState>();
            int required = CurrentPlan.actions.Count(a => a.prescriptionItemId == item && a.arTaskType == "game_training");
            return required > 0 && rows.Count(a => a.prescriptionItemId == item && a.trainingMode == "game" &&
                a.prescriptionModeCompleted && !a.prescriptionModeSkipped) >= required;
        }
        public int FeedbackActionIndex
        {
            get
            {
                if (CurrentResult == null) return -1;
                if (IsSkipFeedback) return CurrentResult.feedbackActionIndex;
                for (int index = 0; index < FeedbackActionCount; index++)
                    if (WasItemCompleted(index) && !Array.Exists(CurrentResult.actionFeedbacks ?? Array.Empty<ActionTrainingFeedback>(), row => row.actionIndex == index)) return index;
                return -1;
            }
        }
        private TrainingAction FeedbackAction => CurrentPlan?.actions != null && CurrentPlan.actions.Length > 0 ?
            (IsV2Prescription ? PrescriptionItems[Mathf.Clamp(FeedbackActionIndex, 0, FeedbackActionCount - 1)] : CurrentPlan.actions[0]) : null;
        public string FeedbackActionName => !string.IsNullOrEmpty(FeedbackAction?.actionName) ? FeedbackAction.actionName :
            GameWorkoutPlan.ActionName(FeedbackAction?.actionId ?? CurrentPlan?.actionId);
        public bool CanContinueAfterFeedback => IsSkipFeedback && IsV2Prescription && HasNextPrescriptionItem &&
            string.IsNullOrEmpty(CurrentResult?.endReason);
        public bool IsV2Prescription => IsPrescribedTraining && CurrentPlan.prescriptionContractVersion == 2;
        public bool CanCalibrateBeforeNextAction => IsV2Prescription && HasNextPrescriptionItem && !HasNextStepInItem &&
            SpineFlowTrainingSession.CurrentPrescriptionGameCompleted && string.IsNullOrEmpty(CurrentResult?.endReason);
        public int CurrentPrescriptionRestSeconds => IsV2Prescription ? CurrentStep.restSeconds : 30;
        // Each side's game sets are separate steps. Switching to the other coach ends the set block.
        public bool RestAfterCurrentPrescriptionStep => HasNextStepInItem &&
            CurrentStep.arTaskType == "game_training" && !NextStepIsCoach;
        public string CurrentPrescriptionDifficulty => IsV2Prescription ? CurrentStep.level : null;
        internal string CurrentMovementVariant => IsV2Prescription ? CurrentStep.movementVariant : null;
        public int CurrentPrescriptionItemNumber => IsV2Prescription ? CurrentItemIndex + 1 : 0;
        public bool HasNextPrescriptionItem => IsV2Prescription && CurrentItemIndex + 1 < FeedbackActionCount;
        public bool HasNextStepInItem => IsV2Prescription && actionOffset + 1 < CurrentPlan.actions.Length &&
            CurrentPlan.actions[actionOffset + 1].prescriptionItemId == CurrentStep.prescriptionItemId;
        private bool NextStepIsCoach => HasNextStepInItem && CurrentPlan.actions[actionOffset + 1].arTaskType == "coach_training";
        public string GameContinueLabel => NextStepIsCoach ? "继续下一侧教练" : HasNextStepInItem ? "继续下一组" :
            HasNextPrescriptionItem ? "继续下一动作" : "填写训练问卷";
        public string CurrentPrescriptionGameScene => !IsV2Prescription ? null : CurrentStep.arTaskType == "game_training"
            ? CurrentStep.sceneName : CurrentPlan.actions.Skip(actionOffset + 1).First(a =>
                a.prescriptionItemId == CurrentStep.prescriptionItemId && a.arTaskType == "game_training" &&
                TrainingActionCatalog.Find(a.actionId) == TrainingActionCatalog.Find(CurrentStep.actionId)).sceneName;
        public bool AllowsPrescriptionCoach(string scene) => !IsV2Prescription ||
            CurrentStep.arTaskType == "coach_training" && SameCoachScene(CurrentStep.sceneName, scene);

        private static bool SameCoachScene(string planned, string actual) => planned == actual ||
            (TrainingActionCatalog.LessonForScene(planned) == TrainingActionCatalog.LessonForScene(actual) &&
             TrainingActionCatalog.ForCoach(planned) != null &&
             TrainingActionCatalog.ForCoach(planned) == TrainingActionCatalog.ForCoach(actual));

        public bool AllowsPrescriptionGame(string scene) => !IsV2Prescription ||
            (CurrentStep.arTaskType == "game_training" && CurrentStep.sceneName == scene &&
                SpineFlowTrainingSession.CurrentPrescriptionCoachReady);

        public string AdvancePrescriptionCoach()
        {
            if (!IsV2Prescription || CurrentStep.arTaskType != "coach_training" ||
                !SpineFlowTrainingSession.CurrentPrescriptionCoachReady) return null;
            return AdvanceStep();
        }

#if UNITY_EDITOR
        // Game fixtures omit coach playback but must satisfy the same completion gate as the player.
        public string SkipRemainingPrescriptionCoaches()
        {
            string next = null;
            while (IsV2Prescription && CurrentStep.arTaskType == "coach_training")
            {
                int reps = SpineFlowTrainingSession.GetPlannedTrainingVolume("coach", 1, 1).TotalRepetitions;
                SpineFlowTrainingSession.CompleteCoachTraining(null, 0, 0, reps);
                next = AdvancePrescriptionCoach();
                if (next == null) return null;
            }
            return next;
        }
#endif

        private string AdvanceStep()
        {
            actionOffset++;
            SpineFlowTrainingSession.AdvanceUnifiedPrescription(actionOffset);
            PublishCurrentLiveProgress();
            return CurrentStep.sceneName;
        }

        public string AdvanceWithinPrescriptionItem()
        {
            if (!HasNextStepInItem || CurrentStep.arTaskType != "game_training" ||
                !SpineFlowTrainingSession.CurrentPrescriptionGameCompleted) return null;
            return AdvanceStep();
        }

        private const string SessionFile = "unified-training-session.json";
        public TrainingPlan CurrentPlan { get; private set; }
        public TrainingHistoryRecord CurrentResult { get; private set; }
        public event Action<TrainingPlan> TrainingStarted;
        public bool HasPendingFeedback => CurrentResult != null && CurrentResult.feedbackPending;
        public bool HasResumableFeedback(string accountId) =>
            HasPendingFeedback && CurrentPlan?.accountId == accountId && CurrentResult.ReachedEnd;
        public bool IsPrescribedTraining => CurrentPlan != null && CurrentPlan.prescriptionOrderId > 0;
        private bool focusLost;
        private void OnApplicationFocus(bool focused) => focusLost = !focused;
        internal bool CanAutoAdvance => IsPrescribedTraining && !openingSurvey && !liveBackground && !focusLost &&
            Time.timeScale > 0 && !AudioListener.pause && !MobileCoachControls.IsPaused &&
            AppBootstrap.Instance?.GetComponent<AppShellUi>()?.IsActionCalibrationPending != true;

        private static void CloseInterruptedFeedback(TrainingHistoryRecord row)
        {
            if (string.IsNullOrEmpty(row.endReason)) row.endReason = "PROCESS_RESTART";
            row.feedbackPending = false;
            row.skipFeedbackPending = false;
        }

        private void Awake()
        {
            if (!JsonFileStore.TryLoad(SessionFile, out SavedSession saved)) return;
            CurrentPlan = saved.plan;
            CurrentResult = saved.result;
            actionOffset = saved.actionOffset;
            // A restarted process cannot continue an in-memory tracking attempt.
            if (CurrentResult != null && !CurrentResult.ReachedEnd)
            {
                CloseInterruptedFeedback(CurrentResult);
                Persist();
            }
            else if (CurrentResult?.feedbackPending == true && FeedbackActionIndex < 0)
            {
                CurrentResult.feedbackPending = false;
                Persist();
            }
        }

        public void ClearCurrentPlan()
        {
            EndLiveProgress();
            CurrentPlan = null;
            CurrentResult = null;
            actionOffset = 0;
            openingSurvey = false;
            SpineFlowTrainingSession.EndUnifiedTraining();
            string path = JsonFileStore.PathFor(SessionFile);
            if (File.Exists(path)) File.Delete(path);
        }

        public bool StartTraining(TrainingPlan plan)
        {
            if (plan == null || plan.actions == null || plan.actions.Length < 2) return false;
            if (plan.prescriptionContractVersion == 2) return StartV2Training(plan);
            if (plan.actions.Length != 2) return false;
            TrainingAction game = Array.Find(plan.actions, action => action?.arTaskType == "game_training");
            if (game == null) return false;
            var entry = TrainingActionCatalog.Find(plan.actionId);
            if (entry == null) return false;
            string gameScene = entry.Game;
            string targetScene = gameScene;
            if (plan.prescriptionOrderId > 0)
            {
                TrainingAction coach = Array.Find(plan.actions, action => action?.arTaskType == "coach_training");
                if (coach == null || coach.holdSeconds < 0 || coach.holdSeconds > 600) return false;
                targetScene = SpineFlowTrainingSession.ResolveSceneForGender(entry.Coach, plan.gender == "male");
            }
            if (!Application.CanStreamedLevelBeLoaded(targetScene)) return false;
            if (HasResumableFeedback(plan.accountId)) return false;
            // Clone once so later UI/config edits cannot change the active prescription.
            plan = JsonUtility.FromJson<TrainingPlan>(JsonUtility.ToJson(plan));
            if (string.IsNullOrWhiteSpace(plan.patientId)) plan.patientId = plan.accountId;
            plan.targetScene = targetScene;
            if (plan.prescriptionOrderId > 0)
                Array.Find(plan.actions, action => action?.arTaskType == "coach_training").sceneName = targetScene;
            Array.Find(plan.actions, action => action?.arTaskType == "game_training").sceneName = gameScene;
            plan.sessionId = Guid.NewGuid().ToString("N");
            plan.startedAt = DateTimeOffset.UtcNow.ToString("O");
            if (!SpineFlowTrainingSession.BeginUnifiedTraining(plan)) return false;
            ReplaySessionContext.Clear();
            CurrentPlan = plan;
            CurrentResult = null;
            SaveCheckpoint(SpineFlowTrainingSession.CaptureUnifiedResult());
            BeginLiveProgress();
            TrainingStarted?.Invoke(plan);
            ScreenOrientationService.SetLandscape();
            SceneManager.LoadScene(plan.targetScene, LoadSceneMode.Single);
            return true;
        }

        private bool StartV2Training(TrainingPlan plan)
        {
            if (HasResumableFeedback(plan.accountId)) return false;
            plan = JsonUtility.FromJson<TrainingPlan>(JsonUtility.ToJson(plan));
            if (!PreparePrescriptionPlan(plan)) return false;
            if (Array.Exists(plan.actions, action => !Application.CanStreamedLevelBeLoaded(action.sceneName))) return false;
            plan.sessionId = Guid.NewGuid().ToString("N");
            plan.startedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);
            plan.targetScene = plan.actions[0].sceneName;
            actionOffset = 0;
            if (!SpineFlowTrainingSession.BeginUnifiedTraining(plan)) return false;
            CurrentPlan = plan;
            CurrentResult = null;
            ReplaySessionContext.Clear();
            SaveCheckpoint(SpineFlowTrainingSession.CaptureUnifiedResult());
            BeginLiveProgress();
            TrainingStarted?.Invoke(plan);
            LoadPrescriptionScene(plan.targetScene);
            return true;
        }

        public static bool PreparePrescriptionPlan(TrainingPlan plan)
        {
            if (!PrescriptionSequence.TryGetOrderedSteps(plan, out var steps)) return false;
            plan.actions = steps;
            plan.feedbackGroupedByPrescriptionItem = true;
            foreach (var action in plan.actions)
                if (action.arTaskType == "coach_training")
                {
                    string baseScene = TrainingActionCatalog.ForCoach(action.sceneName)?.Coach ?? action.sceneName;
                    var lesson = action.actionId == "spine_relax_coach" ? TrainingActionCatalog.SpineRelax
                        : TrainingActionCatalog.LessonForVariant(baseScene, action.movementVariant);
                    action.sceneName = SpineFlowTrainingSession.ResolveSceneForGender(lesson?.PrescriptionScene ?? action.sceneName, plan.gender == "male");
                }
                else if (action.arTaskType == "game_training" && !string.IsNullOrEmpty(action.movementVariant))
                    action.sceneName = TrainingActionCatalog.VariantGame(TrainingActionCatalog.Find(action.actionId), action.movementVariant) ?? action.sceneName;
            return true;
        }

        private static void LoadPrescriptionScene(string scene)
        {
            if (scene == "AppShell") ScreenOrientationService.SetPortrait();
            else ScreenOrientationService.SetLandscape();
            SceneManager.LoadScene(scene, LoadSceneMode.Single);
        }

        internal bool ShowingRelaxPreview => IsV2Prescription && !openingSurvey && !HasPendingFeedback &&
            SpineFlowTrainingSession.HasMobileSession && PreviewAction != null;
        internal bool IsRelaxFollow => IsV2Prescription && CurrentStep.actionId == "spine_relax_game" &&
            actionOffset > 0 && TrainingActionCatalog.LessonForScene(CurrentPlan.actions[actionOffset - 1].sceneName) ==
                TrainingActionCatalog.SpineRelax;
        internal string PreviewAction => IsRelaxFollow ? "spine_relax" :
            IsV2Prescription && CurrentStep.sceneName == "AppShell" && CurrentStep.actionId.EndsWith("_coach", StringComparison.Ordinal)
                ? PrescriptionSequence.PreviewKey(CurrentStep.actionId) : null;
        internal string PreviewName => CurrentStep.actionName;
        private TrainingAction PreviewVolume => IsRelaxFollow ? CurrentStep : CurrentPlan.actions[actionOffset + 1];
        internal string PreviewDose => $"{PreviewVolume.sets} 组 × {PreviewVolume.reps} 次";

        internal bool HasNextPreviewSide => !IsRelaxFollow && actionOffset + 2 < CurrentPlan.actions.Length &&
            CurrentPlan.actions[actionOffset + 2].prescriptionItemId == CurrentStep.prescriptionItemId;

        // Only consume this side's two unscored modes. A second side belongs to the same item.
        private string AdvancePreview()
        {
            SpineFlowTrainingSession.SkipCurrentPrescriptionStep();
            AdvanceStep();
            SpineFlowTrainingSession.SkipCurrentPrescriptionStep();
            return HasNextStepInItem || HasNextPrescriptionItem ? AdvanceStep() : null;
        }

        internal void ContinueRelaxPreview()
        {
            if (!ShowingRelaxPreview) return;
            if (IsRelaxFollow)
            {
                if (SpineFlowTrainingSession.CurrentPrescriptionGameCompleted) ContinuePrescription();
                else SkipCurrentAction();
                return;
            }
            var next = AdvancePreview();
            if (next != null) LoadPrescriptionScene(next);
            else FinishAndReturn();
        }

        public void ContinuePrescription()
        {
            if (AppBootstrap.Instance?.GetComponent<AppShellUi>()?.IsActionCalibrationPending == true) return;
            string next = AdvanceWithinPrescriptionItem();
            if (next == null && !CompletePrescriptionItem(out next)) return;
            if (next != null)
            {
                LoadPrescriptionScene(next);
                return;
            }
            ScreenOrientationService.SetPortrait();
            SceneManager.LoadScene("AppShell", LoadSceneMode.Single);
        }

        private bool CompletePrescriptionItem(out string next)
        {
            next = null;
            if (!IsV2Prescription || !SpineFlowTrainingSession.CurrentPrescriptionGameCompleted || HasNextStepInItem || openingSurvey) return false;
            SaveCheckpoint(SpineFlowTrainingSession.CaptureUnifiedResult());
            if (HasNextPrescriptionItem)
            {
                next = AdvanceStep();
                return true;
            }
            openingSurvey = true;
            PrepareExit(true);
            return true;
        }

        public void SaveCheckpoint(string resultJson)
        {
            if (CurrentPlan == null || string.IsNullOrEmpty(resultJson)) return;
            ResultState state = JsonUtility.FromJson<ResultState>(resultJson);
            TrainingHistoryRecord previous = CurrentResult;
            CurrentResult = new TrainingHistoryRecord
            {
                sessionId = CurrentPlan.sessionId, actionId = CurrentPlan.actionId,
                completedAt = state.createdAt, completed = state.completed,
                resultJson = resultJson, preTrainingEventId = CurrentPlan.preTrainingEventId,
                endReason = state.completed || state.endReason == "SKIPPED_ACTIONS" || state.endReason == "USER_EXIT" ? state.endReason : "",
                feedbackPending = state.completed || previous?.feedbackPending == true,
                planJson = JsonUtility.ToJson(CurrentPlan),
                replaySessionId = ReplaySessionContext.SessionId ?? previous?.replaySessionId,
                feedbackActionIndex = IsV2Prescription ? CurrentItemIndex : 0,
                skipFeedbackPending = previous?.skipFeedbackPending == true,
                deferActionFeedback = true,
                actionFeedbacks = previous?.actionFeedbacks ?? Array.Empty<ActionTrainingFeedback>()
            };
            Persist();
            SaveToUser();
        }

        public void FinishAndReturn()
        {
            PrepareExit(true);
            ReturnToApp();
        }

        public void EndTraining(bool saveProgress)
        {
            StopActiveTraining();
            PrepareExit(saveProgress);
            ReturnToApp();
        }

        public void SkipCurrentAction()
        {
            if (!IsV2Prescription || openingSurvey) return;
            StopActiveTraining();
            PrepareSkipFeedback();
            ReturnToApp();
        }

        private void PrepareSkipFeedback()
        {
            if (!IsV2Prescription || openingSurvey) return;
            SkipRemainingModes();
            CurrentResult.skipFeedbackPending = true;
            CurrentResult.feedbackPending = true;
            openingSurvey = true;
            PublishCurrentLiveProgress();
            Persist();
            SaveToUser();
        }

        private void SkipRemainingModes()
        {
            do
            {
                SpineFlowTrainingSession.SkipCurrentPrescriptionStep();
                if (!HasNextStepInItem) break;
                AdvanceStep();
            } while (true);
        }

        private static void StopActiveTraining()
        {
            FindObjectOfType<MobileCoachControls>(true)?.SetPaused(false);
            FindObjectOfType<PracticeSessionController>(true)?.StopForTrainingNavigation();
            SpineFlowTrainingSession.CapturePartialGameTraining();
            FindObjectOfType<GameWorkoutSession>(true)?.Cancel();
            FindObjectOfType<GameWorkoutScene>(true)?.StopTraining();
        }

        private void PrepareExit(bool saveProgress)
        {
            if (!saveProgress)
            {
                var app = AppBootstrap.Instance;
                var user = app?.State?.Session;
                if (CurrentPlan != null && user?.accountId == CurrentPlan.accountId)
                {
                    user.trainingHistory = (user.trainingHistory ?? Array.Empty<TrainingHistoryRecord>())
                        .Where(row => row.sessionId != CurrentPlan.sessionId).ToArray();
                    app.Users.Save(user);
                }
                ClearCurrentPlan();
                ReplaySessionContext.Clear();
                return;
            }
            if (CurrentPlan != null)
            {
                string snapshot = SpineFlowTrainingSession.CaptureUnifiedResult("USER_EXIT");
                if (!string.IsNullOrEmpty(snapshot)) SaveCheckpoint(snapshot);
                if (CurrentResult != null)
                {
                    CurrentResult.feedbackPending = FeedbackActionIndex >= 0;
                    if (!CurrentResult.completed && string.IsNullOrEmpty(CurrentResult.endReason)) CurrentResult.endReason = "USER_EXIT";
                    Persist();
                    SaveToUser();
                }
            }
            EndLiveProgress();
            SpineFlowTrainingSession.EndUnifiedTraining();
            if (!HasPendingFeedback) ClearCurrentPlan();
        }

        private void ReturnToApp()
        {
            ScreenOrientationService.SetAppShell(IsSkipFeedback);
            SceneManager.LoadScene("AppShell", LoadSceneMode.Single);
        }

        public void RestoreForCurrentUser()
        {
            UserSession user = AppBootstrap.Instance.State.Session;
            if (user == null) return;
            // Keep the current in-session skip prompt. Older interrupted sessions
            // can retain answers, but must never reopen an unanswered survey.
            bool changed = false;
            foreach (var row in user.trainingHistory ?? Array.Empty<TrainingHistoryRecord>())
            {
                if (row == null || row.ReachedEnd || (!row.feedbackPending && !row.skipFeedbackPending) ||
                    (CurrentPlan?.accountId == user.accountId && row.sessionId == CurrentPlan.sessionId)) continue;
                CloseInterruptedFeedback(row);
                changed = true;
            }
            if (changed) AppBootstrap.Instance.Users.Save(user);
            if (CurrentPlan == null || CurrentPlan.accountId != user.accountId)
            {
                CurrentPlan = null;
                CurrentResult = null;
                foreach (var row in user.trainingHistory ?? Array.Empty<TrainingHistoryRecord>())
                {
                    if (row == null || !row.feedbackPending || !row.ReachedEnd || string.IsNullOrEmpty(row.planJson)) continue;
                    CurrentResult = row;
                    CurrentPlan = JsonUtility.FromJson<TrainingPlan>(row.planJson);
                    actionOffset = LegacyBilateralPairs ? row.feedbackActionIndex * 2 : IsV2Prescription ? Array.FindIndex(CurrentPlan.actions,
                        a => a.prescriptionItemId == PrescriptionItems[row.feedbackActionIndex].prescriptionItemId) : 0;
                    row.feedbackPending = FeedbackActionIndex >= 0;
                }
            }
            if (CurrentPlan == null) return;
            if (CurrentResult?.feedbackPending == true && FeedbackActionIndex < 0) CurrentResult.feedbackPending = false;
            Persist();
            SaveToUser();
            if (HasPendingFeedback) AppBootstrap.Instance.GetComponent<AppShellUi>()?.ShowPostTrainingSurvey();
        }

        public bool SubmitFeedback(string feeling, string difficulty)
        {
            if (IsSkipFeedback) return false;
            string nextScene = RecordFeedback(feeling, difficulty);
            if (string.IsNullOrEmpty(nextScene)) return false;
            LoadPrescriptionScene(nextScene);
            return true;
        }

        private string RecordFeedback(string feeling, string difficulty)
        {
            if (!HasPendingFeedback || FeedbackActionIndex < 0) return null;
            int index = FeedbackActionIndex;
            TrainingAction action = FeedbackAction;
            var answers = new List<ActionTrainingFeedback>(CurrentResult.actionFeedbacks ?? Array.Empty<ActionTrainingFeedback>());
            answers.Add(new ActionTrainingFeedback { actionIndex = index, actionId = action?.actionId ?? CurrentPlan.actionId,
                actionName = FeedbackActionName, prescriptionItemId = action?.prescriptionItemId ?? 0,
                recordedAt = DateTimeOffset.UtcNow.ToString("O"), feeling = feeling, difficulty = difficulty });
            bool continueTraining = CanContinueAfterFeedback;
            bool wasSkip = IsSkipFeedback;
            CurrentResult.skipFeedbackPending = false;
            CurrentResult.actionFeedbacks = answers.OrderBy(answer => answer.actionIndex).ToArray();
            if (continueTraining)
            {
                CurrentResult.feedbackPending = false;
                openingSurvey = false;
                return AdvanceStep();
            }
            if (wasSkip) PrepareExit(true);
            if (CurrentResult == null) return null;
            CurrentResult.feedbackPending = FeedbackActionIndex >= 0;
            Persist();
            SaveToUser();
            if (HasPendingFeedback) return null;
            openingSurvey = false;
            ClearCurrentPlan();
            return null;
        }

        public void DeferFeedback()
        {
            if (IsSkipFeedback) PrepareExit(true);
            if (CurrentResult == null) return;
            if (!CurrentResult.ReachedEnd)
            {
                CloseInterruptedFeedback(CurrentResult);
                SaveToUser();
                ClearCurrentPlan();
                return;
            }
            Persist();
            SaveToUser();
            openingSurvey = false;
        }

        public bool SubmitSkipFeedback(string reason)
        {
            string next = RecordSkipFeedback(reason);
            if (string.IsNullOrEmpty(next)) return false;
            LoadPrescriptionScene(next);
            return true;
        }

        private string RecordSkipFeedback(string reason)
        {
            if (!IsSkipFeedback || (reason != "不舒服" && reason != "不想做" && reason != "其他")) return null;
            return RecordFeedback("跳过原因：" + reason, "");
        }

        private void SaveToUser()
        {
            AppBootstrap app = AppBootstrap.Instance;
            UserSession user = app?.State?.Session;
            if (user == null || CurrentPlan == null || CurrentResult == null ||
                user.accountId != CurrentPlan.accountId) return;
            app.Users.AppendTrainingRecord(user, CurrentResult);
        }

        private void Persist()
        {
            JsonFileStore.Save(SessionFile, new SavedSession { plan = CurrentPlan, result = CurrentResult, actionOffset = actionOffset });
        }
    }
}
