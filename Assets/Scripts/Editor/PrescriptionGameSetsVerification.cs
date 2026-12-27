using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using SpineRecovery.App;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Real game starts/clocks/results; synthetic accepted 5IMU output. Network delivery is not asserted.
[InitializeOnLoad]
public static class PrescriptionGameSetsVerification
{
    const string Flag="PrescriptionGameSetsVerification", Folder="output/game-prescription-sets/";
    const BindingFlags F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
    static bool Star => SessionState.GetBool(Flag+"Star",false);
    static bool Limb => SessionState.GetBool(Flag+"Limb",false);
    static bool SkipRests => SessionState.GetBool(Flag+"Skip",false);
    static string Report => Folder+(Star?"star-runtime.txt":Limb?"limb-runtime.txt":SkipRests?"skip-runtime.txt":"runtime.txt");
    static readonly Type Model=typeof(GameWorkoutScene).Assembly.GetType("FiveImuVmcSession");
    static GameWorkoutScene game; static object model,frame;
    static GameObject host; static TrainingSessionService service;
    static int stage,frames,starts,publishes,steps,sets,previousSet=-1,observedRep=-1;
    static double began,at,restAt,readyAt,holdAt; static bool fed,seenHold,restObserved,restClicked;
    static bool lossTested, restSkipped; static string error;
    static bool introSeen;
    static readonly HashSet<string> ids=new HashSet<string>();
    static readonly List<FinalTrainingResult> results=new List<FinalTrainingResult>();
    static object Get(object o,string n)=>o.GetType().GetField(n,F).GetValue(o);
    static void Set(object o,string n,object v)=>o.GetType().GetField(n,F).SetValue(o,v);
    static object Call(object o,string n,params object[] a)=>o.GetType().GetMethod(n,F).Invoke(o,a);
    static void SetAuto(object o,string n,object v)=>Set(o,"<"+n+">k__BackingField",v);
    static void Check(bool ok,string msg){if(!ok)throw new Exception(msg);}
    static void Log(string s){File.AppendAllText(Report,s+"\n");Debug.Log(s);}
    static PrescriptionGameSetsVerification(){if(SessionState.GetBool(Flag,false))Subscribe();}
    static void Subscribe(){EditorApplication.update-=Tick;EditorApplication.update+=Tick;Application.logMessageReceived+=Observe;}
    static void Observe(string s,string stack,LogType type){if(type==LogType.Exception&&error==null)error=s+"\n"+stack;}
    public static void Run()=>Start(false,false);
    public static void RunStar() { SessionState.SetBool(Flag+"Star",true); Start(false,false); }
    public static void RunLimb()=>Start(true,false);
    public static void RunSkipping()=>Start(false,true);
    static void Start(bool limb,bool skip)
    {
        SessionState.SetBool(Flag+"Limb",limb);
        SessionState.SetBool(Flag+"Skip",skip);
        Directory.CreateDirectory(Folder);
        string save=JsonFileStore.PathFor("unified-training-session.json");
        SessionState.SetBool(Flag+"HadSave",File.Exists(save));if(File.Exists(save))File.Copy(save,Folder+"session.backup",true);
        File.WriteAllText(Report,"Integrated app and games. Synthetic model acceptance, real UDP. Natural gameplay at "+(limb?1:4)+"x, prescribed real-time rests and real 10s auto-start. Survey submitted at service boundary; no live doctor server.\n");
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        SessionState.SetBool(Flag,true);Subscribe();EditorApplication.isPlaying=true;
    }
    static void ConfigureModel()
    {
        model=Model.GetField("instance",F).GetValue(null);Call(model,"StopReceiving",false);
        string action=(string)Model.GetMethod("ActionForScene",F).Invoke(null,new object[]{game.gameObject.scene.name});
        var state=Activator.CreateInstance(Model.GetNestedType("ActionState",BindingFlags.NonPublic));
        Set(state,"action",action);Set(state,"startPose","synthetic-accepted");Set(state,"calibrationSessionId",1);
        frame=Activator.CreateInstance(Model.GetNestedType("Frame",BindingFlags.NonPublic));
        FiveImuGameCalibrationVerification.SetExpertFrameIdentity(frame, action);
        var joints=new float[96];for(int i=0;i<24;i++)joints[i*4+3]=1;
        Set(frame,"joints",joints);Set(frame,"rootTranslation",new float[3]);Set(frame,"actionState",state);
        Set(model,"action",action);Set(model,"startPose","synthetic-accepted");Set(model,"calibrationSessionId",1);Set(model,"newestFrame",-1);
        Set(model,"lifetime",new CancellationTokenSource());Model.GetMethod("BeginPoseApplication",F)?.Invoke(model,null);frames=0;
    }
    static PatientPoseReference limbPose;
    static void Feed()
    {
        Set(frame,"frame",++frames);Call(model,"Accept",frame);
        if(!Limb || game.rhythm==null) return;
        // Apply the recording after the synthetic tracker frame so the real notes can be judged.
        Call(model,"LateUpdate");
        var scorer=game.scorer;
        if(scorer.CoachAnimator==null || scorer.UserAnimator==null) return;
        limbPose??=new PatientPoseReference(scorer.CoachAnimator,scorer.UserAnimator);
        limbPose.Apply();
    }
    static void Result(FinalTrainingResult result)
    {
        Check(ids.Add(result.AttemptId),"Duplicate settled attempt");publishes++;results.Add(result);
        Check(game.PrescriptionSets.Finished,"Published before all sets completed");
        Check(result.Planned==game.PrescriptionSets.Sets*game.PrescriptionSets.Reps,"Aggregate planned count wrong");
        Log("PUBLISH once: "+result.Action+" planned="+result.Planned+" available="+result.Available+" hold="+result.TargetHold);
    }
    static void Started()
    {
        starts++;seenHold=false;observedRep=-1;
        Check(EditorApplication.timeSinceStartup-readyAt>=9.5,"Auto-start skipped 10-second preparation");
        Check(game.PrescriptionSets.RestRemaining<=0,"Started during rest");
        Log("START "+starts+" "+game.gameObject.scene.name+" set="+game.PrescriptionSets.CurrentSet+"/"+game.PrescriptionSets.Sets);
    }
    static TrainingResultPanel Panel()=>game.bridgeWave!=null?game.bridgeWave.ResultPanel:game.taikoNightAction!=null?game.taikoNightAction.ResultPanel:game.GetComponent<TrainingResultView>().Root?.GetComponent<TrainingResultPanel>();
    static void ObserveHold()
    {
        if(game.taiko==null||game.taiko.Hold30Timeline==null||!game.taiko.IsRunning)return;
        var reps=game.taiko.AssessmentRepetitions();double clock=game.taiko.Elapsed;float target=game.taiko.PrescribedHoldSeconds;
        Check(reps.Length==game.PrescriptionSets.Reps,"Per-set repetitions flattened");
        for(int i=0;i<reps.Length;i++)
        {
            Check(Math.Abs(reps[i].lower-reps[i].top-target)<.001,"Hold target lost");
            if(clock>=reps[i].top&&clock<reps[i].lower&&observedRep!=i){observedRep=i;holdAt=clock;seenHold=true;}
            if(observedRep==i&&seenHold&&clock>=reps[i].lower){Check(Math.Abs(clock-holdAt-target)<.5,"Natural hold duration mismatch");Log("HOLD "+(clock-holdAt).ToString("F3")+" / "+target+" game seconds");seenHold=false;}
        }
    }
    static double nextProgressCheck;
    static void CheckLiveProgress(PrescriptionGameSets adapter)
    {
        double now=EditorApplication.timeSinceStartup;
        if(now<nextProgressCheck && adapter.CompletedSets==previousSet) return;
        nextProgressCheck=now+.25;
        var live=service.CaptureLiveProgress();
        if(live.side!="none")
        {
            var games=service.CurrentPlan.actions.Where(a=>
                a.prescriptionItemId==live.prescriptionItemId && a.arTaskType=="game_training" && a.actionId==live.actionId).ToArray();
            int offset=Array.IndexOf(games,service.CurrentPlan.actions[live.stepIndex]);
            Check(live.oneSetPerStep && live.setCount==games.Length && live.setIndex==offset,
                "Incorrect live side round");
        }
        else if(adapter.RestRemaining>0)
            Check(live.state=="resting" && live.setIndex==adapter.CompletedSets-1 && live.completedReps==adapter.Reps,
                "Rest must report the set that just finished");
        else if(adapter.CanStart && game.IsMenuVisible)
            Check(live.state=="preparing" && live.setIndex==adapter.CompletedSets && live.completedReps==0 && live.holdRemaining==0,
                "Preparation retained the previous set's counters");
        if(game.rhythm!=null && game.rhythm.IsRunning)
            Check(live.state=="training" && live.completedReps==game.coach.CompletedActionRepetitions,
                "Dynamic limb progress must follow the playing action");
    }
    static void Tick()
    {
        if(!EditorApplication.isPlaying||EditorApplication.isCompiling)return;
        try
        {
            if(began==0)began=EditorApplication.timeSinceStartup;
            Check(error==null,error);Check(EditorApplication.timeSinceStartup-began<850,"Timeout stage="+stage);
            if(stage==0)
            {
                host=new GameObject("Synthetic prescription fixture");host.SetActive(false);UnityEngine.Object.DontDestroyOnLoad(host);
                var bootstrap=host.AddComponent<AppBootstrap>();service=host.AddComponent<TrainingSessionService>();SetAuto(bootstrap,"Training",service);
                typeof(AppBootstrap).GetField("<Instance>k__BackingField",F).SetValue(null,bootstrap);
                var live=host.AddComponent<SpineFlowTrainingSession>();typeof(SpineFlowTrainingSession).GetField("instance",F).SetValue(null,live);
                var plan=Plan();
                Check(TrainingSessionService.PreparePrescriptionPlan(plan),"Doctor plan rejected");SetAuto(service,"CurrentPlan",plan);
                Check(SpineFlowTrainingSession.BeginUnifiedTraining(plan),"Cannot initialize prescribed session");
                SpineFlowTrainingSession.GameResultReady+=Result;
                // Rhythm notes use the unscaled audio clock. Keep the coach animation in sync.
                Time.timeScale=Limb?1:4;
                SceneManager.LoadScene(service.SkipRemainingPrescriptionCoaches());stage=1;return;
            }
            // Coach/survey orchestration uses existing app service; no AppShell UI or real sensor-fitting claim.
            var current=UnityEngine.Object.FindObjectOfType<GameWorkoutScene>();
            if(current==null)
            {
                return;
            }
            if(current!=game)
            {
                limbPose?.Dispose();limbPose=null;
                game=current;fed=false;at=EditorApplication.timeSinceStartup;previousSet=-1;restObserved=restClicked=restSkipped=false;
                introSeen = false;
                game.menu.TrainingStarted+=Started;readyAt=EditorApplication.timeSinceStartup;
            }
            if(game.taikoNightAction!=null&&game.taikoNightAction.ResultPanel==null)return;
            var auto=game.GetComponentInChildren<GamePreparationAutoStart>(true);
            if(auto==null) auto=UnityEngine.Object.FindObjectsOfType<GamePreparationAutoStart>(true).FirstOrDefault(a=>a.gameObject.scene==game.gameObject.scene);
            if(auto!=null&&!(bool)Get(auto,"focused")) Call(auto,"OnApplicationFocus",true); // Hidden batch window: emulate foreground app.
            if(!fed)
            {
                model=Model.GetField("instance",F).GetValue(null);if(Get(model,"receiver")==null)return;
                // Same-action side groups may legitimately reuse calibration. New actions must not.
                if(steps==0||game.gameObject.scene.name!="SideBridge_RingBridge_Hold30"&&game.gameObject.scene.name!="SideBridgeRight_RingBridge_Hold30")
                    Check(!game.CanStartTraining,"New action admitted without calibration");
                ConfigureModel();fed=true;Log("CALIBRATE "+game.gameObject.scene.name);
            }
            if(stage==2)
            {
                if(EditorApplication.timeSinceStartup-at<1)return;
                Check(!game.CanStartTraining&&starts==0,"Lost input allowed start");
                ConfigureModel();readyAt=EditorApplication.timeSinceStartup;stage=3;Log("PASS disconnect blocked start; recalibrated model resumed");
            }
            Feed();
            if (TrainingPauseVerification.ActiveLesson(game) != null)
            {
                Check(!introSeen && !game.IsPlaying && !auto.IsCounting && service.CaptureLiveProgress().setIndex == 0,
                    "Tutorial must open only once on the first set of this side");
                introSeen = true;
                TrainingPauseVerification.CloseLesson(game);
                readyAt = EditorApplication.timeSinceStartup;
                return;
            }
            if (auto?.IsCounting == true && service.CaptureLiveProgress().setIndex == 0)
                Check(introSeen, "First set started counting before the tutorial");
            if(!lossTested&&game.CanStartTraining)
            {lossTested=true;at=EditorApplication.timeSinceStartup;stage=2;return;}
            if(stage==2)return;
            var adapter=game.PrescriptionSets;Check(adapter!=null,"No game-side set adapter");
            CheckLiveProgress(adapter);
            if(Limb && game.rhythm!=null && game.IsPlaying && game.coach.AssessmentDurations.Length>0)
                Check(game.coach.AssessmentDurations.Length==adapter.Reps && game.coach.CurrentTotalScoredSegments==2*adapter.Reps,
                    "Dynamic limb playback must schedule only the current set: "+game.gameObject.scene.name);
            if(starts==0&&EditorApplication.timeSinceStartup-readyAt>25)
                throw new Exception("No auto start: ready="+game.CanStartTraining+" gate="+game.menu.TrainingStartAllowed()+" timer="+auto?.IsCounting+" seconds="+auto?.SecondsRemaining+" focused="+(auto==null?"null":Get(auto,"focused"))+" sets="+adapter.Sets+" allowed="+adapter.CanStart+" autoGate="+typeof(GameWorkoutScene).GetProperty("CanAutoStartFromPreparation",F).GetValue(game)+" active="+auto?.isActiveAndEnabled+" button="+auto?.GetComponent<UnityEngine.UI.Button>().IsInteractable()+" paused="+(auto==null?"null":Get(auto,"paused"))+" time="+Time.timeScale+" audio="+AudioListener.pause+" playing="+game.IsPlaying+" menu="+game.IsMenuVisible+" panel="+((GameObject)Get(game,"panel")).activeInHierarchy);
            if(adapter.CompletedSets!=previousSet)
            {
                if(previousSet>=0){sets++;restAt=EditorApplication.timeSinceStartup;restObserved=true;restClicked=restSkipped=false;
                    if(Limb && game.rhythm!=null)
                    {
                        var score=game.FinalScore;
                        Log($"HITS {game.gameObject.scene.name} set={adapter.CompletedSets} {score.SuccessfulHits}/{score.ExpectedHits}");
                        Check(score.ExpectedHits==2*adapter.Reps && score.SuccessfulHits==score.ExpectedHits,
                            "Expected one hand and one foot hit per repetition in every set");
                    }
                    Check(Math.Abs(adapter.RestRemaining - ((!adapter.Finished || service.RestAfterCurrentPrescriptionStep) ? adapter.RestSeconds : 0)) < 1, "Wrong prescribed rest");
                    restObserved = adapter.RestRemaining > 0;
                    Check(adapter.Finished==SpineFlowTrainingSession.CurrentPrescriptionGameCompleted,"App completed partial sets");
                    Log("REST after set="+sets+" completed="+adapter.CompletedSets+"/"+adapter.Sets);
                }
                previousSet=adapter.CompletedSets;
            }
            ObserveHold();
            if(adapter.RestRemaining>0)
            {
                Check(!game.CanStartTraining&&!adapter.CanContinue,"Rest failed admission");
                if(!restClicked&&Panel()!=null&&Panel().gameObject.activeInHierarchy)
                {
                    int before=starts;var scene=game.gameObject.scene;
                    if(Limb && sets==1) ScreenCapture.CaptureScreenshot(Folder+"skip-rest-ui.png");
                    game.menu.StartTraining();Panel().ReturnButton.onClick.Invoke();
                    Check(before==starts&&game.gameObject.scene==scene,"Click bypassed rest");restClicked=true;
                }
                if((SkipRests || Limb && sets==1) && EditorApplication.timeSinceStartup-restAt>1 && Panel()!=null)
                {
                    Check(Panel().SkipRestButton.gameObject.activeInHierarchy,"Skip rest option missing");
                    Panel().SkipRestButton.onClick.Invoke();
                    Check(adapter.RestRemaining==0&&starts==sets,"Skip rest started gameplay without preparation");
                    restSkipped=true;Log("PASS explicit skip ended rest; next set still requires normal readiness and 10s preparation");
                }
                return;
            }
            if(restObserved)
            {
                Check(restSkipped || EditorApplication.timeSinceStartup-restAt>=game.PrescriptionSets.RestSeconds-0.3,"Rest shorter than prescribed without explicit skip");
                Log((restSkipped?"PASS user-skipped rest=":"PASS real rest=")+(EditorApplication.timeSinceStartup-restAt).ToString("F3"));restObserved=false;
                readyAt=EditorApplication.timeSinceStartup;
            }
            if(!adapter.Finished)return;
            Check(adapter.CanContinue&&SpineFlowTrainingSession.CurrentPrescriptionGameCompleted,"All groups failed completion gate");
            Check(publishes==steps+1,"Expected exactly one result for phone game step");steps++;
            // Repeated completion callback must never append evidence or publish twice.
            Call(game,"OnCompleted");Check(publishes==steps,"Duplicate completion republished");
            if(service.HasNextStepInItem)
            {
                var next=service.CurrentPlan.actions[(int)Get(service,"actionOffset")+1];
                if(next.arTaskType=="game_training")Panel().ReturnButton.onClick.Invoke();
                else {Check(service.AdvanceWithinPrescriptionItem()==next.sceneName,"Wrong next coach");SceneManager.LoadScene(service.SkipRemainingPrescriptionCoaches());}
                return;
            }
            string finalResult=SpineFlowTrainingSession.CaptureUnifiedResult();
            Check(PostActionFeedbackVerification.Complete(service,out string nextScene),"Completed item cannot advance");
            File.WriteAllText(Folder+(Limb?"limb-result-step-":SkipRests?"skip-result-step-":"result-step-")+steps+".json",finalResult);
            if(nextScene==null) while(service.HasPendingFeedback) service.SubmitFeedback("synthetic feeling","synthetic difficulty");
            else Check(!service.HasPendingFeedback,"Intermediate item opened questionnaire");
            Log("ITEM completed; next="+(nextScene??"end"));
            if(nextScene==null)
            {
                int expectedSets=Star||Limb?5:9;
                Check(starts==expectedSets&&sets==expectedSets&&publishes==(Star||Limb?3:7),"Unexpected total sets/results: "+starts+"/"+sets+"/"+publishes);
                Log(Star?"PASS star prescription: bird-dog, dead-bug, repeated bird-dog; 3 items, 5 sets, zero/two-second rests and no final rest, 3 surveys":Limb?"PASS bird-dog and dead-bug each played two sets of three, followed by one lying-cat set":"PASS full prescription: 4 items, 9 sets, 7 phone game steps, rest gates (explicit skip="+SkipRests+"), 10s auto starts, exact hold targets, one result per step, feedback and next-action calibration");Finish(0);return;
            }
            SceneManager.LoadScene(service.SkipRemainingPrescriptionCoaches());
        }
        catch(Exception ex){Log("FAIL "+ex);Finish(1);}
    }
    static TrainingPlan Plan()
    {
        var actions = new List<TrainingAction>(); int position = 0;
        void Item(string key, int sets, int hold, int rest, bool bilateral = false, int reps = 1)
        {
            foreach (string side in bilateral ? new[] { key, "side_bridge_right_hold30" } : new[] { key })
            {
                var entry = TrainingActionCatalog.Find(side);
                actions.Add(new TrainingAction { actionId = side+"_coach", actionName = bilateral ? "侧桥" : side,
                    arTaskType = "coach_training", sceneName = entry.Coach, level = "standard", sets = 1, reps = bilateral ? 2 : 4,
                    holdSeconds = 0, restSeconds = rest, prescriptionItemId = 100+position, prescriptionPosition = position });
                for (int i=0; i<(bilateral?sets:1); i++) actions.Add(new TrainingAction {
                    actionId=side+"_game", actionName=bilateral?"侧桥":side, arTaskType="game_training", sceneName=entry.Game,
                    level="standard",sets=bilateral?1:sets,reps=reps,holdSeconds=hold,restSeconds=rest,prescriptionItemId=100+position,prescriptionPosition=position });
            }
            position++;
        }
        if (Star) { Item("bird_dog_star_hold",2,5,0); Item("dead_bug_star_hold",2,7,2); Item("bird_dog_star_hold",1,3,600); }
        else if (Limb) { Item("bird_dog",2,0,7,reps:3); Item("dead_bug",2,0,17,reps:3); Item("cat_camel",1,0,600); }
        else { Item("hip_thrust_hold30",2,20,30); Item("side_bridge_hold30",2,45,2,true); Item("curl_up",2,0,7); Item("hip_thrust_curve",1,0,600); }
        return new TrainingPlan { accountId="audit-synthetic",patientId="audit-synthetic",sessionId="sets-verification",
            startedAt="2026-12-08T00:00:00.000Z",prescriptionOrderId=9001,prescriptionContractVersion=2,gender="female",actions=actions.ToArray() };
    }
    static void Finish(int code)
    {
        limbPose?.Dispose();limbPose=null;
        SessionState.SetBool(Flag,false);SessionState.SetBool(Flag+"Star",false);EditorApplication.update-=Tick;Application.logMessageReceived-=Observe;
        SpineFlowTrainingSession.GameResultReady-=Result;Time.timeScale=1;
        string save=JsonFileStore.PathFor("unified-training-session.json");
        if(SessionState.GetBool(Flag+"HadSave",false))File.Copy(Folder+"session.backup",save,true);else if(File.Exists(save))File.Delete(save);
        EditorApplication.Exit(code);
    }
}
