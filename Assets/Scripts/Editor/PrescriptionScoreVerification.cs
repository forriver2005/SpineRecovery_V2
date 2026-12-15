using System;
using System.Collections.Generic;
using UnityEngine;
public static class PrescriptionScoreVerification
{
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
    static void Combine(FinalTrainingScore total, IReadOnlyList<FinalTrainingScore> completed, FinalTrainingScore current) => typeof(FinalTrainingScore).GetMethod("Combine",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(total,new object[]{completed,current});
    public static void Run()
    {
        var first=new FinalTrainingScore();first.Reset(FinalTrainingScore.Mode.TimedHold,new[]{new FinalTrainingScore.Plan(24,20,2,2)});
        first.ObserveCoverage(0,20,true);first.ObserveHold(0,10,true,true);first.Finish();
        var saved=first.Snapshot();
        var second=new FinalTrainingScore();second.Reset(FinalTrainingScore.Mode.TimedHold,new[]{new FinalTrainingScore.Plan(44,40,2,2)});
        second.ObserveCoverage(0,40,true);second.ObserveHold(0,40,true,true);
        var total=new FinalTrainingScore();var completed=new List<FinalTrainingScore>{saved};Combine(total,completed,second);
        Check(!total.Finished&&total.Planned==2&&total.TargetHold==60&&total.ValidHold==50,"Partial aggregate lost hold evidence");
        first.Reset(FinalTrainingScore.Mode.TimedHold,new[]{new FinalTrainingScore.Plan(4,2,1,1)});
        Check(saved.TargetHold==20&&saved.ValidHold==10,"Next-set reset changed frozen previous result");
        second.Finish();completed.Add(second.Snapshot());Combine(total,completed,null);
        int events=0;total.Settled+=_=>events++;total.Finish();total.Finish();
        Check(events==1&&total.Score==92&&total.CanPublish,"Weighted score or single publication incorrect");
        var snap=new FinalTrainingResult(total,"hipthrust_hold30","test");
        Check(snap.Planned==2&&snap.TargetHold==60&&snap.DurationSeconds==68,"Result includes rest or lost set duration");
        var missing=new FinalTrainingScore();missing.Reset(FinalTrainingScore.Mode.TimedHold,new[]{new FinalTrainingScore.Plan(24,20,2,2)});missing.ObserveCoverage(0,20,false);missing.Finish();
        var incomplete=new FinalTrainingScore();Combine(incomplete,new[]{saved,missing},null);incomplete.Finish();
        Check(incomplete.CanPublish&&incomplete.Score==62&&Math.Abs(incomplete.Coverage-.5)<.0001,"Lost sensor input was fabricated as valid score");
        Debug.Log("PRESCRIPTION_SCORE_PASS: weighted aggregation, immutable sets, partial data, no rest in duration, unavailable score and single settled event");
    }
}
