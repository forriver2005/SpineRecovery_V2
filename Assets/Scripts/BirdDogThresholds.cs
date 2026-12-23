using UnityEngine;
using Bone = UnityEngine.HumanBodyBones;

// One A pose per participant/session. Only the immutable admin data is shared.
public sealed class BirdDogThresholds
{
    static readonly string[] Parts = { "LeftHand", "RightHand", "LeftUpperLeg", "RightUpperLeg" };
    ActionThresholds.Profile targets;
    // Calibration of the source rig for the SHA above. Replaying the three source
    // frames gives legLength * |JSON hand delta| / |rig hand delta| = 0.67165.
    // Scene rigs have different display scales and even negative humanScale.
    const float SourceLegLength = .67165f;
    static readonly Vector3 SourceAxis = new Vector3(-.07244383f,-.01908487f,.99718990f);
    static readonly Quaternion SourceBasis = Quaternion.Inverse(
        Quaternion.FromToRotation(Vector3.right, SourceAxis)) * Heading(SourceAxis);
    static Quaternion Heading(Vector3 lateral) =>
        Quaternion.LookRotation(Vector3.Cross(lateral,Vector3.up),Vector3.up);

    readonly Vector3[] start = new Vector3[4];
    Quaternion basis;
    float scale;
    Animator owner;
    public bool Ready => owner != null;

    public void Reset() => owner = null;

    // Match ReferenceCoachPreview.Extract. The upper leg key measures a point
    // 70% along the shin, never the upper leg transform at the hip.
    bool Feature(Animator user, int index, out Vector3 value)
    {
        value = default;
        var hips = user.GetBoneTransform(Bone.Hips);
        bool left = index == 0 || index == 2;
        var tip = user.GetBoneTransform(index < 2
            ? (left ? Bone.LeftHand : Bone.RightHand)
            : (left ? Bone.LeftFoot : Bone.RightFoot));
        if (!hips || !tip) return false;
        Vector3 point = tip.position;
        if (index >= 2)
        {
            var knee = user.GetBoneTransform(left ? Bone.LeftLowerLeg : Bone.RightLowerLeg);
            if (!knee) return false;
            point = Vector3.Lerp(knee.position, point, .7f);
        }
        // Admin preview sets the animator root rotation to identity.
        value = user.transform.InverseTransformDirection(point - hips.position) / scale;
        return value.sqrMagnitude < float.PositiveInfinity;
    }

    public bool Capture(Animator user)
    {
        Reset();
        if (!user || !user.isHuman || !PoseScorer.TryCapturePreparationPose(user, user.transform.up, out var pose) ||
            !PoseScorer.MeetsRelaxedBirdDogPreparationPose(pose, 45f, .15f)) return false;
        var lateral = user.transform.InverseTransformDirection(pose.rightUpperLeg - pose.leftUpperLeg);
        if (Vector3.Cross(lateral, Vector3.up).sqrMagnitude < 1e-8f) return false;
        // Match the recording's heading first. Direct FromToRotation on an
        // almost reversed hip axis can otherwise turn extension into flexion.
        basis = SourceBasis * Quaternion.Inverse(Heading(lateral));
        scale = (Vector3.Distance(pose.leftUpperLeg,pose.leftKnee) +
                 Vector3.Distance(pose.leftKnee,pose.leftFoot)) / SourceLegLength;
        if (!(scale > 1e-6f) || float.IsInfinity(scale)) return false;
        for (int i = 0; i < 4; i++)
            if (!Feature(user, i, out start[i])) return false;
        targets ??= ActionThresholds.Get(ActionThresholds.Bird);
        owner = user;
        return true;
    }

    public bool Measure(Animator user, RhythmBodyTarget limb, string difficulty, out float progress)
    {
        progress = 0;
        int col = (int)limb;
        if (!user || user != owner || col < 0 || col >= Parts.Length ||
            !Feature(user, col, out var current)) return false;
        return targets.Measure(difficulty, Parts[col], basis * (current - start[col]), out progress);
    }

    public bool Hit(Animator user, RhythmBodyTarget limb, string difficulty, out float score)
    {
        bool valid = Measure(user, limb, difficulty, out float p);
        score = valid ? 100f * Mathf.Clamp01(p) : 0;
        if (!valid || p < ActionThresholds.Target) return false;
        // A weight shift can also move the supporting limb past a short
        // target. Attribute the extension to the more advanced side.
        var opposite = limb switch
        {
            RhythmBodyTarget.LeftHand => RhythmBodyTarget.RightHand,
            RhythmBodyTarget.RightHand => RhythmBodyTarget.LeftHand,
            RhythmBodyTarget.LeftFoot => RhythmBodyTarget.RightFoot,
            _ => RhythmBodyTarget.LeftFoot
        };
        if (Measure(user, opposite, difficulty, out float other) && other > p)
        {
            score = 0;
            return false;
        }
        return true;
    }
}
