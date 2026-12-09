using System;
using System.Globalization;

/// <summary>A frozen settlement shared by display, legacy mobile delivery and the V2 mode contract.</summary>
public sealed class FinalTrainingResult
{
    public string Version => FinalTrainingScore.Version;
    public string Action { get; }
    public string AttemptId { get; }
    public bool Available { get; }
    public int? Score { get; }
    public int Planned { get; }
    public int Completed { get; }
    public int DurationSeconds { get; }
    public int Samples { get; }
    public double ValidHold { get; }
    public double TargetHold { get; }
    public float Coverage { get; }
    public bool Preview { get; }
    public bool Finished { get; }
    public FinalTrainingResult(FinalTrainingScore score,string action,string attemptId,bool preview=false)
    {
        if(score==null)throw new ArgumentNullException(nameof(score));
        Action=action;AttemptId=attemptId;Preview=preview;Finished=score.Finished;
        Available=score.CanPublish&&!preview;Score=Available?(int?)score.Score:null;
        Planned=score.Planned;Completed=preview?0:score.Kind==FinalTrainingScore.Mode.TimedHold?score.ContinuousCompleted:score.Complete;
        double duration=0;foreach(var a in score.Attempts)duration+=score.Finished?a.plan.duration:a.observed;
        DurationSeconds=preview?0:(int)Math.Min(86400,Math.Ceiling(duration));
        Samples=preview?0:score.MeasuredSamples;ValidHold=score.ValidHold;TargetHold=score.TargetHold;Coverage=score.Coverage;
    }
    // MetaSpineDoctor V2 accepts exactly these six fields for modeResults[].
    // Never serialize an unavailable score as zero, or a preview as measured training.
    public string ToDoctorModeJson()
    {
        if(Preview)return "{\"mode\":\"game\",\"status\":\"NOT_STARTED\",\"completedReps\":0,\"durationSeconds\":0,\"score\":null,\"source\":\"not_started\"}";
        string status=Finished&&Completed>0?"COMPLETED":"INTERRUPTED";
        return "{\"mode\":\"game\",\"status\":\""+status+"\",\"completedReps\":"+Completed+
            ",\"durationSeconds\":"+DurationSeconds+",\"score\":"+(Score.HasValue?Score.Value.ToString(CultureInfo.InvariantCulture):"null")+",\"source\":\"ar_measured\"}";
    }
}
