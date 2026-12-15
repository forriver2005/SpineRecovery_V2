using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class GameHoldRecoveryVerification
{
    const string Flag="GameHoldRecoveryVerification";
    const BindingFlags F=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    static readonly string[] HoldScenes={"Crunch_RingBridge_Hold30","LyingCat_RingBridge_Hold30","HipThrust_RingBridge_Hold30","BirdDog_RingBridge_Hold30","DeadBug_RingBridge_Hold30","BirdDog_RingStar_Hold","DeadBug_RingStar_Hold","SideBridge_RingBridge_Hold30","SideBridgeRight_RingBridge_Hold30","SideBridgeOpposite_RingBridge_Hold30"};
    static bool Dynamic=>SessionState.GetBool(Flag+"Dynamic",false);
    static string[] Scenes=>Dynamic?new[]{"HipThrust_RingBridge_NewScoring","HipThrust_TaikoNight_Dynamic","SideBridge_RingBridge_Dynamic","SideBridgeRight_RingBridge_Dynamic","SideBridgeOpposite_RingBridge_Dynamic"}:HoldScenes;
    static string Report=>"output/game-ratio/"+(Dynamic?"dynamic.txt":"holds.txt");
    public static void RunDynamic(){SessionState.SetBool(Flag+"Dynamic",true);Run();}
    static int index;static double began;
    static GameHoldRecoveryVerification(){if(SessionState.GetBool(Flag,false))EditorApplication.update+=Tick;}
    static object Get(object o,string n)=>o.GetType().GetField(n,F).GetValue(o);
    static void Set(object o,string n,object v)=>o.GetType().GetField(n,F).SetValue(o,v);
    static void Call(object o,string n)=>o.GetType().GetMethod(n,F).Invoke(o,null);
    static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
    static void Log(string t){File.AppendAllText(Report,t+"\n");Debug.Log(t);}
    public static void Run()
    {
        Directory.CreateDirectory("output/game-ratio");File.WriteAllText(Report,"Recorded skeleton replay in real game scenes, synthetic input; no hardware calibration claim.\n");
        index=0;began=EditorApplication.timeSinceStartup;
        EditorSceneManager.OpenScene("Assets/Scenes/"+Scenes[0]+".unity");SessionState.SetBool(Flag,true);EditorApplication.update+=Tick;EditorApplication.isPlaying=true;
    }
    static void Tick()
    {
        if(!EditorApplication.isPlaying||EditorApplication.isCompiling)return;
        try
        {
            if(began==0)began=EditorApplication.timeSinceStartup;
            Check(EditorApplication.timeSinceStartup-began<300,"Hold verification timeout");
            var entry=UnityEngine.Object.FindObjectOfType<GameWorkoutScene>();
            if(entry==null||entry.gameObject.scene.name!=Scenes[index]||entry.GetComponent<TrainingResultView>()?.Root==null)return;
            foreach(var receiver in UnityEngine.Object.FindObjectsOfType<EVMC4U.ExternalReceiver>())receiver.enabled=false;
            foreach(var receiver in UnityEngine.Object.FindObjectsOfType<VmcGameModeSourceBridge>())receiver.enabled=false;
            foreach(var h in UnityEngine.Object.FindObjectsOfType<CoachHapticFeedbackController>())h.enabled=false;
            Set(entry,"usesFiveImu",false);entry.scorer.StopAllCoroutines();entry.scorer.enabled=false;Set(entry.scorer,"calibrated",true);
            entry.menu.SelectStandardDifficulty();var game=entry.taiko;var input=UnityEngine.Object.FindObjectsOfType<AvatarMotionSource>().First(x=>x.Model==entry.scorer.UserAnimator.gameObject);
            entry.StopTraining();string error;Check(game.PrescriptionDose!=null?game.PrescriptionDose.SetDose(1,2,Dynamic?0:5,out error):game.SetActionRepetitionCount(2,out error),error);
            foreach(string scenario in new[]{"follow","rest","missing","gap","late"})
            {
                ((GameObject)Get(entry.menu,"menuRoot")).SetActive(false);((GameObject)Get(entry.menu,"gamingCanvasRoot")).SetActive(true);
                Set(entry.scorer,"calibrated",true);game.StartMode();var assessment=entry.GetComponent<GameTrainingAssessment>();
                Check(game.RuleScoring.TargetsReady,"No references");int pulses=0;Action pulse=()=>pulses++;game.RuleScoring.HoldHitEntered+=pulse;
                using(var from=new HumanPoseHandler(game.CoachAnimator.avatar,game.CoachAnimator.transform))
                using(var to=new HumanPoseHandler(entry.scorer.UserAnimator.avatar,entry.scorer.UserAnimator.transform))
                {
                    Set(game,"elapsed",game.AssessmentRepetitions()[0].start);Call(game,"RenderTimeline");var rest=new HumanPose();from.GetHumanPose(ref rest);rest.muscles=(float[])rest.muscles.Clone();
                    for(int f=1;f<=Math.Ceiling(game.Duration*60);f++)
                    {
                        double now=Math.Min(game.Duration,f/60d);Set(game,"elapsed",now);Call(game,"RenderTimeline");var pose=new HumanPose();from.GetHumanPose(ref pose);
                        var rep=game.AssessmentRepetitions().LastOrDefault(r=>now>=r.start);double middle=(rep.top+rep.lower)*.5;
                        to.SetHumanPose(ref pose);if(scenario=="rest")to.SetHumanPose(ref rest);
                        input.ReportFrame((float)now,55);
                        if(scenario=="missing"||(scenario=="gap"&&now>=middle&&now<middle+.5)||(scenario=="late"&&now<rep.top))input.SetAvailable(false);
                        game.RuleScoring.Tick(1f/60);assessment.ObserveBridge(1f/60);if(Dynamic)Call(game,"UpdateJudgements");
                    }
                }
                assessment.Finish();var s=assessment.FinalScore;
                Log(Scenes[index]+" "+scenario+": score="+s.Score+" hold="+s.ValidHold.ToString("F3")+"/"+s.TargetHold+" hits="+s.SuccessfulHits+"/"+s.ExpectedHits+" pulses="+pulses+" available="+s.CanPublish);
                if(scenario=="missing")Check(s.ValidHold==0&&!s.CanPublish,"Missing data earned score");
                if(scenario=="rest")Check(s.Score<=(Dynamic?75:40),"Rest earned hold credit");
                if(scenario=="follow")Check(s.Score>=95,"Correct hold rejected");
                if(!Dynamic&&index<2&&scenario=="late")Check(s.Score>=95,"Direct target entry requires another rest");
                if(!Dynamic&&index<2&&scenario=="gap")Check(s.Score>=80&&pulses>=4,"Recovery failed to resume/repulse");
                game.RuleScoring.HoldHitEntered-=pulse;game.StopMode();
            }
            entry.StopTraining();index++;
            if(index==Scenes.Length){Log("PASS all hold scenes and recovery cases");Finish(0);}else SceneManager.LoadScene(Scenes[index]);
        }
        catch(Exception e){Log("FAIL "+e);Finish(1);}
    }
    static void Finish(int code){SessionState.SetBool(Flag,false);SessionState.SetBool(Flag+"Dynamic",false);EditorApplication.update-=Tick;EditorApplication.Exit(code);}
}
