using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class RingStarHoldGamesVerification
{
    const string Flag="RingStarHoldGamesVerification",Output="output/ring-star-holds/";
    const BindingFlags P=BindingFlags.Instance|BindingFlags.NonPublic;
    static int index,stage,checks;static double began,phaseAt,frozen;
    static GameWorkoutScene entry;static HipThrustTaikoController game;static HipThrustRingBridgeView shell;
    static RingStarHoldPresentation stars;static RecordedActionHoldScoring scoring;static AvatarMotionSource input;
    static Animator patient;static HumanPoseHandler from,to;
    static RingStarHoldGamesVerification(){if(SessionState.GetBool(Flag,false)){began=EditorApplication.timeSinceStartup;EditorApplication.update+=Tick;}}
    public static void Run()
    {
        Directory.CreateDirectory(Output);Directory.CreateDirectory("output/prescribed-hold");
        File.WriteAllText(Output+"verification.txt","Original delivery art; real game clocks/UI; synthetic separate patient skeleton. No wearable validation.\n");
        index=stage=checks=0;began=EditorApplication.timeSinceStartup;
        EditorSceneManager.OpenScene(RingStarHoldGamesBuilder.Scene(0));SessionState.SetBool(Flag,true);EditorApplication.update+=Tick;EditorApplication.isPlaying=true;
    }
    static void Check(bool ok,string why){checks++;if(!ok)throw new Exception(why);}
    static void Log(string line){File.AppendAllText(Output+"verification.txt",line+"\n");Debug.Log(line);}
    static void Tick()
    {
        if(!EditorApplication.isPlaying||EditorApplication.isCompiling)return;
        try
        {
            Check(EditorApplication.timeSinceStartup-began<420,"Star hold verification timeout");
            var current=UnityEngine.Object.FindObjectOfType<GameWorkoutScene>();
            if(current==null||current.gameObject.scene.name!=Path.GetFileNameWithoutExtension(RingStarHoldGamesBuilder.Scene(index)))return;
            if(current.GetComponent<TrainingResultView>()?.Root==null)return;
            if(entry!=current)
            {
                from?.Dispose();to?.Dispose();entry=current;game=entry.taiko;scoring=game.RuleScoring.recordedAction;
                Check((bool)entry.GetType().GetField("usesFiveImu",P).GetValue(entry),"Star game is missing the mobile five-IMU route");
                // This fixture feeds a separate synthetic skeleton, without a physical model session.
                Set(entry,"usesFiveImu",false);
                shell=UnityEngine.Object.FindObjectOfType<HipThrustRingBridgeView>();stars=UnityEngine.Object.FindObjectOfType<RingStarHoldPresentation>();patient=entry.scorer.UserAnimator;
                foreach(var r in UnityEngine.Object.FindObjectsOfType<EVMC4U.ExternalReceiver>())r.enabled=false;
                foreach(var r in UnityEngine.Object.FindObjectsOfType<VmcGameModeSourceBridge>())r.enabled=false;
                foreach(var h in UnityEngine.Object.FindObjectsOfType<CoachHapticFeedbackController>())h.enabled=false;
                foreach(var h in UnityEngine.Object.FindObjectsOfType<RhythmHitHapticAdapter>())h.enabled=false;
                input=UnityEngine.Object.FindObjectOfType<AvatarMotionSource>();input.Configure(patient);
                entry.scorer.StopAllCoroutines();Set(entry.scorer,"calibrated",true);Set(entry.scorer,"calibrating",false);
                from=new HumanPoseHandler(game.CoachAnimator.avatar,game.CoachAnimator.transform);to=new HumanPoseHandler(patient.avatar,patient.transform);
            }
            Feed();
            if(stage==0)
            {
                Check(stars!=null&&!shell.renderPhaseChart,"New presentation not installed");
                Check(UnityEngine.Object.FindObjectsOfType<HipThrustHitParticles>(true).Where(p=>p.gameObject.scene==entry.gameObject.scene).All(p=>!p.enabled),"Old hit puff overlaps star tails");
                entry.menu.SelectStandardDifficulty();
                input.SetAvailable(false);entry.menu.StartTraining();Check(entry.IsMenuVisible,"Start accepted without input");Feed();
                foreach(float seconds in new[]{20f,45f,0f})Replay(seconds,2);
                Replay(2,5);Interactions();
                entry.StopTraining();game.PrescriptionDose.SetDose(1,1,2,out _);Feed();Capture("menu");
                entry.menu.StartTraining();Check(!entry.IsMenuVisible,"Visible Start failed");phaseAt=EditorApplication.timeSinceStartup;stage=1;return;
            }
            if(stage==1)
            {
                if(!game.IsRunning)return;
                Check(EditorApplication.timeSinceStartup-phaseAt>=4.7,"Shared 5-second countdown skipped");
                game.TogglePause();frozen=game.Elapsed;phaseAt=EditorApplication.timeSinceStartup;stage=2;return;
            }
            if(stage==2)
            {
                if(EditorApplication.timeSinceStartup-phaseAt<.25)return;
                Check(Math.Abs(game.Elapsed-frozen)<.001,"Pause advanced hold clock");
                stars.Render();Check(stars.ActiveNotes.All(n=>!n.Highlighted&&n.ParticleCount==0),"Pause left HIT effects active");
                game.TogglePause();Time.timeScale=2;stage=3;return;
            }
            if(stage==3)
            {
                if(!entry.FinalScore.Finished)return;
                Time.timeScale=1;var result=entry.GetComponent<TrainingResultView>();if(!result.Root.activeInHierarchy)return;result.Refresh();
                Check(result.Root.activeInHierarchy,"No unified settlement");
                Check(SpineFlowTrainingSession.LastGameResult?.Action==entry.actionId,"New scene missing final-score delivery");
                stars.Render();Check(stars.ActiveNotes.Count==0,"Notes remained on settlement");Capture("result");
                result.Root.GetComponent<TrainingResultPanel>().ReturnButton.onClick.Invoke();Check(entry.IsMenuVisible,"Result return failed");
                Feed();entry.menu.StartTraining();entry.StopTraining();phaseAt=EditorApplication.timeSinceStartup;Time.timeScale=8;stage=4;return;
            }
            if(stage==4&&EditorApplication.timeSinceStartup-phaseAt>1)
            {
                Time.timeScale=1;Check(entry.IsMenuVisible&&!game.IsRunning&&stars.ActiveNotes.Count==0,"Canceled countdown restarted");
                Log("PASS "+RingStarHoldGamesBuilder.Actions[index]+": no-input gate, real start/countdown, pause, natural settlement, export, return and cancel.");
                index++;stage=0;from.Dispose();to.Dispose();from=to=null;entry=null;
                if(index==2){Log("PASS BOTH STAR HOLD GAMES checks="+checks);Finish(0);}else SceneManager.LoadScene(Path.GetFileNameWithoutExtension(RingStarHoldGamesBuilder.Scene(index)));
            }
        }
        catch(Exception e){Log("FAIL "+e);Debug.LogException(e);Finish(1);}
    }
    static void Feed(){var pose=new HumanPose();from.GetHumanPose(ref pose);to.SetHumanPose(ref pose);input.ReportFrame(Time.unscaledTime,55);Set(entry.scorer,"calibrated",true);}
    static void Begin(float duration,int reps)
    {
        entry.StopTraining();
        string json="{\"prescriptionContractVersion\":2,\"items\":[{\"itemId\":11,\"actionId\":\""+(index==0?"8":"7")+"\",\"sets\":1,\"reps\":"+reps+(duration>0?",\"holdSeconds\":"+duration.ToString(System.Globalization.CultureInfo.InvariantCulture):"")+"}]}";
        Check(game.PrescriptionDose.SetPrescriptionJson(json,11,out var error),error);
        ((GameObject)Get(entry.menu,"menuRoot")).SetActive(false);entry.gameCanvas.gameObject.SetActive(true);Feed();game.StartMode();Call(shell,"LateUpdate");stars.Render();
    }
    static void Sample(double now)
    {
        Set(game,"elapsed",now);Call(game,"RenderTimeline");Feed();game.RuleScoring.Tick(1f/30);entry.GetComponent<GameTrainingAssessment>().ObserveBridge(1f/30);stars.Render();
    }
    static void Replay(float duration,int reps)
    {
        Begin(duration,reps);float goal=duration==0?30:duration;int previous=-1,pairs=0;
        for(int f=1;f<=Math.Ceiling(game.Duration*30);f++)
        {
            double now=Math.Min(game.Duration,f/30d);Sample(now);var plan=game.AssessmentRepetitions();int ri=0;for(int j=1;j<plan.Length&&now>=plan[j].start;j++)ri=j;
            var rep=plan[ri];Check(Math.Abs(rep.lower-rep.top-goal)<.001,"Prescription hold duration lost");
            Check(stars.ActiveNotes.Count<=2,"Extra notes appeared");
            if(now>=rep.start&&now<rep.lower)
            {
                Check(stars.ActiveNotes.Count==2,"Lift did not spawn the original limb pair");
                Check(stars.ActiveNotes[0].Target==scoring.firstTargets[rep.cycle%scoring.firstTargets.Length]&&stars.ActiveNotes[1].Target==scoring.secondTargets[rep.cycle%scoring.secondTargets.Length],"Pair order differs from recorded repetition");
                if(ri!=previous){pairs++;previous=ri;}
                foreach(var n in stars.ActiveNotes)
                {
                    Check(Math.Abs(n.TailLength-(now<rep.top?goal:rep.lower-now)*stars.tailUnitsPerSecond)<.001,"Tail not proportional to remaining hold time");
                    if(now<rep.top)Check(!n.Highlighted&&n.ParticleCount==0,"Approach produced fake HIT");
                    if(now>rep.top+.2)Check(n.Highlighted,"Correct target failed original HIT threshold");
                }
            }
            else Check(stars.ActiveNotes.Count==0,"Notes spawned during return/preparation");
        }
        entry.GetComponent<GameTrainingAssessment>().Finish();Check(entry.FinalScore.CanPublish&&entry.FinalScore.Score>=98,"Hold settlement regressed");
        Check(pairs==reps,"Wrong number of spawn events");Log($"PASS {RingStarHoldGamesBuilder.Actions[index]} {reps}x{goal}s: paired spawning/alternation, exact length, timed removal, final={entry.FinalScore.Score}.");
        game.StopMode();stars.Render();
    }
    static void Interactions()
    {
        Begin(30,1);var rep=game.AssessmentRepetitions()[0];
        for(int f=1;f/30d<rep.top+4;f++)Sample(f/30d);
        foreach(var n in stars.ActiveNotes)n.GetComponentInChildren<ParticleSystem>().Simulate(.15f,true,false,true);
        Check(stars.ActiveNotes.All(n=>n.Highlighted&&n.ParticleCount>0),"HIT has no tail particles");Capture("hit");
        if(index==0){Capture("hit-4x3",1280,960);Capture("hit-wide",1920,888);Capture("hit");}
        float length=stars.ActiveNotes[0].TailLength;game.TogglePause();stars.Render();
        Check(stars.ActiveNotes.All(n=>!n.Highlighted&&n.ParticleCount==0)&&stars.ActiveNotes[0].TailLength==length,"Paused effects or tail changed");game.TogglePause();
        input.SetAvailable(false);game.RuleScoring.Tick(1f/30);stars.Render();
        Check(stars.ActiveNotes.All(n=>!n.Highlighted&&n.ParticleCount==0),"Signal loss did not immediately clear effects");Capture("miss");
        Sample(game.Elapsed+1d/30);
        Check(stars.ActiveNotes.All(n=>n.Highlighted),"Recovery did not relight");
        var pose=new HumanPose();from.GetHumanPose(ref pose);var resting=new HumanPose();
        double now=game.Elapsed;Set(game,"elapsed",rep.start);Call(game,"RenderTimeline");from.GetHumanPose(ref resting);Set(game,"elapsed",now);Call(game,"RenderTimeline");
        var target=stars.ActiveNotes.First(n=>n.Target==RhythmBodyTarget.LeftHand||n.Target==RhythmBodyTarget.RightHand).Target;
        string prefix=target==RhythmBodyTarget.LeftHand?"Left":"Right";
        for(int m=0;m<pose.muscles.Length;m++)if(HumanTrait.MuscleName[m].StartsWith(prefix)&&(HumanTrait.MuscleName[m].Contains("Arm")||HumanTrait.MuscleName[m].Contains("Forearm")||HumanTrait.MuscleName[m].Contains("Shoulder")))pose.muscles[m]=resting.muscles[m];
        to.SetHumanPose(ref pose);input.ReportFrame((float)now,55);game.RuleScoring.Tick(1f/30);stars.Render();
        Check(!stars.ActiveNotes.Single(n=>n.Target==target).Highlighted&&stars.ActiveNotes.Single(n=>n.Target!=target).Highlighted,"HIT effects are not independent per limb");Capture("one-limb");
        var reference=(RhythmMovementRange)Get(scoring,"range");foreach(var n in stars.ActiveNotes)Check(n.Highlighted==RhythmPoseJudge.MeetsEndpoint(entry.scorer,reference,n.Target,entry.menu.SelectedDifficultyKey,out _),"Hold HIT differs from repetition HIT");
        Sample(rep.lower);Check(stars.ActiveNotes.Count==0,"Tail did not finish at prescribed time");entry.StopTraining();
        Log("PASS independent HIT / fail / lost signal / recovery / pause / end, no stale particles or glow.");
    }
    static void Capture(string suffix,int width=1688,int height=950)
    {
        var flags=BindingFlags.Static|BindingFlags.NonPublic;var type=typeof(PrescribedHoldVerification);
        type.GetField("entry",flags).SetValue(null,entry);type.GetField("game",flags).SetValue(null,game);type.GetField("view",flags).SetValue(null,shell);
        string name=RingStarHoldGamesBuilder.Actions[index]+"-star-"+suffix;
        type.GetMethod("Capture",flags).Invoke(null,new object[]{name,width,height});File.Copy("output/prescribed-hold/"+name+".png",Output+name+".png",true);
    }
    static object Get(object o,string n)=>o.GetType().GetField(n,P).GetValue(o);
    static void Set(object o,string n,object v)=>o.GetType().GetField(n,P).SetValue(o,v);
    static void Call(object o,string n)=>o.GetType().GetMethod(n,P).Invoke(o,null);
    static void Finish(int code){SessionState.SetBool(Flag,false);EditorApplication.update-=Tick;Time.timeScale=1;from?.Dispose();to?.Dispose();EditorApplication.Exit(code);}
}
