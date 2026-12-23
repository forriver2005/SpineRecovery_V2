using System;
using System.IO;
using UnityEditor.SceneManagement;
using UnityEngine;


public static class ThresholdSourceVerification
{
#pragma warning disable 0649
    [Serializable] class Recording { public int startFrame; public Level[] levels; }
    [Serializable] class Level { public int frame; }
#pragma warning restore 0649

    public static void InspectSide()
    {
        foreach(bool right in new[]{false,true})
        foreach(string mode in new[]{"Dynamic","Hold30"})
        {
            EditorSceneManager.OpenScene("Assets/Scenes/SideBridge"+(right?"Right":"")+"_RingBridge_"+mode+".unity");
            var game=UnityEngine.Object.FindObjectOfType<HipThrustTaikoController>(true);
            var a=game.CoachAnimator;
            a.gameObject.SetActive(true);
            a.enabled=true;a.Rebind();a.Update(0);
            var track=game.PhaseTimeline;
            var target=new RecordedThresholdPose(ActionThresholds.Side,right);
            var policy=game.GetComponent<SideBridgePoseScoring>();
            using var teaching=new LumbarTeachingEvidence(LumbarCoachMode.ForScene(
                right ? "SideBridgeOppositePractice" : "SideBridgePractice"));
            var chest=a.GetBoneTransform(HumanBodyBones.Chest);
            var hips=a.GetBoneTransform(HumanBodyBones.Hips);
            var cycle=track.cycles[0];
            void PlayFrame(int f){a.Play(game.RoutineStateName,0,f/track.sourceClip.frameRate/track.sourceClip.length);a.Update(0);}
            foreach (string level in new[]{"simple","standard","hard"})
            {
                policy.Begin(level);
                if (!policy.CaptureTargets(game)) throw new Exception("Missing side reference");
                PlayFrame(cycle.liftStartFrame);
                teaching.Difficulty=level;
                teaching.Reset();
                if (!teaching.Sample(a,a,out _)) throw new Exception("Side coach preparation");
                teaching.CaptureBaseline();
                Vector3 rest=hips.position-chest.position;
                if(!target.Capture(a) || !policy.Evaluate(a,out _,out _))throw new Exception("Missing side A");
                PlayFrame(cycle.holdStartFrame);
                if(!target.Measure(a,level,out float raw)||raw<=0)throw new Exception("Reversed side");
                Vector3 delta=hips.position-chest.position-rest;
                var end=chest.position;
                foreach (float fraction in new[]{.99f,1.01f})
                {
                    chest.position=end-delta*(fraction/raw-1);
                    if(!teaching.TryGetProgress(a,out var taught) || (taught>=1)!=(fraction>=1))
                        throw new Exception($"Side coach boundary right={right} {level} {fraction} got {taught}");
                    if(!policy.Evaluate(a,out float p,out _)||policy.HighAmplitudeReady!=(fraction>=1))
                        throw new Exception($"Side threshold {mode} right={right} {level} {fraction} got {p}");
                }
                chest.position=end;
                Debug.Log($"SIDE BOUNDARY PASS {mode} right={right} {level}");
            }
            foreach(var c in track.cycles)
            {
                void Sample(int f){a.Play(game.RoutineStateName,0,f/track.sourceClip.frameRate/track.sourceClip.length);a.Update(0);}
                Sample(c.liftStartFrame);target.Capture(a);
                float max=0,min=10;
                for(int i=c.holdStartFrame;i<=c.lowerStartFrame;i++){
                    Sample(i);
                    target.Measure(a,"hard",out var p);
                    max=Mathf.Max(p,max);min=Mathf.Min(p,min);
                }
                Debug.Log($"SIDE range {right} {c.liftStartFrame} {min} to {max}");
            }
        }
    }

    static void VerifyCrunch(Animator user,Recording doc,Action<int> apply)
    {
        apply(doc.startFrame);
        if (!CrunchPose.TryCapture(user,out var rest)) throw new Exception("Crunch rest");
        apply(doc.levels[2].frame);
        if (!CrunchPose.TryCapture(user,out var top)) throw new Exception("Crunch top");
        var game=user.gameObject.AddComponent<CrunchHoldScorer>();
        game.Configure(user,rest,top);
        var sample=(Action<float>)Delegate.CreateDelegate(typeof(Action<float>),game,
            typeof(CrunchHoldScorer).GetMethod("Sample",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic));
        using var coach = new LumbarTeachingEvidence(LumbarCoachMode.ForScene("CurlUpPractice"));
        int index=0;
        foreach(string level in new[]{"simple","standard","hard"})
        {
            coach.Reset();coach.Difficulty=level;
            game.SetThresholdLevel(level);
            if(!game.BeginContinuousSession())throw new Exception("Crunch session");
            apply(doc.startFrame);
            if(!coach.Sample(user,user,out _))throw new Exception("Crunch preparation");
            coach.CaptureBaseline();
            sample(.033f);
            if(game.CurrentProgress>=1)throw new Exception("Crunch rest hit");
            apply(doc.levels[index++].frame);
            sample(.033f);
            if(!coach.TryGetProgress(user,out var p)||p<1||game.CurrentProgress<1)
                throw new Exception($"Crunch mismatch {level} {p} {game.CurrentProgress}");
            Debug.Log("CRUNCH PAIR PASS "+level);
        }
    }

    static void VerifyDeadBug()
    {
        var path=Path.Combine(Environment.GetEnvironmentVariable("MOTION_LIBRARY"),"7","1","7_v1.motion.json");
        var frames=JsonUtility.FromJson<CoachMotionPackage>(File.ReadAllText(path)).segments[0].frames;
        var doc=JsonUtility.FromJson<Recording>(Resources.Load<TextAsset>("CoachMotions/DeadBugThresholds").text);
        foreach(var key in new[]{"dead_bug","dead_bug_hold30","dead_bug_star_hold"})
        {
            EditorSceneManager.OpenScene("Assets/Scenes/"+TrainingActionCatalog.Find(key).Game+".unity");
            var scorer=UnityEngine.Object.FindObjectOfType<DeadBugGamingPoseScorer>(true);
            typeof(DeadBugGamingPoseScorer).GetMethod("Awake",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(scorer,null);
            var user=scorer.UserAnimator;
            var coach=scorer.CoachAnimator;
            user.gameObject.SetActive(true);coach.gameObject.SetActive(true);
            coach.enabled=true;coach.Rebind();coach.Update(0);
            var package=RecordedAlternatingCoachMode.Build(JsonUtility.FromJson<CoachMotionPackage>(
                Resources.Load<TextAsset>("ActionLibrary/Motions/clip_29").text),true);
            var teaching=new RecordedThresholdPose(ActionThresholds.Dead);
            var type=typeof(PoseScorer).Assembly.GetType("CoachTargetCriterion");
            var criterion=Activator.CreateInstance(type,new object[]{coach,user,package,45f,null,teaching});
            var reached=type.GetMethod("Reached");
            var range=new RhythmMovementRange();
            range.Begin(scorer,"deadbug_1_up");
            using var handler=new HumanPoseHandler(user.avatar,user.transform);
            var pose=new HumanPose();
            int k=0;
            foreach(var level in new[]{"simple","standard","hard"})
            {
                frames[doc.startFrame].ApplyTo(ref pose);handler.SetHumanPose(ref pose);
                scorer.BeginDeadBugMeasurement(level);
                if(!teaching.Capture(user)||!scorer.DeadBugTargets.Capture(user))throw new Exception("Dead bug A");
                frames[doc.levels[k++].frame].ApplyTo(ref pose);handler.SetHumanPose(ref pose);
                foreach(var part in new[]{RhythmBodyTarget.RightHand,RhythmBodyTarget.LeftFoot})
                {
                    if (!scorer.DeadBugTargets.Measure(user,level,out var progress,part))
                        throw new Exception("Dead bug measurement missing");
                    bool hit=RhythmPoseJudge.MeetsEndpoint(scorer,range,part,level,out float s);
                    Debug.Log($"DEAD REPLAY {key} {level} {part} {progress:R} {hit}");
                    // HumanPose re-targeting changes segment lengths. Check the
                    // replay stays near the authored goal, then independently
                    // bracket the endpoint on this scene's actual skeleton.
                    if (Mathf.Abs(progress - 1) > .02f || hit != (progress >= ActionThresholds.Target))
                        throw new Exception($"Dead bug mismatch {key} {level} {part} {s}");
                    var tip=user.GetBoneTransform(part==RhythmBodyTarget.RightHand ?
                        HumanBodyBones.RightHand : HumanBodyBones.LeftFoot);
                    var end=tip.position;
                    var anchor=user.GetBoneTransform(HumanBodyBones.Hips);
                    var knee=user.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                    Vector3 Point() => (part==RhythmBodyTarget.RightHand ? tip.position :
                        Vector3.Lerp(knee.position,tip.position,.7f))-anchor.position;
                    var b=Point();
                    frames[doc.startFrame].ApplyTo(ref pose);handler.SetHumanPose(ref pose);
                    var a=Point();
                    frames[doc.levels[k-1].frame].ApplyTo(ref pose);handler.SetHumanPose(ref pose);
                    foreach (float fraction in new[]{.999f,1.001f})
                    {
                        tip.position=end+(b-a)*((fraction/progress-1)/(part==RhythmBodyTarget.RightHand?1f:.7f));
                        var region=part==RhythmBodyTarget.RightHand?BodyPart.RightArm:BodyPart.LeftLeg;
                        if ((bool)reached.Invoke(criterion,new object[]{user,1,region,false,level}) != (fraction>=1))
                            throw new Exception($"Dead bug coach boundary {key} {level} {part} {fraction}");
                        if (RhythmPoseJudge.MeetsEndpoint(scorer,range,part,level,out _) != (fraction>=1))
                            throw new Exception($"Dead bug boundary {key} {level} {part} {fraction}");
                    }
                    tip.position=end;
                }
                Debug.Log($"DEAD GAME PASS {key} {level}");
            }
        }
    }

    static void VerifyHip()
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic;
        var path=Path.Combine(Environment.GetEnvironmentVariable("MOTION_LIBRARY"),"5","1","5_v1.motion.json");
        var frames=JsonUtility.FromJson<CoachMotionPackage>(File.ReadAllText(path)).segments[0].frames;
        var doc=JsonUtility.FromJson<Recording>(Resources.Load<TextAsset>("CoachMotions/HipThrustThresholds").text);
        foreach (var scene in new[]{"HipThrustPractice","HipThrust_RingBridge_Hold30","BridgeWave_StandardFollow"})
        {
            EditorSceneManager.OpenScene("Assets/Scenes/"+scene+".unity");
            var wave=UnityEngine.Object.FindObjectOfType<BridgeWave.BridgeWaveHeightInput>(true);
            var rules=UnityEngine.Object.FindObjectOfType<HipThrustRuleScoring>(true);
            var recorder=UnityEngine.Object.FindObjectOfType<MotionRecorder>(true);
            var scorer=UnityEngine.Object.FindObjectOfType<PoseScorer>(true);
            var a=wave ? wave.patient : rules ? rules.calibration.UserAnimator : recorder.UserAnimator;
            a.gameObject.SetActive(true);
            AvatarMotionSource input=null;
            if(rules)
            {
                var coach=rules.transport.CoachAnimator;
                coach.gameObject.SetActive(true);coach.enabled=true;coach.Rebind();coach.Update(0);
                typeof(DeadBugGamingPoseScorer).GetField("calibrated",flags).SetValue(rules.calibration,true);
                input=a.gameObject.AddComponent<AvatarMotionSource>();
                input.Configure(a);
            }
            if(!wave&&!rules)
            {
                var package=(CoachMotionPackage)typeof(HipThrustCoachMode).GetMethod("LoadPracticePackage",
                    System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).Invoke(null,null);
                recorder.CoachAnimator.gameObject.SetActive(true);
                scorer.ConfigureCoachTargetCriterion(recorder.CoachAnimator,package);
            }
            using var handler=new HumanPoseHandler(a.avatar,a.transform);
            var pose=new HumanPose();
            void Apply(int frame){frames[frame].ApplyTo(ref pose);handler.SetHumanPose(ref pose);}
            int k=0;
            foreach(var level in new[]{"simple","standard","hard"})
            {
                Apply(doc.startFrame);
                var reference=new RecordedThresholdPose(ActionThresholds.Hip);
                if(!reference.Capture(a))throw new Exception("Hip reference");
                var chest=a.GetBoneTransform(HumanBodyBones.Chest);
                var hips=a.GetBoneTransform(HumanBodyBones.Hips);
                var rest=hips.position-chest.position;
                if(wave)
                    typeof(BridgeWave.BridgeWaveHeightInput).GetMethod("BeginThreshold",flags).Invoke(wave,new object[]{level});
                else if(rules)
                {
                    rules.Begin(level);
                    typeof(HipThrustRuleScoring).GetField("motion",flags).SetValue(rules,input);
                    Apply(doc.startFrame);
                }
                else
                {
                    scorer.SetCoachingDifficultyKey(level);
                    var reader=(RecordedThresholdPose)typeof(PoseScorer).GetField("coachDisplacement",flags).GetValue(scorer);
                    if(!reader.Capture(a))throw new Exception("Hip coach A");
                }
                bool Hit()
                {
                    if(wave) return (float)typeof(BridgeWave.BridgeWaveHeightInput)
                        .GetMethod("ProjectedHeight",flags).Invoke(wave,null)>=1;
                    if(rules){input.ReportFrame(0,55);rules.Tick(1f/30);return rules.MatchesHipCoach();}
                    var criterion=typeof(PoseScorer).GetField("coachTargetCriterion",flags).GetValue(scorer);
                    return (bool)criterion.GetType().GetMethod("Reached").Invoke(criterion,
                        new object[]{a,1,BodyPart.Torso,false,level});
                }
                if(Hit())throw new Exception("Hip rest hit");
                Apply(doc.levels[k++].frame);
                if(!reference.Measure(a,level,out float raw)||raw<=0)throw new Exception("Hip projection");
                var delta=hips.position-chest.position-rest;
                var end=chest.position;
                foreach(float fraction in new[]{.99f,1.01f})
                {
                    chest.position=end-delta*(fraction/raw-1);
                    if(Hit()!=(fraction>=1))throw new Exception($"Hip boundary {scene} {level} {fraction} {rules?.Progress}");
                }
                chest.position=end;
                Debug.Log($"HIP BOUNDARY PASS {scene} {level}");
            }
        }
    }

    public static void Run()
    {
        VerifyHip();
        InspectSide();
        VerifyDeadBug();
        EditorSceneManager.OpenScene("Assets/Scenes/BirdDogPractice.unity");
        var user = UnityEngine.Object.FindObjectOfType<MotionRecorder>(true).UserAnimator;
        user.gameObject.SetActive(true);
        using var handler = new HumanPoseHandler(user.avatar,user.transform);
        var pose = new HumanPose();

        foreach (var id in new[]{"3","5","6","7"})
        {
            var path=Path.Combine(Environment.GetEnvironmentVariable("MOTION_LIBRARY"),id,id=="6"?"2":"1",id+(id=="6"?"_v2":"_v1")+".motion.json");
            using var sha = System.Security.Cryptography.SHA256.Create();
            string hash = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path))).Replace("-","").ToLowerInvariant();
            string asset = id=="3"?"SideBridge":id=="5"?"HipThrust":id=="6"?"Crunch":"DeadBug";
            if (!Resources.Load<TextAsset>("CoachMotions/"+asset+"Thresholds").text.Contains(hash))
                throw new Exception("Mismatched source "+path);
            var frames=JsonUtility.FromJson<CoachMotionPackage>(File.ReadAllText(path)).segments[0].frames;
            var doc=JsonUtility.FromJson<Recording>(Resources.Load<TextAsset>("CoachMotions/"+asset+"Thresholds").text);
            void Apply(int i){frames[i].ApplyTo(ref pose);handler.SetHumanPose(ref pose);}
            Apply(doc.startFrame);
            string key = id=="3"?ActionThresholds.Side:id=="5"?ActionThresholds.Hip:
                id=="6"?ActionThresholds.Crunch:ActionThresholds.Dead;
            var reader=new RecordedThresholdPose(key);
            if (id=="6") VerifyCrunch(user,doc,Apply);
            Apply(doc.startFrame);
            if (!reader.Capture(user)) throw new Exception("Cannot capture "+key);
            var levels=new[]{"simple","standard","hard"};
            for(int k=0;k<levels.Length;k++)
            {
                Apply(doc.levels[k].frame);
                foreach(var part in id=="7"?new[]{RhythmBodyTarget.RightHand,RhythmBodyTarget.LeftFoot}:new[]{RhythmBodyTarget.Waist})
                {
                    if (!reader.Measure(user,levels[k],out float p,part) || p<1 || p>1.002f)
                        throw new Exception($"Source target missed {key} {levels[k]} {part} {p:R}");
                    Debug.Log($"SOURCE PASS {key} {levels[k]} {part} {p:R}");
                }
            }
        }
    }
}
