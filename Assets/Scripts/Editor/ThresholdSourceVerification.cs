using System;
using System.IO;
using UnityEditor.SceneManagement;
using UnityEngine;
using Bone = UnityEngine.HumanBodyBones;


public static class ThresholdSourceVerification
{
#pragma warning disable 0649
    [Serializable] class Recording
    {
        public string actionId, motionSha256;
        public float bodyScale;
        public int startFrame, actionVersion;
        public Level[] levels;
    }
    [Serializable] class Level { public int frame; public Part[] targets; }
    [Serializable] class Part { public string part; public Vector3 displacement; }
#pragma warning restore 0649

    public static Func<Vector3,Vector3> WorldOffset(Animator user,string action)
    {
        Vector3 P(Bone b) => user.transform.InverseTransformPoint(user.GetBoneTransform(b).position);
        var axis=P(Bone.RightUpperLeg)-P(Bone.LeftUpperLeg);
        var neck=user.GetBoneTransform(Bone.Neck)?P(Bone.Neck):.5f*(P(Bone.LeftUpperArm)+P(Bone.RightUpperArm));
        float Length(Bone a,Bone b)=>Vector3.Distance(P(a),P(b));
        float scale=Vector3.Distance(P(Bone.Hips),neck)+.5f*(Length(Bone.LeftUpperLeg,Bone.LeftLowerLeg)+
            Length(Bone.LeftLowerLeg,Bone.LeftFoot)+Length(Bone.RightUpperLeg,Bone.RightLowerLeg)+
            Length(Bone.RightLowerLeg,Bone.RightFoot));
        var rotation=Quaternion.LookRotation(P(Bone.Chest)-P(Bone.Hips),axis)*
            Quaternion.Inverse(ActionThresholds.SourceBasis(action));
        return d=>user.transform.TransformVector(rotation*d*scale);
    }

    static void VerifyBake(string key)
    {
        var doc=JsonUtility.FromJson<Recording>(UnifiedThresholdVerification.Bundled(key));
        // Library compaction can renumber revisions. Require the original content hash.
        var root=Path.Combine(Environment.GetEnvironmentVariable("MOTION_LIBRARY"),doc.actionId);
        using var sha=System.Security.Cryptography.SHA256.Create();
        var directory=Array.Find(Directory.GetDirectories(root), dir => {
            var path=Path.Combine(dir,"motion.json");
            return File.Exists(path) && BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path)))
                .Replace("-","").ToLowerInvariant()==doc.motionSha256;
        });
        if(directory==null)throw new Exception("Source mismatch "+key);
        using var reader=new BinaryReader(File.OpenRead(Path.Combine(directory,"coach.bin")));
        Vector3 Joint(int frame,int joint)
        {
            reader.BaseStream.Position=12L*(frame*(1+22+10475)+1+joint);
            return new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
        }
        float Length(int a,int b)=>Vector3.Distance(Joint(0,a),Joint(0,b));
        float scale=Length(0,12)+.5f*(Length(1,4)+Length(4,7)+Length(2,5)+Length(5,8));
        if(Mathf.Abs(scale-doc.bodyScale)>1e-5f)throw new Exception("Scale "+key);
        int first=doc.startFrame;
        var axis=(Joint(first,2)-Joint(first,1)).normalized;
        var basis=Quaternion.Inverse(Quaternion.FromToRotation(Vector3.right,axis));
        if(Quaternion.Angle(basis*Quaternion.LookRotation(Joint(first,6)-Joint(first,0),axis),
            ActionThresholds.SourceBasis(key))>.1f)throw new Exception("Axes "+key);
        Vector3 Feature(int f,string part)
        {
            Vector3 J(int n)=>Joint(f,n);
            return (part switch {
                "Hips"=>J(0)-J(6), "Chest"=>J(6)-J(0),
                "LeftLowerLeg"=>J(4)-J(0), "RightLowerLeg"=>J(5)-J(0),
                "LeftHand"=>J(20)-J(0), "RightUpperLeg"=>Vector3.Lerp(J(5),J(8),.7f)-J(0),
                "RightHand"=>J(21)-J(0), "LeftUpperLeg"=>Vector3.Lerp(J(4),J(7),.7f)-J(0),
                _=>throw new Exception(part)
            })/scale;
        }
        foreach(var l in doc.levels)
        foreach(var t in l.targets)
            if(Vector3.Distance(basis*(Feature(l.frame,t.part)-Feature(first,t.part)),t.displacement)>1e-5f)
                throw new Exception($"SMPL-X target mismatch {key} frame {l.frame} {t.part}");
        Debug.Log("SMPL-X SOURCE PASS "+key);
    }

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

    static void VerifyCrunch(Animator user,Recording doc,Action<int> apply, Action calibrateTop)
    {
        apply(doc.startFrame);
        if (!CrunchPose.TryCapture(user,out var rest)) throw new Exception("Crunch rest");
        calibrateTop();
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
        // Legacy Humanoid clips supply only a supported starting pose.
        var doc=JsonUtility.FromJson<Recording>(UnifiedThresholdVerification.Bundled(ActionThresholds.Dead));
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
                frames[212].ApplyTo(ref pose);handler.SetHumanPose(ref pose);
                scorer.BeginDeadBugMeasurement(level);
                if(!teaching.Capture(user)||!scorer.DeadBugTargets.Capture(user))throw new Exception("Dead bug A");
                var offset=WorldOffset(user,ActionThresholds.Dead);
                var levelData=doc.levels[k++];
                foreach(var part in new[]{RhythmBodyTarget.RightHand,RhythmBodyTarget.LeftFoot})
                {
                    bool arm=part==RhythmBodyTarget.RightHand;
                    var tip=user.GetBoneTransform(arm?Bone.RightHand:Bone.LeftLowerLeg);
                    var start=tip.position;
                    var goal=Array.Find(levelData.targets,t=>t.part==(arm?"RightHand":"LeftUpperLeg"));
                    foreach (float fraction in new[]{.999f,1.001f})
                    {
                        tip.position=start+offset(goal.displacement)*fraction;
                        var region=part==RhythmBodyTarget.RightHand?BodyPart.RightArm:BodyPart.LeftLeg;
                        if ((bool)reached.Invoke(criterion,new object[]{user,1,region,false,level}) != (fraction>=1))
                            throw new Exception($"Dead bug coach boundary {key} {level} {part} {fraction}");
                        if (RhythmPoseJudge.MeetsEndpoint(scorer,range,part,level,out _) != (fraction>=1))
                            throw new Exception($"Dead bug boundary {key} {level} {part} {fraction}");
                    }
                    tip.position=start;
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
        var doc=JsonUtility.FromJson<Recording>(UnifiedThresholdVerification.Bundled(ActionThresholds.Hip));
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
                Apply(0);
                var offset=WorldOffset(a,ActionThresholds.Hip);
                var chest=a.GetBoneTransform(HumanBodyBones.Chest);
                var hips=a.GetBoneTransform(HumanBodyBones.Hips);
                var rest=hips.position-chest.position;
                if(wave)
                    typeof(BridgeWave.BridgeWaveHeightInput).GetMethod("BeginThreshold",flags).Invoke(wave,new object[]{level});
                else if(rules)
                {
                    rules.Begin(level);
                    typeof(HipThrustRuleScoring).GetField("motion",flags).SetValue(rules,input);
                    Apply(0);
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
                var delta=offset(doc.levels[k++].targets[0].displacement);
                var end=chest.position;
                foreach(float fraction in new[]{.99f,1.01f})
                {
                    chest.position=end-delta*fraction;
                    if(Hit()!=(fraction>=1))throw new Exception($"Hip boundary {scene} {level} {fraction} {rules?.Progress}");
                }
                chest.position=end;
                Debug.Log($"HIP BOUNDARY PASS {scene} {level}");
            }
        }
    }

    public static void VerifyLessonBakes()
    {
        VerifyBake(ActionThresholds.Relax);
        VerifyBake(ActionThresholds.BirdArms);
        VerifyBake(ActionThresholds.BirdLegs);
        VerifyBake(ActionThresholds.DeadLegs);
    }

    public static void Run()
    {
        VerifyLessonBakes();
        VerifyBake(ActionThresholds.Cat);
        VerifyBake(ActionThresholds.Bird);
        VerifyBake(ActionThresholds.Dead);
        VerifyBake(ActionThresholds.Side);
        VerifyBake(ActionThresholds.Crunch);
        VerifyBake(ActionThresholds.Hip);
        VerifyHip();
        InspectSide();
        VerifyDeadBug();
        EditorSceneManager.OpenScene("Assets/Scenes/BirdDogPractice.unity");
        var user = UnityEngine.Object.FindObjectOfType<MotionRecorder>(true).UserAnimator;
        user.gameObject.SetActive(true);
        using var handler = new HumanPoseHandler(user.avatar,user.transform);
        var pose = new HumanPose();

        var path=Path.Combine(Environment.GetEnvironmentVariable("MOTION_LIBRARY"),"6","2","6_v2.motion.json");
        if (!File.Exists(path)) path=Path.Combine(Environment.GetEnvironmentVariable("MOTION_LIBRARY"),"6","1","6_v1.motion.json");
        var frames=JsonUtility.FromJson<CoachMotionPackage>(File.ReadAllText(path)).segments[0].frames;
        var doc=JsonUtility.FromJson<Recording>(UnifiedThresholdVerification.Bundled(ActionThresholds.Crunch));
        void Apply(int i)
        {
            frames[966].ApplyTo(ref pose);
            handler.SetHumanPose(ref pose);
            if(i!=doc.startFrame)
            {
                var target=Array.Find(doc.levels,l=>l.frame==i).targets[0];
                user.GetBoneTransform(Bone.Chest).position+=WorldOffset(user,ActionThresholds.Crunch)(target.displacement);
            }
        }
        // The game calibrates flexion from a full Humanoid pose, independently
        // of the translation used to test the SMPL-X endpoint.
        VerifyCrunch(user,doc,Apply,()=>{frames[1018].ApplyTo(ref pose);handler.SetHumanPose(ref pose);});
    }
}
