using System;
using System.IO;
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
        string library=Environment.GetEnvironmentVariable("MOTION_LIBRARY");
        if (!string.IsNullOrEmpty(library)) VerifyBake(Path.Combine(library,"smplx_p07","2"));
        Coach("CatCamelPractice");
        Coach("maleCatCamelPractice");
        Repetitions();
        Hold();
        Debug.Log("CATSIM PASS");
    }

    static void VerifyBake(string directory)
    {
        using var sha=System.Security.Cryptography.SHA256.Create();
        var motion=File.ReadAllBytes(Path.Combine(directory,"motion.json"));
        Check(BitConverter.ToString(sha.ComputeHash(motion)).Replace("-","").ToLowerInvariant()
            == config.motionSha256,"Wrong SMPL-X recording");
        using var reader=new BinaryReader(File.OpenRead(Path.Combine(directory,"coach.bin")));
        Vector3 Joint(int frame,int joint)
        {
            reader.BaseStream.Position=12L*(frame*(1+22+10475)+1+joint);
            return new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
        }
        float Length(int a,int b)=>Vector3.Distance(Joint(0,a),Joint(0,b));
        float scale=Length(0,12)+.5f*(Length(1,4)+Length(4,7)+Length(2,5)+Length(5,8));
        Check(Mathf.Abs(scale-config.bodyScale)<1e-5f,"SMPL-X scale");
        int first=config.startFrame;
        var axis=Joint(first,2)-Joint(first,1);
        Check(Vector3.Distance(axis.normalized,new Vector3(.66066237f,-.41021928f,-.62868543f))<1e-5f &&
            Vector3.Distance(Joint(first,6)-Joint(first,0),new Vector3(.14948796f,.11723245f,.09386383f))<1e-5f,
            "SMPL-X calibration axes");
        var basis=Quaternion.Inverse(Quaternion.FromToRotation(Vector3.right,axis.normalized));
        Vector3 Feature(int f)=>(Joint(f,6)-Joint(f,0))/scale;
        foreach(var l in config.levels)
            Check(Vector3.Distance(basis*(Feature(l.frame)-Feature(first)),l.targets[0].displacement)<1e-5f,
                "SMPL-X target frame "+l.frame);
        Debug.Log("CATSIM SMPL-X source PASS");
    }

    static void Offset(Animator user,int k,float fraction)
    {
        Vector3 P(Bone b) => user.transform.InverseTransformPoint(user.GetBoneTransform(b).position);
        var axis=P(Bone.RightUpperLeg)-P(Bone.LeftUpperLeg);
        var original=new Vector3(.66066237f,-.41021928f,-.62868543f);
        var trunk=new Vector3(.14948796f,.11723245f,.09386383f);
        float Length(Bone a,Bone b)=>Vector3.Distance(P(a),P(b));
        var neck=user.GetBoneTransform(Bone.Neck)?P(Bone.Neck):.5f*(P(Bone.LeftUpperArm)+P(Bone.RightUpperArm));
        float scale=Vector3.Distance(P(Bone.Hips),neck)+.5f*(Length(Bone.LeftUpperLeg,Bone.LeftLowerLeg)+
            Length(Bone.LeftLowerLeg,Bone.LeftFoot)+Length(Bone.RightUpperLeg,Bone.RightLowerLeg)+
            Length(Bone.RightLowerLeg,Bone.RightFoot));
        var delta=Quaternion.LookRotation(P(Bone.Chest)-P(Bone.Hips),axis)*
            Quaternion.Inverse(Quaternion.LookRotation(trunk,original))*Quaternion.FromToRotation(Vector3.right,original)*
            config.levels[k].targets[0].displacement;
        user.GetBoneTransform(Bone.Chest).position+=user.transform.TransformVector(delta*scale*fraction);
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
