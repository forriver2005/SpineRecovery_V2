using System;
using UnityEngine;

namespace SpineRecovery.App
{
    [Serializable]
    public sealed class PainHistoryRecord
    {
        public string id;
        public string recordedAt;
        public int painLevel;
        public string source;
        public string[] painParts = Array.Empty<string>();
    }

    [Serializable]
    public sealed class ActionTrainingFeedback
    {
        public int actionIndex;
        public string actionId;
        public string actionName;
        public long prescriptionItemId;
        public string recordedAt;
        public string feeling;
        public string difficulty;
    }

    [Serializable]
    public sealed class TrainingHistoryRecord
    {
        public string sessionId;
        public string completedAt;
        public string actionId;
        public string resultJson;
        public string preTrainingEventId;
        public string feedback;
        public bool completed;
        public bool feedbackPending;
        public string endReason;
        public string planJson;
        public string replaySessionId;
        public int feedbackActionIndex;
        public bool skipFeedbackPending;
        public bool deferActionFeedback;
        public ActionTrainingFeedback[] actionFeedbacks = Array.Empty<ActionTrainingFeedback>();

        // The upload contract requires every prescribed item for completed=true.
        // SKIPPED_ACTIONS is emitted only after reaching the end of the sequence.
        public bool ReachedEnd => completed || endReason == "SKIPPED_ACTIONS";
        public bool FinishedTraining
        {
            get
            {
                if (completed) return true;
                if (!ReachedEnd || string.IsNullOrEmpty(resultJson)) return false;
                try
                {
                    var steps = JsonUtility.FromJson<ResultState>(resultJson)?.actionResults;
                    return steps != null && Array.Exists(steps, step => step?.trainingMode == "game" &&
                        step.prescriptionModeCompleted && !step.prescriptionModeSkipped);
                }
                catch (ArgumentException) { return false; }
            }
        }

        [Serializable]
        internal sealed class ResultState
        {
            public bool completed;
            public string createdAt;
            public string endReason;
            public StepState[] actionResults;
        }

        [Serializable]
        internal sealed class StepState
        {
            public long prescriptionItemId;
            public string trainingMode;
            public bool prescriptionModeSkipped;
            public bool prescriptionModeCompleted;
        }
    }
}
