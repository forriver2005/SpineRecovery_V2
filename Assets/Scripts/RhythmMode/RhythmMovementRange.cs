using System.Collections.Generic;
using UnityEngine;

/// <summary>Normalizes each active arm/leg to its recorded start/end excursion.
/// Absolute angular tolerance alone can mistake half of a small movement for a full rep.</summary>
public sealed class RhythmMovementRange
{
    readonly Dictionary<string,Reference> references=new Dictionary<string,Reference>();
    Reference current;
    readonly List<ProgressSample> history=new List<ProgressSample>();
    double elapsed;
    struct ProgressSample { public double time;public Vector2 value;public Dictionary<HumanBodyBones,Vector3> pose; }
    sealed class Reference { public Dictionary<HumanBodyBones,Vector3> rest,top;public float front; }
    public void Begin(DeadBugGamingPoseScorer scorer,string upState)
    {
        history.Clear();elapsed=0;
        if(references.TryGetValue(upState,out current))return;
        var coach=scorer.CoachAnimator;var state=coach.GetCurrentAnimatorStateInfo(0);float speed=coach.speed;
        try
        {
            current=new Reference();coach.Play(upState,0,0);coach.Update(0);current.rest=scorer.CaptureAssessmentPose(false);
            DeadBugGamingPoseScorer.FloorOrientation(coach,out current.front,out _);
            coach.Play(upState,0,1);coach.Update(0);current.top=scorer.CaptureAssessmentPose(false);references[upState]=current;
        }
        finally{coach.Play(state.fullPathHash,0,state.normalizedTime);coach.Update(0);coach.speed=speed;}
    }

    /// <summary>
    /// Captures the same rest/top reference as Begin, but from the animator
    /// state already selected by a coaching segment. Coaching playback does
    /// not own the game state-name table, while the endpoint calculation is
    /// still exactly the same game calculation.
    /// </summary>
    public void BeginAtState(DeadBugGamingPoseScorer scorer,int stateHash)
    {
        history.Clear();elapsed=0;
        var coach=scorer!=null?scorer.CoachAnimator:null;
        if(coach==null)return;
        var state=coach.GetCurrentAnimatorStateInfo(0);float speed=coach.speed;
        try
        {
            current=new Reference();
            coach.Play(stateHash,0,0);coach.Update(0);
            current.rest=scorer.CaptureAssessmentPose(false);
            DeadBugGamingPoseScorer.FloorOrientation(coach,out current.front,out _);
            coach.Play(stateHash,0,1);coach.Update(0);
            current.top=scorer.CaptureAssessmentPose(false);
        }
        finally{coach.Play(state.fullPathHash,0,state.normalizedTime);coach.Update(0);coach.speed=speed;}
    }
    public float FollowingQuality(DeadBugGamingPoseScorer scorer,RhythmBodyTarget a,RhythmBodyTarget b,double seconds=0,float delayHint=0)
    {
        if(current==null)return 0;
        var user=scorer.CaptureAssessmentPose(true);var coach=scorer.CaptureAssessmentPose(false);
        elapsed+=System.Math.Max(0,seconds);
        if(!Progress(user,a,out float actualA)||!Progress(user,b,out float actualB)||
            !Progress(coach,a,out float expectedA)||!Progress(coach,b,out float expectedB))return 0;
        history.Add(new ProgressSample{time=elapsed,value=new Vector2(expectedA,expectedB),pose=coach});
        while(history.Count>1&&history[0].time<elapsed-TrainingScoringTolerance.MaximumResponseDelay)history.RemoveAt(0);
        float best=0,bestObjective=float.NegativeInfinity;
        foreach(var sample in history)
        {
            // Both contralateral limbs must match the SAME recent coach instant.
            // The angular engine's estimate breaks ties; no future pose is accepted.
            float error=Mathf.Max(Mathf.Abs(actualA-sample.value.x),Mathf.Abs(actualB-sample.value.y));
            float quality=100*(1-Mathf.InverseLerp(.12f,.5f,error));
            if(!HasPlausibleLegDirections(user,sample.pose,a)||!HasPlausibleLegDirections(user,sample.pose,b))quality=0;
            float objective=quality-5*Mathf.Abs((float)(elapsed-sample.time)-delayHint);
            if(objective>bestObjective){bestObjective=objective;best=quality;}
        }
        return best;
    }
    public void Skip(double seconds){elapsed+=System.Math.Max(0,seconds);}
    public RhythmMovementRange CaptureReference()=>new RhythmMovementRange{current=current};
    public bool HasMatchingPosture(DeadBugGamingPoseScorer scorer)
        =>current!=null&&DeadBugGamingPoseScorer.FloorOrientation(scorer.UserAnimator,out float front,out float tilt)&&
            Mathf.Abs(tilt)<.7f&&Mathf.Abs(front)>.35f&&front*current.front>0;
    public bool AtEndpoint(DeadBugGamingPoseScorer scorer,RhythmBodyTarget a,RhythmBodyTarget b,bool up,Vector2 minimum)
    {
        if (up && scorer.DeadBugTargets != null)
            return RhythmPoseJudge.MeetsEndpoint(scorer,this,a,scorer.DeadBugLevel,out _) &&
                   RhythmPoseJudge.MeetsEndpoint(scorer,this,b,scorer.DeadBugLevel,out _);
        if (scorer.BirdDogTargets != null)
        {
            if (up) return RhythmPoseJudge.MeetsEndpoint(scorer,this,a,scorer.BirdDogLevel,out _) &&
                           RhythmPoseJudge.MeetsEndpoint(scorer,this,b,scorer.BirdDogLevel,out _);
            return TryRestEndpoint(scorer,a,out _,out var qa) && qa > 0 &&
                   TryRestEndpoint(scorer,b,out _,out var qb) && qb > 0;
        }
        if(current==null||!DeadBugGamingPoseScorer.FloorOrientation(scorer.UserAnimator,out float front,out float tilt)||
            Mathf.Abs(tilt)>=.7f||Mathf.Abs(front)<=.35f||front*current.front<=0)return false;
        var pose=scorer.CaptureAssessmentPose(true);
        if(!Progress(pose,a,out float x)||!Progress(pose,b,out float y))return false;
        if(!HasPlausibleLegDirections(pose,a,up)||!HasPlausibleLegDirections(pose,b,up))return false;
        return up?x>=minimum.x&&y>=minimum.y:x<=(GameDifficultyPolicy.IsLeg(a)?GameDifficultyPolicy.LegRestLimit:1-minimum.x)&&
            y<=(GameDifficultyPolicy.IsLeg(b)?GameDifficultyPolicy.LegRestLimit:1-minimum.y);
    }
    public float EndpointQuality(DeadBugGamingPoseScorer scorer,RhythmBodyTarget target)
    {
        return TryEndpoint(scorer,target,out _,out float quality)?quality:0;
    }
    public bool TryEndpoint(DeadBugGamingPoseScorer scorer,RhythmBodyTarget target,out float progress,out float quality)
    {
        progress=quality=0;
        if(!HasMatchingPosture(scorer))return false;
        if (scorer.DeadBugTargets != null || scorer.BirdDogTargets != null)
        {
            bool measured = scorer.DeadBugTargets != null
                ? scorer.DeadBugTargets.Measure(scorer.UserAnimator,scorer.DeadBugLevel,out progress,target)
                : scorer.BirdDogTargets.Measure(scorer.UserAnimator,target,scorer.BirdDogLevel,out progress);
            if (!measured) return false;
            quality = 100f * Mathf.Clamp01(progress);
            return true;
        }
        var pose=scorer.CaptureAssessmentPose(true);
        if(!Progress(pose,target,out progress))return false;
        if(!HasPlausibleLegDirections(pose,target,true))return false;
        HumanBodyBones primary=PrimaryBone(target);
        if(!pose.TryGetValue(primary,out var actual)||!current.top.TryGetValue(primary,out var expected))return false;
        bool leg=GameDifficultyPolicy.IsLeg(target);
        float direction=DirectionQuality(actual,expected,leg);
        HumanBodyBones secondary=target==RhythmBodyTarget.LeftHand?HumanBodyBones.LeftLowerArm:
            target==RhythmBodyTarget.RightHand?HumanBodyBones.RightLowerArm:
            target==RhythmBodyTarget.LeftFoot?HumanBodyBones.LeftLowerLeg:HumanBodyBones.RightLowerLeg;
        // Foot pitch/toe orientation does not describe hip extension. Mild knee
        // flexion contributes feedback, but cannot outweigh a correctly raised thigh.
        if(pose.TryGetValue(secondary,out actual)&&current.top.TryGetValue(secondary,out expected))
        {
            direction=.85f*direction+.15f*DirectionQuality(actual,expected,leg);
        }
        quality=Mathf.Min(direction,100*Mathf.InverseLerp(leg?GameDifficultyPolicy.LegExtensionStart:.4f,leg?GameDifficultyPolicy.LegExtensionFull:.9f,progress));
        return true;
    }

    public bool TryRestEndpoint(DeadBugGamingPoseScorer scorer,RhythmBodyTarget target,out float progress,out float quality)
    {
        progress=quality=0;
        if(!HasMatchingPosture(scorer))return false;
        if (scorer.BirdDogTargets != null)
        {
            // No separate return level is authored. Confirm four-point support
            // and release of the easiest target for the return diagnostic.
            if (!scorer.BirdDogTargets.Measure(scorer.UserAnimator,target,"simple",out progress)) return false;
            quality = progress < 1 && RelaxedPreparation.IsFourPoint(scorer.UserAnimator) ? 100 : 0;
            return true;
        }
        var pose=scorer.CaptureAssessmentPose(true);
        if(!Progress(pose,target,out progress))return false;
        if(!HasPlausibleLegDirections(pose,target,false))return false;
        HumanBodyBones primary=PrimaryBone(target);
        if(!pose.TryGetValue(primary,out var actual)||!current.rest.TryGetValue(primary,out var expected))return false;
        bool leg=GameDifficultyPolicy.IsLeg(target);
        float direction=DirectionQuality(actual,expected,leg);
        HumanBodyBones secondary=target==RhythmBodyTarget.LeftHand?HumanBodyBones.LeftLowerArm:
            target==RhythmBodyTarget.RightHand?HumanBodyBones.RightLowerArm:
            target==RhythmBodyTarget.LeftFoot?HumanBodyBones.LeftLowerLeg:HumanBodyBones.RightLowerLeg;
        if(pose.TryGetValue(secondary,out actual)&&current.rest.TryGetValue(secondary,out expected))
            direction=.85f*direction+.15f*DirectionQuality(actual,expected,leg);
        quality=Mathf.Min(direction,100*Mathf.InverseLerp(leg?GameDifficultyPolicy.LegRestStart:.6f,leg?GameDifficultyPolicy.LegRestFull:.1f,progress));
        return true;
    }
    bool HasPlausibleLegDirections(Dictionary<HumanBodyBones,Vector3> pose,RhythmBodyTarget target,bool up)
        =>HasPlausibleLegDirections(pose,up?current.top:current.rest,target);
    static bool HasPlausibleLegDirections(Dictionary<HumanBodyBones,Vector3> pose,Dictionary<HumanBodyBones,Vector3> expected,RhythmBodyTarget target)
    {
        if(target!=RhythmBodyTarget.LeftFoot&&target!=RhythmBodyTarget.RightFoot)return true;
        HumanBodyBones thigh=PrimaryBone(target),shin=target==RhythmBodyTarget.LeftFoot?HumanBodyBones.LeftLowerLeg:HumanBodyBones.RightLowerLeg;
        // Extra amplitude tolerance never permits a wrong-direction thigh or a
        // grossly folded knee. Toe/ankle orientation is deliberately irrelevant.
        return pose.TryGetValue(thigh,out var actualThigh)&&expected.TryGetValue(thigh,out var expectedThigh)&&
            Vector3.Angle(actualThigh,expectedThigh)<=GameDifficultyPolicy.ThighTolerance&&pose.TryGetValue(shin,out var actualShin)&&
            expected.TryGetValue(shin,out var expectedShin)&&Vector3.Angle(actualShin,expectedShin)<=GameDifficultyPolicy.ShinTolerance;
    }
    static float DirectionQuality(Vector3 actual,Vector3 expected,bool leg)
        =>100*(1-Mathf.InverseLerp(leg?GameDifficultyPolicy.LegPerfectAngle:18f,leg?GameDifficultyPolicy.LegZeroAngle:70f,Vector3.Angle(actual,expected)));
    public Vector2 CurrentProgress(DeadBugGamingPoseScorer scorer,RhythmBodyTarget a,RhythmBodyTarget b)
    {
        if (scorer.BirdDogTargets != null || scorer.DeadBugTargets != null)
        {
            TryEndpoint(scorer,a,out float arm,out _);
            TryEndpoint(scorer,b,out float leg,out _);
            return new Vector2(Mathf.Clamp01(arm),Mathf.Clamp01(leg));
        }
        var pose=scorer.CaptureAssessmentPose(true);Progress(pose,a,out float x);Progress(pose,b,out float y);return new Vector2(x,y);
    }
    bool Progress(Dictionary<HumanBodyBones,Vector3> pose,RhythmBodyTarget target,out float result)
    {
        HumanBodyBones bone=PrimaryBone(target);
        result=0;
        if(!pose.TryGetValue(bone,out var actual)||!current.rest.TryGetValue(bone,out var rest)||!current.top.TryGetValue(bone,out var top))return false;
        Vector3 excursion=top-rest;
        if(excursion.sqrMagnitude<.005f)return false;
        result=Mathf.Clamp01(Vector3.Dot(actual-rest,excursion)/excursion.sqrMagnitude);return true;
    }
    static HumanBodyBones PrimaryBone(RhythmBodyTarget target)=>target==RhythmBodyTarget.LeftHand?HumanBodyBones.LeftUpperArm:
        target==RhythmBodyTarget.RightHand?HumanBodyBones.RightUpperArm:
        target==RhythmBodyTarget.LeftFoot?HumanBodyBones.LeftUpperLeg:HumanBodyBones.RightUpperLeg;
}
