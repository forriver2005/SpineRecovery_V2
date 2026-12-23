using UnityEngine;

// The smaller motion range applies only to the dynamic game.
internal sealed class P09SideBridgeRight : ActionPostProcessor
{
    internal SideBridgeRetarget Motion { get; }
    internal P09SideBridgeRight(Animator avatar, Quaternion[] neutral)
    {
        if (avatar.gameObject.scene.name == CoachModeNavigation.SideBridgeRightGameScene)
            Motion = new SideBridgeRetarget(neutral, left: false);
    }

    internal override Quaternion[] LocalPose(Quaternion[] raw, float dt, float? waist, float[] sensors) =>
        Motion?.Retarget(raw, dt) ?? raw;
}
