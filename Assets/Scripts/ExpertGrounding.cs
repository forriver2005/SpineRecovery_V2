using System;
using UnityEngine;
using B = UnityEngine.HumanBodyBones;

// P11 only. SolarXR's calibrated waist Y axis points along the trunk.
// Its elevation is independent of heading and of the quaternion sign.
internal sealed class BridgeWaistMotion
{
    readonly Quaternion[] result = new Quaternion[24];
    readonly Quaternion inverseTrunk;
    readonly float waistRest, hipRest;
    float filtered;
    // P11 can lose extension once the lifting phase leaves the model's 64-sample
    // window. Keep a short average of the actual supported pose, never a target height.
    readonly float[] holdPitch = new float[10]; // pelvis through upper spine, including both legs
    Vector3 leftGravity, rightGravity;
    float holdWaist, stableSeconds, holdWeight;
    internal float? Excursion { get; private set; }

    internal static float? Tilt(FiveImuVmcSession.Frame frame)
    {
        if ((frame.protocolId != "P11" && frame.protocolId != "P07") || frame.layout != "wrists_shanks_waist" ||
            frame.trackerRotations?.Length != 20) return null;
        var q = frame.trackerRotations;
        var waist = new Quaternion(q[16], q[17], q[18], q[19]);
        float norm = Quaternion.Dot(waist, waist);
        if (!(norm > .8f && norm < 1.2f)) return null;
        return -Mathf.Asin(Mathf.Clamp((waist.normalized * Vector3.up).y, -1f, 1f)) * Mathf.Rad2Deg;
    }

    internal static float? Reference(System.Collections.Generic.IEnumerable<float?> hold)
    {
        int count = 0;
        float min = 90f, max = -90f, sum = 0;
        foreach (var sample in hold)
        {
            if (!sample.HasValue) continue;
            min = Mathf.Min(min, sample.Value);
            max = Mathf.Max(max, sample.Value);
            sum += sample.Value;
            count++;
        }
        if (count < 6 || max - min > 6f || Mathf.Abs(sum / count) > 35f) return null;
        return sum / count;
    }

    internal BridgeWaistMotion(Quaternion[] neutral, float waist)
    {
        inverseTrunk = Quaternion.Inverse(neutral[0] * neutral[3]);
        hipRest = Hip(neutral);
        waistRest = waist;
    }

    static float Pitch(Quaternion q) => Mathf.DeltaAngle(0f, 2f * Mathf.Atan2(q.x, q.w) * Mathf.Rad2Deg);
    static float Hip(Quaternion[] q) => .5f * (Pitch(q[1]) + Pitch(q[2]));

    static bool TryGravity(float[] trackers, int offset, out Vector3 gravity)
    {
        gravity = default;
        if (trackers?.Length != 20) return false;
        var q = new Quaternion(trackers[offset], trackers[offset+1], trackers[offset+2], trackers[offset+3]);
        float norm = Quaternion.Dot(q, q);
        if (!(norm > .8f && norm < 1.2f)) return false;
        gravity = Quaternion.Inverse(q.normalized) * Vector3.up;
        return true;
    }

    void Stabilize(float dt, float waist, float trunk, float extension, float[] trackers)
    {
        const float settle = .28f, stillDegrees = 1.25f;
        if (!(dt > 0f && dt <= .2f) || waist < 10f || trunk < 4f || extension < 6f ||
            (stableSeconds < settle && (waist < 12f || trunk < 7f || extension < 10f)) ||
            !TryGravity(trackers, 8, out var left) || !TryGravity(trackers, 12, out var right))
        {
            stableSeconds = holdWeight = 0f;
            return;
        }

        // Compare with a fixed sensor reference, not the previous sample. Even
        // very slow lowering must eventually leave the noise band.
        float motion = Mathf.Max(Mathf.Abs(waist - holdWaist),
            Mathf.Max(Vector3.Angle(left, leftGravity), Vector3.Angle(right, rightGravity)));
        if (stableSeconds < settle)
        {
            if (motion > stillDegrees) stableSeconds = 0f;
            // The first quiet sample can be on the way up. Use the settled
            // sensor readings as the reference for releasing this hold.
            if (stableSeconds == 0f || stableSeconds + dt >= settle)
            {
                holdWaist = waist;
                leftGravity = left;
                rightGravity = right;
            }
            float alpha = 1f - Mathf.Exp(-dt / .075f);
            for (int i = 0; i < holdPitch.Length; i++)
            {
                float pitch = Pitch(result[i]);
                holdPitch[i] = stableSeconds == 0f ? pitch : Mathf.LerpAngle(holdPitch[i], pitch, alpha);
            }
            stableSeconds += dt;
            holdWeight = 1f;
            return;
        }

        // Release progressively on a real change in waist or either shin.
        // Keep yaw, lateral movement and upper-body articulation live.
        float weight = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(stillDegrees, 6f, motion));
        holdWeight = Mathf.MoveTowards(holdWeight, weight, dt / .21f);
        if (holdWeight <= 0f)
        {
            stableSeconds = 0f;
            return;
        }
        for (int i = 0; i < holdPitch.Length; i++)
        {
            float delta = Mathf.DeltaAngle(Pitch(result[i]), holdPitch[i]);
            result[i] *= Quaternion.AngleAxis(holdWeight * Mathf.Clamp(delta, -15f, 15f), Vector3.right);
        }
    }

    internal Quaternion[] Apply(Quaternion[] pose, float dt, float? tilt, float[] trackers)
    {
        Excursion = tilt - waistRest;
        float waist = Excursion ?? 0f;
        float trunk = -Pitch(inverseTrunk * (pose[0] * pose[3]));
        float hip = Hip(pose);
        float extension = hip - hipRest;
        float knee = .5f * (Pitch(pose[4]) + Pitch(pose[5]));
        // Require both the sensor and prediction to rise. Never carry a peak
        // through a return, missing sample, strap jump or straight-leg pose.
        if (waist <= 3f || waist > 55f || trunk <= 1f || extension <= 2f ||
            knee < 48f || knee > 135f || Mathf.Abs(Pitch(pose[1]) - Pitch(pose[2])) > 30f)
        {
            filtered = stableSeconds = holdWeight = 0f;
            return pose;
        }
        float gate = Mathf.InverseLerp(3f, 9f, waist) * Mathf.InverseLerp(1f, 5f, trunk);
        float deficit = Mathf.Max(0, waist - trunk - 1f);
        float target = gate * Mathf.Min(7f, Mathf.Min(.70f * deficit, .33f * (extension - 2f)));
        target = Mathf.Min(target, Mathf.Max(0f, 1f - hip));
        float alpha = dt > .2f ? 1f : 1f - Mathf.Exp(-Mathf.Max(0, dt) / .07f);
        filtered = Mathf.Min(target, Mathf.Lerp(filtered, target, alpha));
        Array.Copy(pose, result, result.Length);
        if (filtered > .001f) Amplify(pose);
        Stabilize(dt, waist, trunk, extension, trackers);
        return result;
    }

    void Amplify(Quaternion[] pose)
    {
        // Rotate the pelvis and thighs around the hip while preserving upper
        // chest and foot orientations. No translations or bone scaling.
        var pelvis = Quaternion.AngleAxis(-.55f * filtered, Vector3.right);
        var thigh = Quaternion.AngleAxis(filtered, Vector3.right);
        result[0] = pose[0] * pelvis;
        var spine = pose[3] * pose[6];
        result[9] = Quaternion.Inverse(pelvis * spine) * spine * pose[9];
        for (int i = 1; i <= 2; i++)
        {
            result[i] = thigh * pose[i];
            var shin = pose[i] * pose[i+3];
            result[i+6] = Quaternion.Inverse(pelvis * thigh * shin) * shin * pose[i+6];
        }
    }
}

// Calibrate the floor once, then ground the actual skin after FK.
internal sealed class ExpertGrounding : IDisposable
{
    private readonly SmplVrmSkinTransfer transfer;
    private readonly Transform display;
    private readonly AutoGroundRootFromAvatar floor;
    private readonly CoachAvatarVisual.GroundSampler sampler;
    private readonly Quaternion correction;
    private readonly SideBridgeRetarget sideBridge;
    private readonly BridgeWaistMotion bridge;
    internal HipThrustHoldGeometry.TargetPose BridgeRest { get; }
    internal float? WaistExcursion => bridge?.Excursion;
    internal int PoseFrame { get; private set; }
    internal float PoseSeconds { get; private set; }
    private readonly LyingCatRetarget lyingCat;
    private readonly Transform fixedHips;
    private readonly LyingCatContacts catContacts;
    // Keep the caller's raw rotations intact throughout avatar transfer.
    private readonly Quaternion[] groundedPose = new Quaternion[24];

    internal Vector3 Up => display != null ? display.up : Vector3.up;
    internal Vector3 Origin => display != null ? display.position :
        Vector3.up * (floor != null ? floor.FloorHeight : 0f);
    internal Quaternion Correction => correction;
    internal float LastShift { get; private set; }

    internal ExpertGrounding(Animator avatar, SmplVrmSkinTransfer target, string protocol, Quaternion[] neutral,
        float? waistRest = null)
    {
        transfer = target;
        display = avatar.GetComponentInParent<ViewFollowGroup>(true)?.transform;
        floor = avatar.GetComponentInParent<AutoGroundRootFromAvatar>(true);
        if (protocol == "P07")
        {
            fixedHips = avatar.GetBoneTransform(B.Hips);
            lyingCat = new LyingCatRetarget(neutral, transfer, waistRest);
        }
        transfer.Apply(lyingCat?.Retarget(neutral, 0f) ?? neutral, Vector3.zero, fixedHips);
        var skin = transfer.Skin;
        var basis = skin.transform.rotation;
        var normal = FitPlane(avatar, skin, protocol, Up);
        correction = Quaternion.Inverse(basis) * Quaternion.FromToRotation(normal, Up) * basis;
        sampler = new CoachAvatarVisual.GroundSampler(skin);
        if (lyingCat != null && lyingCat.ContactWeight > 0f)
        {
            Apply(neutral);
            catContacts = new LyingCatContacts(avatar, Up);
        }
        if (protocol == "P11")
        {
            // Use the accepted hold on this avatar, including the floor correction.
            // A scene transition may happen after the user has already started lifting.
            Apply(neutral);
            if (new HipThrustHoldGeometry().TryMeasurePose(avatar, out var rest) &&
                rest.hasBridgeLift && Mathf.Abs(rest.bodyFrontUp) >= .65f && rest.torsoVertical <= .55f)
                BridgeRest = rest;
            if (waistRest.HasValue) bridge = new BridgeWaistMotion(neutral, waistRest.Value);
        }
        // Only the two dynamic side bridge games use this smaller motion range.
        string scene = avatar.gameObject.scene.name;
        if ((protocol == "P08" && scene == CoachModeNavigation.SideBridgeGameScene) ||
            (protocol == "P09" && scene == CoachModeNavigation.SideBridgeRightGameScene))
            sideBridge = new SideBridgeRetarget(neutral, protocol == "P08");
    }

    internal void Apply(Quaternion[] pose, float seconds = 1f / 30f, float? waistTilt = null,
        float[] trackers = null)
    {
        if (sideBridge != null) pose = sideBridge.Retarget(pose, seconds);
        if (bridge != null) pose = bridge.Apply(pose, seconds, waistTilt, trackers);
        if (lyingCat != null) pose = lyingCat.Retarget(pose, seconds, waistTilt);
        PoseFrame++;
        PoseSeconds = seconds;
        Array.Copy(pose, groundedPose, groundedPose.Length);
        groundedPose[0] = correction * pose[0];
        catContacts?.Restore();
        transfer.Apply(groundedPose, Vector3.zero, fixedHips);
        Vector3 up = Up;
        catContacts?.Align(transfer, up, lyingCat.ContactWeight);
        float height = sampler.Height(Origin, up);
        if (float.IsInfinity(height) || float.IsNaN(height)) return;
        LastShift = -height;
        transfer.ShiftRoot(up * LastShift);
    }

    public void Dispose()
    {
        catContacts?.Restore();
        sampler.Dispose();
    }

    // Mean of the last half-second of accepted hold frames, with hemisphere
    // correction for equivalent q and -q. Reuse this pose after a scene change.
    internal static Quaternion[] Reference(System.Collections.Generic.IEnumerable<Quaternion[]> hold, Quaternion[] first)
    {
        var result = new Quaternion[first.Length];
        int count = 0;
        foreach (var pose in hold)
        {
            if (Quaternion.Angle(pose[0], first[0]) > 20f) continue;
            count++;
            for (int j=0; j<result.Length; j++)
            {
                var q = pose[j];
                float sign = Quaternion.Dot(q, first[j]) < 0f ? -1f : 1f;
                for (int k=0; k<4; k++) result[j][k] += sign * q[k];
            }
        }
        if (count == 0) return (Quaternion[])first.Clone();
        for (int j=0; j<result.Length; j++) result[j] = result[j].normalized;
        return result;
    }

    // The stable hold uses all prescribed supports. During motion hands, feet and
    // pelvis can lift freely. The plane normal is never fitted to a lifted limb.
    private static Vector3 FitPlane(Animator avatar, SkinnedMeshRenderer skin, string protocol, Vector3 up)
    {
        Vector3 Bone(B b) => avatar.GetBoneTransform(b).position;
        Vector3 hips = Bone(B.Hips), head = Bone(B.Head);
        Vector3 left = Bone(B.LeftUpperArm), right = Bone(B.RightUpperArm);
        Vector3 axis, across;
        Vector3 support = default, hipFromElbow = default;
        float bodySpan = 0f;
        string[][] patches;
        if (protocol is "P04" or "P05" or "P06" or "P07")
        {
            Vector3 lh = Bone(B.LeftHand), rh = Bone(B.RightHand);
            Vector3 lk = Bone(B.LeftLowerLeg), rk = Bone(B.RightLowerLeg);
            axis = lh + rh - lk - rk;
            across = (lh - rh).normalized + (lk - rk).normalized;
            patches = new[] { new[]{"hand_l"}, new[]{"hand_r"}, new[]{"tibia_l"}, new[]{"tibia_r"} };
        }
        else if (protocol is "P08" or "P09")
        {
            bool l = protocol == "P08";
            var elbow = Bone(l ? B.LeftLowerArm : B.RightLowerArm);
            axis = Bone(l ? B.LeftLowerLeg : B.RightLowerLeg) - elbow;
            across = Bone(l ? B.LeftFoot : B.RightFoot) - elbow;
            support = across;
            hipFromElbow = hips - elbow;
            bodySpan = .5f * (left + right - Bone(B.LeftFoot) - Bone(B.RightFoot)).magnitude;
            string s = l ? "_l" : "_r";
            patches = new[] { new[]{"ulna"+s,"radius"+s}, new[]{"hand"+s}, new[]{"tibia"+s},
                new[]{"talus"+s,"calcn"+s,"toes"+s}, new[]{"pelvis","femur"+s} };
        }
        else
        {
            bool tabletop = protocol is "P01" or "P03";
            axis = tabletop ? head - hips : left + right - Bone(B.LeftFoot) - Bone(B.RightFoot);
            across = (left-right).normalized + (Bone(B.LeftUpperLeg)-Bone(B.RightUpperLeg)).normalized;
            patches = tabletop
                ? new[] { new[]{"pelvis"}, new[]{"thorax"}, new[]{"head"} }
                : new[] { new[]{"pelvis"}, new[]{"thorax"}, new[]{"head"},
                    new[]{"talus_l","calcn_l","toes_l"}, new[]{"talus_r","calcn_r","toes_r"} };
        }
        var seed = Vector3.Cross(axis.normalized, across.normalized);
        if (seed.sqrMagnitude < .01f) return up;
        seed.Normalize();
        if (Vector3.Dot(seed, up) < 0) seed = -seed;
        // Reject implausible planes from a collapsed or non-resting calibration.
        if (Vector3.Dot(seed, up) < .5f) return up;
        var bones = skin.bones;
        var weights = skin.sharedMesh.boneWeights;
        var byBone = new int[bones.Length];
        for (int j = 0; j < bones.Length; j++)
            byBone[j] = Array.FindIndex(patches, set => Array.IndexOf(set, bones[j].name) >= 0);
        var mesh = new Mesh();
        Vector3[] vertices;
        try { skin.BakeMesh(mesh, true); vertices = mesh.vertices; }
        finally { if (Application.isPlaying) UnityEngine.Object.Destroy(mesh); else UnityEngine.Object.DestroyImmediate(mesh); }
        var group = new int[vertices.Length];
        var matrix = skin.transform.localToWorldMatrix;
        float span = Mathf.Max(.001f, Vector3.Distance(head, hips));
        for (int i = 0; i < vertices.Length; i++)
        {
            vertices[i] = (matrix.MultiplyPoint3x4(vertices[i]) - hips) / span;
            group[i] = byBone[weights[i].boneIndex0];
        }

        // Minimize squared support clearances above the tangent plane, normalized
        // by trunk length. A weak prior resolves ambiguous or narrow support planes.
        var gaps = new float[patches.Length];
        float Cost(Vector3 n)
        {
            if (Vector3.Dot(n, up) < .5f) return float.PositiveInfinity;
            for (int j=0; j<gaps.Length; j++) gaps[j] = float.PositiveInfinity;
            float min = float.PositiveInfinity;
            for (int i=0; i<vertices.Length; i++)
            {
                float y = Vector3.Dot(n, vertices[i]);
                if (y < min) min = y;
                int j = group[i];
                if (j >= 0 && y < gaps[j]) gaps[j] = y;
            }
            float sum = 0;
            foreach (float y in gaps) sum += (y - min) * (y - min);
            float loss = sum / gaps.Length + .015f * (n - seed).sqrMagnitude;
            // The side-rest support line alone can leave the floor ambiguous.
            if (bodySpan > .001f)
            {
                var line = Vector3.ProjectOnPlane(support, n);
                if (line.sqrMagnitude < .0001f) return float.PositiveInfinity;
                float t = Mathf.Clamp01(Vector3.Dot(hipFromElbow, line) / line.sqrMagnitude);
                float separation = Vector3.Dot(hipFromElbow - t * support, n) / bodySpan;
                // Both side-rest demonstrations put the pelvis approximately
                // one sixth of a shoulder-to-ankle span above the support line.
                float error = separation - 1f / 6f;
                loss += 8f * error * error;
            }
            return loss;
        }
        var best = seed;
        float cost = Cost(best);
        for (float degrees = 12f; degrees > .3f; degrees *= .5f)
        {
            var center = best;
            var tangent = Vector3.ProjectOnPlane(axis, center).normalized;
            for (int j=0; j<8; j++)
            {
                var offset = Quaternion.AngleAxis(45f*j, center) * tangent;
                var candidate = (center + Mathf.Tan(degrees * Mathf.Deg2Rad) * offset).normalized;
                float next = Cost(candidate);
                if (next < cost) { cost = next; best = candidate; }
            }
        }
        return best;
    }
}
