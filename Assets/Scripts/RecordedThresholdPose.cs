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
        action = key;
        right = rightSupport;
    }

    // Unit vectors at the registered source frame. The chest heading remains
    // well-conditioned even when the two hips are vertically stacked.
    static (Vector3 lateral, Vector3 trunk) Axes(string key) => key switch
    {
        ActionThresholds.Side => (new Vector3(.426401f,.8857998f,-.1831415f),new Vector3(-.8656377f,.4288221f,-.258424f)),
        ActionThresholds.Hip => (new Vector3(.0232252f,.0479186f,-.9985812f),new Vector3(-.9791051f,-.1565035f,.1298458f)),
        ActionThresholds.Crunch => (new Vector3(.8307421f,.235066f,-.5045906f),new Vector3(-.0577155f,-.3537171f,-.9335701f)),
        ActionThresholds.Dead => (new Vector3(.9680548f,.144969f,-.2045826f),new Vector3(-.0707367f,-.3927853f,-.9169058f)),
        _ => throw new System.ArgumentException(key)
    };

    static Quaternion Heading(Vector3 trunk) => Quaternion.LookRotation(Vector3.ProjectOnPlane(trunk,Vector3.up),Vector3.up);
    static Vector3 Local(Animator a, Bone b)
    {
        var t = a.GetBoneTransform(b);
        return t ? a.transform.InverseTransformPoint(t.position) : new Vector3(float.NaN,0,0);
    }
    static Vector3 Chest(Animator a) => Local(a, a.GetBoneTransform(Bone.Chest) ? Bone.Chest : Bone.Spine);
    Vector3 Feature(Animator a, int i)
    {
        var hips = Local(a,Bone.Hips);
        if (action != ActionThresholds.Dead)
            return action == ActionThresholds.Crunch ? Chest(a)-hips : hips-Chest(a);
        if (i < 2) return Local(a,i == 0 ? Bone.LeftHand : Bone.RightHand)-hips;
        return Vector3.Lerp(Local(a,i == 2 ? Bone.LeftLowerLeg : Bone.RightLowerLeg),
            Local(a,i == 2 ? Bone.LeftFoot : Bone.RightFoot),.7f)-hips;
    }

    public bool Capture(Animator a)
    {
        Reset();
        if (!a || !a.isHuman) return false;
        var knee = Local(a,Bone.LeftLowerLeg);
        scale = (Vector3.Distance(Local(a,Bone.LeftUpperLeg),knee)+Vector3.Distance(knee,Local(a,Bone.LeftFoot)))/.67165f;
        var trunk = Chest(a)-Local(a,Bone.Hips);
        if (!(scale > 1e-6f && scale < float.PositiveInfinity &&
              Vector3.ProjectOnPlane(trunk,Vector3.up).sqrMagnitude > 1e-10f)) return false;
        var source = Axes(action);
        toBody = Quaternion.Inverse(Heading(trunk));
        toRecording = Quaternion.Inverse(Quaternion.FromToRotation(Vector3.right,source.lateral))*Heading(source.trunk);
        for (int i=0; i<(action == ActionThresholds.Dead ? 4 : 1); i++)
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
        int i = action == ActionThresholds.Dead ? (int)limb : 0;
        if (!a || a != owner || i < 0 || i >= 4) return false;
        var delta = toBody * ((Feature(a,i)-start[i])/scale);
        if (right) delta.x = -delta.x;
        string part = action == ActionThresholds.Dead ? Limbs[i] : action == ActionThresholds.Crunch ? "Chest" : "Hips";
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
