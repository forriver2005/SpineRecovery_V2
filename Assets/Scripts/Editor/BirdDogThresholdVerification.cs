using System;
using System.Reflection;
using UnityEditor.SceneManagement;
using UnityEngine;
using Bone = UnityEngine.HumanBodyBones;
using Object = UnityEngine.Object;

// Run with -batchmode -executeMethod BirdDogThresholdVerification.Run -quit.
public static class BirdDogThresholdVerification
{
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static readonly string[] Keys = { "simple", "standard", "hard" };
    [Serializable] class Data { public Level[] levels; public string motionSha256; }
    [Serializable] class Level { public Target[] targets, mirrorTargets; public int frame; }
    [Serializable] class Target { public string part; public Vector3 displacement; }
    static Data data;
    static Target[] Pair(int index, bool leftHand)
    {
        var level = data.levels[index];
        string hand = leftHand ? "LeftHand" : "RightHand";
        return Array.Exists(level.targets, t => t.part == hand) ? level.targets : level.mirrorTargets;
    }
    static CoachMotionPackage library;
    static object Get(object obj,string field) => obj.GetType().GetField(field,Flags).GetValue(obj);
    static void Set(object obj,string field,object value) => obj.GetType().GetField(field,Flags).SetValue(obj,value);
    static object Call(object obj,string method,params object[] args) => obj.GetType().GetMethod(method,Flags).Invoke(obj,args);
    static void Check(bool ok,string message) { if(!ok) throw new Exception(message); }
    static T Find<T>() where T : Object => Object.FindObjectOfType<T>(true);
    static void Open(string name) => EditorSceneManager.OpenScene("Assets/Scenes/"+name+".unity");
    static void Apply(HumanPoseHandler handler,CoachMotionFrame frame)
    {
        var pose=new HumanPose(); frame.ApplyTo(ref pose); handler.SetHumanPose(ref pose);
    }

    public static void Run()
    {
        data=JsonUtility.FromJson<Data>(Resources.Load<TextAsset>("CoachMotions/BirdDogThresholds").text);
        library=RecordedAlternatingCoachMode.Build(JsonUtility.FromJson<CoachMotionPackage>(
            Resources.Load<TextAsset>("CoachMotions/BirdDogRecordedSides").text),false);
        Coach("BirdDogPractice");
        Coach("maleBirdDogPractice");
        Game();
        foreach(string scene in new[]{TrainingActionCatalog.Find("bird_dog_hold30").Game,
            TrainingActionCatalog.Find("bird_dog_star_hold").Game,"DeadBug_RingSkinC_Recorded"})
        {
            Open(scene);
            var scorer=Find<DeadBugGamingPoseScorer>();
            Call(scorer,"Awake");
            Check((scorer.BirdDogTargets!=null)==scene.StartsWith("BirdDog"),scene);
            if(scorer.BirdDogTargets!=null) Hold(scorer,scene);
        }
        Debug.Log("BIRDSIM PASS");
    }

    // Inject exact feature-space displacements into the real scene skeleton,
    // independently of the runtime reader. Each sample starts from the same A.
    static void Offset(Animator user,Target[] pair,float hand,float leg)
    {
        Transform T(Bone b)=>user.GetBoneTransform(b);
        var offset=ThresholdSourceVerification.WorldOffset(user,ActionThresholds.Bird);
        foreach(var t in pair)
        {
            bool arm=t.part.EndsWith("Hand");
            var node=arm?T((Bone)Enum.Parse(typeof(Bone),t.part)):T(t.part.StartsWith("Left")?Bone.LeftLowerLeg:Bone.RightLowerLeg);
            node.localPosition+=node.parent.InverseTransformVector(offset(t.displacement)*(arm?hand:leg));
        }
    }

    static void Coach(string scene)
    {
        Open(scene);
        var scorer=Find<PoseScorer>();
        var user=(Animator)Get(scorer,"userAnimator");
        var coach=(Animator)Get(scorer,"coachAnimator");
        user.gameObject.SetActive(true); coach.gameObject.SetActive(true);
        scorer.ConfigureCoachTargetCriterion(coach,library);
        using var backend=new KeyframeCoachMotionBackend(coach,library);
        using var handler=new HumanPoseHandler(user.avatar,user.transform);
        var rest=library.segments[0].frames[0];
        Apply(handler,rest);
        Check(scorer.BirdDogTargets.Capture(user),scene+" preparation");
        for(int i=0;i<library.segments.Length;i++)
        {
            backend.PlaySegment(i);
            for(int n=0;n<600&&!backend.HasReachedSegmentEnd();n++) backend.Tick(1f/30);
            Check(backend.HasReachedSegmentEnd(),"Playback stopped at "+i);
        }
        for(int k=0;k<3;k++)
        {
            scorer.SetCoachingDifficultyKey(Keys[k]);
            foreach(bool mirror in new[]{false,true})
            {
                int segment=mirror?3:1;
                var part=mirror?BodyPart.LeftArm:BodyPart.RightArm;
                var leg=mirror?BodyPart.RightLeg:BodyPart.LeftLeg;
                Set(scorer,"currentSegmentInfo",new SegmentHoldInfo(segment,0,0,"",0,0,
                    TrainingSegmentKind.CoreAction,library.segments[segment].poseGuidanceRule));
                bool Reached(BodyPart p)=>(bool)Call(scorer,"IsCoachTargetReached",p,false);
                foreach(float ratio in new[]{0f,.5f,.999f,1.001f,1.1f,.5f,0f})
                {
                    Apply(handler,rest);
                    Offset(user,Pair(k,mirror),ratio,ratio);
                    Check(Reached(part)==(ratio>=1)&&Reached(leg)==(ratio>=1),$"{scene} {k} {mirror} {ratio}");
                }
                var frames=library.segments[segment].frames;
                int armCount=0,legCount=0;
                foreach(var frame in frames)
                {
                    Apply(handler,frame);
                    if(Reached(part))armCount++;
                    if(Reached(leg))legCount++;
                }
                Debug.Log($"BIRDSIM {scene} {Keys[k]} mirror={mirror} library arm={armCount} leg={legCount} frames={frames.Length}");
            }
        }
    }

    static void Hold(DeadBugGamingPoseScorer scorer,string scene)
    {
        var hold=Find<RecordedActionHoldScoring>();
        var user=scorer.UserAnimator;
        user.gameObject.SetActive(true);
        var coach=scorer.CoachAnimator;
        coach.gameObject.SetActive(true);coach.enabled=true;coach.Rebind();coach.Update(0);
        var input=user.gameObject.AddComponent<AvatarMotionSource>();
        input.Configure(user);input.ReportFrame(0,55);
        Set(scorer,"assessmentMotion",input);Set(scorer,"calibrated",true);
        Set(hold.transport,"recordedRepetitions",new[]{new HipThrustHold30Timeline.Repetition(0,1,0,1,5,3)});
        using var u=new HumanPoseHandler(user.avatar,user.transform);
        for(int k=0;k<3;k++)
        {
            Apply(u,library.segments[0].frames[0]);
            Check(hold.Begin(Keys[k]),"Hold begin");
            Set(hold.transport,"elapsed",1.5d);
            hold.Tick(.05f,true);
            Check(!hold.Accepted,"Rest hold");
            bool left=hold.FirstTarget==RhythmBodyTarget.LeftHand||hold.SecondTarget==RhythmBodyTarget.LeftHand;
            Offset(user,Pair(k,left),1.01f,1.01f);
            hold.Tick(.05f,true);
            Check(hold.Accepted&&hold.ValidSeconds>.049,"Hold missed "+scene+" "+Keys[k]);
            hold.Tick(.05f,false);
            Check(!hold.Accepted&&hold.ValidSeconds<.051,"Gap counted");
            Debug.Log($"BIRDSIM {scene} {Keys[k]} hold PASS");
        }
    }

    static void Game()
    {
        Open("BirdDog_RingSkinC_Recorded");
        var scorer=Find<DeadBugGamingPoseScorer>();
        var judge=Find<RhythmPoseJudge>();
        var rhythm=Find<RhythmModeController>();
        var motion=Find<AvatarMotionSource>();
        Call(scorer,"Awake");
        var user=scorer.UserAnimator;var coach=scorer.CoachAnimator;
        user.gameObject.SetActive(true);coach.gameObject.SetActive(true);
        coach.enabled=true;coach.Rebind();coach.Update(0);
        if(!motion) motion=user.gameObject.AddComponent<AvatarMotionSource>();
        motion.Configure(user);motion.ReportFrame(0,55);
        Set(scorer,"assessmentMotion",motion);Set(scorer,"calibrated",true);Set(scorer,"sessionActive",true);
        judge.ConfigurePoseScorer(scorer);
        var controller=Find<CoachActionController>();
        using var c=new HumanPoseHandler(coach.avatar,coach.transform);
        using var u=new HumanPoseHandler(user.avatar,user.transform);
        for(int k=0;k<3;k++)
        {
            controller.SetTrainingDifficulty((CoachActionController.TrainingDifficulty)k);
            Check(scorer.SelectedDifficultyKey==Keys[k],"Game difficulty");
            foreach(string scenario in new[]{"below","above","arm","leg","opposite","stale","recording"})
            {
                var result=new FinalTrainingScore();
                result.Reset(FinalTrainingScore.Mode.Repetition,new[]{new FinalTrainingScore.Plan(4,2,1,1)});
                result.ExpectHits(8);result.ObserveCoverage(0,4,true);
                for(int n=1;n<=4;n++)
                {
                    string state="birddog_"+n+"_up";
                    Check(rhythm.TryGetSegmentTargets(state,out var a,out var b),"Missing pair");
                    var reference=judge.CaptureTarget(state);
                    coach.Play(state,0,0);coach.Update(0);
                    var pose=new HumanPose();c.GetHumanPose(ref pose);u.SetHumanPose(ref pose);
                    motion.ReportFrame(0,55);
                    scorer.BeginBirdDogMeasurement(Keys[k]);
                    Check(scorer.BirdDogTargets.Ready,"Game A "+state);
                    coach.Play(state,0,1);coach.Update(0);
                    if(scenario=="recording"){c.GetHumanPose(ref pose);u.SetHumanPose(ref pose);}
                    else
                    {
                        bool mirrored=(a==RhythmBodyTarget.RightFoot) ^ (scenario=="opposite");
                        float ratio=scenario=="below"?.999f:1.001f;
                        Offset(user,Pair(k,mirrored),
                            scenario=="leg"?0:ratio,scenario=="arm"?0:ratio);
                    }
                    Call(scorer,"ScoreCurrentPose",1f/60);
                    Call(judge,"HandleLimbScoresChanged",scorer.LastLimbScores);
                    motion.ReportFrame(1,scenario=="stale"?0:55);
                    foreach(var limb in new[]{a,b})result.RecordHit(judge.TryHit(limb,reference,out _));
                }
                result.Finish();
                Debug.Log($"BIRDSIM game {Keys[k]} {scenario} {result.SuccessfulHits}/8 score={result.Score}");
                if(scenario!="recording")Check(result.CanPublish&&result.Score==(scenario=="above"?100:
                    scenario=="arm"||scenario=="leg"?75:40),"Game "+scenario);
            }
        }
    }
}
