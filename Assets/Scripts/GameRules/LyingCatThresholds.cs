using System;
using UnityEngine;
using Bone = UnityEngine.HumanBodyBones;

// One participant's four-point starting pose. Both coach and games use the
// signed projection of the pelvis relative to the chest in this fixed frame.
public sealed class LyingCatThresholds
{
    public const float Target = 1f;
    // The JSON only labels B. Crossing the midpoint back towards A arms
    // the next repetition, without imposing a second difficulty threshold.
    public const float Rest = .5f;
    public const string Resource = "CoachMotions/LyingCatThresholds";

    [Serializable] class Document
    {
        public int schemaVersion, startFrame;
        public string motionSha256, actionClass;
        public Level[] levels;
    }
    [Serializable] class Level { public string name; public Part[] targets; }
    [Serializable] class Part { public string part; public Vector3 displacement; }

    static int Index(string name) => name switch
    {
        "简单" or "simple" => 0,
        "标准" or "中等" or "standard" => 1,
        "困难" or "hard" => 2,
        _ => -1
    };

    static Vector3[] Load()
    {
        var asset = Resources.Load<TextAsset>(Resource);
        var data = asset ? JsonUtility.FromJson<Document>(asset.text) : null;
        if (data == null || data.schemaVersion != 2 || data.actionClass != "ab" ||
            data.levels?.Length != 3 || data.startFrame != 259 ||
            data.motionSha256 != "3aaf855da406fa27063639db9a980cfbce0217bafa11e777d44f4e231d07f6ee")
            throw new InvalidOperationException("Missing or incompatible lying cat thresholds");
        var result = new Vector3[3];
        foreach (var level in data.levels)
        {
            int i = Index(level?.name);
            if (i < 0 || result[i].sqrMagnitude > 0 || level.targets?.Length != 1 ||
                level.targets[0]?.part != "Hips")
                throw new InvalidOperationException("Invalid lying cat level or body part");
            result[i] = level.targets[0].displacement;
            float norm = result[i].sqrMagnitude;
            if (!(norm > 0 && norm < float.PositiveInfinity))
                throw new InvalidOperationException("Invalid lying cat displacement");
        }
        return result;
    }

    // The same admin avatar as BirdDogThresholds. Its normalized thigh +
    // shin length is 0.67165. Unity humanScale on the scene rigs can be
    // negative and varies independently of the display hierarchy scale.
    const float SourceLegLength = .67165f;
    static readonly Vector3 SourceAxis = new Vector3(-.00998991f,.02607801f,.99960990f); // frame 259
    static readonly Quaternion SourceBasis = Quaternion.Inverse(
        Quaternion.FromToRotation(Vector3.right, SourceAxis)) * Heading(SourceAxis);
    static Quaternion Heading(Vector3 axis) =>
        Quaternion.LookRotation(Vector3.Cross(axis, Vector3.up), Vector3.up);
    static Vector3[] targets;
    Animator owner;
    Transform hips, chest;
    Vector3 start;
    Quaternion basis;
    float scale;
    public bool Ready => owner && hips && chest;
    public void Reset() => owner = null;

    public bool Capture(Animator user)
    {
        Reset();
        if (!user || !user.isHuman) return false;
        hips = user.GetBoneTransform(Bone.Hips);
        chest = user.GetBoneTransform(Bone.Chest) ?? user.GetBoneTransform(Bone.Spine);
        var left = user.GetBoneTransform(Bone.LeftUpperLeg);
        var right = user.GetBoneTransform(Bone.RightUpperLeg);
        var knee = user.GetBoneTransform(Bone.LeftLowerLeg);
        var foot = user.GetBoneTransform(Bone.LeftFoot);
        if (!hips || !chest || !left || !right || !knee || !foot) return false;
        Vector3 Local(Transform t) => user.transform.InverseTransformPoint(t.position);
        var axis = Local(right) - Local(left);
        if (Vector3.Cross(axis, Vector3.up).sqrMagnitude < 1e-8f) return false;
        basis = SourceBasis * Quaternion.Inverse(Heading(axis));
        scale = (Vector3.Distance(Local(left),Local(knee)) +
                 Vector3.Distance(Local(knee),Local(foot))) / SourceLegLength;
        if (!(scale > 0 && scale < float.PositiveInfinity)) return false;
        start = user.transform.InverseTransformVector(hips.position - chest.position);
        if (!(start.sqrMagnitude < float.PositiveInfinity)) return false;
        targets ??= Load();
        owner = user;
        return true;
    }

    public bool Measure(Animator user, string difficulty, out float progress)
    {
        progress = 0;
        int i = Index(difficulty);
        if (!Ready || user != owner || i < 0) return false;
        Vector3 current = user.transform.InverseTransformVector(hips.position - chest.position);
        Vector3 d = targets[i];
        progress = Vector3.Dot(basis * (current - start) / scale, d) / d.sqrMagnitude;
        if (float.IsNaN(progress) || float.IsInfinity(progress)) return false;
        // Float round-off in the retargeted source keyframes is below 0.02%.
        if (Mathf.Abs(progress - Target) < .0002f) progress = Target;
        return true;
    }
}
