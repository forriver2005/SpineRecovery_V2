using UnityEngine;
using System.Collections.Generic;

/// <summary>Opt-in scoring for the two new scenes. The legacy menu/calibration and transport remain in charge.</summary>
public sealed class HipThrustRuleScoring : MonoBehaviour
{
    [SerializeField] private SideBridgePoseGeometry.SupportSide supportSide = SideBridgePoseGeometry.SupportSide.Left;
    public HipThrustTaikoController transport;
    public DeadBugGamingPoseScorer calibration;
    public SideBridgePoseScoring sideBridge;
    public RecordedActionHoldScoring recordedAction;
    public readonly HipThrustHoldRule Rule = new HipThrustHoldRule();
    public event System.Action HoldHitEntered;
    bool previousHoldHit;
    public bool IsTimedHold => transport!=null&&transport.Hold30Timeline!=null&&!transport.Hold30Timeline.UsesRecordedTiming;
    public bool HoldAccepted => recordedAction!=null?recordedAction.Accepted:
        sideBridge!=null?MatchesSideBridgeCoach():MatchesHipCoach();
    public float Progress { get; private set; }
    public float Quality { get; private set; }
    public bool TargetsReady { get; private set; }
    public bool InputFresh { get; private set; }
    public bool HasMeasurement { get; private set; }
    public float TrackingQuality { get; private set; }
    public float CoachProgress { get; private set; }
    public float MatchedDelay { get; private set; }
    sealed class CoachPoseSample {public double time;public HipThrustHoldGeometry.TargetPose pose;public float progress;}
    readonly List<CoachPoseSample> coachHistory=new List<CoachPoseSample>();
    public float LiveScore => recordedAction!=null?recordedAction.LiveScore:sideBridge!=null?sideBridge.Rule.LiveScore:Rule.LiveScore;
    public float LastRoundBest => recordedAction!=null?recordedAction.LastBest:sideBridge!=null?sideBridge.Rule.LastRoundBest:Rule.LastRoundBest;
    public string Status => !TargetsReady ? "动作参考不可用" :
        recordedAction!=null ? !InputFresh?"等待动作数据":recordedAction.Accepted?"姿势达标 · 有效保持中":recordedAction.Instruction :
        sideBridge!=null&&(calibration==null||!calibration.IsCalibrated)
            ? calibration!=null&&calibration.IsCalibrationBypassed?"流程预览 · 未记录训练成绩":"请先完成动作校准" :
        !InputFresh ? "等待动作数据" :
        sideBridge!=null && !sideBridge.PostureReady ? (sideBridge.RightSupport ? "请保持右侧支撑、肩髋叠放" : "请保持左侧支撑、肩髋叠放") :
        sideBridge!=null ? SideStatus :
        Rule.Phase == HipThrustHoldRule.Stage.Holding ? "保持计分" : "抬起进入保持位后计分";
    string SideStatus => !sideBridge.SupportReady?(sideBridge.RightSupport?"请调整右侧支撑肘和肩髋排列":"请调整左侧支撑肘和肩髋排列"):
        sideBridge.Rule.RoundFinished?"本次已记录 · 跟随下一次示范":
        !sideBridge.Rule.LowConfirmed?"请先回到低位":
        sideBridge.Rule.HoldingCorrectly?"姿势达标 · 有效保持中":
        sideBridge.Rule.Phase==SideBridgeHoldRule.Stage.Lowering?"请完全放下后计次":"请按教练调整抬起幅度和姿势";
    readonly HipThrustHoldGeometry geometry = new HipThrustHoldGeometry();
    internal HipThrustHoldGeometry Geometry => geometry;
    readonly HipThrustHoldGeometry coachGeometry = new HipThrustHoldGeometry();
    AvatarMotionSource motion;
    int lastCounter;
    float lastFrameAt = float.NegativeInfinity;
    readonly RecordedThresholdPose target = new RecordedThresholdPose(ActionThresholds.Hip);
    string level;
    bool supported;
    readonly BridgeWave.WaveHeightFilter sideWave = new BridgeWave.WaveHeightFilter();
    bool externalCoachingMode;
    System.Func<bool> externalHipPredicate;
    System.Func<bool> externalSideBridgePredicate;

    /// <summary>
    /// Lets Coaching use the same public target predicates without requiring
    /// the Taiko transport and its game-scene timeline components.
    /// </summary>
    public void ConfigureExternalCoaching(
        System.Func<bool> hipPredicate,
        System.Func<bool> sideBridgePredicate)
    {
        externalCoachingMode = true;
        externalHipPredicate = hipPredicate;
        externalSideBridgePredicate = sideBridgePredicate;
    }

    public void Begin(string difficulty)
    {
        if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name.StartsWith("SideBridgeOpposite"))
            supportSide = SideBridgePoseGeometry.SupportSide.Right;
        if (sideBridge != null) sideBridge.SetSupportSide(supportSide);
        previousHoldHit=false; Rule.Reset(difficulty); Progress=Quality=MatchedDelay=0; InputFresh=false;coachHistory.Clear();
        sideWave.Reset();
        level=difficulty;
        target.Reset();
        supported=false;
        if (sideBridge==null && recordedAction==null) Rule.UseRecordedTarget();
        if(sideBridge!=null) sideBridge.Begin(difficulty);
        bool continuous=transport.Hold30Timeline!=null&&!transport.Hold30Timeline.UsesRecordedTiming;
        Rule.ContinuousHold=continuous;if(continuous)Rule.SetFullScoreSeconds(transport.Hold30Timeline.PrescribedHoldSeconds);
        motion=FindObjectOfType<AvatarMotionSource>();
        lastCounter=motion!=null?motion.LastPacketframeCounterInFrame:0;
        lastFrameAt=float.NegativeInfinity;
        TargetsReady=recordedAction!=null?recordedAction.Begin(difficulty):CaptureTargets();
        if(!TargetsReady) Debug.LogError(transport.ActionDisplayName+"评分无法采样录制动作的 A/B 参考姿态。",this);
    }

    bool CaptureTargets()
    {
        var animator=transport.CoachAnimator; var timeline=transport.PhaseTimeline;
        if(animator==null || !animator.isHuman || timeline==null) return false;
        if (sideBridge == null)
            return geometry.CaptureTargets(animator, calibration != null ? calibration.UserAnimator : null,
                timeline, transport.RoutineStateName, coachGeometry, Rule.ContinuousHold);

        var state = animator.GetCurrentAnimatorStateInfo(0);
        float speed = animator.speed;
        try { return sideBridge.CaptureTargets(transport); }
        finally { animator.Play(state.fullPathHash, 0, state.normalizedTime); animator.Update(0); animator.speed = speed; }
    }

    // Observe packet freshness even while the transport is paused. Otherwise a
    // packet received early in a long pause could appear newly received on resume.
    void Update() { ObserveInput(); }

    void ObserveInput()
    {
        if(motion==null) motion=FindObjectOfType<AvatarMotionSource>();
        if(motion!=null && motion.LastPacketframeCounterInFrame!=lastCounter)
        { lastCounter=motion.LastPacketframeCounterInFrame; lastFrameAt=Time.unscaledTime; }
    }

    public void Tick(float deltaTime)
    {
        ObserveInput();
        InputFresh=motion!=null && motion.HasFreshFrame && Time.unscaledTime-lastFrameAt<=(sideBridge!=null?.35f:.5f);
        bool valid=TargetsReady && InputFresh && deltaTime>0 && deltaTime<=.1001f && calibration!=null && calibration.IsCalibrated;
        if(recordedAction!=null)
        {
            recordedAction.Tick(deltaTime,valid);HasMeasurement=recordedAction.Measured;
            Progress=recordedAction.Progress;Quality=TrackingQuality=recordedAction.Quality;
            ObserveHoldHit();return;
        }
        if(sideBridge!=null&&TargetsReady)sideBridge.UpdateReference();
        Progress=Quality=TrackingQuality=CoachProgress=0;HasMeasurement=supported=false;
        if(valid)
        {
            if(sideBridge!=null)
            {
                valid=sideBridge.Evaluate(calibration.UserAnimator,out float progress,out float quality,deltaTime);
                HasMeasurement=valid;
                // Only the two 5-IMU dynamic scenes supply SideWave. Leave
                // timed holds, coaching, legacy input and the target gate alone.
                var source = FiveImuVmcSession.BridgeSource(calibration.UserAnimator);
                Progress = valid && sideBridge.PostureReady && source?.SideWave != null
                    ? sideWave.Read(source, progress, Time.frameCount, deltaTime) : progress;
                Quality=quality;
                TrackingQuality=sideBridge.TrackingQuality;
            }
            else
            {
                valid=geometry.TryMeasurePose(calibration.UserAnimator,out var pose);
                HasMeasurement=valid;
                valid=valid&&HipThrustHoldGeometry.HasSupineSupport(pose,geometry.holdTarget);
                float measuredProgress=0;
                valid=valid&&target.Sample(calibration.UserAnimator,level,out measuredProgress);
                HasMeasurement=supported=valid;
                if(valid)
                {
                    geometry.CalibrateGameHeight(calibration.UserAnimator, pose);
                    Progress=Mathf.Clamp01(measuredProgress); Quality=geometry.CalculatePoseQuality(pose,geometry.holdTarget,true);
                    if(geometry.TryMeasurePose(transport.CoachAnimator,out var expected))
                    {
                        double now=transport.Elapsed;
                        coachHistory.Add(new CoachPoseSample{time=now,pose=expected,progress=coachGeometry.CalculateProgress(expected)});
                        while(coachHistory.Count>1&&(coachHistory[0].time<now-TrainingScoringTolerance.MaximumResponseDelay||coachHistory.Count>160))coachHistory.RemoveAt(0);
                        float bestObjective=float.NegativeInfinity,previousDelay=MatchedDelay;
                        foreach(var sample in coachHistory)
                        {
                            float difference=Mathf.Abs(Progress-sample.progress),delay=(float)(now-sample.time);
                            if(delay<0||delay>TrainingScoringTolerance.MaximumResponseDelay)continue;
                            float quality=Mathf.Min(100*(1-Mathf.InverseLerp(.12f,.5f,difference)),geometry.CalculatePoseQuality(pose,sample.pose,false));
                            float objective=quality-100*Mathf.Max(0,difference-.05f)-2*Mathf.Abs(delay-previousDelay);
                            if(objective>bestObjective){bestObjective=objective;TrackingQuality=quality;CoachProgress=sample.progress;MatchedDelay=delay;}
                        }
                    }
                }
            }
        }
        if(sideBridge!=null)
        {
            if(!HasMeasurement||!TargetsReady||!InputFresh||calibration==null||!calibration.IsCalibrated)sideBridge.InvalidateInput();
            if (!valid || !sideBridge.PostureReady) sideWave.Reset();
            sideBridge.Step(Progress,Quality,deltaTime,valid);
        }
        else
        {
            float eligible=-1;
            if(Rule.ContinuousHold&&transport.Hold30Timeline!=null)
            {
                var reps=transport.Hold30Timeline.Repetitions;int index=0;
                for(int i=1;i<reps.Length&&transport.Elapsed>=reps[i].start;i++)index=i;
                var rep=reps[index];
                eligible=(float)System.Math.Max(0,System.Math.Min(transport.Elapsed,rep.lower)-System.Math.Max(transport.Elapsed-deltaTime,rep.top));
            }
            float holdQuality=supported && Progress>=ActionThresholds.Target ? Quality : 0;
            Rule.Step(Progress,holdQuality,deltaTime,valid,eligible);
        }
        ObserveHoldHit();
    }
    void ObserveHoldHit()
    {
        bool hit=false;
        if(IsTimedHold && (recordedAction==null||!recordedAction.IsLimbAction))
            foreach(var rep in transport.AssessmentRepetitions())
                if(transport.Elapsed>=rep.top&&transport.Elapsed<rep.lower){hit=HoldAccepted;break;}
        if(hit&&!previousHoldHit)HoldHitEntered?.Invoke();
        previousHoldHit=hit;
    }
    public void BreakContinuity()
    {
        previousHoldHit=false;
        sideWave.Reset();
        recordedAction?.BreakContinuity();
        Rule.BreakContinuity();
        if (sideBridge != null) sideBridge.Rule.BreakContinuity();
    }

    public bool MatchesHipCoach() => externalCoachingMode
        ? externalHipPredicate != null && externalHipPredicate()
        : recordedAction != null ? recordedAction.Matches
        : sideBridge==null&&TargetsReady&&InputFresh&&HasMeasurement&&calibration!=null&&calibration.IsCalibrated&&
        supported && Progress>=ActionThresholds.Target;

    public bool MatchesReturn() => recordedAction != null ? recordedAction.Matches :
        TargetsReady && InputFresh && HasMeasurement && calibration != null && calibration.IsCalibrated &&
        (sideBridge != null ? sideBridge.PostureReady && Progress <= sideBridge.Rule.LowProgress :
            supported && Progress <= (level == "simple" ? .10f : level == "hard" ? .18f : .15f));

    public bool MatchesSideBridgeCoach() => externalCoachingMode
        ? externalSideBridgePredicate != null && externalSideBridgePredicate()
        : sideBridge!=null && TargetsReady && InputFresh && HasMeasurement && calibration!=null && calibration.IsCalibrated &&
        sideBridge.Matches(calibration.UserAnimator,transport.CoachAnimator);

    public string Result(int demonstrated) => sideBridge!=null
        ? $"示范结束  {demonstrated} 次{transport.ActionDisplayName}\n实际合格 {sideBridge.Rule.QualifiedRounds}/{demonstrated} 次 · 完整往返 {sideBridge.Rule.CompletedRounds} 次\n有效保持累计 {sideBridge.Rule.TotalValidHoldSeconds:0.0} 秒\n最高保持分 {sideBridge.Rule.SessionBest:0}/100（不代表处方已完成）"
        : $"训练完成  示范 {demonstrated} 次{transport.ActionDisplayName}\n最高 {Rule.SessionBest:0} / 100　上轮 {Rule.LastRoundBest:0}\n识别往返 {Rule.CompletedRounds} 次";
}
