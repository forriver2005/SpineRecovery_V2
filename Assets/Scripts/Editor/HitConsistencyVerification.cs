using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static class HitConsistencyVerification
{
    const string Flag="HitConsistencyVerification", Folder="output/hit-consistency/";
    const BindingFlags F=BindingFlags.Instance|BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public;
    static int sceneIndex,stage,step,hudIndex; static double began,at;
    static GameWorkoutScene entry; static RecordedActionHoldScoring action;
    static RhythmHitHapticAdapter adapter; static Motor motor;
    static readonly List<string> received=new List<string>();
    static readonly Type Replay=typeof(RingStarHoldGamesVerification);
    static object Get(object o,string n)=>o.GetType().GetField(n,F).GetValue(o);
    static void Set(object o,string n,object v)=>o.GetType().GetField(n,F).SetValue(o,v);
    static void ReplaySet(string n,object v)=>Replay.GetField(n,F).SetValue(null,v);
    static object Call(object o,string n,params object[] a)=>o.GetType().GetMethod(n,F).Invoke(o,a);
    static void RunReplay(string n,params object[] a)=>Replay.GetMethod(n,F).Invoke(null,a);
    static void Check(bool ok,string s){if(!ok)throw new Exception(s);}
    static void Log(string s){File.AppendAllText(Folder+"runtime.txt",s+"\n");Debug.Log(s);}
    static HitConsistencyVerification(){if(SessionState.GetBool(Flag,false))EditorApplication.update+=Tick;}
    public static void Contracts()
    {
        Pure();PrescriptionScoreVerification.Run();MainIntegrationVerification.Run();
        Debug.Log("HIT_CONSISTENCY_CONTRACTS_PASS");
    }
    public static void Pure()
    {
        foreach(int hits in new[]{1,2,4,8})
        {
            var score=new FinalTrainingScore();score.Reset(FinalTrainingScore.Mode.Repetition,new[]{new FinalTrainingScore.Plan(4,2,1,1)});
            score.ExpectHits(hits);score.ObserveCoverage(0,4,true);
            for(int i=0;i<hits;i++)score.RecordHit(true);
            score.Finish();Check(score.CanPublish&&score.Score>=95,"All real HITs got a low/unavailable result");
            Check(score.Snapshot().Score==score.Score&&score.Complete==1,"Set snapshot/count lost HIT evidence");
            var aggregate=new FinalTrainingScore();
            Call(aggregate,"Combine",new List<FinalTrainingScore>{score.Snapshot(),score.Snapshot()},null);
            aggregate.Finish();Check(aggregate.Score>=95&&aggregate.Complete==2,"Multi-set all-HIT score/count lost");
            var missing=new FinalTrainingScore();missing.Reset(FinalTrainingScore.Mode.Repetition,new[]{new FinalTrainingScore.Plan(4,2,1,1)});
            missing.ExpectHits(hits);for(int i=0;i<hits;i++)missing.RecordHit(true);missing.Finish();
            Check(!missing.CanPublish,"No telemetry published a result");
            var miss=new FinalTrainingScore();miss.Reset(FinalTrainingScore.Mode.Repetition,new[]{new FinalTrainingScore.Plan(4,2,1,1)});
            miss.ExpectHits(hits);miss.ObserveCoverage(0,4,true);for(int i=0;i<hits;i++)miss.RecordHit(i!=0);miss.Finish();
            Check(!miss.AllJudgementsHit&&miss.Score==Mathf.RoundToInt(FinalTrainingScore.MapRatio((hits-1d)/hits)),"A MISS got the all-HIT bonus");
        }
        GameRatioScoringVerification.Pure();
        Debug.Log("HIT_CONSISTENCY_PURE_PASS");
    }
    public static void Run()
    {
        Directory.CreateDirectory(Folder);Directory.CreateDirectory("output/ring-star-holds");File.WriteAllText(Folder+"runtime.txt","Actual recorded skeletons and motor HTTP on loopback; no wearable hardware.\n");
        Pure();EditorSceneManager.OpenScene(RingStarHoldGamesBuilder.Scene(0));
        SessionState.SetBool(Flag,true);EditorApplication.update+=Tick;EditorApplication.isPlaying=true;
    }
    static void Tick()
    {
        if(!EditorApplication.isPlaying||EditorApplication.isCompiling)return;
        try
        {
            if(began==0)began=EditorApplication.timeSinceStartup;
            Check(EditorApplication.timeSinceStartup-began<300,"HIT verification timeout");
            if(stage==3)
            {
                entry=UnityEngine.Object.FindObjectOfType<GameWorkoutScene>();
                if(entry==null||entry.gameObject.scene.name!=GameTestMenu.Scenes[hudIndex])return;
                if(entry.taikoNightAction!=null&&entry.taikoNightAction.ResultPanel==null)return;
                if(EditorApplication.timeSinceStartup-at<.5)return;
                foreach(var popup in UnityEngine.Object.FindObjectsOfType<ScorePopup>(true))
                {popup.ShowLiveScore(99);Check(!popup.IsShowing,"Live score popup displayed in game");}
                if(entry.taikoNightAction!=null)
                    Check(!((TMPro.TMP_Text)Get(entry.taikoNightAction,"scoreText")).gameObject.activeSelf,"Taiko live score visible");
                var night=UnityEngine.Object.FindObjectOfType<TaikoNight.TaikoNightBridgePresentation>();
                if(night!=null)Check(!((TMPro.TMP_Text)Get(night,"scoreText")).gameObject.activeSelf,"Bridge Taiko live score visible");
                if(entry.taiko!=null)
                {
                    Call(entry.taiko,"UpdateScore");
                    var text=(TMPro.TMP_Text)Get(entry.taiko,"scoreLabel");
                    Check(text==null||!text.gameObject.activeSelf,"Transport live score visible");
                    var shell=UnityEngine.Object.FindObjectOfType<HipThrustRingBridgeView>();
                    if(shell!=null)
                    {
                        ((GameObject)Get(entry.menu,"menuRoot")).SetActive(false);entry.gameCanvas.gameObject.SetActive(true);
                        Call(shell,"LateUpdate");Check(!shell.score.enabled&&!shell.combo.enabled,"Ring score/last score visible");
                    }
                }
                if(entry.rhythm!=null&&entry.taiko==null&&entry.taikoNightAction==null)
                {
                    var assessment=entry.GetComponent<GameTrainingAssessment>();
                    Call(assessment,"FinalBeginRhythm",new double[]{4});
                    Check(assessment.FinalScore.ExpectedHits==2,"Two-limb repetition has wrong HIT count");
                    entry.rhythm.ResolveNote(null,new RhythmNoteResult(RhythmBodyTarget.RightHand,RhythmJudgement.Good,65,0,Vector3.zero));
                    entry.rhythm.ResolveNote(null,new RhythmNoteResult(RhythmBodyTarget.LeftFoot,RhythmJudgement.Good,65,0,Vector3.zero));
                    assessment.FinalScore.ObserveCoverage(0,4,true);assessment.FinalScore.Finish();
                    Check(assessment.FinalScore.CanPublish&&assessment.FinalScore.Score>=95,"Actual note HIT callbacks did not reach final scoring");
                }
                Log("PASS gameplay score hidden: "+entry.gameObject.scene.name);
                if(++hudIndex==GameTestMenu.Scenes.Length){Log("PASS 18 game HUDs, both hold games and actual motor requests");Finish(0);return;}
                at=EditorApplication.timeSinceStartup;UnityEngine.SceneManagement.SceneManager.LoadScene(GameTestMenu.Scenes[hudIndex]);return;
            }
            if(stage==0)
            {
                entry=UnityEngine.Object.FindObjectOfType<GameWorkoutScene>();if(entry==null||entry.GetComponent<TrainingResultView>()?.Root==null)return;
                if(entry.gameObject.scene.name!=Path.GetFileNameWithoutExtension(RingStarHoldGamesBuilder.Scene(sceneIndex)))return;
                Set(entry,"usesFiveImu",false);
                foreach(var r in UnityEngine.Object.FindObjectsOfType<EVMC4U.ExternalReceiver>())r.enabled=false;
                foreach(var r in UnityEngine.Object.FindObjectsOfType<VmcGameModeSourceBridge>())r.enabled=false;
                foreach(var p in UnityEngine.Object.FindObjectsOfType<CoachCalibrationPanel>())UnityEngine.Object.DestroyImmediate(p);
                adapter=UnityEngine.Object.FindObjectOfType<RhythmHitHapticAdapter>();adapter.enabled=false;
                var haptics=(CoachHapticFeedbackController)Get(adapter,"hapticController");haptics.enabled=false;
                entry.scorer.StopAllCoroutines();Set(entry.scorer,"calibrated",true);
                var game=entry.taiko;action=game.RuleScoring.recordedAction;
                var input=UnityEngine.Object.FindObjectsOfType<AvatarMotionSource>().First(m=>m.Model==entry.scorer.UserAnimator.gameObject);
                ReplaySet("entry",entry);ReplaySet("game",game);ReplaySet("scoring",action);ReplaySet("input",input);
                ReplaySet("shell",UnityEngine.Object.FindObjectOfType<HipThrustRingBridgeView>());
                ReplaySet("stars",UnityEngine.Object.FindObjectOfType<RingStarHoldPresentation>());
                ReplaySet("from",new HumanPoseHandler(game.CoachAnimator.avatar,game.CoachAnimator.transform));
                ReplaySet("to",new HumanPoseHandler(entry.scorer.UserAnimator.avatar,entry.scorer.UserAnimator.transform));ReplaySet("index",sceneIndex);
                entry.menu.SelectStandardDifficulty();
                foreach(float duration in new[]{3f,20f,45f})
                {
                    RunReplay("Begin",duration,2);
                    var pulses=new List<RhythmBodyTarget>();Action<RhythmBodyTarget> capture=t=>pulses.Add(t);action.LimbHitEntered+=capture;
                    for(int f=1;f<=Math.Ceiling(game.Duration*30);f++)
                    {
                        RunReplay("Sample",Math.Min(game.Duration,f/30d));
                        if(pulses.Count>0)Check(pulses.All(t=>Enum.IsDefined(typeof(RhythmBodyTarget),t)),"Invalid limb");
                    }
                    entry.GetComponent<GameTrainingAssessment>().Finish();
                    Check(entry.FinalScore.CanPublish&&entry.FinalScore.Score>90,"Visible HIT not credited: "+entry.FinalScore.Score);
                    Check(pulses.Count==4,"Steady holds should pulse once per limb per repetition: "+pulses.Count);
                    var plan=game.AssessmentRepetitions();
                    for(int i=0;i<2;i++)Check(pulses[i*2]==action.firstTargets[plan[i].cycle]&&pulses[i*2+1]==action.secondTargets[plan[i].cycle],"Opposite limbs pulsed");
                    Log("PASS "+entry.actionId+" "+duration+"s x2: score="+entry.FinalScore.Score+", correct pairs, no end-of-action pulse");
                    action.LimbHitEntered-=capture;
                }
                // Late entry must credit displayed HIT, even if no low-pose frame was observed.
                RunReplay("Begin",3f,1);var rep=game.AssessmentRepetitions()[0];int n=0;Action<RhythmBodyTarget> enter=t=>n++;action.LimbHitEntered+=enter;
                RunReplay("Sample",rep.top+.1);Check(action.Accepted&&n==2,"Start directly at visible HIT rejected");
                RunReplay("Sample",rep.top+.2);Check(n==2,"Steady HIT repeated pulse");
                input.SetAvailable(false);game.RuleScoring.Tick(1f/30);Check(!action.Accepted,"Lost input credited hold");
                RunReplay("Sample",rep.top+.3);Check(n==4,"Return to HIT failed to repulse both limbs");
                action.LimbHitEntered-=enter;
                RunReplay("Interactions");
                Log("PASS independent limb HIT, departure/re-entry, disconnect/recovery and pause rules");
                entry.StopTraining();
                ((HumanPoseHandler)Replay.GetField("from",F).GetValue(null)).Dispose();((HumanPoseHandler)Replay.GetField("to",F).GetValue(null)).Dispose();
                motor=new Motor();haptics.enabled=true;haptics.StopAllCoroutines();haptics.StopAllHaptics();Call(haptics,"ClearAutomaticallyDiscoveredEndpoints");
                foreach(TrackerWearLocation loc in Enum.GetValues(typeof(TrackerWearLocation)))haptics.ConfigureEndpoint(loc,"127.0.0.1:"+motor.Port+"/"+loc,100);
                haptics.SetEnabled(true);adapter.enabled=true;step=0;stage=1;return;
            }
            if(stage==1)
            {
                received.Clear();while(motor.Requests.TryDequeue(out _)){}
                action.BreakContinuity();
                switch(step)
                {
                    case 0: Call(action,"UpdateLimbHit",RhythmBodyTarget.RightHand,true);Call(action,"UpdateLimbHit",RhythmBodyTarget.LeftFoot,true);break;
                    case 1: Call(action,"UpdateLimbHit",RhythmBodyTarget.LeftHand,true);Call(action,"UpdateLimbHit",RhythmBodyTarget.LeftHand,true);break;
                    case 2: Call(action,"UpdateLimbHit",RhythmBodyTarget.RightFoot,true);break;
                    case 3: Call(adapter,"HandleHipThrustHit",true);break;
                    case 4: adapter.enabled=false;adapter.enabled=true;Call(action,"UpdateLimbHit",RhythmBodyTarget.RightHand,true);break;
                }
                at=EditorApplication.timeSinceStartup;stage=2;return;
            }
            while(motor.Requests.TryDequeue(out string req))received.Add(req);
            if(EditorApplication.timeSinceStartup-at<.4)return;
            string[][] expected={new[]{"RightForearm","LeftLowerLeg"},new[]{"LeftForearm"},new[]{"RightLowerLeg"},Array.Empty<string>(),new[]{"RightForearm"}};
            var paths=expected[step].Select(s=>"/"+s+"/motor?duration_ms=100").OrderBy(s=>s).ToArray();
            Check(received.OrderBy(s=>s).SequenceEqual(paths),"Motor mapping/count mismatch: "+string.Join(",",received));
            Log("PASS actual motor HTTP case "+step+": "+string.Join(",",paths));
            if(++step<expected.Length){stage=1;return;}
            motor.Dispose();motor=null;
            if(++sceneIndex<2){stage=0;UnityEngine.SceneManagement.SceneManager.LoadScene(Path.GetFileNameWithoutExtension(RingStarHoldGamesBuilder.Scene(sceneIndex)));return;}
            Log("PASS both star games, scoring and actual motor requests");stage=3;at=EditorApplication.timeSinceStartup;UnityEngine.SceneManagement.SceneManager.LoadScene(GameTestMenu.Scenes[0]);
        }
        catch(Exception ex){Log("FAIL "+ex);Finish(1);}
    }
    static void Finish(int code){motor?.Dispose();SessionState.SetBool(Flag,false);EditorApplication.update-=Tick;EditorApplication.Exit(code);}
    sealed class Motor:IDisposable
    {
        readonly TcpListener listener=new TcpListener(IPAddress.Loopback,0);readonly Thread worker;volatile bool closed;
        public readonly ConcurrentQueue<string> Requests=new ConcurrentQueue<string>();public int Port=>((IPEndPoint)listener.LocalEndpoint).Port;
        public Motor(){listener.Start();worker=new Thread(Read){IsBackground=true};worker.Start();}
        void Read(){while(!closed)try{using(var c=listener.AcceptTcpClient())using(var stream=c.GetStream()){c.ReceiveTimeout=1000;var r=new StreamReader(stream,Encoding.ASCII,false,1024,true);var line=r.ReadLine();if(line!=null)Requests.Enqueue(line.Split(' ')[1]);while(!string.IsNullOrEmpty(r.ReadLine())){}var b=Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nOK");stream.Write(b,0,b.Length);}}catch(Exception){if(closed)return;}}
        public void Dispose(){closed=true;listener.Stop();worker.Join(1000);}
    }
}
