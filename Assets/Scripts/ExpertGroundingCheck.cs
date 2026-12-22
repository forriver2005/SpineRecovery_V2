#if UNITY_EDITOR
using UnityEditor.SceneManagement;
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using B = UnityEngine.HumanBodyBones;
using Obj = UnityEngine.Object;

public static class ExpertGroundingCheck
{
    static readonly string Input = Environment.GetEnvironmentVariable("SPINE_GROUND_INPUT");
    static readonly string Output = Environment.GetEnvironmentVariable("SPINE_GROUND_OUTPUT");
    static readonly string[] Protocols = "P01 P03 P04 P05 P06 P07 P08 P09 P10 P11 P16".Split(' ');
    static readonly string[] Scenes = "DeadBugPractice DeadBugPractice BirdDogPractice BirdDogPractice BirdDogPractice CatCamelPractice SideBridgePractice SideBridgeOppositePractice CurlUpPractice HipThrustPractice AppShell".Split(' ');
    static Quaternion[][] Frames(string clip)
    {
        using var r = new BinaryReader(File.OpenRead(Path.Combine(Input,clip+"net.bin")));
        var poses = new Quaternion[r.BaseStream.Length/384][];
        for(int k=0;k<poses.Length;k++){
            var q=poses[k]=new Quaternion[24];
            for(int i=0;i<24;i++) q[i]=new Quaternion(r.ReadSingle(),r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
        }
        return poses;
    }
    static Animator Load(string scene, bool male)
    {
        Animator a;
        if(scene=="AppShell"){
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
            a=Obj.Instantiate(Resources.Load<GameObject>("ReplayAvatars/"+(male?"male":"female"))).GetComponentInChildren<Animator>(true);
        }else{
            EditorSceneManager.OpenScene("Assets/Scenes/"+(male?"male":"")+scene+".unity");
            a=Obj.FindObjectOfType<MotionRecorder>(true).UserAnimator;
        }
        for(Transform t=a.transform;t;t=t.parent)t.gameObject.SetActive(true);
        a.cullingMode=AnimatorCullingMode.AlwaysAnimate;
        a.enabled=true; a.Rebind();a.Update(0);a.enabled=false;
        return a;
    }
    private static void Init(Animator a)
    {
        for (Transform t=a.transform; t!=null; t=t.parent) t.gameObject.SetActive(true);
        a.cullingMode=AnimatorCullingMode.AlwaysAnimate;
        a.enabled=true; a.Rebind(); a.Update(0);
    }

    private static void Test(Animator user, string p, string mode, Func<float> progress, StreamWriter log,
        SideBridgeHoldRule sideRule = null)
    {
        user.enabled=false;
        var t=SmplVrmSkinTransfer.Create(user);
        var start=user.transform.localPosition;
        var head=user.GetBoneTransform(B.Head);
        var hips=user.GetBoneTransform(B.Hips);
        log.WriteLine($"{mode} {p} {user.transform.position:F3} parents {string.Join("/",user.GetComponentsInParent<Transform>().Select(x=>x.name))}");
        bool dynamicSide = mode == "game" && (p == "P08" || p == "P09");
        var hand = user.GetBoneTransform(dynamicSide && p == "P08" ? B.RightHand : B.LeftHand);
        var feet = p == "P11" ? new[] {user.GetBoneTransform(B.LeftFoot), user.GetBoneTransform(B.RightFoot)} : null;
        var footOffsets = new Vector3[2];
        var anchor = dynamicSide ? user.GetBoneTransform(B.Chest) : hips;
        var contacts = p == "P07" ? new[] {hand, user.GetBoneTransform(B.RightHand),
            user.GetBoneTransform(B.LeftLowerLeg), user.GetBoneTransform(B.RightLowerLeg)} : null;
        using var sample=new CoachAvatarVisual.GroundSampler(t.Skin);
        var watch=new System.Diagnostics.Stopwatch();
        for(int take=1; take<=2; take++)
        {
            string clip=p+"X"+take;
            var poses=Frames(clip);
            var neutral=ExpertGrounding.Reference(poses.Take(15),poses[15]);
            using var g=new ExpertGrounding(user,t,p,neutral);
            var up=g.Up;
            var origin=g.Origin;
            var span=Vector3.Distance(hips.position,head.position);
            Vector3[] startContacts = null;
            float contactDrift=0f, lowCurve=0f, highCurve=0f, neutralCurve=0f;
            float Curve()
            {
                var trunk=user.GetBoneTransform(B.Chest).position-hips.position;
                var lumbar=user.GetBoneTransform(B.Spine).position-hips.position;
                return Vector3.Dot(Vector3.ProjectOnPlane(lumbar,trunk),up)/span;
            }
            if (contacts != null)
            {
                CheckCatFilter(neutral, poses, t);
                g.Apply(neutral);
                startContacts=contacts.Select(c=>c.position).ToArray();
                neutralCurve=Curve();
            }
            float Height() => sample.Height(origin,up);
            float maxLocalError=0;
            var raw=new List<float>();
            var after=new List<float>();
            var step=new List<float>();
            var scores=new List<float>();
            var baseline=new List<float>();
            var hipHeights=new List<float>();
            var acceleration=new List<float>();
            var original = new Quaternion[24];
            float last=0;
            watch.Reset();
            foreach(var pose in poses)
            {
                t.Apply(pose,Vector3.zero);
                raw.Add(Height()/span);
                if(progress!=null) baseline.Add(progress());
                var offset = hand.position - anchor.position;
                if (feet != null)
                    for (int i=0;i<feet.Length;i++) footOffsets[i] = feet[i].position - hips.position;
                var anchorRotation = anchor.rotation;
                var basis=t.Skin.transform.rotation;
                Array.Copy(pose, original, pose.Length);
                watch.Start();
                g.Apply(pose);
                watch.Stop();
                if (!original.SequenceEqual(pose)) throw new Exception("Raw pose changed");
                float y=Height()/span;
                float hip=Vector3.Dot(hips.position-origin,up)/span;
                if(float.IsNaN(y)||Mathf.Abs(y)>.0001f) throw new Exception($"Ground error {clip} {y}");
                // Dynamic side bridges change the support arm and trunk.
                // Check the free hand relative to the chest in that case.
                var rotation = dynamicSide ? anchor.rotation * Quaternion.Inverse(anchorRotation)
                    : basis * g.Correction * Quaternion.Inverse(basis);
                if (contacts != null)
                {
                    // P07 IK changes shoulder-to-hand vectors to keep four contacts stationary.
                    for(int i=0;i<contacts.Length;i++)
                        contactDrift=Mathf.Max(contactDrift,Vector3.Distance(contacts[i].position,startContacts[i])/span);
                    float curve=Curve()-neutralCurve;
                    lowCurve=Mathf.Min(lowCurve,curve);
                    highCurve=Mathf.Max(highCurve,curve);
                }
                else maxLocalError=Mathf.Max(maxLocalError,Vector3.Distance(hand.position-anchor.position,
                    rotation*offset)/span);
                // P11 must preserve the model's leg geometry under the single floor rotation.
                if (feet != null)
                    for (int i=0;i<feet.Length;i++)
                        maxLocalError=Mathf.Max(maxLocalError,Vector3.Distance(feet[i].position-hips.position,
                            rotation*footOffsets[i])/span);
                if(after.Count>0) step.Add(Mathf.Abs(hip-last));
                last=hip;
                int k=hipHeights.Count;
                if(k>=2) acceleration.Add(Mathf.Abs(hip-2*hipHeights[k-1]+hipHeights[k-2]));
                hipHeights.Add(hip);
                after.Add(y);
                if(progress!=null) scores.Add(progress());
            }
            float P95(List<float> x) => x.OrderBy(v=>v).ElementAt((int)(.95f*x.Count));
            string Range(List<float> x) => x.Count==0 ? "-" : $"{x.Min():F3}..{x.Max():F3} zero={x.Count(y=>y<=.001f)} full={x.Count(y=>y>=.999f)}";
            log.WriteLine($"{mode} {clip} n={poses.Length} tilt={Quaternion.Angle(Quaternion.identity,g.Correction):F2} span={span:F3} floor={raw.Min():F3}..{raw.Max():F3} residual={after.Max(y=>Mathf.Abs(y)):F6} hip={hipHeights.Min():F3}..{hipHeights.Max():F3} step95={P95(step):F4} maxStep={step.Max():F4} delta={maxLocalError:F6} ms={watch.Elapsed.TotalMilliseconds/poses.Length:F3} raw={Range(baseline)} corrected={Range(scores)}");
            log.Flush();
            log.WriteLine($"motion {mode} {clip} p95SecondDifference={P95(acceleration):F5}");
            if (contacts != null)
            {
                log.WriteLine($"cat {mode} {clip} contactDrift={contactDrift:F4} curve={lowCurve:F4}..{highCurve:F4}");
                if (!(contactDrift < .025f && lowCurve < -.015f && highCurve > .015f))
                    throw new Exception("Cat support drift or missing bend direction: "+clip);
            }
            if (scores.Count > 0 && scores.Max()-scores.Min() < .5f)
                throw new Exception("Bridge game range remains restricted: "+clip);
            if (dynamicSide)
            {
                // The test clips contain multiple lifts. A single initial low
                // and a single final return used to pass the range test.
                int returns = 0, confirmed = 0;
                bool raised = false;
                foreach (float value in scores)
                {
                    bool crossed = raised ? value <= sideRule.LowProgress : value >= sideRule.EnterProgress;
                    confirmed = crossed ? confirmed + 1 : 0;
                    if (confirmed < 3) continue;
                    if (raised) returns++;
                    raised = !raised;
                    confirmed = 0;
                }
                log.WriteLine($"side {clip} returns={returns}");
                if (returns < 2) throw new Exception("Side bridge failed repeated returns: " + clip);
            }
            t.RestoreRoot();
            // The hierarchy is stored in single precision. Fail over 1/1000 trunk length.
            if(Vector3.Distance(start,user.transform.localPosition)>.0001f || maxLocalError>.001f)
                throw new Exception($"Pose or offset drift {clip} {maxLocalError} {Vector3.Distance(start,user.transform.localPosition)}");
        }
    }

    static void CheckCatFilter(Quaternion[] rest, Quaternion[][] poses, SmplVrmSkinTransfer transfer)
    {
        var cat=new LyingCatRetarget(rest,transfer);
        var sample=poses[poses.Length/5];
        var flipped=sample.Select(q=>new Quaternion(-q.x,-q.y,-q.z,-q.w)).ToArray();
        var regular=(Quaternion[])cat.Retarget(sample,.3f).Clone();
        var other=cat.Retarget(flipped,.3f);
        for(int i=0;i<24;i++)
            if(!(Quaternion.Angle(regular[i],other[i])<.1f))throw new Exception("Cat quaternion sign");
        var lifted=(Quaternion[])rest.Clone();
        lifted[18]*=Quaternion.AngleAxis(70f,Vector3.forward);
        if (!ReferenceEquals(cat.Retarget(lifted,.033f),lifted)) throw new Exception("Cat support release");
        var baseline=(Quaternion[])cat.Retarget(rest,.033f).Clone();
        cat.Retarget(sample,.033f);
        var afterGap=cat.Retarget(rest,.25f);
        for(int i=0;i<24;i++)
            if(!(Quaternion.Angle(baseline[i],afterGap[i])<.1f))throw new Exception("Cat stale pose");
    }

    static void CheckSideFilter(bool left)
    {
        var rest = Enumerable.Repeat(Quaternion.identity, 24).ToArray();
        var lift = (Quaternion[])rest.Clone();
        lift[1] = lift[2] = Quaternion.AngleAxis(left ? -12f : 12f, Vector3.forward);
        int freeArm = left ? 17 : 16;
        lift[freeArm] = Quaternion.AngleAxis(30f, Vector3.right);
        var filter = new SideBridgeRetarget(rest, left);
        const float dt = 1f / 30f;
        var target = (Quaternion[])filter.Retarget(lift, dt).Clone();
        filter.Retarget(rest, 1f);
        var step = filter.Retarget(lift, dt);
        float angle = Quaternion.Angle(rest[1], step[1]);
        if (angle <= 0 || angle >= Quaternion.Angle(rest[1], target[1]) || step[freeArm] != lift[freeArm])
            throw new Exception("Side bridge filter must smooth only the support chain");
        var twoSteps = filter.Retarget(lift, dt)[1];
        filter.Retarget(rest, 1f);
        if (Quaternion.Angle(twoSteps, filter.Retarget(lift, 2*dt)[1]) > .05f)
            throw new Exception("Side bridge smoothing depends on sample rate");
        var turned = (Quaternion[])lift.Clone();
        turned[0] = Quaternion.AngleAxis(60f, Vector3.right);
        if (!filter.Retarget(turned, dt).SequenceEqual(turned) ||
            !filter.Retarget(rest, dt).SequenceEqual(rest) ||
            !filter.Retarget(lift, 1f).SequenceEqual(target))
            throw new Exception("Side bridge kept stale rotations after turn or stream break");
    }

    static void CheckSideDisplay()
    {
        foreach (int fps in new[] {30, 60, 90})
        {
            float height = .65f;
            for (int i=0; i<fps/6; ++i)
            {
                float next = BridgeWave.SideBridgeWaveView.FollowHeight(height, .22f, 1f/fps);
                if (next < .22f || next > height || height-next > 4f/fps+.00001f)
                    throw new Exception("Side bridge height overshoot or jump");
                height = next;
            }
            if (height != .22f || BridgeWave.SideBridgeWaveView.FollowHeight(height, .9f, .5f) != .9f)
                throw new Exception("Side bridge ball failed to settle or recover after interruption");
        }
    }

    public static void CheckBridgeHold()
    {
        Quaternion X(float degrees) => Quaternion.AngleAxis(degrees, Vector3.right);
        Quaternion[] Pose(float lift)
        {
            var q = Enumerable.Repeat(Quaternion.identity, 24).ToArray();
            q[0] = X(-105f - 18f * lift);
            q[1] = q[2] = X(-30f + 24f * lift);
            q[4] = q[5] = X(98f - 12f * lift);
            return q;
        }
        var rest = Pose(0f);
        var top = Pose(1f);
        var drift = Pose(.6f);
        foreach (int hz in new[] { 15, 30, 60 })
        {
            float dt = 1f / hz;
            var bridge = new BridgeWaistMotion(rest, 0f);
            var trackers = new float[20];
            trackers[11] = trackers[15] = 1f;
            for (int rep = 0; rep < 2; rep++)
            {
                for (int i = 0; i < hz; i++) bridge.Apply(top, dt, 25f, trackers);
                var peak = (Quaternion[])bridge.Apply(top, dt, 25f, trackers).Clone();
                for (int i = 0; i < 5 * hz; i++)
                {
                    trackers[11] *= -1f;
                    var held = bridge.Apply(drift, dt, 25f + .6f * Mathf.Sin(i * dt * 3f), trackers);
                    for (int j = 0; j < 10; j++)
                        if (Quaternion.Angle(peak[j], held[j]) > .1f) throw new Exception("P11 stationary drift");
                }
                // Tiny per-frame changes must sum to a release, including when
                // only one shin moves and the waist signal is stuck.
                for (int i = 1; i <= 2 * hz; i++)
                {
                    float delta = 8f * i / (2 * hz);
                    if (rep == 1) { var q = X(delta); trackers[8] = q.x; trackers[11] = q.w; }
                    bridge.Apply(drift, dt, rep == 0 ? 25f - delta : 25f, trackers);
                }
                var lowered = bridge.Apply(drift, dt, rep == 0 ? 17f : 25f, trackers);
                if (Quaternion.Angle(peak[1], lowered[1]) < 5f) throw new Exception("P11 retained peak");
                if (!bridge.Apply(rest, dt, 0f, trackers).SequenceEqual(rest)) throw new Exception("P11 failed return");
            }
            foreach (var gap in new[] { "waist", "shin", "time" })
            {
                for (int i = 0; i < hz; i++) bridge.Apply(top, dt, 25f, trackers);
                bridge.Apply(drift, gap == "time" ? .5f : dt, gap == "waist" ? null : 25f,
                    gap == "shin" ? null : trackers);
                if (Quaternion.Angle(bridge.Apply(drift, dt, 25f, trackers)[1], top[1]) < 4f)
                    throw new Exception("P11 stale hold after " + gap);
            }
        }
    }

    public static void Run()
    {
        using var log=new StreamWriter(Path.Combine(Output,"check.txt"));
        CheckBridgeHold();
        CheckSideFilter(true);
        CheckSideFilter(false);
        CheckSideDisplay();
        foreach(var p in new[]{"P11","P08","P09"}){
            string game=p=="P11"?"BridgeWave_StandardFollow":p=="P08"?"SideBridge_RingBridge_Dynamic":"SideBridgeRight_RingBridge_Dynamic";
            EditorSceneManager.OpenScene("Assets/Scenes/"+game+".unity");
            if(p=="P11"){
                var flow=Obj.FindObjectOfType<BridgeWave.BridgeWaveFollowController>(true);
                var user=Obj.FindObjectOfType<BridgeWave.BridgeWaveHeightInput>(true).patient;
                var coach=flow.coachPreview.animator;
                Init(user); Init(coach);
                var hip=new HipThrustHoldGeometry();
                if(!hip.CaptureTargets(coach,user,flow.game.standardTrack.source,"hipthrust_routine"))throw new Exception("Hip targets");
                Test(user,p,"game",()=>hip.ReadProgress(user),log);
            }else{
                var tr=Obj.FindObjectOfType<HipThrustTaikoController>(true);
                var user=tr.RuleScoring.calibration.UserAnimator;
                Init(user); Init(tr.CoachAnimator);
                var policy=tr.GetComponent<SideBridgePoseScoring>();policy.Begin("standard");
                if(!policy.CaptureTargets(tr))throw new Exception("Side targets");
                bool right=p=="P09";
                Test(user,p,"game",()=>SideBridgePoseGeometry.TryMeasure(user,right,out var body)&&policy.Geometry.IsSupport(body)?policy.Geometry.Progress(body):float.NaN,log,policy.Rule);
            }
        }
        foreach(bool male in new[]{false,true})
            for(int i=0;i<Protocols.Length;i++)
                Test(Load(Scenes[i],male),Protocols[i],male?"male":"female",null,log);
        log.WriteLine("PASS");
        log.Flush();
    }
}
#endif
