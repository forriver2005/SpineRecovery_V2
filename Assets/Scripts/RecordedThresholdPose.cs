using SpineRecovery.Thresholds;
using UnityEngine;

// Maps the existing rhythm target enum and score convention to anatomical parts.
// All calibration, measurement and projection are shared with non-game callers.
public sealed class RecordedThresholdPose
{
    readonly string key;
    readonly bool reflect;
    readonly PoseSnapshot pose = new();
    ThresholdProfile profile;
    IThresholdSession session;
    Animator owner;
    public bool Ready => owner != null && session.IsReady;

    public RecordedThresholdPose(string key, bool rightSupport = false)
    {
        this.key = key;
        reflect = rightSupport;
    }

    public void Reset()
    {
        owner = null;
        session?.Reset();
    }

    public bool Capture(Animator a)
    {
        Reset();
        var current = ActionThresholds.Get(key);
        if (profile != current)
        {
            profile = current;
            session = profile.CreateSession(reflect);
        }
        if (!HumanoidPoseReader.Fill(a,profile,pose) || !session.CaptureReference(pose)) return false;
        owner = a;
        return true;
    }

    string Part(RhythmBodyTarget limb)
    {
        if (profile.Parts.Count == 1) return profile.Parts[0];
        switch (limb)
        {
            case RhythmBodyTarget.LeftHand: return "LeftHand";
            case RhythmBodyTarget.RightHand: return "RightHand";
            case RhythmBodyTarget.LeftFoot: return Has("LeftLowerLeg") ? "LeftLowerLeg" : "LeftUpperLeg";
            case RhythmBodyTarget.RightFoot: return Has("RightLowerLeg") ? "RightLowerLeg" : "RightUpperLeg";
            default: return null;
        }
    }

    bool Has(string name)
    {
        for (int i=0; i<profile.Parts.Count; i++) if (profile.Parts[i] == name) return true;
        return false;
    }

    public bool Measure(Animator a, string level, out float progress, RhythmBodyTarget limb = RhythmBodyTarget.Waist)
    {
        progress = 0;
        if (!a || a != owner) return false;
        string part = Part(limb);
        if (part == null || !HumanoidPoseReader.Fill(a,profile,pose,part)) return false;
        var result = session.Evaluate(pose,level,part);
        progress = result.Progress;
        return result.IsValid;
    }

    public bool Sample(Animator a, string level, out float progress)
    {
        progress = 0;
        return ((a && owner == a) || Capture(a)) && Measure(a,level,out progress);
    }

    public bool Hit(Animator a, string level, RhythmBodyTarget limb, out float score)
    {
        score = 0;
        if (!Measure(a,level,out float p,limb)) return false;
        score = 100f*Mathf.Clamp01(p);
        return p >= ActionThresholds.Target;
    }
}
