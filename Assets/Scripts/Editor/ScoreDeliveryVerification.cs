using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class ScoreDeliveryVerification
{
    const string Flag="ScoreDeliveryVerification";
    const string Output="output/score-delivery/";
    const BindingFlags P=BindingFlags.Instance|BindingFlags.NonPublic;
    static readonly string[] Scenes=GameTestMenu.Scenes.Concat(new[]{"SideBridgeOpposite_RingBridge_Dynamic","SideBridgeOpposite_RingBridge_Hold30"}).Distinct().ToArray();
    static int index,checks;
    static double began;
    [Serializable] sealed class ActionResult {public string trainingMode;public int overallScore;public string scoreMappingVersion;}
    [Serializable] sealed class GameResult {public int score;public string scoreMappingVersion;}
    [Serializable] sealed class Result {public string status;public int overallScore;public ActionResult[] actionResults;public GameResult[] gameResults;}
    static ScoreDeliveryVerification(){if(SessionState.GetBool(Flag,false)){began=EditorApplication.timeSinceStartup;EditorApplication.update+=Tick;}}
    public static void Run()
    {
        Directory.CreateDirectory(Output);File.WriteAllText(Output+"verification.txt","Synthetic settlement evidence; real scene bindings and production serialization. No network send.\n");
        EditorSceneManager.OpenScene("Assets/Scenes/"+Scenes[0]+".unity");
        index=checks=0;began=EditorApplication.timeSinceStartup;
        SessionState.SetBool(Flag,true);EditorApplication.update+=Tick;EditorApplication.isPlaying=true;
    }
    static void Check(bool pass,string why){checks++;if(!pass)throw new Exception(why);}
    static void Log(string s){File.AppendAllText(Output+"verification.txt",s+"\n");Debug.Log(s);}
    static void Tick()
    {
        if(!EditorApplication.isPlaying||EditorApplication.isCompiling)return;
        try
        {
            Check(EditorApplication.timeSinceStartup-began<240,"Scene binding timeout");
            var entry=UnityEngine.Object.FindObjectOfType<GameWorkoutScene>();
            if(entry==null||entry.gameObject.scene.name!=Scenes[index]||entry.FinalScore==null)return;
            var panel=UnityEngine.Object.FindObjectsOfType<TrainingResultPanel>(true).FirstOrDefault();
            if(panel==null)return;
            if(index==0){PreparePhone();Lifecycle();}
            var score=entry.FinalScore;
            Reset(score,GameWorkoutPlan.IsTimedHold(entry.actionId));
            // Exercise the actual menu event's registered scene/session subscribers.
            ((Action)Get(entry.menu,"TrainingStarted"))?.Invoke();
            SpineFlowTrainingSession.BeginGameTraining("simple"); // legacy callback follows the shared menu event
            Observe(score);panel.Show("合同测试",score);
            Check(!panel.ReturnButton.interactable,"Pending settlement can be returned before final endpoint evidence");
            score.Finish();panel.Refresh("合同测试",score);
            var snapshot=SpineFlowTrainingSession.LastGameResult;
            Check(snapshot!=null&&snapshot.Available&&snapshot.Score==score.Score,"Scene did not publish its authoritative score: "+entry.actionId);
            Check(panel.ScoreLabel.text=="75"&&snapshot.Score==75,"Half dose must be 75 in display and export");
            string metric=((TMPro.TMP_Text)Get(panel,"quality")).text;
            Check(metric.Contains(GameWorkoutPlan.IsTimedHold(entry.actionId)?"10.0 / 20.0":"1 / 2"),"Missing numerator/denominator: "+metric);
            var saved=snapshot.Score;
            SpineFlowTrainingSession.CompleteGameTraining(new[]{new DeadBugCheckpointScore{isUp=true,averageScore=40,bestScore=40,holdFrameCount=30}},20,20);
            var phone=UnityEngine.Object.FindObjectOfType<SpineFlowTrainingSession>();
            string json=(string)Call(phone,"BuildResultJson");var result=JsonUtility.FromJson<Result>(json);
            Check(result.gameResults.Length==1&&result.gameResults[0].score==saved,"Legacy callback replaced settlement");
            Check(result.gameResults[0].scoreMappingVersion==FinalTrainingScore.Version,"Wrong game score version");
            Check(result.actionResults.Single(a=>a.trainingMode=="game").overallScore==saved,"Action and game score disagree");
            Check(result.overallScore==Mathf.RoundToInt(80*.7f+saved.Value*.3f),"Legacy session aggregate semantics changed");
            File.WriteAllText(Output+Scenes[index]+"-mode.json",snapshot.ToDoctorModeJson());
            File.WriteAllText(Output+Scenes[index]+"-legacy.json",json);
            Log("PASS "+Scenes[index]+": UI="+saved+", game/action export="+saved+", V2 mode="+saved+", old callback ignored.");
            SpineFlowTrainingSession.ReleaseFinalGameTraining(score);
            score.Reset(FinalTrainingScore.Mode.TimedHold,new[]{new FinalTrainingScore.Plan(3,1,1,1)});
            Check(snapshot.Score==saved,"Export retained a mutable source reference");
            index++;
            if(index==Scenes.Length){Log("PASS all "+Scenes.Length+" scene bindings and lifecycle cases; checks="+checks);Finish(0);}
            else SceneManager.LoadScene(Scenes[index]);
        }
        catch(Exception e){Log("FAIL "+e);Finish(1);}
    }
    static void Lifecycle()
    {
        int emitted=0;Action<FinalTrainingResult> listener=r=>emitted++;
        SpineFlowTrainingSession.GameResultReady+=listener;
        try
        {
            var a=new FinalTrainingScore();Reset(a,false);SpineFlowTrainingSession.BeginFinalGameTraining(a,"test","standard",false);Observe(a);
            SpineFlowTrainingSession.ReleaseFinalGameTraining(a);a.Finish();
            Check(emitted==0&&SpineFlowTrainingSession.LastGameResult==null,"Canceled run published late");
            SpineFlowTrainingSession.CompleteGameTraining(new[]{new DeadBugCheckpointScore{isUp=true,averageScore=99,bestScore=99,holdFrameCount=30}},20,20);
            Check(Get(UnityEngine.Object.FindObjectOfType<SpineFlowTrainingSession>(),"gameMeasurement")==null,"Canceled run accepted a late legacy callback");
            var b=new FinalTrainingScore();Reset(b,true);SpineFlowTrainingSession.BeginFinalGameTraining(b,"test","standard",false);Observe(b);b.Finish();b.Finish();
            Check(emitted==1&&SpineFlowTrainingSession.LastGameResult.Score==75,"Duplicate event or incorrect hold ratio");
            var c=new FinalTrainingScore();Reset(c,true);SpineFlowTrainingSession.BeginFinalGameTraining(c,"test","standard",false);c.ObserveCoverage(0,20,false);c.Finish();
            var missing=SpineFlowTrainingSession.LastGameResult;
            Check(!missing.Available&&missing.Score==null&&missing.ToDoctorModeJson().Contains("\"score\":null"),"Missing data exported as a measured zero");
            File.WriteAllText(Output+"missing-mode.json",missing.ToDoctorModeJson());
            File.WriteAllText(Output+"missing-legacy.json",(string)Call(UnityEngine.Object.FindObjectOfType<SpineFlowTrainingSession>(),"BuildResultJson"));
            var d=new FinalTrainingScore();Reset(d,true);SpineFlowTrainingSession.BeginFinalGameTraining(d,"test","standard",true);Observe(d);d.Finish();
            Check(SpineFlowTrainingSession.LastGameResult.ToDoctorModeJson().Contains("NOT_STARTED"),"Preview exported as training");
            File.WriteAllText(Output+"preview-mode.json",SpineFlowTrainingSession.LastGameResult.ToDoctorModeJson());
            File.WriteAllText(Output+"preview-legacy.json",(string)Call(UnityEngine.Object.FindObjectOfType<SpineFlowTrainingSession>(),"BuildResultJson"));
            var e=new FinalTrainingScore();Reset(e,false);SpineFlowTrainingSession.BeginFinalGameTraining(e,"test","standard",false);e.ObserveCoverage(0,4,true);
            e.ObservePart(0,FinalTrainingScore.Part.Target,2,true,0);var end=new FinalScoreWindow(.25);end.Add(.25,0);e.SetEndpoint(0,false,end,.25);e.Finish();
            Check(SpineFlowTrainingSession.LastGameResult.Score==40,"Valid stationary evidence was hidden instead of scoring zero");
            File.WriteAllText(Output+"stationary-mode.json",SpineFlowTrainingSession.LastGameResult.ToDoctorModeJson());
            File.WriteAllText(Output+"stationary-legacy.json",(string)Call(UnityEngine.Object.FindObjectOfType<SpineFlowTrainingSession>(),"BuildResultJson"));
            SpineFlowTrainingSession.ReleaseFinalGameTraining(e);
            Log("PASS cancel, replay/reset, duplicate finish, unavailable=null, measured zero, preview and immutable snapshots.");
        }
        finally{SpineFlowTrainingSession.GameResultReady-=listener;}
    }
    static void Reset(FinalTrainingScore s,bool hold)
    {
        s.Reset(hold?FinalTrainingScore.Mode.TimedHold:FinalTrainingScore.Mode.Repetition,new[]{new FinalTrainingScore.Plan(hold?22:4,hold?20:2,1,1)});
        if(!hold)s.ExpectHits(2);
    }
    static void Observe(FinalTrainingScore s)
    {
        s.ObserveCoverage(0,s.Kind==FinalTrainingScore.Mode.TimedHold?20:4,true);
        if(s.Kind==FinalTrainingScore.Mode.TimedHold){s.ObserveHold(0,10,true,true);return;}
        s.RecordHit(true);s.RecordHit(false);
        s.ObserveMovement(0,Vector2.zero,true,false,false);s.ObserveMovement(0,Vector2.one,false,true,false);s.ObserveMovement(0,Vector2.zero,true,false,true);
        s.ObservePart(0,FinalTrainingScore.Part.Target,2,true,100);s.ObservePart(0,FinalTrainingScore.Part.Lift,1,true,0);s.ObservePart(0,FinalTrainingScore.Part.Lower,1,true,0);
        var end=new FinalScoreWindow(.25);end.Add(.25,100);s.SetEndpoint(0,false,end,.25);
    }
    static void PreparePhone()
    {
        var phone=UnityEngine.Object.FindObjectOfType<SpineFlowTrainingSession>();var field=phone.GetType().GetField("startPayload",P);
        const string launch="{\"protocolVersion\":1,\"messageType\":\"START_SESSION\",\"sessionId\":\"score_contract\",\"userId\":\"synthetic_patient\",\"requestToken\":\"fixture\",\"callback\":{\"packageName\":\"com.metaspine.mobile\",\"action\":\"com.metaspine.action.AR_SESSION_RESULT\"},\"trainingPlan\":{\"recommendedActions\":[{\"actionId\":\"test_coach\",\"arTaskType\":\"coach\",\"sets\":1,\"reps\":1,\"prescriptionItemId\":7,\"prescriptionPosition\":0},{\"actionId\":\"test_game\",\"arTaskType\":\"game\",\"sets\":1,\"reps\":1,\"prescriptionItemId\":7,\"prescriptionPosition\":0}]}}";
        field.SetValue(phone,JsonUtility.FromJson(launch,field.FieldType));
        SpineFlowTrainingSession.BeginCoachTraining();phone.GetType().GetField("coachStartedAt",P).SetValue(phone,Time.realtimeSinceStartup-10);
        SpineFlowTrainingSession.CompleteCoachTraining(new[]{new SegmentScore{segmentKind=TrainingSegmentKind.CoreAction,averageScore=80,bestScore=80,rawAverageScore=80,rawBestScore=80,frameCount=60}},20,20,1);
    }
    static object Get(object o,string n)=>o.GetType().GetField(n,P).GetValue(o);
    static object Call(object o,string n,params object[] args)=>o.GetType().GetMethod(n,P).Invoke(o,args);
    static void Finish(int code){SessionState.SetBool(Flag,false);EditorApplication.update-=Tick;EditorApplication.Exit(code);}
}
