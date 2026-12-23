using System;
using System.Reflection;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;
using Bone = UnityEngine.HumanBodyBones;

// Unity -batchmode -executeMethod LyingCatThresholdVerification.Run -quit
// Optional MOTION_LIBRARY provides the SMPL-X P07 v2 skeleton bake.
public static class LyingCatThresholdVerification
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly string[] Keys = { "simple", "standard", "hard" };
    static readonly HipThrustDifficultyMode[] Modes =
        { HipThrustDifficultyMode.Easy, HipThrustDifficultyMode.Medium, HipThrustDifficultyMode.Hard };
    [Serializable] class Document { public string motionSha256; public float bodyScale; public int startFrame; public Level[] levels; }
    [Serializable] class Level { public int frame; public Part[] targets; }
    [Serializable] class Part { public Vector3 displacement; }
    static Document config;
    static void Check(bool ok,string reason) { if (!ok) throw new Exception(reason); }
    static void Set(object obj,string field,object value) => obj.GetType().GetField(field,Private).SetValue(obj,value);
    static T Find<T>() where T : Object => Object.FindObjectOfType<T>(true);
    static void Open(string name) => EditorSceneManager.OpenScene("Assets/Scenes/"+name+".unity");
    static void Apply(HumanPoseHandler handler,CoachMotionFrame frame)
    {
        var h=new HumanPose();
        frame.ApplyTo(ref h);
        h.bodyPosition=Vector3.zero;
        handler.SetHumanPose(ref h);
    }
    static CoachMotionFrame[] Clip(string path) =>
        JsonUtility.FromJson<CoachMotionPackage>(Resources.Load<TextAsset>(path).text).segments[0].frames;

    public static void Run()
    {
        config=JsonUtility.FromJson<Document>(Resources.Load<TextAsset>(LyingCatThresholds.Resource).text);
        Coach("CatCamelPractice");
        Coach("maleCatCamelPractice");
        Repetitions();
        Hold();
        Debug.Log("CATSIM PASS");
    }

    static void Offset(Animator user,int k,float fraction)
    {
        var offset=ThresholdSourceVerification.WorldOffset(user,ActionThresholds.Cat);
        user.GetBoneTransform(Bone.Chest).position+=offset(config.levels[k].targets[0].displacement)*fraction;
    }

    static void Coach(string scene)
    {
        Open(scene);
        var profile=LumbarCoachMode.ForScene(scene);
        var package=LumbarCoachMode.BuildPackage(profile,
            JsonUtility.FromJson<CoachMotionPackage>(Resources.Load<TextAsset>("ActionLibrary/Motions/clip_23").text));
        var recorder=Find<MotionRecorder>();
        var user=recorder.UserAnimator;
        var coach=recorder.CoachAnimator;
        user.gameObject.SetActive(true);coach.gameObject.SetActive(true);
        var scorer=Find<PoseScorer>();
        scorer.ConfigureLumbarTeaching(profile);
        var evidence=(LumbarTeachingEvidence)typeof(PoseScorer).GetField("lumbarTeachingEvidence",Private).GetValue(scorer);
        using var handler=new HumanPoseHandler(user.avatar,user.transform);
        using var backend=new KeyframeCoachMotionBackend(coach,package);
        for(int i=0;i<package.segments.Length;i++)
        {
            backend.PlaySegment(i);
            for(int t=0;t<600&&!backend.HasReachedSegmentEnd();t++)backend.Tick(1f/30);
            Check(backend.HasReachedSegmentEnd(),scene+" playback");
        }
        var rest=package.segments[0].frames[0];
        for(int k=0;k<3;k++)
        {
            scorer.SetCoachingDifficultyKey(Keys[k]);
            void Start(CoachMotionFrame frame)
            {
                evidence.Reset();Apply(handler,frame);
                Check(evidence.Sample(user,coach,out _),scene+" unsupported A");
                evidence.CaptureBaseline();
                Check(evidence.HasBaseline,"No coach baseline");
            }
            Start(rest);
            foreach(float ratio in new[]{0f,.999f,1.001f,0f})
            {
                Apply(handler,rest);Offset(user,k,ratio);
                Check(evidence.TryGetProgress(user,out var p) &&
                    (p>=profile.feedbackEnterMin)==(ratio>=1),$"{scene} {k} {ratio}: {p}");
                Check(evidence.TryGetProgress(user,TrackerWearLocation.Abdomen,out var h)&&
                    Mathf.Abs(h-p)<.00001f,"Waist feedback diverged");
            }
            float max=0;
            foreach(var frame in package.segments[1].frames)
            {
                Apply(handler,frame);
                if(evidence.TryGetProgress(user,out var p))max=Mathf.Max(max,p);
            }
            Debug.Log($"CATSIM {scene} {Keys[k]} clip_23 peak={max:F4}");
        }
    }

    static void Repetitions()
    {
        Open("LyingCatPractice_TaikoNight");
        var user=Find<MotionRecorder>().UserAnimator;
        user.gameObject.SetActive(true);
        using var handler=new HumanPoseHandler(user.avatar,user.transform);
        var frames=Clip(RecordedLyingCatCoachMotion.ResourcePath);
        int first=Array.FindIndex(frames,f=>f.time>=30);
        int top=Array.FindIndex(frames,f=>f.time>=35);
        Apply(handler,frames[first]);Check(LyingCatPose.TryCapture(user,out var rest),"No rest");
        Apply(handler,frames[top]);Check(LyingCatPose.TryCapture(user,out var peak),"No peak");
        var scorer=user.GetComponent<LyingCatHoldScorer>()??user.gameObject.AddComponent<LyingCatHoldScorer>();
        scorer.Configure(user,rest,peak);
        var sample=(Action<float>)Delegate.CreateDelegate(typeof(Action<float>),scorer,
            typeof(LyingCatHoldScorer).GetMethod("Sample",Private));
        bool hit=false;
        scorer.RoundCompleted+=_=>hit=scorer.ValidHoldSeconds>=scorer.TargetHoldSeconds;
        for(int k=0;k<3;k++)
        {
            scorer.SetDifficultyMode(Modes[k]);
            foreach(var scenario in new[]{"below","above","reverse","recording"})
            {
                hit=false;
                Check(scorer.BeginContinuousSession(),"Taiko start");
                var a=frames[first];
                void Tick(CoachMotionFrame f,float ratio=0)
                {
                    Apply(handler,f);
                    if(ratio!=0)Offset(user,k,ratio);
                    sample(1f/30);
                }
                for(int t=0;t<10;t++)Tick(a);
                if(scenario=="recording")
                {
                    for(int t=first;t<frames.Length&&frames[t].time<=40;t++)Tick(frames[t]);
                }
                else for(int t=0;t<30;t++) Tick(a,scenario=="above"?1.001f:scenario=="below"?.999f:-1f);
                for(int t=0;t<15;t++)Tick(a);
                Debug.Log($"CATSIM Taiko {Keys[k]} {scenario} HIT={hit}");
                if(scenario!="recording")Check(hit==(scenario=="above"),"Unexpected HIT "+scenario);
            }
        }
    }

    static void Hold()
    {
        Open("LyingCat_RingBridge_Hold30");
        var hold=Find<RecordedActionHoldScoring>();
        var scorer=hold.calibration;
        typeof(DeadBugGamingPoseScorer).GetMethod("Awake",Private).Invoke(scorer,null);
        var user=scorer.UserAnimator;user.gameObject.SetActive(true);
        var coach=hold.transport.CoachAnimator;
        coach.gameObject.SetActive(true);coach.enabled=true;coach.Rebind();coach.Update(0);
        var input=user.gameObject.AddComponent<AvatarMotionSource>();
        input.Configure(user);input.ReportFrame(0,55);
        Set(scorer,"assessmentMotion",input);Set(scorer,"calibrated",true);
        Set(hold.transport,"recordedRepetitions",new[]{new HipThrustHold30Timeline.Repetition(0,1,0,1,5,3)});
        using var handler=new HumanPoseHandler(user.avatar,user.transform);
        var frames=Clip(RecordedLyingCatCoachMotion.ResourcePath);
        int first=Array.FindIndex(frames,f=>f.time>=30);
        int peak=Array.FindIndex(frames,f=>f.time>=35);
        for(int k=0;k<3;k++)
        {
            Apply(handler,frames[first]);Check(hold.Begin(Keys[k]),"Hold start");
            Set(hold.transport,"elapsed",1.5d);
            hold.Tick(1f/30,true);
            Check(!hold.Accepted,"Rest hold");
            for(int i=first;i<=peak;i++)
            {
                Apply(handler,frames[i]);hold.Tick(1f/30,true);
            }
            for(int i=0;i<15;i++){Apply(handler,frames[peak]);hold.Tick(1f/30,true);}
            double seconds=hold.ValidSeconds;
            Debug.Log($"CATSIM Hold {Keys[k]} progress={hold.Progress:F5} valid={seconds:F2} accepted={hold.Accepted}");
            Check(hold.Accepted&&seconds>0,"Hold missed");
            hold.Tick(1f/30,false);
            Check(!hold.Accepted&&hold.ValidSeconds==seconds,"Gap credited");
            Apply(handler,frames[peak]);hold.Tick(1f/30,true);
            Check(hold.Accepted&&hold.ValidSeconds>seconds,"No hold recovery");
        }
    }
}
