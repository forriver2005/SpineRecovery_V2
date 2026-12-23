using UnityEngine;

// One participant's four-point starting pose. Both coach and games use the
// signed projection of the chest relative to the pelvis in this fixed frame.
public sealed class LyingCatThresholds
{
    public const float Target = ActionThresholds.Target;
    // The JSON only labels B. Crossing the midpoint back towards A arms
    // the next repetition, without imposing a second difficulty threshold.
    public const float Rest = .5f;
    public const string Resource = ActionThresholds.CatResource;

    readonly RecordedThresholdPose pose = new RecordedThresholdPose(ActionThresholds.Cat);
    public bool Ready => pose.Ready;
    public void Reset() => pose.Reset();
    public bool Capture(Animator user) => pose.Capture(user);
    public bool Measure(Animator user, string difficulty, out float progress)
        => pose.Measure(user,difficulty,out progress);
}
