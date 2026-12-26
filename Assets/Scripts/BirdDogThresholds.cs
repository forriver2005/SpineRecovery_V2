using UnityEngine;

// One A pose per participant/session. Only the immutable admin data is shared.
public sealed class BirdDogThresholds
{
    readonly RecordedThresholdPose pose;
    public BirdDogThresholds(string key = ActionThresholds.Bird) => pose = new RecordedThresholdPose(key);
    public bool Ready => pose.Ready;
    public void Reset() => pose.Reset();

    public bool Capture(Animator user)
    {
        Reset();
        return user && user.isHuman && PoseScorer.TryCapturePreparationPose(user,user.transform.up,out var rest)
            && PoseScorer.MeetsRelaxedBirdDogPreparationPose(rest,45f,.15f) && pose.Capture(user);
    }

    public bool Measure(Animator user, RhythmBodyTarget limb, string difficulty, out float progress)
        => pose.Measure(user,difficulty,out progress,limb);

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
