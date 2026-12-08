using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Observes existing training clocks and poses; does not drive animation,
/// HIT, vibration, phase transitions or the prescription executor.</summary>
[DefaultExecutionOrder(250)]
public sealed partial class GameTrainingAssessment : MonoBehaviour
{
    // Legacy diagnostic measurements; all end-of-game views use FinalScore (v2).
    public TrainingQualitySummary Summary { get; } = new TrainingQualitySummary();
    public bool IsCollecting { get; private set; }
    public bool IsFinished { get; private set; }
    public GameWorkoutScene Entry { get; private set; }
    HipThrustHold30Timeline.Repetition[] bridgePlan;
    TrainingBridgeAttempt[] bridgeAttempts;
    AvatarMotionSource motion;
    int lastPacket,segmentIndex=-1;
    int validSamples;
    float lastPacketTime=float.NegativeInfinity;
    double segmentDuration,segmentObserved,segmentQualified,endpointGood,endpointConfirmedAt;
    bool segmentUp,finishing;
    double finishElapsed;
    bool[] qualifiedPhases;
    readonly List<PendingEndpoint> pendingEndpoints=new List<PendingEndpoint>();
    sealed class PendingEndpoint
    {
        public int phase;public RhythmMovementRange reference;public RhythmBodyTarget first,second;
        public bool up;public Vector2 minimum;public double elapsed,good;
    }
    RhythmBodyTarget first,second;
    bool hasTargets;
    RhythmMovementRange movementRange;
    Vector2[] minimumMotion,maximumMotion;
    public float EndpointQuality(RhythmBodyTarget target)=>movementRange!=null?movementRange.EndpointQuality(Entry.scorer,target):0;
    public RhythmMovementRange CaptureHitReference()=>movementRange?.CaptureReference();
    float Threshold => GameDifficultyPolicy.FollowingThreshold(Entry.menu.SelectedDifficultyKey);
    Vector2 EndpointMinimums => new Vector2(GameDifficultyPolicy.MinimumExtension(Entry.menu.SelectedDifficultyKey,first),
        GameDifficultyPolicy.MinimumExtension(Entry.menu.SelectedDifficultyKey,second));

    public void Initialize(GameWorkoutScene entry)
    {
        Entry=entry;
        if(entry.rhythm!=null)entry.rhythm.NoteResolved+=RecordNoteHit;

        gameObject.AddComponent<TrainingResultView>().Initialize(this);
        if(entry.taikoNightAction!=null)entry.taikoNightAction.Assessment=this;
        else if(entry.taiko!=null)entry.taiko.Assessment=this;
        else
        {
            entry.coach.ScoringSessionStarted+=BeginRhythm;
            entry.coach.SegmentPlaybackStarted+=BeginSegment;
            entry.coach.ScoringCheckpointStarted+=EndSegment;
            entry.coach.ScoringSessionCompleted+=RequestFinish;
        }
    }

    void RecordNoteHit(RhythmNoteResult result) => FinalScore.RecordHit(result.IsHit);

    void OnDestroy()
    {
        if(Entry==null)return;
        if(Entry.rhythm!=null)Entry.rhythm.NoteResolved-=RecordNoteHit;

        if(Entry.taikoNightAction!=null)Entry.taikoNightAction.Assessment=null;
        else if(Entry.taiko!=null)Entry.taiko.Assessment=null;
        else if(Entry.coach!=null)
        {
            Entry.coach.ScoringSessionStarted-=BeginRhythm;
            Entry.coach.SegmentPlaybackStarted-=BeginSegment;
            Entry.coach.ScoringCheckpointStarted-=EndSegment;
            Entry.coach.ScoringSessionCompleted-=RequestFinish;
        }
    }

    void ResetInput()
    {
        motion=FindObjectOfType<AvatarMotionSource>();
        lastPacket=motion!=null?motion.LastPacketframeCounterInFrame:0;
        lastPacketTime=float.NegativeInfinity;IsCollecting=true;IsFinished=false;
        validSamples=0;
    }

    // Observe input during pauses too: an old packet must never become fresh on resume.
    void Update()
    {
        if(Entry.taikoNightAction!=null)return;
        if(motion==null)motion=FindObjectOfType<AvatarMotionSource>();
        if(motion!=null && motion.LastPacketframeCounterInFrame!=lastPacket)
        {lastPacket=motion.LastPacketframeCounterInFrame;lastPacketTime=Time.unscaledTime;}
        if(IsCollecting && Entry.menu.IsTrainingMenuVisible)IsCollecting=false;
        if(IsCollecting && Entry.taiko!=null && Entry.taiko.IsPaused && bridgeAttempts!=null)
            foreach(var attempt in bridgeAttempts)attempt.BreakContinuity();
        if(IsCollecting&&Entry.taiko==null&&Entry.coach.IsActionPaused){pendingEndpoints.Clear();endpointGood=0;}
        if(IsCollecting && (Entry.taiko!=null?Entry.taiko.IsPaused:Entry.coach.IsActionPaused))FinalScore.BreakContinuity();
    }
    bool Fresh => Entry.scorer!=null && Entry.scorer.IsCalibrated && motion!=null &&
        motion.HasFreshFrame && Time.unscaledTime-lastPacketTime<=.5f;

    public void BeginTaiko(int count, Vector3 phases, float target, string difficulty)
    {
        ResetInput();minimumMotion=maximumMotion=null;
        var durations=new double[count];var targets=new double[count];var following=new double[count];
        for(int i=0;i<count;i++)
        {durations[i]=phases.x+phases.y+phases.z;targets[i]=target;following[i]=phases.x+phases.z;}
        Summary.Reset(durations,targets,true,false,GameDifficultyPolicy.FollowingThreshold(difficulty),following);
    }

    public void ObserveTaiko(int index,float seconds,bool tracked,float quality,float following)
    {
        if(!IsCollecting)return;
        bool usable=tracked&&seconds>0&&seconds<=.1001f;
        if(usable)validSamples++;
        Summary.Observe(index,seconds,usable,quality,usable&&quality>=Summary.Threshold,following);
    }

    public void RecordTaikoRound(int index,float hold,float target)
    {
        if(IsCollecting)Summary.RecordDose(index,hold,hold,true,hold+.0001f>=target);
    }

    public void CancelTaiko() { IsCollecting=false;IsFinished=false; }

    public void BeginBridge()
    {
        ResetInput();bridgePlan=Entry.taiko.AssessmentRepetitions();
        bridgeAttempts=new TrainingBridgeAttempt[bridgePlan.Length];
        var durations=new double[bridgePlan.Length];var targets=new double[bridgePlan.Length];
        var following=new double[bridgePlan.Length];
        bool continuous=Entry.taiko.Hold30Timeline!=null&&!Entry.taiko.Hold30Timeline.UsesRecordedTiming;
        var rules=Entry.taiko.RuleScoring;
        for(int i=0;i<bridgePlan.Length;i++)
        {
            var rep=bridgePlan[i];durations[i]=rep.end-rep.start;
            following[i]=(rep.top-rep.start)+(rep.end-rep.lower);
            targets[i]=rules!=null && rules.sideBridge!=null && !continuous && rules.TargetsReady
                ? rules.sideBridge.RecordedHoldTargets[rep.cycle] : rep.lower-rep.top;
            bridgeAttempts[i]=new TrainingBridgeAttempt();
        }
        Summary.Reset(durations,targets,true,continuous,Threshold,following);
        FinalBeginBridge(continuous);
        ResetMotionEvidence();
    }

    public void ObserveBridge(float deltaTime)
    {
        if(!IsCollecting||Entry.taiko.IsPaused||bridgePlan==null)return;
        FinalObserveBridge(deltaTime);
        var rules=Entry.taiko.RuleScoring;
        double now=Entry.taiko.Elapsed,dt=Math.Max(0,deltaTime),before=now-dt;
        bool tracked=rules!=null && rules.HasMeasurement && rules.InputFresh && Entry.scorer.IsCalibrated &&
            motion!=null && motion.LastBonePacketCounterInFrame>0;
        // A stalled rendering frame cannot manufacture seconds of patient evidence.
        // Its elapsed time remains in the denominator, but no pose is extrapolated.
        bool usable=tracked && dt<=.1001;
        if (usable) validSamples++;
        float quality=rules!=null?rules.TrackingQuality:0;
        for(int i=0;i<bridgePlan.Length;i++)
        {
            var rep=bridgePlan[i];
            double overlap=Math.Max(0,Math.Min(now,rep.end)-Math.Max(before,rep.start));
            double holding=Math.Max(0,Math.Min(now,rep.lower)-Math.Max(before,rep.top));
            if(overlap>0)
            {
                Summary.Observe(i,overlap,usable,quality,usable&&quality>=Threshold,Math.Max(0,overlap-holding));
                if(usable)ObserveMotion(i,new Vector2(rules.Progress,rules.Progress));
            }
        }
        if(rules==null)return;
        int index=0;
        for(int i=1;i<bridgePlan.Length&&now>=bridgePlan[i].start;i++)index=i;
        if(bridgePlan.Length==0)return;
        if(rules.recordedAction!=null)
        {
            var actionHold=rules.recordedAction;
            Summary.RecordDose(index,actionHold.ValidSeconds,actionHold.LongestSeconds,now>=bridgePlan[index].end,
                TrainingScoringTolerance.HoldQualified(actionHold.ValidSeconds,Summary.Repetitions[index].targetSeconds,true));
            return;
        }
        if(rules.sideBridge!=null)
        {
            var rule=rules.sideBridge.Rule;
            double credit=Summary.IsContinuous?rule.BestContinuousSeconds:rule.RoundValidHoldSeconds;
            if(rule.RoundFinished)credit=rule.LastRoundHoldSeconds;
            double longest=rule.BestContinuousSeconds;
            // The delivery state machine owns both live and settled hold time.
            // A second threshold-based observer could disagree after a brief
            // calibration wobble or count time rejected for instability.
            Summary.RecordDose(index,credit,longest,rule.RoundFinished,
                TrainingScoringTolerance.HoldQualified(credit,Summary.Repetitions[index].targetSeconds,Summary.IsContinuous));
            return;
        }
        var p=bridgePlan[index];var attempt=bridgeAttempts[index];
        // Dynamic holds follow the same bounded lag as pose matching; fixed
        // 30-second instructions keep their original, unshifted hold window.
        double delay=Summary.IsContinuous?0:rules.MatchedDelay;
        double hold=Math.Max(0,Math.Min(now-delay,p.lower)-Math.Max(before-delay,p.top));
        float low=Entry.menu.SelectedDifficultyKey=="simple"?.10f:Entry.menu.SelectedDifficultyKey=="hard"?.18f:.15f;
        bool good=usable&&quality>=Threshold&&Mathf.Abs(rules.Progress-rules.CoachProgress)<=GameDifficultyPolicy.BridgeProgressTolerance(Entry.menu.SelectedDifficultyKey);
        attempt.Step(dt,hold,usable,rules.Quality>0&&rules.Progress<=low,good,now>=p.lower);
        double achieved=Summary.IsContinuous?attempt.LongestHold:attempt.TotalHold;
        Summary.RecordDose(index,achieved,attempt.LongestHold,attempt.Completed,
            TrainingScoringTolerance.HoldQualified(achieved,Summary.Repetitions[index].targetSeconds,Summary.IsContinuous));
    }

    void BeginRhythm()
    {
        ResetInput();segmentIndex=-1;hasTargets=false;finishing=false;finishElapsed=0;pendingEndpoints.Clear();
        movementRange=new RhythmMovementRange();
        var durations=Entry.coach.AssessmentDurations;
        Summary.Reset(durations,durations,false,false,Threshold);
        FinalBeginRhythm(durations);
        qualifiedPhases=new bool[durations.Length*2];
        ResetMotionEvidence();
    }
    void BeginSegment(CoachActionController.SegmentPlaybackInfo info)
    {
        if(!IsCollecting||finishing)return;
        segmentIndex++;segmentDuration=Entry.coach.SegmentSeconds(info.stateName,info.playbackSpeed);
        segmentObserved=segmentQualified=endpointGood=0;
        endpointConfirmedAt=double.NegativeInfinity;segmentUp=!info.stateName.EndsWith("_down",StringComparison.Ordinal);
        // Down states may not spawn notes. They use the same contralateral pair as their up state.
        string up=info.stateName.EndsWith("_down",StringComparison.Ordinal)?info.stateName.Substring(0,info.stateName.Length-5)+"_up":info.stateName;
        hasTargets=Entry.rhythm!=null && Entry.rhythm.TryGetSegmentTargets(up,out first,out second);
        if(hasTargets)movementRange.Begin(Entry.scorer,up);
        FinalBeginSegment();
    }
    void LateUpdate()
    {
        if(!IsCollecting||Entry.taikoNightAction!=null||Entry.taiko!=null||Entry.coach.IsActionPaused)return;
        if(finishing)
        {
            ProcessPendingEndpoints(Time.deltaTime);finishElapsed+=Time.deltaTime;
            if((pendingEndpoints.Count==0&&finalPending.Count==0)||finishElapsed>=TrainingScoringTolerance.MaximumResponseDelay)Finish();
            return;
        }
        if(segmentIndex<0||Entry.coach.IsHoldingPose)return;
        SampleRhythm(Time.deltaTime);
    }
    void SampleRhythm(double seconds)
    {
        ProcessPendingEndpoints(seconds);
        var limbs=Entry.scorer.LastLimbScores;
        var a=Limb(limbs,first);var b=Limb(limbs,second);
        bool tracked=Fresh&&hasTargets&&a.validSegmentCount>0&&b.validSegmentCount>0&&seconds<=.1001;
        if (tracked) validSamples++;
        // The weaker active limb owns the quality: a stationary left arm cannot
        // be hidden by a good right leg or three inactive limbs.
        float quality=Mathf.Min(a.rawScore,b.rawScore);
        if(tracked)quality=Mathf.Min(quality,movementRange.FollowingQuality(Entry.scorer,first,second,seconds,.5f*(a.matchedDelay+b.matchedDelay)));
        else if(movementRange!=null)movementRange.Skip(seconds);
        if(tracked)ObserveMotion(segmentIndex/2,movementRange.CurrentProgress(Entry.scorer,first,second));
        bool good=tracked&&quality>=Threshold;
        double dt=Math.Min(Math.Max(0,seconds),Math.Max(0,segmentDuration-segmentObserved));
        segmentObserved+=dt;if(good)segmentQualified+=dt;
        bool atEndpoint=tracked&&movementRange.AtEndpoint(Entry.scorer,first,second,segmentUp,EndpointMinimums);
        endpointGood=good&&atEndpoint?endpointGood+dt:0;
        if(endpointGood+.00001>=.08)endpointConfirmedAt=segmentObserved;
        Summary.Observe(segmentIndex/2,dt,tracked,quality,good);
        FinalObserveRhythm(dt,tracked,quality);
    }
    void EndSegment(CoachActionController.ScoringCheckpointInfo info)
    {
        if(!IsCollecting||segmentIndex<0)return;
        double remaining=segmentDuration-segmentObserved;
        if(remaining>0&&remaining<=.1)SampleRhythm(remaining);
        FinalEndSegment();
        float fraction=GameDifficultyPolicy.QualifiedPhaseFraction(Entry.menu.SelectedDifficultyKey);
        bool success=segmentDuration>0 && segmentQualified/segmentDuration>=fraction && segmentDuration-endpointConfirmedAt<=.3;
        if(success)ConfirmPhase(segmentIndex);
        else if(segmentDuration>0&&segmentQualified/segmentDuration>=fraction&&hasTargets)
            pendingEndpoints.Add(new PendingEndpoint{phase=segmentIndex,reference=movementRange.CaptureReference(),first=first,second=second,
                up=info.isUp,minimum=EndpointMinimums});
    }
    void ConfirmPhase(int phase)
    {
        if(phase<0||qualifiedPhases==null||phase>=qualifiedPhases.Length)return;
        qualifiedPhases[phase]=true;int rep=phase/2;
        bool qualified=qualifiedPhases[rep*2]&&qualifiedPhases[rep*2+1];
        Summary.RecordDose(rep,0,0,qualified,qualified);
    }
    void ProcessPendingEndpoints(double seconds)
    {
        FinalProcessPending(seconds);
        for(int i=pendingEndpoints.Count-1;i>=0;i--)
        {
            var p=pendingEndpoints[i];p.elapsed+=Math.Max(0,seconds);
            bool valid=Fresh&&seconds<=.1001&&p.elapsed<=TrainingScoringTolerance.MaximumResponseDelay+.00001;
            p.good=valid&&p.reference.AtEndpoint(Entry.scorer,p.first,p.second,p.up,p.minimum)?p.good+seconds:0;
            if(p.good+.00001>=.08){ConfirmPhase(p.phase);pendingEndpoints.RemoveAt(i);}
            else if(p.elapsed>=TrainingScoringTolerance.MaximumResponseDelay)pendingEndpoints.RemoveAt(i);
        }
    }
    void RequestFinish()
    {
        // Keep observing the patient's final return during the existing outro.
        // No coach hold is added and these samples add no time or quality credit.
        if(pendingEndpoints.Count==0&&finalPending.Count==0)Finish();else{finishing=true;finishElapsed=0;}
    }
    static AnatomicalPoseScore Limb(AnatomicalLimbScores s,RhythmBodyTarget target)
    {
        switch(target)
        {
            case RhythmBodyTarget.LeftHand:return s.leftArm;
            case RhythmBodyTarget.RightHand:return s.rightArm;
            case RhythmBodyTarget.LeftFoot:return s.leftLeg;
            default:return s.rightLeg;
        }
    }
    void ResetMotionEvidence()
    {
        minimumMotion=new Vector2[Summary.Planned];maximumMotion=new Vector2[Summary.Planned];
        for(int i=0;i<Summary.Planned;i++){minimumMotion[i]=Vector2.one*float.PositiveInfinity;maximumMotion[i]=Vector2.one*float.NegativeInfinity;}
    }
    void ObserveMotion(int index,Vector2 value)
    {
        if(index<0||index>=Summary.Planned)return;
        minimumMotion[index]=Vector2.Min(minimumMotion[index],value);maximumMotion[index]=Vector2.Max(maximumMotion[index],value);
    }
    public void Finish()
    {
        FinalFinish();
        if(minimumMotion!=null)for(int i=0;i<Summary.Planned;i++)
        {
            var range=maximumMotion[i]-minimumMotion[i];
            // Matching the coach's neutral pose while doing nothing is not training.
            if(Mathf.Max(range.x,range.y)<.15f)Summary.RejectStationary(i);
            else if(Entry.taiko==null)
                // Delay compensation must not turn half an excursion into a full
                // exercise. Use the weaker limb's actual observed movement span.
                Summary.CapMovementQuality(i,100*Mathf.InverseLerp(.35f,.70f,Mathf.Min(range.x,range.y)));
        }
        IsCollecting=false;IsFinished=true;
        SpineFlowTrainingSession.SaveUnifiedGameAssessment(Entry.actionId,
            Entry.taikoNightAction!=null?Entry.taikoNightAction.DifficultyKey:Entry.menu.SelectedDifficultyKey,
            Summary, validSamples, Entry.taikoNightAction!=null?(int?)Mathf.CeilToInt(Entry.taikoNightAction.ActiveSeconds):null);
    }
}
