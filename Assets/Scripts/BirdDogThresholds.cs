using System;
using UnityEngine;
using Bone = UnityEngine.HumanBodyBones;

// One A pose per participant/session. Only the immutable admin data is shared.
public sealed class BirdDogThresholds
{
    [Serializable] sealed class Document
    {
        public int schemaVersion, startFrame;
        public string actionClass, motionSha256;
        public Level[] levels;
    }
    [Serializable] sealed class Level
    {
        public string name;
        public Target[] targets, mirrorTargets;
    }
    [Serializable] sealed class Target
    {
        public string part;
        public Vector3 displacement;
    }

    static readonly string[] Parts = { "LeftHand", "RightHand", "LeftUpperLeg", "RightUpperLeg" };
    static Vector3[,] targets;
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

    static int Index(string key) => key switch
    {
        "简单" or "simple" => 0,
        "标准" or "中等" or "standard" => 1,
        "困难" or "hard" => 2,
        _ => -1
    };

    static Vector3[,] Load()
    {
        var asset = Resources.Load<TextAsset>("CoachMotions/BirdDogThresholds");
        var data = asset ? JsonUtility.FromJson<Document>(asset.text) : null;
        if (data == null || data.schemaVersion != 2 || data.actionClass != "abb" ||
            data.startFrame != 0 || data.levels?.Length != 3 ||
            data.motionSha256 != "4aa028f02255c93b15bcf76270e9e4dc23f8840003006d17dcf9c7d803181683")
            throw new InvalidOperationException("Invalid BirdDogThresholds resource");
        var result = new Vector3[3,4];
        foreach (var level in data.levels)
        {
            int row = Index(level.name);
            if (row < 0 || level.targets?.Length != 2 || level.mirrorTargets?.Length != 2)
                throw new InvalidOperationException("Incomplete bird dog level: " + level.name);
            foreach (var pair in new[] { level.targets, level.mirrorTargets })
            foreach (var target in pair)
            {
                int col = Array.IndexOf(Parts, target.part);
                float magnitude = target.displacement.sqrMagnitude;
                if (col < 0 || result[row,col] != Vector3.zero || !(magnitude > 0) || float.IsInfinity(magnitude))
                    throw new InvalidOperationException("Invalid bird dog target: " + target.part);
                result[row,col] = target.displacement;
            }
        }
        return result;
    }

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
        targets ??= Load();
        owner = user;
        return true;
    }

    public bool Measure(Animator user, RhythmBodyTarget limb, string difficulty, out float progress)
    {
        progress = 0;
        int col = (int)limb, row = Index(difficulty);
        if (!user || user != owner || row < 0 || col < 0 || col >= 4 ||
            !Feature(user, col, out var current)) return false;
        Vector3 d = targets[row,col];
        progress = Vector3.Dot(basis * (current - start[col]), d) / d.sqrMagnitude;
        return !float.IsNaN(progress) && !float.IsInfinity(progress);
    }

    public bool Hit(Animator user, RhythmBodyTarget limb, string difficulty, out float score)
    {
        bool valid = Measure(user, limb, difficulty, out float p);
        score = valid ? 100f * Mathf.Clamp01(p) : 0;
        if (!valid || p < 1f) return false;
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
