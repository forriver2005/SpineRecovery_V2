using UnityEngine;

// One instance per calibrated session. No registered rule means base grounding only.
internal abstract class ActionPostProcessor
{
    internal static ActionPostProcessor Create(string id, Animator avatar, SmplVrmSkinTransfer rig,
        Quaternion[] neutral, float? waist) => id switch
    {
        "P01" => new P01DeadBug(),
        "P03" => new LeftReachHold(leg: true),
        "P04" => new P04BirdDog(),
        "P05" => new LeftReachHold(leg: false),
        "P07" => new P07LyingCat(avatar, rig, neutral, waist),
        "P08" => new P08SideBridgeLeft(avatar, neutral),
        "P09" => new P09SideBridgeRight(avatar, neutral),
        "P11" => new P11HipThrust(avatar, neutral, waist),
        "P12" => new P12CurlFlat(),
        "P17" => new P17DeadBugEasy(),
        "P18" => new P18StraightBridgeLeft(),
        "P19" => new P19StraightBridgeRight(),
        "P20" => new P20SideLiftLeft(),
        "P21" => new P21SideLiftRight(),
        "P22" => new P22CurlOverhead(),
        _ => null
    };

    // The neutral pose and incoming rotations are read-only. Local-axis rules
    // return their own buffer, ground-space rules edit the pipeline copy.
    internal virtual Transform FixedHips => null;
    internal virtual Quaternion[] CalibrationPose(Quaternion[] neutral) => neutral;
    internal virtual void Calibrate(ExpertGrounding ground, Quaternion[] aligned, float[] sensors) { }
    internal virtual Quaternion[] LocalPose(Quaternion[] raw, float dt, float? waist, float[] sensors) => raw;
    internal virtual void GroundedPose(Quaternion[] pose, float dt, float[] sensors) { }
    internal virtual void Restore() { }
    internal virtual void AfterTransfer(SmplVrmSkinTransfer rig, Vector3 up) { }
}
