using System;
using UnityEngine;

/// <summary>Action-specific acceptance for the shared ring hold transport. Existing geometry/scorers remain authoritative.</summary>
public sealed class RecordedActionHoldScoring : MonoBehaviour
{
    public enum ActionKind { BirdDog, DeadBug, Crunch, LyingCat }
    public ActionKind kind;
    public HipThrustTaikoController transport;
    public DeadBugGamingPoseScorer calibration;
    public string[] upStates;
    public RhythmBodyTarget[] firstTargets,secondTargets;
    public event Action<RhythmBodyTarget> LimbHitEntered;
    readonly bool[] limbHits = new bool[4];
    public bool Ready { get; private set; }
    public bool Measured { get; private set; }
    public bool Accepted { get; private set; }
    public bool Matches { get; private set; }
    public float TargetSeconds => IsLimbAction ? 0f : crunch != null ? crunch.TargetSeconds : cat != null ? cat.TargetSeconds : 0f;
    public float Progress { get; private set; }
    public float Quality { get; private set; }
    public double ValidSeconds { get; private set; }
    public double LongestSeconds { get; private set; }
    public float LastBest { get; private set; }
    public RhythmBodyTarget FirstTarget => firstTargets!=null&&firstTargets.Length>0?firstTargets[cycle%firstTargets.Length]:RhythmBodyTarget.Waist;
    public RhythmBodyTarget SecondTarget => secondTargets!=null&&secondTargets.Length>0?secondTargets[cycle%secondTargets.Length]:RhythmBodyTarget.Waist;
    public bool IsLimbAction => kind==ActionKind.BirdDog||kind==ActionKind.DeadBug;
    public float LiveScore => Accepted?100f*Mathf.Clamp01((float)(ValidSeconds/transport.PrescribedHoldSeconds)):0;
    public string Instruction => IsLimbAction?$"{TargetName(FirstTarget)}＋{TargetName(SecondTarget)} · 保持伸展":"保持目标姿势";
    public string[] PhaseNames => IsLimbAction?new[]{"伸展","保持","收回"}:kind==ActionKind.Crunch?new[]{"卷起","保持","回落"}:new[]{"拱背","保持","还原"};
    RhythmMovementRange range;
    CrunchHoldScorer crunch;
    LyingCatHoldScorer cat;
    LyingCatAnatomicalConstraint constraint;
    int repetition=-1,cycle;
    string difficulty;
    double continuous;

    void Awake()
    {
        // Install only for these four opt-in scenes; legacy calibration stays unchanged.
        var preparation=calibration.GetComponent<RecordedHoldPreparation>()??calibration.gameObject.AddComponent<RecordedHoldPreparation>();
        preparation.Kind=kind;
        var controls=calibration.GetComponent<HoldCalibrationControls>()??calibration.gameObject.AddComponent<HoldCalibrationControls>();
        controls.scorer=calibration;controls.menu=transport.GetComponent<HipThrustPrescriptionDose>().menu;
    }

    public bool Begin(string level)
    {
        difficulty=level;repetition=-1;ValidSeconds=LongestSeconds=LastBest=0;Accepted=Measured=Matches=false;
        var user=calibration.UserAnimator;
        if(user==null||!user.isHuman)return Ready=false;
        if(IsLimbAction)
        {
            range=new RhythmMovementRange();
            if(upStates==null||upStates.Length==0||firstTargets.Length!=upStates.Length||secondTargets.Length!=upStates.Length)return Ready=false;
        }
        else
        {
            var coach=transport.CoachAnimator;var state=coach.GetCurrentAnimatorStateInfo(0);float speed=coach.speed;
            try
            {
                using(var patient=new PatientPoseReference(coach,user))
                {
                    var timeline=transport.PhaseTimeline;
                    Sample(timeline.cycles[0].liftStartFrame);patient.Apply();
                    if(kind==ActionKind.Crunch)
                    {
                        if(!CrunchPose.TryCapture(user,out var rest))return Ready=false;
                        Sample(HipThrustHold30Timeline.PeakFrame(timeline,0));patient.Apply();
                        if(!CrunchPose.TryCapture(user,out var top))return Ready=false;
                        crunch=user.GetComponent<CrunchHoldScorer>()??user.gameObject.AddComponent<CrunchHoldScorer>();
                        crunch.enabled=false;crunch.Configure(user,rest,top);crunch.SetDifficultyMode(Difficulty());
                    }
                    else
                    {
                        if(!LyingCatPose.TryCapture(user,out var rest))return Ready=false;
                        Sample(HipThrustHold30Timeline.PeakFrame(timeline,0));patient.Apply();
                        if(!LyingCatPose.TryCapture(user,out var top))return Ready=false;
                        constraint=user.GetComponent<LyingCatAnatomicalConstraint>()??user.gameObject.AddComponent<LyingCatAnatomicalConstraint>();
                        constraint.enabled=false;
                        cat=user.GetComponent<LyingCatHoldScorer>()??user.gameObject.AddComponent<LyingCatHoldScorer>();
                        cat.enabled=false;cat.Configure(user,rest,top);cat.SetDifficultyMode(Difficulty());
                    }
                }
                if(constraint!=null)constraint.Configure(user);
            }
            finally{coach.Play(state.fullPathHash,0,state.normalizedTime);coach.Update(0);coach.speed=speed;}
        }
        Ready=true;SelectRepetition(0);return Ready;
    }
    HipThrustDifficultyMode Difficulty()=>difficulty=="simple"?HipThrustDifficultyMode.Easy:difficulty=="hard"?HipThrustDifficultyMode.Hard:HipThrustDifficultyMode.Medium;
    void Sample(int frame){var clip=transport.PhaseTimeline.sourceClip;var coach=transport.CoachAnimator;coach.Play(transport.RoutineStateName,0,frame/clip.frameRate/clip.length);coach.Update(0);}
    void SelectRepetition(int index)
    {
        if(repetition>=0)LastBest=100f*Mathf.Clamp01((float)(ValidSeconds/transport.PrescribedHoldSeconds));
        repetition=index;cycle=transport.AssessmentRepetitions()[index].cycle;
        ValidSeconds=LongestSeconds=continuous=0;
        Array.Clear(limbHits,0,limbHits.Length);
        if(IsLimbAction)range.Begin(calibration,upStates[cycle%upStates.Length]);
        else
        {
            ITaikoHoldScorer scorer = (ITaikoHoldScorer)crunch ?? cat;
            if (index == 0) Ready = scorer.BeginContinuousSession();
            else scorer.ResetForNextRepetition();
        }
    }
    public void Tick(float dt,bool fresh)
    {
        Accepted=Measured=Matches=false;Progress=Quality=0;
        if(!Ready)return;
        var plan=transport.AssessmentRepetitions();int index=0;
        for(int i=1;i<plan.Length&&transport.Elapsed>=plan[i].start;i++)index=i;
        if(index!=repetition)SelectRepetition(index);
        var rep=plan[index];double now=transport.Elapsed;
        double eligible=Math.Max(0,Math.Min(now,rep.lower)-Math.Max(now-dt,rep.top));
        bool usable=fresh&&dt>0&&dt<=.1001f&&calibration.IsCalibrated&&calibration.HasCurrentUserInput;
        bool accepted=false;
        if(IsLimbAction)
        {
            Measured=usable&&calibration.CaptureAssessmentPose(true).Count>=6;
            if(Measured)
            {
                var minimum=new Vector2(GameDifficultyPolicy.MinimumExtension(difficulty,FirstTarget),GameDifficultyPolicy.MinimumExtension(difficulty,SecondTarget));
                var progress=range.CurrentProgress(calibration,FirstTarget,SecondTarget);Progress=Mathf.Min(progress.x,progress.y);
                bool low=range.AtEndpoint(calibration,FirstTarget,SecondTarget,false,minimum);
                Quality=Mathf.Min(range.EndpointQuality(calibration,FirstTarget),range.EndpointQuality(calibration,SecondTarget));
                // The same per-limb HIT predicate drives the tail, haptics and hold credit.
                // Model calibration already accepted the start pose; do not require
                // observing another low frame before granting a visible HIT.
                bool firstHit=TryLimbHit(FirstTarget,out _), secondHit=TryLimbHit(SecondTarget,out _);
                accepted=firstHit&&secondHit;
                Matches=now<rep.lower?accepted:low;
                bool inHold=now>=rep.top&&now<rep.lower;
                UpdateLimbHit(FirstTarget,inHold&&firstHit);
                UpdateLimbHit(SecondTarget,inHold&&secondHit);
            }
        }
        else
        {
            if(constraint!=null&&usable)constraint.Apply(dt);
            if(usable){if(crunch!=null)crunch.Sample(dt);else cat.Sample(dt);}
            else if(crunch!=null)crunch.BreakTargetContinuity();else cat.BreakTargetContinuity();
            var scorer=(ITaikoHoldScorer)crunch??cat;
            Measured=usable&&scorer.TrackingAvailable;
            Progress=crunch!=null?crunch.CurrentProgress:cat.CurrentProgress;
            // The static game is pose-driven, not the practice A->B->A state
            // machine. Re-entering B after signal loss must resume credit without
            // requiring another A pose or an increment of its private timer.
            bool onTarget=crunch!=null ? crunch.AtCoachTarget : cat.AtCoachTarget;
            // Both scorers validate the base pose before publishing progress.
            bool form=crunch!=null || cat.SupportAvailable;
            Quality=crunch!=null ? crunch.PostureQuality : cat.PostureQuality;
            accepted=Measured&&form&&(constraint==null||!constraint.RejectedInputThisFrame)&&onTarget;
            Matches=Measured&&(now<rep.lower?accepted:crunch!=null?crunch.IsRelaxedPreparationPose(calibration.UserAnimator,Vector3.up):cat.IsRelaxedPreparationPose(calibration.UserAnimator,Vector3.up));
        }
        Accepted=accepted;
        if(IsLimbAction&&!Measured) Array.Clear(limbHits,0,limbHits.Length);
        if(eligible>0&&Accepted)
        {
            if (!IsLimbAction && continuous == 0)
                eligible = Math.Min(now-rep.top, eligible + Math.Max(0, TargetSeconds-dt));
            ValidSeconds+=eligible;continuous+=eligible;LongestSeconds=Math.Max(LongestSeconds,continuous);
        }
        else if(!Accepted)continuous=0;
    }
    void UpdateLimbHit(RhythmBodyTarget target,bool hit)
    {
        int index=(int)target;
        bool entered=hit&&!limbHits[index]; limbHits[index]=hit;
        if(entered) LimbHitEntered?.Invoke(target);
    }
    public void BreakContinuity(){crunch?.BreakTargetContinuity();cat?.BreakTargetContinuity();continuous=0;Accepted=false;Array.Clear(limbHits,0,limbHits.Length);}
    // The trail uses the exact per-limb endpoint HIT rule of the repetition game.
    // Hold-dose credit requires both active limbs to meet this same predicate.
    public bool TryLimbHit(RhythmBodyTarget target,out float score)
    {
        score=0;
        return IsLimbAction&&Ready&&Measured&&calibration.IsCalibrated&&calibration.HasCurrentUserInput&&
            (target==FirstTarget||target==SecondTarget)&&
            RhythmPoseJudge.MeetsEndpoint(calibration,range,target,difficulty,out score);
    }
    public void Stop(){crunch?.CancelSession();cat?.CancelSession();Accepted=false;}
    void OnDisable()=>Stop();
    static string TargetName(RhythmBodyTarget target)=>target==RhythmBodyTarget.LeftHand?"左手":target==RhythmBodyTarget.RightHand?"右手":target==RhythmBodyTarget.LeftFoot?"左腿":"右腿";
}
