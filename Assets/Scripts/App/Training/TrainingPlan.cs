using System;

namespace SpineRecovery.App
{
    [Serializable]
    public sealed class TrainingAction
    {
        public string actionId;
        public string actionName;
        public string movementVariant;
        public string arTaskType;
        public string level = "standard";
        public int sets = 1;
        public int reps = 1;
        public string sceneName;
        public string motionPackageUri;
        public int holdSeconds = -1;
        public int restSeconds = 30;
        public long prescriptionItemId;
        public int prescriptionPosition;
    }

    [Serializable]
    public sealed class TrainingPlan
    {
        public string sessionId;
        public string accountId;
        public string patientId;
        public string gender;
        public string startedAt;
        public string preTrainingEventId;
        public long prescriptionOrderId;
        public string prescriptionJson;
        public int prescriptionContractVersion;
        public bool feedbackGroupedByPrescriptionItem;
        public string actionId;
        public string targetScene;
        public TrainingAction[] actions = Array.Empty<TrainingAction>();
    }
}
