using System;
using System.Collections.Generic;
using SpineRecovery.App;
using UnityEngine;

// Game-only adapter. The frozen phone prescription and its navigation remain authoritative.
[DefaultExecutionOrder(900)]
public sealed class PrescriptionGameSets : MonoBehaviour
{
    const float ReportSeconds = 5f;
    float reportRemaining = ReportSeconds;
    public float AutoContinueRemaining => Mathf.Max(reportRemaining, RestRemaining);
    public float RestSeconds { get; private set; }
    public GameWorkoutScene Game { get; private set; }
    public int Sets { get; private set; }
    public int Reps { get; private set; }
    public int CompletedSets { get; private set; }
    public int CurrentSet => Mathf.Min(Sets, CompletedSets + 1);
    public bool Finished => CompletedSets == Sets;
    internal bool IsSettling => completionSeen;
    public float RestRemaining { get; private set; }
    public bool CanStart => !Finished && RestRemaining <= 0 && !running && !completionSeen;
    public bool CanContinue => Finished && RestRemaining <= 0 && !leaving;
    public FinalTrainingScore TotalScore { get; } = new FinalTrainingScore();
    readonly List<FinalTrainingScore> settled = new List<FinalTrainingScore>();
    bool running, completionSeen, sawUnfinished, bound, leaving, background;
    int completedReps;
    double lastTick;
    HipThrustHoldGeometry bridge;
    Animator bridgePatient;

    internal static void Attach(GameWorkoutScene game)
    {
        if (AppBootstrap.Instance?.Training.IsV2Prescription != true) return;
        var volume = SpineFlowTrainingSession.GetPlannedTrainingVolume("game", 1, 1);
        var adapter = game.gameObject.AddComponent<PrescriptionGameSets>();
        adapter.Game = game; adapter.Sets = volume.sets; adapter.Reps = volume.repetitionsPerSet;
        adapter.RestSeconds = AppBootstrap.Instance.Training.CurrentPrescriptionRestSeconds;
        adapter.lastTick = Time.realtimeSinceStartupAsDouble;
        game.PrescriptionSets = adapter;
        if (adapter.Sets > 1 && FiveImuVmcSession.ActionForScene(game.gameObject.scene.name) == "hipthrust")
        {
            adapter.bridge = game.bridgeWave != null ? game.bridgeWave.input.Geometry : game.taiko.RuleScoring.Geometry;
            adapter.bridgePatient = game.bridgeWave != null ? game.bridgeWave.input.patient : game.scorer.UserAnimator;
        }
    }

    // Only game consumers use this; coach dose and the original prescription stay intact.
    public static SpineFlowTrainingVolume GameVolume(int fallbackSets = 1, int fallbackReps = 1)
    {
        var volume = SpineFlowTrainingSession.GetPlannedTrainingVolume("game", fallbackSets, fallbackReps);
        return AppBootstrap.Instance?.Training.IsV2Prescription == true
            ? new SpineFlowTrainingVolume(1, volume.repetitionsPerSet) : volume;
    }

    internal void Started()
    {
        if (!CanStart) return;
        running = true; completionSeen = sawUnfinished = false;
        if (!bound)
        {
            SpineFlowTrainingSession.BeginFinalGameTraining(TotalScore, Game.actionId,
                Game.menu.SelectedDifficultyKey, false);
            bound = true;
        }
    }
    internal void Completed(int repetitions)
    {
        if (!running || completionSeen) return;
        completedReps = repetitions;
        completionSeen = true;
    }
    internal void CancelAttempt()
    {
        if (!running || completionSeen) return;
        running = false; sawUnfinished = false;
        TotalScore.Combine(settled, null);
    }
    void LateUpdate()
    {
        double now = Time.realtimeSinceStartupAsDouble;
        float dt = (float)Math.Max(0, now - lastTick); lastTick = now;
        if (Game.IsPaused) return;
        if (Finished || RestRemaining > 0) UpdateBreak(dt);
        if (bridge != null && !Finished && RestRemaining <= 0 && !background &&
            (Game.bridgeWave != null
                ? Game.bridgeWave.State == BridgeWave.BridgeWaveFollowController.RunState.Countdown
                : running && !Game.taiko.IsRunning && !completionSeen))
            bridge.ObservePreparation(bridgePatient, CompletedSets);
        if (!running) return;
        var score = Game.FinalScore;
        if (score == null || score.Planned == 0) return;
        if (!score.Finished) sawUnfinished = true;
        if (!sawUnfinished) return;
        TotalScore.Combine(settled, score);
        if (!completionSeen || !score.Finished) return;
        if (completedReps != Reps || score.Planned != Reps)
        {
            Debug.LogError("Prescription set count does not match the doctor's dose.");
            running = false; completionSeen = false; return;
        }
        settled.Add(score.Snapshot());
        CompletedSets++;
        running = completionSeen = false;
        TotalScore.Combine(settled, null);
        RestRemaining = !Finished || AppBootstrap.Instance.Training.RestAfterCurrentPrescriptionStep ? RestSeconds : 0;
        lastTick = now;
        if (Finished)
        {
            // Exactly one settled event for the whole phone game step, not one per set.
            TotalScore.Finish();
            SpineFlowTrainingSession.MarkPrescriptionGameCompleted(Sets * Reps);
        }
        if (RestRemaining <= 0 && !Finished) EndRest();
    }
    void UpdateBreak(float dt)
    {
        if (leaving || background || AppBootstrap.Instance?.Training.CanAutoAdvance != true) return;
        // Show the report during prescribed rest rather than adding a second delay.
        if (Finished) reportRemaining = Mathf.Max(0, reportRemaining - dt);
        if (RestRemaining > 0)
        {
            RestRemaining = Mathf.Max(0, RestRemaining - dt);
            if (RestRemaining <= 0) EndRest();
        }
        if (Finished && AutoContinueRemaining <= 0) Continue();
    }
    public void SkipRest()
    {
        if (RestRemaining <= 0 || leaving) return;
        EndRest();
    }
    void EndRest()
    {
        RestRemaining = 0;
        if (Finished) return;
        Game.StopTraining();
        Game.PrepareMenu(AppBootstrap.Instance.Training.CurrentPrescriptionDifficulty);
    }
    internal void Continue()
    {
        if (!CanContinue || !SpineFlowTrainingSession.CurrentPrescriptionGameCompleted ||
            AppBootstrap.Instance?.Training.CanAutoAdvance != true) return;
        leaving = true;
        AppBootstrap.Instance.Training.ContinuePrescription();
    }
    void OnApplicationPause(bool paused) { background = paused; lastTick = Time.realtimeSinceStartupAsDouble; }
    void OnApplicationFocus(bool focused) { lastTick = Time.realtimeSinceStartupAsDouble; }
    void OnDestroy() => SpineFlowTrainingSession.ReleaseFinalGameTraining(TotalScore);
}
