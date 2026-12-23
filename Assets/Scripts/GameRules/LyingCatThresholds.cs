using UnityEngine;
using Bone = UnityEngine.HumanBodyBones;

// One participant's four-point starting pose. Both coach and games use the
// signed projection of the chest relative to the pelvis in this fixed frame.
public sealed class LyingCatThresholds
{
    public const float Target = ActionThresholds.Target;
    // The JSON only labels B. Crossing the midpoint back towards A arms
    // the next repetition, without imposing a second difficulty threshold.
    public const float Rest = .5f;
    public const string Resource = ActionThresholds.CatResource;

    // SMPL-X P07 v2, frame 128. Retarget the patient's initial body frame
    // to the baked skeleton before applying the exporter's lateral rotation.
    static readonly Vector3 SourceAxis = new Vector3(.66066237f,-.41021928f,-.62868543f);
    static readonly Vector3 SourceTrunk = new Vector3(.14948796f,.11723245f,.09386383f);
    static readonly Quaternion SourceBasis = Quaternion.Inverse(
        Quaternion.FromToRotation(Vector3.right,SourceAxis)) * Quaternion.LookRotation(SourceTrunk,SourceAxis);
    ActionThresholds.Profile targets;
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
        var neck = user.GetBoneTransform(Bone.Neck);
        var lk = user.GetBoneTransform(Bone.LeftLowerLeg);
        var rk = user.GetBoneTransform(Bone.RightLowerLeg);
        var lf = user.GetBoneTransform(Bone.LeftFoot);
        var rf = user.GetBoneTransform(Bone.RightFoot);
        if (!hips || !chest || !left || !right || !lk || !rk || !lf || !rf) return false;
        Vector3 Local(Transform t) => user.transform.InverseTransformPoint(t.position);
        var axis = Local(right) - Local(left);
        start = Local(chest) - Local(hips);
        // Imported rigs can have very small local units. Test collinearity
        // using directions so that avatar display scale does not reject A.
        axis = axis.normalized;
        if (!(Vector3.Cross(axis,start.normalized).sqrMagnitude > 1e-8f)) return false;
        basis = SourceBasis * Quaternion.Inverse(Quaternion.LookRotation(start,axis));
        float Length(Transform a,Transform b) => Vector3.Distance(Local(a),Local(b));
        // Neck is optional in Unity Humanoid. Estimate its base from the
        // shoulder line only on rigs without a mapped neck.
        var neckPoint = neck ? Local(neck) : .5f*(Local(user.GetBoneTransform(Bone.LeftUpperArm)) +
            Local(user.GetBoneTransform(Bone.RightUpperArm)));
        scale = Vector3.Distance(Local(hips),neckPoint) + .5f*(Length(left,lk)+Length(lk,lf)+Length(right,rk)+Length(rk,rf));
        if (!(scale > 0 && scale < float.PositiveInfinity)) return false;
        if (!(start.sqrMagnitude < float.PositiveInfinity)) return false;
        targets ??= ActionThresholds.Get(ActionThresholds.Cat);
        owner = user;
        return true;
    }

    public bool Measure(Animator user, string difficulty, out float progress)
    {
        progress = 0;
        if (!Ready || user != owner) return false;
        Vector3 current = user.transform.InverseTransformVector(chest.position - hips.position);
        return targets.Measure(difficulty, "Chest", basis * (current - start) / scale, out progress);
    }
}
