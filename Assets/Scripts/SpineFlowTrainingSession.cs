using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.SceneManagement;

public struct SpineFlowTrainingVolume
{
    public int sets;
    public int repetitionsPerSet;

    public SpineFlowTrainingVolume(int sets, int repetitionsPerSet)
    {
        this.sets = Mathf.Max(1, sets);
        this.repetitionsPerSet = Mathf.Max(1, repetitionsPerSet);
    }

    public int TotalRepetitions
    {
        get
        {
            long total = (long)sets * repetitionsPerSet;
            return total > int.MaxValue ? int.MaxValue : (int)total;
        }
    }
}

// Persists the phone-launched SpineFlow session across a supported coaching
// scene and its gaming scene, aggregates their real measurements, and returns
// one result to the phone when the user leaves the gaming completion panel.
public sealed class SpineFlowTrainingSession : MonoBehaviour
{
    private const int ProtocolVersion = 1;
    private const string PayloadExtra = "spineflow_payload_json";
    private const string ProtocolVersionExtra = "spineflow_protocol_version";
    private const string MobilePackage = "com.metaspine.mobile";
    private const string MobileActivity = "com.metaspine.mobile.MainActivity";
    private const string PracticeStartAcknowledgedSessionKey =
        "SpineFlow.PracticeStartAcknowledgedSession";
    private const string ResultAction = "com.metaspine.action.AR_SESSION_RESULT";
    private const string StartMessage = "START_SESSION";
    private const string ResultMessage = "SESSION_RESULT";
    private const string MeasuredOrigin = "ar_pose_measurement_v2";
    private const string ScoreSummaryOrigin = "ar_score_summary_v1";
    private const string CoachOrigin = "ar_coach_session_v2";
    private const string MeasuredDetail = "MEASURED_AR_RESULT";
    private const string ScoreSummaryDetail = "MEASURED_AR_SCORE_SUMMARY";
    private const string MissingDetail = "AR_DETAILS_UNAVAILABLE";
    private const string DeadBugSceneName = "DeadBug";
    private const string DeadBugPracticeSceneName = CoachModeNavigation.DeadBugCoachScene;
    private const string MaleDeadBugSceneName = "maleDeadBug 1";
    private const string MaleDeadBugPracticeSceneName = CoachModeNavigation.MaleDeadBugCoachScene;
    private const string BirdDogPracticeSceneName = CoachModeNavigation.BirdDogCoachScene;
    private const string MaleBirdDogPracticeSceneName = CoachModeNavigation.MaleBirdDogCoachScene;
    private const string HipThrustPracticeSceneName = "HipThrustPractice";
    private const string MaleHipThrustPracticeSceneName = "maleHipThrustPractice";
    private const string UnifiedPracticeSceneName = "testPractice";
    private const string DefaultCoachSceneName = DeadBugPracticeSceneName;
    private const string ActionLibrarySceneName = "ActionLibrary";
    private const string LegacyDeadBugGameSceneName = "DeadBugGaming";
    private const string LegacyBirdDogGameSceneName = "BirdDogGaming";
    private const string LegacyHipThrustSceneName = "HipThrust";
    private const string LegacyHipTrustGameSceneName = "HipTrustGaming";
    private const string LegacyUnifiedGameSceneName = "testGaming";
    private const string DeadBugGameSceneName = "SpineV2Minimal";
    private const string BirdDogGameSceneName = "BirdDogMinimal";
    private const string HipThrustGameSceneName = "HipThrustMinimal";
    private const float MinimumAcceptedMotionDegrees = 8f;
    private const int MinimumAcceptedSamples = 10;
    private const float CoreActionWeight = 1f;
    private const float ReturnTransitionWeight = 0.2f;
    private const float BoundaryPoseWeight = 0.1f;
    private const float CoachModeWeight = 0.7f;
    private const float GameModeWeight = 0.3f;
    private const string ScoreMappingVersion = "formal-core-v3";

    [Serializable]
    private sealed class CallbackPayload
    {
        public string packageName;
        public string action;
    }

    [Serializable]
    private sealed class PlannedAction
    {
        public string actionId;
        public string actionName;
        public string arTaskType;
        public string level;
        public int sets;
        public int reps;
        public string motionPackageUri;
        public string movementVariant;
        public int holdSeconds = -1;
        public long prescriptionItemId;
        public int prescriptionPosition;
    }

    [Serializable]
    private sealed class TrainingPlanPayload
    {
        public PlannedAction[] recommendedActions;
    }

    [Serializable]
    private sealed class UserProfilePayload
    {
        public string gender;
    }

    [Serializable]
    private sealed class StartPayload
    {
        public int protocolVersion;
        public string messageType;
        public string sessionId;
        public string userId;
        public string requestToken;
        public string targetScene;
        public UserProfilePayload userProfile;
        public CallbackPayload callback;
        public TrainingPlanPayload trainingPlan;
    }

    [Serializable]
    private sealed class MetricPayload
    {
        public int speed;
        public int smoothness;
        public int stability;
        public int symmetry;
        public int holdTime;
        public int rangeOfMotion;
    }

    [Serializable]
    private sealed class WarningPayload
    {
        public string type;
        public string message;
        public int count;
    }

    [Serializable]
    private sealed class ActionResultPayload
    {
        public string actionId;
        public string actionName;
        public int overallScore;
        public int rawOverallScore;
        public string trainingMode;
        public long prescriptionItemId;
        public int prescriptionPosition;
        public bool prescriptionModeCompleted;
        public bool prescriptionModeSkipped;
        public int plannedRepetitions;
        public int completedRepetitions;
        public int durationSeconds;
        public int averageScore;
        public int rawAverageScore;
        public int bestScore;
        public int rawBestScore;
        public int scoreSampleCount;
        public bool scoreAvailable;
        public string trackingQuality;
        public string timelineStatus;
        public string scoreMappingVersion;
        public float minimumUserMotionDegrees;
        public float minimumCoachMotionDegrees;
        public MetricPayload metrics;
        public bool metricsAvailable;
        public WarningPayload[] warnings;
        public bool passed;
        public bool cheatingDetected;
    }

    [Serializable]
    private sealed class GameResultPayload
    {
        public string playedGameId;
        public int plannedRepetitions;
        public float trackingCoverage;
        public float creditedSeconds;
        public float targetSeconds;
        public bool assessmentAvailable;
        public string gameId;
        public string gameName;
        public int score;
        public int averageScore;
        public int rawAverageScore;
        public int bestScore;
        public int rawBestScore;
        public int scoreSampleCount;
        public int completedRepetitions;
        public string scoreMappingVersion;
        public string level;
        public int durationSeconds;
    }

    [Serializable]
    private sealed class ResultPayload
    {
        public string schemaVersion = "0.1";
        public int protocolVersion = ProtocolVersion;
        public string messageType = ResultMessage;
        public string sessionId;
        public string userId;
        public string requestToken;
        public long prescriptionOrderId;
        public string status;
        public string endReason;
        public string createdAt;
        public string sourceApp = "ar_app";
        public string detailStatus;
        public string dataOrigin;
        public string timelineStatus;
        public string trackingQuality;
        public bool simulated;
        public bool completed;
        public int durationSeconds;
        public int overallScore;
        public int rawOverallScore;
        public string scoreMappingVersion;
        public ActionResultPayload[] actionResults;
        public GameResultPayload[] gameResults;
        public string[] abnormalEvents;
    }

    private sealed class ModeMeasurement
    {
        public string playedGameId;
        public TrainingQualitySummary gameAssessment;
        public FinalTrainingScore finalGameAssessment;
        public int averageScore;
        public int rawAverageScore;
        public int bestScore;
        public int rawBestScore;
        public int scoreSampleCount;
        public int completedRepetitions;
        public float userMotionDegrees;
        public float coachMotionDegrees;
        public int durationSeconds;
        public string level;
        public string trackingQuality;
        public FinalTrainingResult finalResult;
        public string MappingVersion => finalResult!=null?finalResult.Version:ScoreMappingVersion;

        public bool IsAcceptable =>
            HasScoreSummary && (finalResult!=null ? finalResult.Completed>0 :
            userMotionDegrees >= MinimumAcceptedMotionDegrees &&
            coachMotionDegrees >= MinimumAcceptedMotionDegrees);

        public bool HasScoreSummary => finalResult!=null ? finalResult.Available :
            durationSeconds > 0 &&
            scoreSampleCount >= MinimumAcceptedSamples &&
            averageScore >= 0 && averageScore <= 100 &&
            bestScore >= 0 && bestScore <= 100;
    }

    private static SpineFlowTrainingSession instance;

    private bool unifiedSession;
    private PlannedAction[] unifiedActions;
    private int unifiedActionOffset;
    private bool prescriptionGameCompleted;
    private readonly List<ActionResultPayload> previousPrescriptionActions = new List<ActionResultPayload>();
    private readonly List<GameResultPayload> previousPrescriptionGames = new List<GameResultPayload>();
    private StartPayload startPayload;
    private ModeMeasurement coachMeasurement;
    private ModeMeasurement gameMeasurement;
    private float coachStartedAt;
    private float coachPausedSecondsAtStart;
    private float gameStartedAt;
    private float gamePausedSecondsAtStart;
    private bool coachTiming;
    private CoachTimelineStatus coachTimelineStatus = CoachTimelineStatus.Interrupted;
    private CoachEndReason coachEndReason = CoachEndReason.TechnicalError;
    private bool coachOutcomeSet;
    private bool prescriptionCoachSkipped;
    private bool prescriptionGameSkipped;
    private bool gameTiming;
    private FinalTrainingScore finalGameSource;
    private string finalGameAction,finalGameAttempt;
    private bool finalGamePreview;
    private bool finalGameOwned;
    public static FinalTrainingResult LastGameResult { get; private set; }
    // The V2 mobile host attaches the frozen mode result to its original item/session
    // identity; it must not recompute a score or manufacture prescription identity.
    public static event Action<FinalTrainingResult> GameResultReady;
    private bool resultSent;
    private string pendingGameLevel = "standard";
    private string lastAcceptedLaunchJson;
    private string pendingLaunchScene;
    private bool hasLoadedInitialScene;
    private bool practiceStartConfirmationAcknowledged;
    private static CoachMotionPackage cachedMotionPackage;
#if UNITY_EDITOR
    private bool editorPracticeConfirmationSessionActive;
#endif

    public static event Action PracticeStartConfirmationReset;
    public static event Action MobileSessionAccepted;

    public static bool HasMobileSession => instance != null && instance.HasValidStartPayload();

    public static CoachMotionPackage CachedMotionPackage => cachedMotionPackage;

    public static string CurrentMobileSessionId =>
        instance != null && instance.HasValidStartPayload()
            ? instance.startPayload.sessionId
            : null;

    public static string CurrentGender =>
        instance != null && instance.HasValidStartPayload()
            ? instance.startPayload.userProfile?.gender
            : null;

    public static string CurrentCoachActionId
    {
        get
        {
            PlannedAction action = instance != null
                ? instance.FindPlannedAction("coach")
                : null;
            return action?.actionId;
        }
    }

    public static string CurrentCoachScene => instance != null
        ? ResolveCoachSceneFromAction(instance.FindPlannedAction("coach"))
        : null;

    public static void CacheMotionPackage(CoachMotionPackage package)
    {
        cachedMotionPackage = package;
    }

    public static bool IsMaleMobileSession => instance != null && instance.IsMaleSession();

    public static bool ShouldShowPracticeStartConfirmation =>
        ShouldShowPracticeStartConfirmationForSession(
            HasPracticeStartConfirmationSession,
            instance != null && instance.practiceStartConfirmationAcknowledged);

    private static bool HasPracticeStartConfirmationSession
    {
        get
        {
            if (HasMobileSession)
            {
                return true;
            }

#if UNITY_EDITOR
            return instance != null && instance.editorPracticeConfirmationSessionActive;
#else
            return false;
#endif
        }
    }

    public static bool ShouldShowPracticeStartConfirmationForSession(
        bool hasMobileSession,
        bool confirmationAcknowledged)
    {
        return !hasMobileSession || !confirmationAcknowledged;
    }

    public static void AcknowledgePracticeStartConfirmation()
    {
        if (instance != null && HasPracticeStartConfirmationSession)
        {
            instance.practiceStartConfirmationAcknowledged = true;
            if (instance.HasValidStartPayload())
            {
                PlayerPrefs.SetString(
                    PracticeStartAcknowledgedSessionKey,
                    instance.startPayload.sessionId);
                PlayerPrefs.Save();
            }
        }
    }

#if UNITY_EDITOR
    public static void BeginEditorPracticeConfirmationSession()
    {
        if (!Application.isPlaying || instance == null)
        {
            Debug.LogWarning(
                "[SpineFlow] Enter Play Mode before starting the simulated mobile session.");
            return;
        }

        instance.editorPracticeConfirmationSessionActive = true;
        instance.practiceStartConfirmationAcknowledged = false;
        PracticeStartConfirmationReset?.Invoke();
        Debug.Log(
            "[SpineFlow] Simulated mobile confirmation session started. " +
            "The practice confirmation will stay dismissed after Start Training " +
            "until Play Mode ends or F6 starts a new simulated session.",
            instance);
    }
#endif

    /// <summary>
    /// Keeps mobile-launched training in the matching avatar scenes. Scenes without a male
    /// counterpart (for example DeadBugGaming) deliberately remain shared.
    /// </summary>
    public static string ResolveSceneForMobileSession(string sceneName)
    {
        bool isMale = HasMobileSession
            ? IsMaleMobileSession
            : sceneName?.StartsWith("male", StringComparison.Ordinal) == true;
        string genderScene = ResolveSceneForGender(sceneName, isMale);

        if (string.Equals(genderScene, ActionLibrarySceneName, StringComparison.Ordinal))
        {
            return ActionLibrarySceneName;
        }

        if (string.Equals(genderScene, LegacyDeadBugGameSceneName, StringComparison.Ordinal))
        {
            return DeadBugGameSceneName;
        }

        if (string.Equals(genderScene, LegacyBirdDogGameSceneName, StringComparison.Ordinal))
        {
            return BirdDogGameSceneName;
        }

        if (string.Equals(genderScene, LegacyHipThrustSceneName, StringComparison.Ordinal) ||
            string.Equals(genderScene, LegacyHipTrustGameSceneName, StringComparison.Ordinal))
        {
            return HipThrustGameSceneName;
        }

        if (string.Equals(genderScene, LegacyUnifiedGameSceneName, StringComparison.Ordinal))
        {
            return ResolveUnifiedGameScene();
        }

        return genderScene;
    }

    private static string ResolveUnifiedGameScene()
    {
        string actionId = cachedMotionPackage?.actionId ?? CurrentCoachActionId ?? string.Empty;
        if (actionId.IndexOf("bird", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return BirdDogGameSceneName;
        }

        if (actionId.IndexOf("hip", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return HipThrustGameSceneName;
        }

        return DeadBugGameSceneName;
    }

    private static string ResolveCoachSceneFromAction(PlannedAction action)
    {
        if (action == null || string.IsNullOrWhiteSpace(action.actionId))
        {
            return null;
        }

        if (action.actionId == "spine_relax_coach")
            return ResolveSceneForGender(TrainingActionCatalog.SpineRelax.PrescriptionScene, IsMaleMobileSession);

        var entry = TrainingActionCatalog.Find(action.actionId);
        if (entry != null)
        {
            var lesson = TrainingActionCatalog.LessonForVariant(entry.Coach, action.movementVariant);
            return ResolveSceneForGender(lesson?.PrescriptionScene ?? entry.Coach, IsMaleMobileSession);
        }
        LumbarCoachProfile lumbar = LumbarCoachMode.ForAction(action.actionId);
        if (lumbar != null)
            return ResolveSceneForGender(lumbar.sceneName, IsMaleMobileSession);

        string actionId = action.actionId.Trim().ToLowerInvariant()
            .Replace("-", string.Empty)
            .Replace("_", string.Empty)
            .Replace(" ", string.Empty);
        if (actionId.Contains("birddog"))
        {
            return ResolveSceneForGender(BirdDogPracticeSceneName, IsMaleMobileSession);
        }

        if (actionId.Contains("deadbug"))
        {
            return ResolveSceneForGender(DeadBugPracticeSceneName, IsMaleMobileSession);
        }

        if (actionId.Contains("hipthrust") || actionId.Contains("glutebridge") ||
            actionId.Contains("bridge") || actionId.Contains("clip26") ||
            actionId.Contains("臀桥"))
        {
            return IsMaleMobileSession
                ? MaleHipThrustPracticeSceneName
                : HipThrustPracticeSceneName;
        }

        return null;
    }

    public static string ResolveSceneForGender(string sceneName, bool isMale)
    {
        var lesson = TrainingActionCatalog.LessonForScene(sceneName);
        if (lesson != null) return isMale ? lesson.MaleScene : lesson.Scene;
        switch (sceneName)
        {
            case "DeadBugPracticeOld":
            case "maleDeadBugPracticeOld":
            case DeadBugPracticeSceneName:
            case MaleDeadBugPracticeSceneName:
                return isMale ? MaleDeadBugPracticeSceneName : DeadBugPracticeSceneName;
            case "BirdDogPracticeOld":
            case "maleBirdDogPracticeOld":
            case BirdDogPracticeSceneName:
            case MaleBirdDogPracticeSceneName:
                return isMale ? MaleBirdDogPracticeSceneName : BirdDogPracticeSceneName;
        }

        LumbarCoachProfile lumbar = LumbarCoachMode.ForScene(sceneName);
        if (lumbar != null)
            return isMale ? "male" + lumbar.sceneName : lumbar.sceneName;
        if (!isMale)
        {
            return sceneName;
        }

        if (string.Equals(sceneName, DeadBugSceneName, StringComparison.Ordinal))
        {
            return MaleDeadBugSceneName;
        }

        if (string.Equals(sceneName, HipThrustPracticeSceneName, StringComparison.Ordinal))
        {
            return MaleHipThrustPracticeSceneName;
        }

        return sceneName;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void CreatePersistentSession()
    {
        if (instance != null)
        {
            return;
        }

        GameObject sessionObject = new GameObject(nameof(SpineFlowTrainingSession));
        sessionObject.hideFlags = HideFlags.HideInHierarchy;
        instance = sessionObject.AddComponent<SpineFlowTrainingSession>();
        DontDestroyOnLoad(sessionObject);
    }

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }

        instance = this;
        DontDestroyOnLoad(gameObject);
#if UNITY_ANDROID && !UNITY_EDITOR
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = 60;
#endif
        SceneManager.sceneLoaded += OnSceneLoaded;
        ReadStartPayloadFromAndroidIntent();
    }

    private void OnDestroy()
    {
        DetachFinalGame();
        SceneManager.sceneLoaded -= OnSceneLoaded;
        if (instance == this)
        {
            LastGameResult=null;
            instance = null;
        }
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        if (hasFocus)
        {
            ReadStartPayloadFromAndroidIntent();
        }
    }

    private void OnApplicationPause(bool paused)
    {
        if (!paused)
        {
            ReadStartPayloadFromAndroidIntent();
        }
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        hasLoadedInitialScene = true;
        TryLoadPendingLaunchScene(scene.name);
    }

    public static SpineFlowTrainingVolume GetPlannedTrainingVolume(
        string mode,
        int fallbackSets,
        int fallbackRepetitionsPerSet)
    {
        PlannedAction action = instance != null ? instance.FindPlannedAction(mode) : null;
        if (action == null || action.sets < 1 || action.reps < 1)
        {
            return new SpineFlowTrainingVolume(
                fallbackSets,
                fallbackRepetitionsPerSet);
        }

        return new SpineFlowTrainingVolume(action.sets, action.reps);
    }

    public static bool BeginUnifiedTraining(SpineRecovery.App.TrainingPlan plan)
    {
        CreatePersistentSession();
        instance.unifiedSession = true;
        var actions = new List<PlannedAction>();
        foreach (var action in plan.actions)
        {
            actions.Add(new PlannedAction
            {
                actionId = action.actionId, actionName = action.actionName,
                arTaskType = action.arTaskType, level = action.level,
                sets = action.sets, reps = action.reps, motionPackageUri = action.motionPackageUri,
                movementVariant = action.movementVariant,
                holdSeconds = action.holdSeconds,
                prescriptionItemId = action.prescriptionItemId,
                prescriptionPosition = action.prescriptionPosition
            });
        }
        instance.unifiedActions = actions.ToArray();
        instance.unifiedActionOffset = 0;
        instance.previousPrescriptionActions.Clear();
        instance.previousPrescriptionGames.Clear();
        instance.prescriptionGameCompleted = false;
        instance.startPayload = new StartPayload
        {
            protocolVersion = ProtocolVersion, messageType = StartMessage,
            sessionId = plan.sessionId, userId = plan.patientId ?? plan.accountId,
            targetScene = plan.targetScene,
            userProfile = new UserProfilePayload { gender = plan.gender },
            trainingPlan = new TrainingPlanPayload { recommendedActions = new[] { actions[0], actions[1] } }
        };
        if (plan.prescriptionContractVersion == 2) instance.SelectPrescriptionStep(0);
        if (!instance.HasValidStartPayload()) return false;
        instance.ResetMeasurementsForNewSession();
        instance.PublishPendingMotionPackage();
        MobileSessionAccepted?.Invoke();
        return true;
    }

    public static string CaptureUnifiedResult(string endReason = null)
    {
        string json = instance != null && instance.unifiedSession && instance.HasValidStartPayload()
            ? instance.BuildResultJson() : null;
        if (json == null || endReason == null) return json;
        var result = JsonUtility.FromJson<ResultPayload>(json);
        if (!result.completed && result.endReason != "SKIPPED_ACTIONS")
        {
            result.endReason = endReason;
            result.status = "INTERRUPTED";
        }
        return JsonUtility.ToJson(result);
    }

    public static bool CurrentPrescriptionCoachCompleted => instance != null && instance.coachOutcomeSet &&
        instance.coachTimelineStatus == CoachTimelineStatus.Completed;

    public static bool CurrentPrescriptionCoachReady => instance != null && instance.CoachesReady();

    private bool CoachesReady()
    {
        if (unifiedSession && unifiedActions != null && ResolveMode(unifiedActions[unifiedActionOffset]) == "game")
        {
            long itemId = unifiedActions[unifiedActionOffset].prescriptionItemId;
            int expected = 0, completed = 0;
            for (int index = 0; index < unifiedActionOffset; index++)
            {
                var action = unifiedActions[index];
                if (action.prescriptionItemId == itemId && ResolveMode(action) == "coach") expected++;
            }
            foreach (var action in previousPrescriptionActions)
                if (action.prescriptionItemId == itemId && action.trainingMode == "coach" &&
                    action.prescriptionModeCompleted && !action.prescriptionModeSkipped) completed++;
            return expected > 0 && completed == expected;
        }
        return CurrentPrescriptionCoachCompleted && !prescriptionCoachSkipped;
    }

    public static bool CurrentPrescriptionGameCompleted => instance != null && instance.prescriptionGameCompleted;

    public static void SkipCurrentPrescriptionStep()
    {
        if (instance == null || !instance.unifiedSession) return;
        if (ResolveMode(instance.unifiedActions[instance.unifiedActionOffset]) == "coach")
        {
            instance.prescriptionCoachSkipped = !CurrentPrescriptionCoachCompleted;
            instance.coachMeasurement ??= CreateUnavailableMeasurement("coach");
        }
        else
        {
            instance.prescriptionGameSkipped = !instance.prescriptionGameCompleted;
            if(instance.prescriptionGameSkipped)
            {
                // A deliberate game skip replaces partial-set evidence, including
                // a completed side of a bilateral prescription item. Native V2
                // maps scoreAvailable=false to score:null and the skip flag to SKIPPED.
                instance.DetachFinalGame(); LastGameResult=null; instance.gameTiming=false;
                var measured=instance.gameMeasurement;
                instance.gameMeasurement=CreateUnavailableMeasurement("game");
                // Keep already observed progress monotonic for doctor result revisions;
                // skipping removes the score, not the fact that some time was spent.
                instance.gameMeasurement.durationSeconds=measured?.durationSeconds??0;
                instance.gameMeasurement.completedRepetitions=measured?.completedRepetitions??0;
                long item=instance.unifiedActions[instance.unifiedActionOffset].prescriptionItemId;
                foreach(var row in instance.previousPrescriptionActions)
                    if(row.trainingMode=="game"&&row.prescriptionItemId==item)
                    {
                        row.scoreAvailable=false;row.scoreSampleCount=0;
                        row.overallScore=row.rawOverallScore=row.averageScore=row.rawAverageScore=row.bestScore=row.rawBestScore=0;
                        row.prescriptionModeSkipped=true;row.prescriptionModeCompleted=false;
                    }
            }
        }
        instance.SaveUnifiedCheckpoint();
    }

    public static int PlannedPrescriptionGameHoldSeconds =>
        SpineRecovery.App.AppBootstrap.Instance?.Training.IsV2Prescription == true
            ? instance?.FindPlannedAction("game")?.holdSeconds ?? -1 : -1;

    // P16 uses the prescription's second slot for a measured, unscored follow-along.
    internal static void RecordRelaxProgress(int completed, int duration)
    {
        var session = instance;
        if (session == null || !session.unifiedSession || session.prescriptionGameCompleted ||
            session.unifiedActions[session.unifiedActionOffset].actionId != "spine_relax_game") return;
        var measurement = session.gameMeasurement ??= CreateUnavailableMeasurement("game");
        measurement.completedRepetitions = completed;
        measurement.durationSeconds = duration;
        measurement.trackingQuality = "measured";
        if (completed == GetPlannedTrainingVolume("game", 1, 1).TotalRepetitions)
            MarkPrescriptionGameCompleted(completed);
        else session.SaveUnifiedCheckpoint();
    }

    public static void MarkPrescriptionGameCompleted(int completedRepetitions)
    {
        if (instance == null || SpineRecovery.App.AppBootstrap.Instance?.Training.IsV2Prescription != true ||
            !CurrentPrescriptionCoachReady ||
            completedRepetitions != GetPlannedTrainingVolume("game", 1, 1).TotalRepetitions) return;
        instance.prescriptionGameCompleted = true;
        instance.SaveUnifiedCheckpoint();
    }

    public static void AdvanceUnifiedPrescription(int offset)
    {
        var session = instance;
        var action = session.unifiedActions[session.unifiedActionOffset];
        string mode = ResolveMode(action);
        var measurement = mode == "coach" ? session.coachMeasurement : session.gameMeasurement;
        session.previousPrescriptionActions.Add(session.BuildActionResult(action, mode,
            measurement ?? CreateUnavailableMeasurement(mode)));
        if (mode == "game" && measurement != null && action.actionId != "spine_relax_game")
            session.previousPrescriptionGames.Add(session.BuildGameResult(action, measurement));
        session.SelectPrescriptionStep(offset);
        session.prescriptionGameCompleted = false;
        session.ResetMeasurementsForNewSession();
        session.PublishPendingMotionPackage();
        session.SaveUnifiedCheckpoint();
    }

    private void SelectPrescriptionStep(int offset)
    {
        unifiedActionOffset = offset;
        var step = unifiedActions[offset];
        var entry = TrainingActionCatalog.Find(step.actionId);
        PlannedAction coach = Array.Find(unifiedActions, a => a.prescriptionItemId == step.prescriptionItemId &&
            ResolveMode(a) == "coach" && TrainingActionCatalog.Find(a.actionId) == entry);
        PlannedAction game = ResolveMode(step) == "game" ? step : Array.Find(unifiedActions,
            a => a.prescriptionItemId == step.prescriptionItemId && ResolveMode(a) == "game" && TrainingActionCatalog.Find(a.actionId) == entry);
        startPayload.trainingPlan.recommendedActions = new[] { coach, game };
    }

    public static int PlannedCoachHoldSeconds => instance != null ? instance.FindPlannedAction("coach")?.holdSeconds ?? -1 : -1;

    public static void EndUnifiedTraining()
    {
        if (instance == null || !instance.unifiedSession) return;
        instance.startPayload = null;
        instance.ResetMeasurementsForNewSession();
    }

    private void SaveUnifiedCheckpoint()
    {
        if (unifiedSession && SpineRecovery.App.AppBootstrap.Instance != null)
            SpineRecovery.App.AppBootstrap.Instance.Training.SaveCheckpoint(BuildResultJson());
    }

    public static void RefreshMobileLaunchFromIntent()
    {
        if (instance != null)
        {
            instance.ReadStartPayloadFromAndroidIntent();
        }
    }

    public static int GetPlannedRepetitions(string mode, int fallback)
    {
        SpineFlowTrainingVolume volume = GetPlannedTrainingVolume(
            mode,
            1,
            fallback);
        return volume.TotalRepetitions;
    }

    public static void BeginCoachTraining()
    {
        if (instance == null)
        {
            return;
        }

        instance.coachMeasurement = null;
        instance.coachStartedAt = Time.realtimeSinceStartup;
        instance.coachPausedSecondsAtStart = MobileCoachControls.TotalPausedSeconds;
        instance.coachTiming = true;
        instance.coachOutcomeSet = false;
        instance.coachTimelineStatus = CoachTimelineStatus.Interrupted;
        instance.coachEndReason = CoachEndReason.TechnicalError;
    }

    public static void CompleteCoachTraining(
        IReadOnlyList<SegmentScore> scores,
        float userMotionDegrees,
        float coachMotionDegrees,
        int completedRepetitions)
    {
        EndCoachTraining(
            scores,
            userMotionDegrees,
            coachMotionDegrees,
            completedRepetitions,
            CoachTimelineStatus.Completed,
            CoachEndReason.NormalCompletion);
    }

    public static void EndCoachTraining(
        IReadOnlyList<SegmentScore> scores,
        float userMotionDegrees,
        float coachMotionDegrees,
        int completedRepetitions,
        CoachTimelineStatus timelineStatus,
        CoachEndReason endReason)
    {
        if (instance == null)
        {
            return;
        }

        instance.coachMeasurement = BuildPracticeMeasurement(
            scores,
            userMotionDegrees,
            coachMotionDegrees,
            instance.ElapsedSeconds(
                instance.coachStartedAt,
                instance.coachTiming,
                instance.coachPausedSecondsAtStart),
            "coach",
            completedRepetitions);
        instance.coachTiming = false;
        instance.coachTimelineStatus = timelineStatus;
        instance.coachEndReason = endReason;
        instance.coachOutcomeSet = true;
        instance.SaveUnifiedCheckpoint();
    }

    public static void BeginGameTraining(string level)
    {
        if (instance == null)
        {
            return;
        }

        // The shared scene starts authoritative scoring before the legacy menu callback.
        if(instance.finalGameSource!=null)return;

        // A replay replaces only the game attempt; the completed practice
        // measurement remains part of this phone-launched training session.
        instance.gameMeasurement = null;
        instance.prescriptionGameCompleted = false;
        LastGameResult=null;
        instance.finalGameOwned=false;
        instance.gameStartedAt = Time.realtimeSinceStartup;
        instance.gamePausedSecondsAtStart = MobileCoachControls.TotalPausedSeconds;
        instance.gameTiming = true;
        instance.pendingGameLevel = string.IsNullOrWhiteSpace(level) ? "standard" : level;
    }

    public static void CompleteGameTraining(
        IReadOnlyList<DeadBugCheckpointScore> scores,
        float userMotionDegrees,
        float coachMotionDegrees)
    {
        if (instance == null)
        {
            return;
        }
        if (instance.gameMeasurement?.gameAssessment != null) return;

        if(instance.finalGameOwned)return;

        instance.gameMeasurement = BuildGameMeasurement(
            scores,
            userMotionDegrees,
            coachMotionDegrees,
            instance.ElapsedSeconds(
                instance.gameStartedAt,
                instance.gameTiming,
                instance.gamePausedSecondsAtStart),
            instance.pendingGameLevel);
        instance.gameTiming = false;
        instance.SaveUnifiedCheckpoint();
    }

    public static void SaveUnifiedGameAssessment(
        string playedGameId, string difficulty, TrainingQualitySummary summary, int validSamples, int? activeSeconds = null)
    {
        if (instance == null || !instance.unifiedSession || !instance.HasValidStartPayload()) return;
        if (instance.finalGameOwned) return;
        int score = summary.HasAssessment ? summary.Score : 0;
        instance.gameMeasurement = new ModeMeasurement
        {
            playedGameId = playedGameId,
            gameAssessment = summary,
            averageScore = score,
            rawAverageScore = score,
            bestScore = score,
            rawBestScore = score,
            scoreSampleCount = validSamples,
            completedRepetitions = summary.Qualified,
            durationSeconds = activeSeconds ?? (instance.gameTiming
                ? instance.ElapsedSeconds(instance.gameStartedAt, true, instance.gamePausedSecondsAtStart)
                : instance.gameMeasurement?.durationSeconds ?? Mathf.CeilToInt((float)summary.ObservedSeconds)),
            level = difficulty
        };
        instance.gameTiming = false;
        instance.SaveUnifiedCheckpoint();
    }

    public static void SaveUnifiedFinalGameAssessment(string playedGameId, string difficulty,
        FinalTrainingScore assessment, int validSamples, int activeSeconds, int completedRepetitions)
    {
        if (instance == null || !instance.unifiedSession || !instance.HasValidStartPayload()) return;
        if (instance.finalGameOwned) return;
        int score = assessment.CanPublish ? assessment.Score : 0;
        instance.gameMeasurement = new ModeMeasurement
        {
            playedGameId = playedGameId, finalGameAssessment = assessment,
            averageScore = score, rawAverageScore = score, bestScore = score, rawBestScore = score,
            scoreSampleCount = validSamples, durationSeconds = activeSeconds,
            completedRepetitions = completedRepetitions, level = difficulty
        };
        instance.gameTiming = false;
        instance.SaveUnifiedCheckpoint();
    }

    public static void BeginFinalGameTraining(FinalTrainingScore source,string action,string level,bool preview)
    {
        if(instance==null||source==null)return;
        instance.DetachFinalGame();
        BeginGameTraining(level);
        instance.finalGameSource=source;instance.finalGameAction=action;
        instance.finalGameOwned=true;
        instance.finalGameAttempt=Guid.NewGuid().ToString("N");instance.finalGamePreview=preview;
        source.Settled+=instance.CompleteFinalGame;
    }

    private void CompleteFinalGame(FinalTrainingScore score)
    {
        if(score!=finalGameSource||!score.Finished)return;
        var snapshot=new FinalTrainingResult(score,finalGameAction,finalGameAttempt,finalGamePreview);
        LastGameResult=snapshot;
        gameMeasurement=snapshot.Preview ? null : new ModeMeasurement {playedGameId=finalGameAction,finalResult=snapshot,averageScore=snapshot.Score??0,rawAverageScore=snapshot.Score??0,
            bestScore=snapshot.Score??0,rawBestScore=snapshot.Score??0,scoreSampleCount=snapshot.Samples,
            completedRepetitions=snapshot.Completed,durationSeconds=snapshot.DurationSeconds,level=pendingGameLevel};
        gameTiming=false;
        SaveUnifiedCheckpoint();
        GameResultReady?.Invoke(snapshot);
    }

    public static void ReleaseFinalGameTraining(FinalTrainingScore source)
    {
        if(instance==null||source!=instance.finalGameSource)return;
        if(!source.Finished){instance.gameMeasurement=null;LastGameResult=null;instance.gameTiming=false;}
        instance.DetachFinalGame();
    }

    public static void CapturePartialGameTraining()
    {
        var session = instance;
        if (session?.finalGameSource == null || session.finalGamePreview) return;
        var snapshot = new FinalTrainingResult(session.finalGameSource, session.finalGameAction, session.finalGameAttempt);
        session.gameMeasurement = new ModeMeasurement {
            playedGameId = session.finalGameAction, finalResult = snapshot,
            averageScore = snapshot.Score ?? 0, rawAverageScore = snapshot.Score ?? 0,
            bestScore = snapshot.Score ?? 0, rawBestScore = snapshot.Score ?? 0,
            scoreSampleCount = snapshot.Samples, completedRepetitions = snapshot.Completed,
            durationSeconds = snapshot.DurationSeconds, level = session.pendingGameLevel
        };
        // Detach before StopTraining clears the runtime score and its unfinished measurement.
        session.DetachFinalGame();
        session.gameTiming = false;
    }
    private void DetachFinalGame()
    {
        if(finalGameSource!=null)finalGameSource.Settled-=CompleteFinalGame;
        finalGameSource=null;
    }

    public static bool TryReturnToMobile()
    {
        if (instance != null && instance.unifiedSession) return false;
        if (instance != null &&
            instance.HasValidStartPayload() &&
            instance.TrySendResultToMobile())
        {
            return true;
        }

        return TryLaunchMobileApp();
    }

    private int ElapsedSeconds(
        float startedAt,
        bool timing,
        float pausedSecondsAtStart = 0f)
    {
        if (!timing)
        {
            return 0;
        }

        float pausedSeconds = Mathf.Max(
            0f,
            MobileCoachControls.TotalPausedSeconds - pausedSecondsAtStart);
        return Mathf.Max(
            0,
            Mathf.CeilToInt(Time.realtimeSinceStartup - startedAt - pausedSeconds));
    }

    private static ModeMeasurement BuildPracticeMeasurement(
        IReadOnlyList<SegmentScore> scores,
        float userMotionDegrees,
        float coachMotionDegrees,
        int durationSeconds,
        string level,
        int completedRepetitions)
    {
        double weightedTotal = 0d;
        double rawWeightedTotal = 0d;
        float semanticWeightTotal = 0f;
        int sampleCount = 0;
        float bestScore = 0f;
        float rawBestScore = 0f;
        if (scores != null)
        {
            foreach (SegmentScore score in scores)
            {
                int frames = Mathf.Max(0, score.frameCount);
                float weight = SegmentWeight(score.segmentKind);
                float rawAverage = ResolveRawScore(
                    score.rawAverageScore,
                    score.rawBestScore,
                    score.averageScore);
                float rawBest = ResolveRawScore(
                    score.rawBestScore,
                    score.rawAverageScore,
                    score.bestScore);
                weightedTotal += score.averageScore * weight;
                rawWeightedTotal += rawAverage * weight;
                semanticWeightTotal += weight;
                sampleCount += frames;
                bestScore = Mathf.Max(bestScore, score.bestScore);
                rawBestScore = Mathf.Max(rawBestScore, rawBest);
            }
        }

        int averageScore = semanticWeightTotal > 0f
            ? FormalActionScoreMappingSettings.RoundForDisplay(
                (float)(weightedTotal / semanticWeightTotal))
            : 0;
        int rawAverageScore = semanticWeightTotal > 0f
            ? Mathf.Clamp(
                Mathf.RoundToInt((float)(rawWeightedTotal / semanticWeightTotal)),
                0,
                100)
            : 0;
        return new ModeMeasurement
        {
            averageScore = averageScore,
            rawAverageScore = rawAverageScore,
            bestScore =
                FormalActionScoreMappingSettings.RoundForDisplay(bestScore),
            rawBestScore = Mathf.Clamp(Mathf.RoundToInt(rawBestScore), 0, 100),
            scoreSampleCount = sampleCount,
            completedRepetitions = Mathf.Max(0, completedRepetitions),
            userMotionDegrees = Mathf.Max(0f, userMotionDegrees),
            coachMotionDegrees = Mathf.Max(0f, coachMotionDegrees),
            durationSeconds = Mathf.Max(0, durationSeconds),
            level = level,
            trackingQuality = ResolveTrackingQuality(scores)
        };
    }

    private static string ResolveTrackingQuality(IReadOnlyList<SegmentScore> scores)
    {
        if (scores == null || scores.Count == 0)
        {
            return "unavailable";
        }

        bool hasSamples = false;
        bool hasPartial = false;
        bool hasUnavailable = false;
        foreach (SegmentScore score in scores)
        {
            if (score.trackingQuality == CoachTrackingQuality.Measured)
            {
                hasSamples = true;
            }
            else if (score.trackingQuality == CoachTrackingQuality.Partial)
            {
                hasSamples = true;
                hasPartial = true;
            }
            else
            {
                hasUnavailable = true;
            }
        }

        return !hasSamples
            ? "unavailable"
            : hasPartial || hasUnavailable
                ? "partial"
                : "measured";
    }

    private static ModeMeasurement BuildGameMeasurement(
        IReadOnlyList<DeadBugCheckpointScore> scores,
        float userMotionDegrees,
        float coachMotionDegrees,
        int durationSeconds,
        string level)
    {
        double weightedTotal = 0d;
        double rawWeightedTotal = 0d;
        float semanticWeightTotal = 0f;
        int sampleCount = 0;
        float bestScore = 0f;
        float rawBestScore = 0f;
        int completedRepetitions = 0;
        FormalActionScoreMappingSettings mapping =
            new FormalActionScoreMappingSettings();
        if (scores != null)
        {
            foreach (DeadBugCheckpointScore score in scores)
            {
                int frames = score.frameScores != null
                    ? score.frameScores.Count
                    : Mathf.Max(0, score.TotalFrameCount);
                float weight = score.isUp
                    ? CoreActionWeight
                    : ReturnTransitionWeight;
                float displayedAverage = score.isUp
                    ? mapping.Map(score.averageScore)
                    : score.averageScore;
                float displayedBest = score.isUp
                    ? mapping.Map(score.bestScore)
                    : score.bestScore;
                weightedTotal += displayedAverage * weight;
                rawWeightedTotal += score.averageScore * weight;
                semanticWeightTotal += weight;
                sampleCount += frames;
                bestScore = Mathf.Max(bestScore, displayedBest);
                rawBestScore = Mathf.Max(rawBestScore, score.bestScore);
                if (score.isUp)
                {
                    completedRepetitions++;
                }
            }
        }

        int averageScore = semanticWeightTotal > 0f
            ? FormalActionScoreMappingSettings.RoundForDisplay(
                (float)(weightedTotal / semanticWeightTotal))
            : 0;
        int rawAverageScore = semanticWeightTotal > 0f
            ? Mathf.Clamp(
                Mathf.RoundToInt((float)(rawWeightedTotal / semanticWeightTotal)),
                0,
                100)
            : 0;
        return new ModeMeasurement
        {
            averageScore = averageScore,
            rawAverageScore = rawAverageScore,
            bestScore =
                FormalActionScoreMappingSettings.RoundForDisplay(bestScore),
            rawBestScore = Mathf.Clamp(Mathf.RoundToInt(rawBestScore), 0, 100),
            scoreSampleCount = sampleCount,
            completedRepetitions = completedRepetitions,
            userMotionDegrees = Mathf.Max(0f, userMotionDegrees),
            coachMotionDegrees = Mathf.Max(0f, coachMotionDegrees),
            durationSeconds = Mathf.Max(0, durationSeconds),
            level = string.IsNullOrWhiteSpace(level) ? "standard" : level
        };
    }

    private static float SegmentWeight(TrainingSegmentKind kind)
    {
        if (kind == TrainingSegmentKind.CoreAction)
        {
            return CoreActionWeight;
        }

        if (kind == TrainingSegmentKind.ReturnTransition)
        {
            return ReturnTransitionWeight;
        }

        return BoundaryPoseWeight;
    }

    private static float ResolveRawScore(
        float rawScore,
        float companionRawScore,
        float displayedFallback)
    {
        if (rawScore <= 0f && companionRawScore <= 0f && displayedFallback > 0f)
        {
            return displayedFallback;
        }

        return rawScore;
    }

    private bool TrySendResultToMobile()
    {
        if (resultSent)
        {
            return true;
        }

        if (!HasValidStartPayload())
        {
            Debug.LogWarning("[SpineFlow] No valid phone session is available for result delivery.", this);
            return false;
        }

        string resultJson = BuildResultJson();
#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            using (AndroidJavaClass unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (AndroidJavaObject activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
            using (AndroidJavaObject intent = new AndroidJavaObject("android.content.Intent"))
            {
                intent.Call<AndroidJavaObject>("setAction", ResultAction);
                intent.Call<AndroidJavaObject>(
                    "setClassName", MobilePackage, MobileActivity);
                intent.Call<AndroidJavaObject>("putExtra", ProtocolVersionExtra, ProtocolVersion);
                intent.Call<AndroidJavaObject>("putExtra", PayloadExtra, resultJson);
                intent.Call<AndroidJavaObject>("addFlags", 0x04000000 | 0x20000000);
                activity.Call("startActivity", intent);
                resultSent = true;
                activity.Call("finish");
                return true;
            }
        }
        catch (Exception error)
        {
            Debug.LogError($"[SpineFlow] Failed to return to the mobile app: {error}", this);
            return false;
        }
#else
        Debug.Log($"[SpineFlow] Mobile result preview:\n{resultJson}", this);
        return false;
#endif
    }

    private static bool TryLaunchMobileApp()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            using (AndroidJavaClass unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (AndroidJavaObject activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
            using (AndroidJavaObject launchIntent =
                new AndroidJavaObject("android.content.Intent"))
            {
                launchIntent.Call<AndroidJavaObject>(
                    "setAction",
                    "android.intent.action.MAIN");
                launchIntent.Call<AndroidJavaObject>(
                    "setClassName", MobilePackage, MobileActivity);
                launchIntent.Call<AndroidJavaObject>(
                    "addCategory",
                    "android.intent.category.LAUNCHER");
                launchIntent.Call<AndroidJavaObject>(
                    "addFlags",
                    0x04000000 | 0x20000000);
                activity.Call("startActivity", launchIntent);
                activity.Call("finish");
                return true;
            }
        }
        catch (Exception error)
        {
            Debug.LogError($"[SpineFlow] Failed to launch the mobile app: {error}");
            return false;
        }
#else
        Debug.Log(
            "[SpineFlow] Returning to the mobile app is only available in an Android build.");
        return false;
#endif
    }

    private string BuildResultJson()
    {
        if (unifiedSession && unifiedActions != null && unifiedActions[0].prescriptionItemId > 0)
            return BuildUnifiedPrescriptionResultJson();

        if (coachOutcomeSet && coachMeasurement != null && (!unifiedSession || gameMeasurement == null))
        {
            return BuildCoachResultJson();
        }

        bool hasCompleteScoreSummary =
            gameMeasurement != null && gameMeasurement.HasScoreSummary &&
            (unifiedSession || (coachMeasurement != null && coachMeasurement.HasScoreSummary));
        bool hasCompletePoseEvidence =
            hasCompleteScoreSummary &&
            (coachMeasurement == null || coachMeasurement.IsAcceptable) &&
            gameMeasurement.IsAcceptable;
        ResultPayload result = new ResultPayload
        {
            sessionId = startPayload.sessionId,
            userId = startPayload.userId,
            requestToken = startPayload.requestToken,
            prescriptionOrderId = SpineRecovery.App.AppBootstrap.Instance?.Training.CurrentPlan?.prescriptionOrderId ?? 0,
            createdAt = DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture),
            status = hasCompleteScoreSummary ? "COMPLETED" : "INTERRUPTED",
            endReason = hasCompleteScoreSummary ? "NORMAL_COMPLETION" : "INSUFFICIENT_MEASUREMENT",
            detailStatus = hasCompletePoseEvidence
                ? MeasuredDetail
                : hasCompleteScoreSummary
                    ? ScoreSummaryDetail
                    : MissingDetail,
            dataOrigin = hasCompletePoseEvidence
                ? MeasuredOrigin
                : hasCompleteScoreSummary
                    ? ScoreSummaryOrigin
                    : string.Empty,
            completed = hasCompleteScoreSummary,
            simulated = false,
            durationSeconds = TotalMeasuredDuration(),
            overallScore = hasCompleteScoreSummary
                ? (coachMeasurement == null ? gameMeasurement.averageScore : CombineModeScores(
                    coachMeasurement.averageScore, gameMeasurement.averageScore))
                : 0,
            rawOverallScore = hasCompleteScoreSummary
                ? (coachMeasurement == null ? gameMeasurement.rawAverageScore : CombineModeScores(
                    coachMeasurement.rawAverageScore, gameMeasurement.rawAverageScore))
                : 0,
            scoreMappingVersion = gameMeasurement?.finalResult!=null?"coach-formal-core-v3_game-"+FinalTrainingScore.Version:ScoreMappingVersion,
            abnormalEvents = new string[0]
        };

        List<ActionResultPayload> actions = new List<ActionResultPayload>();
        List<GameResultPayload> games = new List<GameResultPayload>();
        foreach (PlannedAction action in startPayload.trainingPlan.recommendedActions)
        {
            string mode = ResolveMode(action);
            ModeMeasurement measurement = mode == "coach" ? coachMeasurement : gameMeasurement;
            if (measurement == null) continue;
            actions.Add(BuildActionResult(action, mode, measurement));
            if (mode == "game" && (measurement.finalResult == null || measurement.finalResult.Available))
            {
                games.Add(BuildGameResult(action, measurement));
            }
        }

        result.actionResults = actions.ToArray();
        result.gameResults = games.ToArray();
        return JsonUtility.ToJson(result);
    }

    private string BuildUnifiedPrescriptionResultJson()
    {
        var actions = new List<ActionResultPayload>(previousPrescriptionActions);
        var games = new List<GameResultPayload>(previousPrescriptionGames);
        var current = unifiedActions[unifiedActionOffset];
        string mode = ResolveMode(current);
        var measurement = mode == "coach" ? coachMeasurement : gameMeasurement;
        if (measurement != null || mode == "game" && prescriptionGameCompleted)
            actions.Add(BuildActionResult(current, mode, measurement ?? CreateUnavailableMeasurement(mode)));
        if (mode == "game" && gameMeasurement != null && current.actionId != "spine_relax_game")
            games.Add(BuildGameResult(current, gameMeasurement));
        bool finished = (prescriptionGameCompleted || prescriptionGameSkipped) && unifiedActionOffset + 1 == unifiedActions.Length;
        bool skipped = actions.Exists(action => action.trainingMode == "game" && action.prescriptionModeSkipped);
        bool completed = finished && !skipped;
        int duration = 0, score = 0, raw = 0, measured = 0;
        foreach (var action in actions)
        {
            duration += action.durationSeconds;
            if (action.scoreSampleCount < MinimumAcceptedSamples) continue;
            measured++;
            score += action.averageScore;
            raw += action.rawAverageScore;
        }
        return JsonUtility.ToJson(new ResultPayload
        {
            sessionId = startPayload.sessionId,
            userId = startPayload.userId,
            prescriptionOrderId = SpineRecovery.App.AppBootstrap.Instance.Training.CurrentPlan.prescriptionOrderId,
            createdAt = SpineRecovery.App.AppBootstrap.Instance.Training.CurrentPlan.startedAt,
            status = completed ? "COMPLETED" : "INTERRUPTED",
            endReason = completed ? "NORMAL_COMPLETION" : finished && skipped ? "SKIPPED_ACTIONS" : "INCOMPLETE_PRESCRIPTION",
            completed = completed,
            durationSeconds = duration,
            overallScore = measured == 0 ? 0 : Mathf.RoundToInt((float)score / measured),
            rawOverallScore = measured == 0 ? 0 : Mathf.RoundToInt((float)raw / measured),
            detailStatus = measured == 0 ? MissingDetail : ScoreSummaryDetail,
            scoreMappingVersion = ScoreMappingVersion,
            actionResults = actions.ToArray(),
            gameResults = games.ToArray(),
            abnormalEvents = Array.Empty<string>()
        });
    }

    private string BuildCoachResultJson()
    {
        bool hasGameMeasurement = gameMeasurement != null;
        bool hasCompletePoseEvidence =
            (coachMeasurement == null || coachMeasurement.IsAcceptable) &&
            (!hasGameMeasurement || gameMeasurement.IsAcceptable);
        List<ActionResultPayload> actions = new List<ActionResultPayload>();
        List<GameResultPayload> games = new List<GameResultPayload>();
        foreach (PlannedAction action in startPayload.trainingPlan.recommendedActions)
        {
            string mode = ResolveMode(action);
            if (mode == "game" && finalGameOwned && finalGamePreview) continue;
            ModeMeasurement measurement = mode == "coach"
                ? coachMeasurement
                : gameMeasurement ?? CreateUnavailableMeasurement("game");
            actions.Add(BuildActionResult(action, mode, measurement));
            if (mode == "game" && gameMeasurement != null &&
                (measurement.finalResult == null || measurement.finalResult.Available))
            {
                games.Add(BuildGameResult(action, measurement));
            }
        }

        int overallScore = coachMeasurement.averageScore;
        int rawOverallScore = coachMeasurement.rawAverageScore;
        if (hasGameMeasurement)
        {
            overallScore = CombineModeScores(
                coachMeasurement.averageScore,
                gameMeasurement.averageScore);
            rawOverallScore = CombineModeScores(
                coachMeasurement.rawAverageScore,
                gameMeasurement.rawAverageScore);
        }

        ResultPayload result = new ResultPayload
        {
            sessionId = startPayload.sessionId,
            userId = startPayload.userId,
            requestToken = startPayload.requestToken,
            prescriptionOrderId = SpineRecovery.App.AppBootstrap.Instance?.Training.CurrentPlan?.prescriptionOrderId ?? 0,
            createdAt = DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture),
            // The envelope carries a usable result record. timelineStatus carries
            // whether the playback itself completed or was stopped early.
            status = CoachTimelineStatusToWire(coachTimelineStatus),
            endReason = CoachEndReasonToWire(coachEndReason),
            detailStatus = hasCompletePoseEvidence
                ? MeasuredDetail
                : coachMeasurement.trackingQuality == "unavailable"
                    ? MissingDetail
                    : ScoreSummaryDetail,
            dataOrigin = CoachOrigin,
            timelineStatus = CoachTimelineStatusToWire(coachTimelineStatus),
            trackingQuality = coachMeasurement.trackingQuality,
            completed = coachTimelineStatus == CoachTimelineStatus.Completed,
            simulated = false,
            durationSeconds = TotalMeasuredDuration(),
            overallScore = overallScore,
            rawOverallScore = rawOverallScore,
            scoreMappingVersion = ScoreMappingVersion,
            actionResults = actions.ToArray(),
            gameResults = games.ToArray(),
            abnormalEvents = new string[0]
        };
        return JsonUtility.ToJson(result);
    }

    private static ModeMeasurement CreateUnavailableMeasurement(string level)
    {
        return new ModeMeasurement
        {
            level = level,
            trackingQuality = "unavailable",
            durationSeconds = 0,
            scoreSampleCount = 0,
            completedRepetitions = 0,
            averageScore = 0,
            rawAverageScore = 0,
            bestScore = 0,
            rawBestScore = 0
        };
    }

    private static string CoachTimelineStatusToWire(CoachTimelineStatus status)
    {
        switch (status)
        {
            case CoachTimelineStatus.Completed:
                return "completed";
            case CoachTimelineStatus.EndedEarly:
                return "ended_early";
            case CoachTimelineStatus.SafetyStopped:
                return "safety_stopped";
            default:
                return "interrupted";
        }
    }

    private static string CoachEndReasonToWire(CoachEndReason reason)
    {
        switch (reason)
        {
            case CoachEndReason.NormalCompletion:
                return "NORMAL_COMPLETION";
            case CoachEndReason.UserEnded:
                return "USER_ENDED";
            case CoachEndReason.HeadsetDisconnected:
                return "HEADSET_DISCONNECTED";
            case CoachEndReason.SafetyStop:
                return "SAFETY_STOP";
            default:
                return "TECHNICAL_ERROR";
        }
    }

    private ActionResultPayload BuildActionResult(
        PlannedAction action,
        string mode,
        ModeMeasurement measurement)
    {
        int planned = SafeRepetitionProduct(action.sets, action.reps);
        bool countTargets = mode == "coach" && (action.actionId == "spine_relax_coach" ||
            TrainingActionCatalog.LessonForVariant(TrainingActionCatalog.Find(action.actionId)?.Coach, action.movementVariant) != null);
        return new ActionResultPayload
        {
            actionId = action.actionId,
            actionName = action.actionName,
            overallScore = measurement.averageScore,
            rawOverallScore = measurement.rawAverageScore,
            trainingMode = mode,
            prescriptionItemId = action.prescriptionItemId,
            prescriptionPosition = action.prescriptionPosition,
            prescriptionModeCompleted = mode == "coach" ? coachOutcomeSet &&
                coachTimelineStatus == CoachTimelineStatus.Completed : unifiedSession ? prescriptionGameCompleted :
                    measurement.finalResult != null && measurement.finalResult.Finished && !measurement.finalResult.Preview,
            prescriptionModeSkipped = mode == "coach" ? prescriptionCoachSkipped : prescriptionGameSkipped,
            plannedRepetitions = planned,
            completedRepetitions = mode == "game" && prescriptionGameCompleted && action.prescriptionItemId > 0
                ? planned : measurement.completedRepetitions,
            durationSeconds = measurement.durationSeconds,
            averageScore = measurement.averageScore,
            rawAverageScore = measurement.rawAverageScore,
            bestScore = measurement.bestScore,
            rawBestScore = measurement.rawBestScore,
            scoreSampleCount = measurement.scoreSampleCount,
            scoreAvailable = measurement.finalResult?.Available ?? measurement.finalGameAssessment?.CanPublish ?? measurement.gameAssessment?.HasAssessment ?? measurement.HasScoreSummary,
            trackingQuality = measurement.trackingQuality,
            timelineStatus = coachOutcomeSet
                ? CoachTimelineStatusToWire(coachTimelineStatus)
                : string.Empty,
            scoreMappingVersion = measurement.MappingVersion,
            minimumUserMotionDegrees = measurement.userMotionDegrees,
            minimumCoachMotionDegrees = measurement.coachMotionDegrees,
            metrics = new MetricPayload(),
            metricsAvailable = false,
            warnings = new WarningPayload[0],
            // Timeline completion controls navigation. A new lesson passes only after its full dose.
            passed = action.actionId == "spine_relax_game" ? prescriptionGameCompleted :
                measurement.IsAcceptable && (!countTargets || measurement.completedRepetitions >= planned),
            cheatingDetected = false
        };
    }

    private GameResultPayload BuildGameResult(PlannedAction action, ModeMeasurement measurement)
    {
        string actionId = action.actionId ?? string.Empty;
        string baseId = actionId.EndsWith("_game", StringComparison.Ordinal)
            ? actionId.Substring(0, actionId.Length - "_game".Length)
            : actionId;
        return new GameResultPayload
        {
            playedGameId = measurement.playedGameId,
            plannedRepetitions = measurement.finalResult?.Planned ?? measurement.finalGameAssessment?.Planned ?? measurement.gameAssessment?.Planned ?? SafeRepetitionProduct(action.sets, action.reps),
            trackingCoverage = measurement.finalResult?.Coverage ?? measurement.finalGameAssessment?.Coverage ?? measurement.gameAssessment?.Coverage ?? 0f,
            creditedSeconds = (float)(measurement.finalResult?.ValidHold ?? measurement.gameAssessment?.CreditedSeconds ?? 0),
            targetSeconds = (float)(measurement.finalResult?.TargetHold ?? measurement.gameAssessment?.TargetSeconds ?? 0),
            assessmentAvailable = measurement.finalResult?.Available ?? measurement.finalGameAssessment?.CanPublish ?? measurement.gameAssessment?.HasAssessment ?? measurement.HasScoreSummary,
            gameId = baseId + "_challenge",
            gameName = string.IsNullOrWhiteSpace(action.actionName)
                ? "Dead Bug Challenge"
                : action.actionName,
            score = measurement.averageScore,
            averageScore = measurement.averageScore,
            rawAverageScore = measurement.rawAverageScore,
            bestScore = measurement.bestScore,
            rawBestScore = measurement.rawBestScore,
            scoreSampleCount = measurement.scoreSampleCount,
            completedRepetitions = measurement.completedRepetitions,
            scoreMappingVersion = measurement.MappingVersion,
            level = measurement.level,
            durationSeconds = measurement.durationSeconds
        };
    }

    private static int CombineModeScores(int coachScore, int gameScore)
    {
        return FormalActionScoreMappingSettings.RoundForDisplay(
            coachScore * CoachModeWeight +
            gameScore * GameModeWeight);
    }

    private static int SafeRepetitionProduct(int sets, int repetitionsPerSet)
    {
        long total = (long)Mathf.Max(0, sets) * Mathf.Max(0, repetitionsPerSet);
        return total > int.MaxValue ? int.MaxValue : (int)total;
    }

    private int TotalMeasuredDuration()
    {
        int duration = 0;
        if (coachMeasurement != null)
        {
            duration += coachMeasurement.durationSeconds;
        }

        if (gameMeasurement != null)
        {
            duration += gameMeasurement.durationSeconds;
        }

        return Mathf.Max(0, duration);
    }

    private PlannedAction FindPlannedAction(string mode)
    {
        if (!HasValidStartPayload())
        {
            return null;
        }

        foreach (PlannedAction action in startPayload.trainingPlan.recommendedActions)
        {
            if (ResolveMode(action) == mode)
            {
                return action;
            }
        }

        return null;
    }

    private bool HasValidStartPayload()
    {
        if (startPayload == null || startPayload.protocolVersion != ProtocolVersion ||
            startPayload.messageType != StartMessage ||
            string.IsNullOrWhiteSpace(startPayload.sessionId) ||
            string.IsNullOrWhiteSpace(startPayload.userId) ||
            (!unifiedSession && (string.IsNullOrWhiteSpace(startPayload.requestToken) ||
            startPayload.callback == null || startPayload.callback.packageName != MobilePackage ||
            startPayload.callback.action != ResultAction)) ||
            startPayload.trainingPlan == null ||
            startPayload.trainingPlan.recommendedActions == null ||
            startPayload.trainingPlan.recommendedActions.Length != 2)
        {
            return false;
        }

        bool hasCoach = false;
        bool hasGame = false;
        foreach (PlannedAction action in startPayload.trainingPlan.recommendedActions)
        {
            if (action == null || string.IsNullOrWhiteSpace(action.actionId) ||
                action.sets < 1 || action.sets > 20 || action.reps < 1 || action.reps > 100)
            {
                return false;
            }

            string mode = ResolveMode(action);
            if (mode == "coach")
            {
                if (hasCoach)
                {
                    return false;
                }

                hasCoach = true;
            }
            else if (mode == "game")
            {
                if (hasGame)
                {
                    return false;
                }

                hasGame = true;
            }
            else
            {
                return false;
            }
        }

        return hasCoach && hasGame;
    }

    private bool IsMaleSession()
    {
        return HasValidStartPayload() &&
            string.Equals(
                startPayload.userProfile != null ? startPayload.userProfile.gender : null,
                "male",
                StringComparison.OrdinalIgnoreCase);
    }

    private static string ResolveMode(PlannedAction action)
    {
        string searchable = ((action != null ? action.arTaskType : null) + " " +
            (action != null ? action.actionId : null)).ToLowerInvariant();
        if (searchable.Contains("coach"))
        {
            return "coach";
        }

        if (searchable.Contains("game"))
        {
            return "game";
        }

        return string.Empty;
    }

    private void ReadStartPayloadFromAndroidIntent()
    {
        if (unifiedSession || SpineRecovery.App.AppBootstrap.Instance != null) return;
#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            using (AndroidJavaClass unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (AndroidJavaObject activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
            using (AndroidJavaObject intent = activity.Call<AndroidJavaObject>("getIntent"))
            {
                string json = intent.Call<string>("getStringExtra", PayloadExtra);
                if (string.IsNullOrWhiteSpace(json) || json == lastAcceptedLaunchJson)
                {
                    return;
                }

                int intentProtocolVersion = intent.Call<int>(
                    "getIntExtra",
                    ProtocolVersionExtra,
                    -1);
                AcceptMobileLaunch(json, intentProtocolVersion);
            }
        }
        catch (Exception error)
        {
            Debug.LogError($"[SpineFlow] Failed to read the mobile start payload: {error}", this);
        }
#endif
    }

    private void AcceptMobileLaunch(string json, int intentProtocolVersion)
    {
        lastAcceptedLaunchJson = json;
        StartPayload candidate;
        try
        {
            candidate = JsonUtility.FromJson<StartPayload>(json);
        }
        catch (Exception error)
        {
            Debug.LogError($"[SpineFlow] Invalid mobile start JSON: {error}", this);
            return;
        }

        if (candidate == null)
        {
            Debug.LogError("[SpineFlow] Mobile start payload is empty.", this);
            return;
        }

        startPayload = candidate;
        if (!HasValidStartPayload())
        {
            Debug.LogError(
                "[SpineFlow] Mobile start payload failed validation; staying in the current scene.",
                this);
            return;
        }

        if (intentProtocolVersion != -1 && intentProtocolVersion != ProtocolVersion)
        {
            Debug.LogError(
                $"[SpineFlow] Unsupported Intent protocol version {intentProtocolVersion}.",
                this);
            return;
        }

        ResetMeasurementsForNewSession();
        string requestedScene = ResolveSceneForMobileSession(startPayload.targetScene?.Trim());
        string recommendedCoachScene = ResolveCoachSceneFromAction(
            FindPlannedAction("coach"));
        string targetScene = requestedScene;
        if (!string.IsNullOrEmpty(recommendedCoachScene) &&
            (string.IsNullOrEmpty(requestedScene) ||
             IsBuiltInCoachScene(requestedScene)))
        {
            targetScene = recommendedCoachScene;
        }

        if (string.IsNullOrEmpty(targetScene))
        {
            targetScene = DefaultCoachSceneName;
        }
        if (!IsSupportedPracticeScene(targetScene))
        {
            Debug.LogError(
                $"[SpineFlow] Unsupported mobile target scene '{startPayload.targetScene}'.",
                this);
            return;
        }

        pendingLaunchScene = targetScene;
        PublishPendingMotionPackage();
        PlannedAction coachAction = FindPlannedAction("coach");
        Debug.Log(
            $"[SpineFlow] Accepted mobile session {startPayload.sessionId}; " +
            $"first scene is {targetScene}; coach volume is " +
            $"{coachAction.sets} sets x {coachAction.reps} reps.",
            this);
        MobileSessionAccepted?.Invoke();
        TryLoadPendingLaunchScene(SceneManager.GetActiveScene().name);
    }

    private static bool IsSupportedPracticeScene(string sceneName)
    {
        return RecordedAlternatingCoachMode.IsRecordedScene(sceneName) || LumbarCoachMode.ForScene(sceneName) != null ||
            string.Equals(sceneName, ActionLibrarySceneName, StringComparison.Ordinal) ||
            string.Equals(sceneName, DeadBugPracticeSceneName, StringComparison.Ordinal) ||
            string.Equals(sceneName, BirdDogPracticeSceneName, StringComparison.Ordinal) ||
            string.Equals(sceneName, HipThrustPracticeSceneName, StringComparison.Ordinal) ||
            string.Equals(sceneName, MaleHipThrustPracticeSceneName, StringComparison.Ordinal) ||
            string.Equals(sceneName, UnifiedPracticeSceneName, StringComparison.Ordinal);
    }

    private static bool IsBuiltInCoachScene(string sceneName)
    {
        return RecordedAlternatingCoachMode.IsRecordedScene(sceneName) || LumbarCoachMode.ForScene(sceneName) != null ||
            string.Equals(sceneName, ActionLibrarySceneName, StringComparison.Ordinal) ||
            string.Equals(sceneName, DeadBugPracticeSceneName, StringComparison.Ordinal) ||
            string.Equals(sceneName, BirdDogPracticeSceneName, StringComparison.Ordinal) ||
            string.Equals(sceneName, HipThrustPracticeSceneName, StringComparison.Ordinal) ||
            string.Equals(sceneName, MaleHipThrustPracticeSceneName, StringComparison.Ordinal);
    }

    private void PublishPendingMotionPackage()
    {
        PracticeSceneInitializer.PendingMotionPackageUri = null;
        PlannedAction[] actions = startPayload?.trainingPlan?.recommendedActions;
        if (actions == null)
        {
            return;
        }

        foreach (PlannedAction action in actions)
        {
            if (action != null && !string.IsNullOrWhiteSpace(action.motionPackageUri))
            {
                PracticeSceneInitializer.PendingMotionPackageUri = action.motionPackageUri.Trim();
                return;
            }
        }
    }

    private void ResetMeasurementsForNewSession()
    {
        DetachFinalGame();LastGameResult=null;finalGameOwned=false;
        coachMeasurement = null;
        coachOutcomeSet = false;
        prescriptionCoachSkipped = false;
        prescriptionGameSkipped = false;
        gameMeasurement = null;
        coachTiming = false;
        gameTiming = false;
        resultSent = false;
        pendingGameLevel = "standard";
        practiceStartConfirmationAcknowledged =
            HasValidStartPayload() &&
            string.Equals(
                PlayerPrefs.GetString(PracticeStartAcknowledgedSessionKey),
                startPayload.sessionId,
                StringComparison.Ordinal);
        cachedMotionPackage = null;
#if UNITY_EDITOR
        editorPracticeConfirmationSessionActive = false;
#endif
        PracticeStartConfirmationReset?.Invoke();
    }

    private void TryLoadPendingLaunchScene(string currentSceneName)
    {
        if (!hasLoadedInitialScene || string.IsNullOrEmpty(pendingLaunchScene))
        {
            return;
        }

        string targetScene = pendingLaunchScene;
        pendingLaunchScene = null;
        if (string.Equals(currentSceneName, targetScene, StringComparison.Ordinal))
        {
            Debug.Log($"[SpineFlow] Mobile launch is already in {targetScene}.", this);
            return;
        }

        if (!Application.CanStreamedLevelBeLoaded(targetScene))
        {
            Debug.LogError(
                $"[SpineFlow] Target scene {targetScene} is missing from Build Settings.",
                this);
            return;
        }

        Debug.Log($"[SpineFlow] Routing {currentSceneName} -> {targetScene}.", this);
        SceneManager.LoadScene(targetScene, LoadSceneMode.Single);
    }
}
