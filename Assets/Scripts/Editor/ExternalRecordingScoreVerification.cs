// Independent offline test adapter. Production scoring and original recordings are unchanged.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Globalization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class ExternalRecordingScoreVerification
{
    const string Flag = "ExternalRecordingScoreVerification";
    const string Output = "D:/SpineFlow/tmp/recorded-game-score-20261210/run";
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    sealed class Case
    {
        public string folder, file, scene;
        public Case(string folder, string file, string scene) { this.folder=folder; this.file=file; this.scene=scene; }
        public string Path => "D:/SpineFlow/Recordings/"+folder+"/1/"+file+".motion.json";
    }
    static readonly Case[] Cases = {
        new Case("1_卧位猫", "1_v1", "LyingCat_RingBridge_Hold30"),
        new Case("4_臀桥", "4_v1", "HipThrust_RingBridge_Hold30"),
        new Case("5_臀桥", "5_v1", "HipThrust_RingBridge_Hold30"),
        new Case("5_侧桥", "5_v1", "SideBridge_RingBridge_Hold30"),
        new Case("6_卷腹", "6_v1", "Crunch_RingBridge_Hold30"),
        new Case("7_死虫", "7_v1", "DeadBug_RingBridge_Hold30"),
        new Case("8_鸟狗", "8_v1", "BirdDog_RingBridge_Hold30"),
        new Case("4_臀桥", "4_v1", "HipThrust_RingBridge_NewScoring"),
        new Case("5_臀桥", "5_v1", "HipThrust_RingBridge_NewScoring"),
        new Case("5_侧桥", "5_v1", "SideBridge_RingBridge_Dynamic"),
        new Case("7_死虫", "7_v1", "DeadBug_RingSkinC_Recorded"),
        new Case("8_鸟狗", "8_v1", "BirdDog_RingSkinC_Recorded")
    };
    static int index, stage, scenarioIndex;
    static readonly string[] Scenarios={"follow_control","stationary_control","raw","duration_fit"};
    static double started;
    static GameWorkoutScene entry;
    static Animator patient;
    static AvatarMotionSource motion;
    static GameTrainingAssessment assessment;
    static CoachMotionFrame[] frames;
    static float sourceDuration;
    static readonly CultureInfo CI=CultureInfo.InvariantCulture;
    static ExternalRecordingScoreVerification() { if(SessionState.GetBool(Flag,false)) EditorApplication.update+=Tick; }
    public static void Run()
    {
        Directory.CreateDirectory(Output);
        File.WriteAllText(Output+"/results.csv", "case,recording,scene,scenario,score,canPublish,coverage,validHold,targetHold,continuousCompleted,completed,planned,targetQuality,processQuality,returnQuality,inputSeconds,gameSeconds,meanLiveQuality,measuredFrames,totalFrames,expectedHits,judgedHits,successfulHits,status\n");
        File.WriteAllText(Output+"/errors.txt", "");
        File.WriteAllText(Output+"/run.log", "External recording -> independent patient Humanoid. Standard difficulty, 30 Hz, pre-calibrated scoring isolation. Hold dose: 1 set x 3 repetitions x 5 seconds. raw=original time; duration_fit=whole recording linearly mapped to game duration (NOT phase-aligned); follow_control=scene coach copied to separate patient; stationary_control=scene coach initial pose. Existing bridge judgements and rhythm note Update/Resolve callbacks are driven by the offline test clock. No wearable/model inference or real-time performance claim.\n");
        index=stage=scenarioIndex=0; started=EditorApplication.timeSinceStartup;
        SessionState.SetBool(Flag,true);
        EditorSceneManager.OpenScene("Assets/Scenes/"+Cases[0].scene+".unity");
        EditorApplication.update-=Tick; EditorApplication.update+=Tick; EditorApplication.isPlaying=true;
    }
    static void Tick()
    {
        if(!EditorApplication.isPlaying || EditorApplication.isCompiling) return;
        try
        {
            if(EditorApplication.timeSinceStartup-started>900) throw new Exception("Overall test timeout");
            entry=UnityEngine.Object.FindObjectOfType<GameWorkoutScene>();
            if(entry==null || entry.gameObject.scene.name!=Cases[index].scene) return;
            assessment=entry.GetComponent<GameTrainingAssessment>();
            if(assessment==null || entry.GetComponent<TrainingResultView>()?.Root==null) return;
            if(stage==0)
            {
                foreach(var receiver in UnityEngine.Object.FindObjectsOfType<EVMC4U.ExternalReceiver>()) receiver.enabled=false;
                foreach(var bridge in UnityEngine.Object.FindObjectsOfType<VmcGameModeSourceBridge>()) bridge.enabled=false;
                foreach(var haptic in UnityEngine.Object.FindObjectsOfType<RhythmHitHapticAdapter>()) haptic.enabled=false;
                foreach(var haptic in UnityEngine.Object.FindObjectsOfType<CoachHapticFeedbackController>()) haptic.enabled=false;
                patient=entry.scorer.UserAnimator;
                if(patient==null || !patient.isHuman || patient==entry.scorer.CoachAnimator) throw new Exception("Independent patient Humanoid unavailable");
                motion=UnityEngine.Object.FindObjectOfType<AvatarMotionSource>();
                motion.Configure(patient); motion.enabled=true; patient.enabled=false;
                entry.menu.SelectStandardDifficulty();
                ((GameObject)Get(entry.menu,"menuRoot")).SetActive(false);
                Set(entry.scorer,"assessmentMotion",motion); Set(entry.scorer,"calibrated",true); Set(entry.scorer,"sessionActive",true);
                entry.scorer.StopAllCoroutines(); motion.ReportFrame(0,55);
                var package=JsonUtility.FromJson<CoachMotionPackage>(File.ReadAllText(Cases[index].Path));
                if(!package.IsValid(out string error)) throw new Exception(error);
                if(package.segments.Length!=1) throw new Exception("Test requires explicit mapping for multi-segment input");
                frames=package.segments[0].frames; sourceDuration=frames[frames.Length-1].time;
                if(entry.taiko==null) { Call(entry.coach,"StartSegmentedDeadBug"); stage=1; return; }
                stage=2;
            }
            if(stage==1)
            {
                if(!assessment.IsCollecting) return;
                entry.coach.StopAllCoroutines(); stage=2;
            }
            if(stage==2)
            {
                string scenario=Scenarios[scenarioIndex];
                try { if(entry.taiko!=null) Bridge(scenario); else Rhythm(scenario); }
                catch(Exception ex) { Log("CASE_ERROR "+index+" "+scenario+" "+ex); File.AppendAllText(Output+"/errors.txt",index+" "+scenario+" "+ex+"\n"); }
                Next();
            }
        }
        catch(Exception ex) { Log("ERROR "+index+" "+ex); File.AppendAllText(Output+"/errors.txt",index+" "+ex+"\n"); Next(); }
    }
    static void Next()
    {
        scenarioIndex++;if(scenarioIndex==Scenarios.Length){scenarioIndex=0;index++;}stage=0;
        if(index==Cases.Length) { SessionState.SetBool(Flag,false); EditorApplication.update-=Tick; Log("FINISHED cases="+index); if(Application.isBatchMode)EditorApplication.Exit(0);else EditorApplication.isPlaying=false; }
        else SceneManager.LoadScene(Cases[index].scene);
    }
    static HumanPose ReadPose(HumanPoseHandler handler) { var p=new HumanPose();handler.GetHumanPose(ref p);p.muscles=(float[])p.muscles.Clone();return p; }
    static bool Apply(HumanPoseHandler handler, HumanPoseHandler coach, HumanPose rest, string scenario, double now, double duration)
    {
        HumanPose pose;
        if(scenario=="follow_control") pose=ReadPose(coach);
        else if(scenario=="stationary_control") pose=rest;
        else
        {
            double t=scenario=="duration_fit"?now/duration*sourceDuration:now;
            if(t>sourceDuration+1e-4) return false;
            int left=0,right=frames.Length-1;
            while(left+1<right) { int m=(left+right)/2;if(frames[m].time<=t)left=m;else right=m; }
            var a=frames[left];var b=frames[right];float k=b.time>a.time?Mathf.Clamp01((float)((t-a.time)/(b.time-a.time))):0;
            pose=new HumanPose {bodyPosition=Vector3.Lerp(a.bodyPosition,b.bodyPosition,k),bodyRotation=Quaternion.Slerp(a.bodyRotation,b.bodyRotation,k),muscles=new float[95]};
            for(int j=0;j<95;j++)pose.muscles[j]=Mathf.Lerp(a.muscles[j],b.muscles[j],k);
        }
        handler.SetHumanPose(ref pose);return true;
    }
    static void Bridge(string scenario)
    {
        var game=entry.taiko; Set(entry.scorer,"calibrated",true); Set(entry.scorer,"sessionActive",true);
        game.StopMode();
        ((GameObject)Get(entry.menu,"menuRoot")).SetActive(true);
        if(game.PrescriptionDose!=null && !game.PrescriptionDose.SetDose(1,3,game.PrescriptionDose.preserveRecordedTiming?0:5,out string error)) throw new Exception(error);
        ((GameObject)Get(entry.menu,"menuRoot")).SetActive(false);
        game.StartMode(); if(!game.RuleScoring.TargetsReady)throw new Exception("Scoring reference unavailable");
        double duration=game.Duration,totalQuality=0;int measured=0,count=(int)Math.Ceiling(duration*30);
        using(var from=new HumanPoseHandler(game.CoachAnimator.avatar,game.CoachAnimator.transform))
        using(var to=new HumanPoseHandler(patient.avatar,patient.transform))
        using(var csv=new StreamWriter(Output+"/frames-"+index+"-"+scenario+".csv"))
        {
            Set(game,"elapsed",0d);Call(game,"RenderTimeline");var rest=ReadPose(from);
            csv.WriteLine("gameTime,sourceTime,inputAvailable,measurement,liveQuality,progress,validHold,coverage");
            for(int n=1;n<=count;n++)
            {
                double now=Math.Min(duration,n/30d);double dt=now-(n-1)/30d;
                Set(game,"elapsed",now);Call(game,"RenderTimeline");
                bool available=Apply(to,from,rest,scenario,now,duration);
                if(available)motion.ReportFrame((float)now,55);else motion.SetAvailable(false);
                game.RuleScoring.Tick((float)dt); assessment.ObserveBridge((float)dt);
                Call(game,"UpdateJudgements");
                var rule=game.RuleScoring;if(rule.HasMeasurement) { measured++;totalQuality+=rule.TrackingQuality; }
                csv.WriteLine(string.Join(",",F(now),F(scenario=="duration_fit"?now/duration*sourceDuration:now),available,rule.HasMeasurement,F(rule.TrackingQuality),F(rule.Progress),F(assessment.FinalScore.ValidHold),F(assessment.FinalScore.Coverage)));
            }
        }
        assessment.Finish();Save(scenario,duration,measured,count,measured>0?totalQuality/measured:0);game.StopMode();
    }
    static void Rhythm(string scenario)
    {
        var source=entry.scorer; var coach=source.CoachAnimator;
        Set(source,"calibrated",true);Set(source,"sessionActive",true);
        var ups=(string[])Get(entry.coach,"upSegmentStates");var downs=(string[])Get(entry.coach,"downSegmentStates");
        var profile=Call(entry.coach,"GetSelectedDifficultyProfile");
        float up=(float)profile.GetType().GetField("upSpeed").GetValue(profile),down=(float)profile.GetType().GetField("downSpeed").GetValue(profile);
        int loops=(int)profile.GetType().GetField("loopCount").GetValue(profile);
        var durations=Enumerable.Range(0,ups.Length*loops).Select(i=>(double)entry.coach.SegmentSeconds(ups[i%ups.Length],up)+entry.coach.SegmentSeconds(downs[i%downs.Length],down)).ToArray();
        Set(entry.coach,"<AssessmentDurations>k__BackingField",durations);Call(assessment,"BeginRhythm");
        entry.rhythm.StartRhythmMode();
        var song=(RhythmSongClock)Get(entry.rhythm,"songClock");
        var judge=(RhythmPoseJudge)Get(entry.rhythm,"poseJudge");
        ((AnatomicalMotionScoringEngine)Get(source,"scoringEngine")).ResetSession();
        double duration=durations.Sum(),clock=0,totalQuality=0;int measured=0,count=0;
        using(var from=new HumanPoseHandler(coach.avatar,coach.transform))
        using(var to=new HumanPoseHandler(patient.avatar,patient.transform))
        using(var csv=new StreamWriter(Output+"/frames-"+index+"-"+scenario+".csv"))
        {
            coach.Play(ups[0],0,0);coach.Update(0);var rest=ReadPose(from);
            csv.WriteLine("gameTime,sourceTime,inputAvailable,leftArm,rightArm,leftLeg,rightLeg,coverage");
            for(int rep=0;rep<durations.Length;rep++)for(int direction=0;direction<2;direction++)
            {
                string name=direction==0?ups[rep%ups.Length]:downs[rep%downs.Length];float speed=direction==0?up:down;
                double seconds=entry.coach.SegmentSeconds(name,speed);
                Call(assessment,"BeginSegment",new CoachActionController.SegmentPlaybackInfo(name,speed));
                SetSongTime(song,clock);
                Call(entry.rhythm,"HandleCoachSegmentStarted",new CoachActionController.SegmentPlaybackInfo(name,speed));
                for(int n=1;n<=Math.Ceiling(seconds*30);n++)
                {
                    double t=Math.Min(seconds,n/30d),dt=t-(n-1)/30d,now=clock+t;count++;
                    coach.Play(name,0,(float)(t/seconds));coach.Update(0);
                    bool available=Apply(to,from,rest,scenario,now,duration);
                    if(available)motion.ReportFrame((float)now,55);else motion.SetAvailable(false);
                    Call(assessment,"Update");
                    typeof(TrainingToleranceScenarios).GetMethod("ScoreWithHistory",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{source,patient,coach,(float)dt});
                    Call(judge,"HandleLimbScoresChanged",source.LastLimbScores);
                    SetSongTime(song,now);
                    foreach(var note in ((System.Collections.IEnumerable)Get(entry.rhythm,"activeNotes")).Cast<RhythmNoteView>().ToArray())Call(note,"Update");
                    Call(assessment,"SampleRhythm",dt);
                    var limbs=source.LastLimbScores;
                    if(available){measured++;totalQuality+=(limbs.leftArm.rawScore+limbs.rightArm.rawScore+limbs.leftLeg.rawScore+limbs.rightLeg.rawScore)/4;}
                    csv.WriteLine(string.Join(",",F(now),F(scenario=="duration_fit"?now/duration*sourceDuration:now),available,F(limbs.leftArm.rawScore),F(limbs.rightArm.rawScore),F(limbs.leftLeg.rawScore),F(limbs.rightLeg.rawScore),F(assessment.FinalScore.Coverage)));
                }
                Call(assessment,"EndSegment",new CoachActionController.ScoringCheckpointInfo(name,0,1,rep,direction==0,0));clock+=seconds;
            }
        }
        assessment.Finish();Save(scenario,duration,measured,count,measured>0?totalQuality/measured:0);entry.rhythm.StopRhythmMode();
    }
    static void SetSongTime(RhythmSongClock song,double time)=>Set(song,"startDspTime",AudioSettings.dspTime+(double)Get(song,"calibrationOffsetSeconds")-time);
    static void Save(string scenario,double duration,int measured,int count,double quality)
    {
        var s=assessment.FinalScore;
        File.AppendAllText(Output+"/results.csv",string.Join(",",index,Cases[index].folder,Cases[index].scene,scenario,F(s.ExactScore),s.CanPublish,F(s.Coverage),F(s.ValidHold),F(s.TargetHold),s.ContinuousCompleted,s.Complete,s.Planned,F(s.TargetQuality),F(s.ProcessQuality),F(s.ReturnQuality),F(sourceDuration),F(duration),F(quality),measured,count,s.ExpectedHits,s.JudgedHits,s.SuccessfulHits,"COMPLETED")+"\n");
        Log(index+" "+Cases[index].folder+" "+scenario+" score="+F(s.ExactScore)+" coverage="+F(s.Coverage)+" publish="+s.CanPublish);
    }
    static string F(double value)=>value.ToString("0.######",CI);
    static object Get(object target,string name)=>target.GetType().GetField(name,Private).GetValue(target);
    static void Set(object target,string name,object value)=>target.GetType().GetField(name,Private).SetValue(target,value);
    static object Call(object target,string name,params object[] args)=>target.GetType().GetMethod(name,Private).Invoke(target,args);
    static void Log(string message){File.AppendAllText(Output+"/run.log",message+"\n");Debug.Log("[ExternalRecordingScore] "+message);}
}
