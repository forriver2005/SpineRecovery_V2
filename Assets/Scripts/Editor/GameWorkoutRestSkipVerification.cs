using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class GameWorkoutRestSkipVerification
{
    const string Flag="GameWorkoutRestSkipVerification",Report="output/game-prescription-sets/workout-skip.txt";
    const BindingFlags F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
    static readonly Type Model=typeof(GameWorkoutScene).Assembly.GetType("FiveImuVmcSession");
    static GameWorkoutScene game;static object model,frame;static int stage,frames,starts;static double began,restAt;static bool ready;
    static object Get(object o,string n)=>o.GetType().GetField(n,F).GetValue(o);
    static void Set(object o,string n,object v)=>o.GetType().GetField(n,F).SetValue(o,v);
    static object Call(object o,string n,params object[] args)=>o.GetType().GetMethod(n,F).Invoke(o,args);
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
    static GameWorkoutRestSkipVerification(){if(SessionState.GetBool(Flag,false))EditorApplication.update+=Tick;}
    public static void Run()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Report));File.WriteAllText(Report,"Standalone workout, natural game completion, explicit skip through result button. Synthetic model acceptance.\n");
        EditorSceneManager.OpenScene("Assets/Scenes/HipThrust_RingBridge_Hold30.unity");SessionState.SetBool(Flag,true);EditorApplication.update+=Tick;EditorApplication.isPlaying=true;
    }
    static void Tick()
    {
        if(!EditorApplication.isPlaying||EditorApplication.isCompiling)return;
        try
        {
            if(began==0)began=EditorApplication.timeSinceStartup;
            Check(EditorApplication.timeSinceStartup-began<90,"Standalone skip test timed out");
            game=UnityEngine.Object.FindObjectOfType<GameWorkoutScene>();if(game==null)return;
            if(!ready)
            {
                model=Model.GetField("instance",F).GetValue(null);if(Get(model,"receiver")==null)return;
                Call(model,"StopReceiving",false);
                var state=Activator.CreateInstance(Model.GetNestedType("ActionState",BindingFlags.NonPublic));
                Set(state,"action","hipthrust");Set(state,"startPose","accepted-test");Set(state,"calibrationSessionId",1);
                frame=Activator.CreateInstance(Model.GetNestedType("Frame",BindingFlags.NonPublic));var joints=new float[96];for(int i=0;i<24;i++)joints[i*4+3]=1;
                Set(frame,"joints",joints);Set(frame,"rootTranslation",new float[3]);Set(frame,"actionState",state);
                Set(model,"action","hipthrust");Set(model,"startPose","accepted-test");Set(model,"calibrationSessionId",1);Set(model,"newestFrame",-1);Set(model,"calibrationFrame",frame);
                Set(model,"lifetime",new System.Threading.CancellationTokenSource());game.menu.TrainingStarted+=()=>starts++;ready=true;
            }
            Set(frame,"frame",++frames);Call(model,"Accept",frame);
            if(EditorApplication.timeSinceStartup-began>1)foreach(var panel in UnityEngine.Object.FindObjectsOfType<CoachCalibrationPanel>())UnityEngine.Object.DestroyImmediate(panel);
            var session=GameWorkoutSession.Instance;
            if(stage==0)
            {
                if(!game.CanStartTraining)return;
                Check(session.SetPlan(new GameWorkoutPlan{actions=new[]{new GameWorkoutAction{action="hipthrust_hold30",sets=2,reps=1,holdSeconds=2}}},out string error),error);
                Check(session.StartPlan(out error),error);Time.timeScale=4;stage=1;
            }
            if(stage==1&&session.RestSecondsRemaining>0)
            {Check(starts==1,"Incorrect first set count");restAt=EditorApplication.timeSinceStartup;stage=2;}
            if(stage==2&&EditorApplication.timeSinceStartup-restAt>.5)
            {
                var panel=game.GetComponent<TrainingResultView>().Root.GetComponent<TrainingResultPanel>();
                Check(panel.SkipRestButton.gameObject.activeInHierarchy,"Standalone skip button invisible");
                panel.SkipRestButton.onClick.Invoke();stage=3;
            }
            if(stage==3&&starts==2)
            {Check(EditorApplication.timeSinceStartup-restAt<3,"Skip did not end current rest promptly");File.AppendAllText(Report,"PASS skip rest through actual button, second set starts once after normal readiness\n");stage=4;}
            if(stage==4&&session.IsComplete)
            {Check(starts==2,"Duplicate set start");File.AppendAllText(Report,"PASS both sets naturally completed; standalone workout still works\n");Finish(0);}
        }
        catch(Exception ex){File.AppendAllText(Report,"FAIL "+ex+"\n");Finish(1);}
    }
    static void Finish(int code){SessionState.SetBool(Flag,false);EditorApplication.update-=Tick;Time.timeScale=1;EditorApplication.Exit(code);}
}
