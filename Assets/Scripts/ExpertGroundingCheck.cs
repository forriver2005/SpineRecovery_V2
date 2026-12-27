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
        foreach (int fps in new[]{30, 60, 90})
        foreach (bool left in new[]{true,false})
        {
            var input = new BridgeWave.WaveHeightFilter();
            var side = new SideBridgeRetarget(Enumerable.Repeat(Quaternion.identity,24).ToArray(), left);
            float dt = 1f / fps;
            input.Sample(0f, 10f, dt, side);
            if (input.Advance(dt) != 0f) throw new Exception("Belt-only lift");
            for (int i=0; i<fps; ++i) { input.Sample(1f, 7f, dt, side); input.Advance(dt); }
            if (input.Advance(dt) < .99f) throw new Exception("Side wave missing peak");
            for (int i=0; i<fps; ++i) { input.Sample(0f, 0f, dt, side); input.Advance(dt); }
            if (input.Advance(dt) != 0f) throw new Exception("Side wave missing return");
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

    // Deliberately let the network regress while both sensors stay still.
    // Use a real low pose, so a change in rig axes also breaks this check.
    static void CheckDeadBugHold()
    {
        var poses = Frames("P01X1");
        var rest = ExpertGrounding.Reference(poses.Take(15), poses[15]);
        var avatar = Load("DeadBugPractice", false);
        var rig = SmplVrmSkinTransfer.Create(avatar);
        var sensors = new float[20];
        for (int j = 3; j < 20; j += 4) sensors[j] = 1f;
        using var ground = new ExpertGrounding(avatar, rig, "P01", rest, null, (float[])sensors.Clone());
        Vector3 Reach(int start, int end) => (rig.Joint(end) - rig.Joint(start)).normalized;
        float Height(Quaternion[] pose)
        {
            rig.CalculatePose(pose);
            return Vector3.Dot(ground.Correction * (Reach(17, 21) + Reach(1, 7)), ground.LocalUp);
        }
        var low = poses.OrderBy(Height).First();
        var drift = low.Zip(rest, (a,b) => Quaternion.Slerp(a,b,.5f)).ToArray();
        void Sensor(int offset, float angle)
        {
            var q = Quaternion.AngleAxis(angle, Vector3.right);
            for (int j=0; j<4; ++j) sensors[offset+j] = q[j];
        }
        foreach (int rate in new[] { 15, 30, 60 })
        foreach (int moving in new[] { 4, 8 })
        {
            float dt = 1f / rate;
            Sensor(4, 88f);
            Sensor(8, 10f);
            ground.Apply(low, .5f, null, sensors);
            var hand = Reach(17,21);
            var leg = Reach(1,7);
            for (int i=0; i<rate; ++i) ground.Apply(low, dt, null, sensors);
            for (int i=0; i<4*rate; ++i)
            {
                for (int j=4; j<8; ++j) sensors[j] *= -1f;
                ground.Apply(drift, dt, null, sensors);
                if (Vector3.Angle(hand, Reach(17,21)) > .1f || Vector3.Angle(leg, Reach(1,7)) > .1f)
                    throw new Exception("P01 stationary diagonal drift");
            }
            for (int i=1; i<=rate; ++i)
            {
                Sensor(moving, (moving == 4 ? 88f : 10f) - 9f*i/rate);
                ground.Apply(drift, dt, null, sensors);
            }
            if (Vector3.Angle(hand, Reach(17,21)) < 10f || Vector3.Angle(leg, Reach(1,7)) < 10f)
                throw new Exception("P01 slow return blocked");
            for (int i=0; i<rate; ++i) ground.Apply(low, dt, null, sensors);
            ground.Apply(drift, .3f, null, sensors);
            if (Vector3.Angle(hand, Reach(17,21)) < 10f) throw new Exception("P01 stale hold");
        }
    }

    static void CheckBirdDogReach()
    {
        var poses = Frames("P04X1");
        var rest = ExpertGrounding.Reference(poses.Take(15), poses[15]);
        var avatar = Load("BirdDogPractice", true);
        var rig = SmplVrmSkinTransfer.Create(avatar);
        var sensors = new float[20];
        for (int j = 3; j < 20; j += 4) sensors[j] = 1f;
        using var ground = new ExpertGrounding(avatar, rig, "P04", rest, null, (float[])sensors.Clone());
        float Height(int start, int end) =>
            Vector3.Dot((rig.Joint(end) - rig.Joint(start)).normalized, ground.LocalUp);
        // Select an under-reaching frame from the left-hand diagonal.
        var sample = poses.First(p =>
        {
            ground.Apply(p, .3f);
            return Height(16,20) > -.65f && Height(16,20) < -.3f &&
                Height(2,8) > -.32f && Height(2,8) < -.05f;
        });
        var before = Enumerable.Range(0,24).Select(rig.Joint).ToArray();
        float arm = Height(16,20), leg = Height(2,8);
        void Set(int sensor, float degrees)
        {
            var q = Quaternion.AngleAxis(degrees, Vector3.right);
            for (int j=0; j<4; j++) sensors[4*sensor+j] = q[j];
        }
        void Replay()
        {
            for (int i=0; i<30; i++) ground.Apply(sample, 1f/30f, null, sensors);
        }
        void Unchanged(params int[] joints)
        {
            foreach (int j in joints)
                if (Vector3.Distance(before[j], rig.Joint(j)) > .0001f)
                    throw new Exception("P04 unexpected displacement at joint " + j);
        }
        Set(1, 70f);
        Set(2, 25f);
        Replay();
        Unchanged(20,21,7,8);
        Set(0, 70f);
        Set(3, 25f);
        Replay();
        Unchanged(20,21,7,8);
        Set(1, 0f);
        Set(2, 0f);
        Replay();
        Unchanged(17,19,21,1,4,7);
        if (Height(16,20) < arm + .05f || Height(2,8) < leg + .02f)
            throw new Exception("P04 missing diagonal assistance");
        ground.Apply(sample, .3f, null, sensors);
        Unchanged(20,21,7,8);
    }

    // Use recorded poses with controlled IMU motion to separate a prediction
    // drifting back to rest from the wearer deliberately returning.
    static void CheckSingleLimbReach(bool leg, bool male)
    {
        string id = leg ? "P03" : "P05";
        var poses = Frames(id + "X1");
        var rest = ExpertGrounding.Reference(poses.Take(15), poses[15]);
        var avatar = Load(leg ? "DeadBugLegsOnlyPractice" : "BirdDogArmsOnlyPractice", male);
        var rig = SmplVrmSkinTransfer.Create(avatar);
        var sensors = new float[20];
        for (int j = 3; j < 20; j += 4) sensors[j] = 1f;
        using var ground = new ExpertGrounding(avatar, rig, id, rest, null, (float[])sensors.Clone());
        var output = new float[99];
        foreach (int side in new[] { 0, 1 })
        {
            int root = (leg ? 1 : 16) + side, end = (leg ? 7 : 20) + side;
            int sensor = 4 * ((leg ? 2 : 0) + side);
            float Reach(Vector3 up) => (leg ? -1 : 1) * Mathf.Asin(Mathf.Clamp(
                Vector3.Dot((rig.Joint(end) - rig.Joint(root)).normalized, up), -1f, 1f)) * Mathf.Rad2Deg;
            var peak = poses.OrderByDescending(p =>
            {
                rig.CalculatePose(p);
                return Reach(Quaternion.Inverse(ground.Correction) * ground.LocalUp);
            }).First();
            Quaternion[] Sample(float t) => rest.Zip(peak, (a,b) => Quaternion.Slerp(a,b,t)).ToArray();
            var drift = Sample(leg ? .35f : .6f);
            foreach (int rate in new[] { 15, 30, 60 })
            {
                float dt = 1f / rate;
                float Step(Quaternion[] p, float angle, bool unmodified = false, float lateral = 0f)
                {
                    var q = Quaternion.AngleAxis(angle, Vector3.right) * Quaternion.AngleAxis(lateral, Vector3.up);
                    float sign = sensors[sensor+3] > 0f ? -1f : 1f;
                    for (int j=0; j<4; ++j) sensors[sensor+j] = q[j] * sign;
                    var original = (Quaternion[])p.Clone();
                    ground.Apply(p, dt, null, sensors);
                    if (!original.SequenceEqual(p)) throw new Exception(id + " modified source");
                    ground.CopyDisplayPose(output);
                    for (int j = 1; j < 24; ++j)
                    {
                        if (!unmodified && (j == root || leg && j == 4 + side)) continue;
                        int k = 3 + j * 4;
                        var local = new Quaternion(output[k], output[k+1], output[k+2], output[k+3]);
                        if (!(Quaternion.Angle(local, p[j].normalized) < .12f))
                            throw new Exception($"{id} side={side} unexpected change at joint {j}");
                    }
                    return Reach(ground.LocalUp);
                }
                float top = leg ? 12f : 72f;
                ground.Apply(drift, .3f);
                float raw = Reach(ground.LocalUp);
                for (int i=0; i<=rate; ++i) Step(Sample(i*dt), top*i*dt, true);
                float best = Step(peak, top, true);
                if (!(best - raw > 12f)) throw new Exception(id + " insufficient test excursion");
                for (int i=0; i<rate; ++i) Step(peak, top);
                for (int i=1; i<=3*rate; ++i)
                {
                    var p = i < rate ? Sample(1f - (leg ? .65f : .4f)*i*dt) : drift;
                    float jitter = i == 2*rate ? 8f : .3f * Mathf.Sin(i);
                    if (!(Mathf.Abs(Step(p, top + jitter) - best) < 1f)) throw new Exception(id + " peak drift");
                }
                if (leg)
                {
                    // About 3 degrees of lateral drift with unchanged distance
                    // from rest. A genuine return in this direction must still release.
                    for (int i=1; i<=rate*3; ++i)
                    {
                        float turn = 14f * Mathf.Min(1f, i * dt);
                        if (Mathf.Abs(Step(drift, top, lateral: turn) - best) >= 1f)
                            throw new Exception("P03 released on lateral drift");
                    }
                    for (int i=1; i<=rate; ++i) Step(drift, top, lateral: 14f + 30f*i*dt);
                    if (Mathf.Abs(Reach(ground.LocalUp) - raw) >= .1f)
                        throw new Exception("P03 blocked off-axis return");
                    Step(rest, 0f, true);
                    for (int i=0; i<rate; ++i) Step(peak, top);
                    for (int i=0; i<rate; ++i) Step(drift, top - 1.3f);
                    if (Mathf.Abs(Reach(ground.LocalUp) - best) >= 1f)
                        throw new Exception("P03 released on small shin movement");
                }
                float previous = Reach(ground.LocalUp);
                for (int i=1; i<=rate; ++i)
                {
                    float current = Step(drift, top - 10f*i*dt);
                    if (!(Mathf.Abs(current - previous) < 190f*dt)) throw new Exception(id + " return jump");
                    previous = current;
                }
                if (!(Mathf.Abs(previous - raw) < .1f)) throw new Exception(id + " blocked slow return");
                Step(rest, 0f, true);
                for (int i=0; i<rate; ++i) Step(peak, top);
                Step(drift, top);
                ground.Apply(drift, .3f, null, sensors);
                Step(drift, 0f, true);
            }
        }
    }

    public static void RunSpecialists()
    {
        CheckSideDisplay();
        CheckDeadBugHold();
        CheckBirdDogReach();
        foreach (bool male in new[] { false, true })
        {
            CheckSingleLimbReach(true, male);
            CheckSingleLimbReach(false, male);
        }
        CheckBridgeHold();
        CheckSideFilter(true);
        CheckSideFilter(false);
        var poses = Frames("P07X1");
        var rest = ExpertGrounding.Reference(poses.Take(15), poses[15]);
        var rig = SmplVrmSkinTransfer.Create(Load("CatCamelPractice", false));
        CheckCatFilter(rest, poses, rig);
        var cat = new LyingCatRetarget(rest, rig);
        foreach (int direction in new[] { -1, 1 })
        {
            var sample = (Quaternion[])rest.Clone();
            sample[9] *= Quaternion.AngleAxis(direction * 10f, Vector3.right);
            var lumbar = cat.Retarget(sample, .3f)[3];
            float pitch = Mathf.DeltaAngle(0f, 2f * Mathf.Atan2(lumbar.x, lumbar.w) * Mathf.Rad2Deg);
            float expected = direction > 0 ? 15f + .84f * 7.8f * 2.45f : 15f - 1.03f * 34f * (float)Math.Tanh(7.8f / 9f);
            if (!(Mathf.Abs(pitch - expected) < .1f)) throw new Exception("Unexpected cat bend " + pitch);
        }
        // A tilted belt must never turn a weak arch into extension.
        var rounded = (Quaternion[])rest.Clone();
        rounded[9] *= Quaternion.AngleAxis(4f, Vector3.right);
        var conflict = new LyingCatRetarget(rest, rig, 0f).Retarget(rounded, .3f, 18f)[3];
        var baseline = cat.Retarget(rounded, .3f)[3];
        if (Quaternion.Angle(conflict, baseline) > .1f) throw new Exception("P07 inverted arch");
        rig.RestoreRoot();
        RunPreviews();
        Debug.Log("SPECIALIST_CHECKS_PASS");
    }

    // Measure rendered surfaces, since wrist/hip offsets differ between avatars.
    static float HandGap(SmplVrmSkinTransfer rig, string protocol)
    {
        var mesh = new Mesh();
        Vector3[] vertices;
        try { rig.Skin.BakeMesh(mesh, true); vertices = mesh.vertices; }
        finally { Obj.DestroyImmediate(mesh); }
        var weights = rig.Skin.sharedMesh.boneWeights;
        int free = protocol == "P18" ? 1 : 0;
        var hand = new List<Vector3>();
        var leg = new List<Vector3>();
        for (int i = 0; i < vertices.Length; ++i)
        {
            int joint = rig.SourceJoint(weights[i].boneIndex0);
            if (joint == 22+free) hand.Add(rig.MeshPointToSmpl(vertices[i]));
            else if (joint == 0 || joint == 1+free) leg.Add(rig.MeshPointToSmpl(vertices[i]));
        }
        float gap = float.PositiveInfinity;
        foreach (var a in hand)
            foreach (var b in leg) gap = Mathf.Min(gap, (a-b).sqrMagnitude);
        return Mathf.Sqrt(gap);
    }

    // Input pairs: 24 local xyzw rotations per frame, plus dt and five tracker
    // xyzw rotations. Exercise the same preview prefabs used by AppShell.
    public static void RunPreviews()
    {
        foreach (string protocol in "P12 P17 P18 P19 P20 P21 P22".Split(' '))
        foreach (bool male in new[]{false, true})
        foreach (int take in new[]{1, 2})
        {
            string clip = protocol + "X" + take;
            var poses = Frames(clip);
            using var input = new BinaryReader(File.OpenRead(Path.Combine(Input, clip + "imu.bin")));
            if (poses.Length < 16 || input.BaseStream.Length != 84L * poses.Length)
                throw new InvalidDataException(clip);
            var avatar = Load("AppShell", male);
            var rig = SmplVrmSkinTransfer.Create(avatar);
            var rest = ExpertGrounding.Reference(poses.Take(15), poses[15]);
            var reference = new float[20];
            input.ReadSingle();
            for (int j=0; j<20; j++) reference[j] = input.ReadSingle();
            input.BaseStream.Position = 0;
            using var g = new ExpertGrounding(avatar, rig, protocol, rest, null, reference);
            using var sampler = new CoachAvatarVisual.GroundSampler(rig.Skin);
            var copy = new Quaternion[24];
            var sensors = new float[20];
            var hip = avatar.GetBoneTransform(B.Hips);
            float span = Vector3.Distance(hip.position, avatar.GetBoneTransform(B.Head).position);
            var ankle = avatar.GetBoneTransform(protocol == "P21" ? B.RightFoot : B.LeftFoot);
            float low = float.PositiveInfinity, high = float.NegativeInfinity;
            void Check(Quaternion[] pose, float dt, float[] trackers)
            {
                Array.Copy(pose, copy, 24);
                g.Apply(pose, dt, null, trackers);
                float residual = sampler.Height(g.Origin, g.Up);
                if (!copy.SequenceEqual(pose) || !(Mathf.Abs(residual) < .001f * span))
                    throw new Exception("Invalid preview pose or ground contact " + clip);
            }
            Check(rest, .5f, null);
            Check(rest, 0f, sensors);
            var chest = avatar.GetBoneTransform(B.Chest);
            float chestStart = Vector3.Dot(chest.position - hip.position, g.Up) / span;
            float chestRise = 0f;
            int good = 0, frame = 0;
            var peakSensors = new float[20];
            foreach (var pose in poses)
            {
                float dt = input.ReadSingle();
                for (int j=0; j<20; j++) sensors[j] = input.ReadSingle();
                Check(pose, dt, sensors);
                float lift = Vector3.Dot(ankle.position - hip.position, g.Up) / span;
                low = Mathf.Min(low, lift);
                high = Mathf.Max(high, lift);
                if (protocol is "P20" or "P21")
                {
                    int side = protocol == "P20" ? 0 : 1;
                    var leg = rig.Joint(7) + rig.Joint(8) - rig.Joint(1) - rig.Joint(2);
                    var sideways = Vector3.Cross(leg, g.LocalUp).normalized;
                    var ankles = rig.Joint(8-side) - rig.Joint(7+side);
                    var toes = rig.Joint(11-side) - rig.Joint(10+side);
                    if (Vector3.Dot(ankles, g.LocalUp) > .06f &&
                        Mathf.Abs(Vector3.Dot(ankles, sideways)) < .025f &&
                        Mathf.Abs(Vector3.Dot(toes, sideways)) < .025f) good++;
                }
                if (frame++ % 15 == 0 && (protocol is "P18" or "P19"))
                {
                    float gap = HandGap(rig, protocol);
                    const float limit = .03f;
                    if (!(gap < limit)) throw new Exception($"Hand clearance {clip} {frame}: {gap}/{limit}");
                }
                if (protocol == "P12")
                {
                    // The shoulder, elbow and wrist must retain the predicted
                    // local rotations even while the spine is being assisted.
                    for (int i=0; i<2; ++i)
                    for (int j=16+i; j<=20+i; j+=2)
                    {
                        int parent = j < 18 ? j-3 : j-2;
                        var actual = Quaternion.Inverse(rig.Global(parent)) * rig.Global(j);
                        if (!(Quaternion.Angle(actual, pose[j].normalized) < .12f))
                            throw new Exception("P12 constrained arm joint " + j);
                    }
                }
                if (protocol is "P12" or "P22")
                {
                    float rise = Vector3.Dot(chest.position - hip.position, g.Up) / span - chestStart;
                    if (rise > chestRise) { chestRise = rise; Array.Copy(sensors, peakSensors, 20); }
                }
            }
            if ((protocol is "P20" or "P21") && good < .95f * poses.Length)
                throw new Exception($"Poor side alignment {clip}: {good}/{poses.Length}");
            if (protocol == "P12")
            {
                if (!(chestRise > .08f)) throw new Exception("P12 missing curl " + clip);
                // A small persistent prediction error with a tilted belt
                // should settle again after each full repetition.
                var drift = (Quaternion[])rest.Clone();
                var curl = (Quaternion[])rest.Clone();
                for (int j=3; j<=9; j+=3)
                {
                    drift[j] *= Quaternion.AngleAxis(1f, Vector3.right);
                    curl[j] *= Quaternion.AngleAxis(5f, Vector3.right);
                }
                foreach (int rate in new[]{15,30,60})
                {
                    for (int i=0; i<rate; ++i) Check(curl,1f/rate,peakSensors);
                    for (int i=0; i<rate; ++i) Check(drift,1f/rate,peakSensors);
                    float residual = Vector3.Dot(chest.position - hip.position, g.Up) / span - chestStart;
                    if (!(Mathf.Abs(residual) < .01f)) throw new Exception($"P12 return {clip} {residual}");
                }
            }
            if (protocol == "P22")
            {
                if (!(chestRise > .15f)) throw new Exception("Missing trunk rise " + clip);
                // Replay the moving wrists over a static torso. No false curl.
                Check(rest, .5f, peakSensors);
                if (Mathf.Abs(Vector3.Dot(chest.position - hip.position, g.Up) / span - chestStart) > .001f)
                    throw new Exception("Wrist-only curl " + clip);
            }
            if ((protocol is "P20" or "P21") && !(high-low > .10f))
                throw new Exception("Missing bilateral lift " + clip);
            rig.RestoreRoot();
        }
        Debug.Log("PREVIEW_GROUNDING_PASS");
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
