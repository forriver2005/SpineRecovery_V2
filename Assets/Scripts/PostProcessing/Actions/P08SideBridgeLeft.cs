using UnityEngine;

// The smaller motion range applies only to the dynamic game.
internal sealed class P08SideBridgeLeft : ActionPostProcessor
{
    internal SideBridgeRetarget Motion { get; }
    internal P08SideBridgeLeft(Animator avatar, Quaternion[] neutral)
    {
        if (avatar.gameObject.scene.name == CoachModeNavigation.SideBridgeGameScene)
            Motion = new SideBridgeRetarget(neutral, left: true);
    }

    internal override Quaternion[] LocalPose(Quaternion[] raw, float dt, float? waist, float[] sensors) =>
        Motion?.Retarget(raw, dt) ?? raw;
}
