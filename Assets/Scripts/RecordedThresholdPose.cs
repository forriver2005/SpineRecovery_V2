using UnityEngine;
using Bone = UnityEngine.HumanBodyBones;

// Each participant owns an A pose. Only the validated displacement table is shared.
public sealed class RecordedThresholdPose
{
    readonly string action;
    readonly bool right;
    readonly Vector3[] start = new Vector3[4];
    static readonly string[] Limbs = { "LeftHand", "RightHand", "LeftUpperLeg", "RightUpperLeg" };
    Animator owner;
    Quaternion toBody, toRecording;
    float scale;
    ActionThresholds.Profile profile;
    public bool Ready => owner != null;
    public void Reset() => owner = null;

    public RecordedThresholdPose(string key, bool rightSupport = false)
    {
        action = ActionThresholds.BaseKey(key) ?? key;
        right = rightSupport;
    }

    bool KneeAction => action == ActionThresholds.DeadLegs || action == ActionThresholds.BirdLegs ||
        action == ActionThresholds.Relax;
    bool LimbAction => KneeAction || action == ActionThresholds.BirdArms ||
        action == ActionThresholds.Dead || action == ActionThresholds.Bird;
    bool ChestAction => action == ActionThresholds.Crunch || action == ActionThresholds.Cat;

    static Vector3 Local(Animator a, Bone b)
    {
        var t = a.GetBoneTransform(b);
        // Work relative to the pelvis in avatar axes. Adding a large root or
        // pelvis translation before subtracting it can mask millimetre targets.
        var origin = a.GetBoneTransform(Bone.Hips);
        var point = Vector3.zero;
        bool relative = false;
        while (t && t != a.transform)
        {
            if (t == origin) relative = true;
            point = t.localRotation * Vector3.Scale(t.localScale,point);
            if (!relative) point += t.localPosition;
            t = t.parent;
        }
        return t && relative ? point : new Vector3(float.NaN,0,0);
    }
    static Vector3 Chest(Animator a) => Local(a, a.GetBoneTransform(Bone.Chest) ? Bone.Chest : Bone.Spine);
    Vector3 Feature(Animator a, int i)
    {
        if (!LimbAction) return ChestAction ? Chest(a) : -Chest(a);
        if (i < 2) return Local(a,i == 0 ? Bone.LeftHand : Bone.RightHand);
        var knee = Local(a,i == 2 ? Bone.LeftLowerLeg : Bone.RightLowerLeg);
        return KneeAction ? knee : Vector3.Lerp(knee,
            Local(a,i == 2 ? Bone.LeftFoot : Bone.RightFoot),.7f);
    }

    public bool Capture(Animator a)
    {
        Reset();
        if (!a || !a.isHuman) return false;
        if (!a.GetBoneTransform(Bone.Hips)) return false;
        var left=Local(a,Bone.LeftUpperLeg);
        var rightHip=Local(a,Bone.RightUpperLeg);
        var lk=Local(a,Bone.LeftLowerLeg);
        var rk=Local(a,Bone.RightLowerLeg);
        // Neck is optional on Humanoid rigs. Approximate its base using the shoulder line.
        var neck=a.GetBoneTransform(Bone.Neck) ? Local(a,Bone.Neck) :
            .5f*(Local(a,Bone.LeftUpperArm)+Local(a,Bone.RightUpperArm));
        scale=neck.magnitude+.5f*(Vector3.Distance(left,lk)+Vector3.Distance(lk,Local(a,Bone.LeftFoot))+
            Vector3.Distance(rightHip,rk)+Vector3.Distance(rk,Local(a,Bone.RightFoot)));
        var trunk=Chest(a).normalized;
        var lateral=(rightHip-left).normalized;
        if (!(scale > 1e-6f && scale < float.PositiveInfinity &&
              Vector3.Cross(trunk,lateral).sqrMagnitude > 1e-8f)) return false;
        toBody=Quaternion.Inverse(Quaternion.LookRotation(trunk,lateral));
        toRecording=ActionThresholds.SourceBasis(action);
        for (int i=0; i<(LimbAction ? 4 : 1); i++)
        {
            start[i] = Feature(a,i);
            if (!(start[i].sqrMagnitude < float.PositiveInfinity)) return false;
        }
        profile = ActionThresholds.Get(action);
        owner = a;
        return true;
    }

    public bool Measure(Animator a, string level, out float progress, RhythmBodyTarget limb = RhythmBodyTarget.Waist)
    {
        progress = 0;
        int i = LimbAction ? (int)limb : 0;
        if (!a || a != owner || i < 0 || i >= 4) return false;
        var delta = toBody * ((Feature(a,i)-start[i])/scale);
        if (right) delta.y = -delta.y; // LookRotation uses the lateral direction as local up.
        string part = KneeAction && i >= 2 ? (i == 2 ? "LeftLowerLeg" : "RightLowerLeg") :
            LimbAction ? Limbs[i] : ChestAction ? "Chest" : "Hips";
        return profile.Measure(level,part,toRecording*delta,out progress);
    }

    public bool Sample(Animator a, string level, out float progress)
    {
        progress = 0;
        return ((a && owner == a) || Capture(a)) && Measure(a,level,out progress);
    }

    public bool Hit(Animator a, string level, RhythmBodyTarget limb, out float score)
    {
        score = 0;
        if (!Measure(a, level, out float p, limb)) return false;
        score = 100f*Mathf.Clamp01(p);
        return p >= ActionThresholds.Target;
    }
}
