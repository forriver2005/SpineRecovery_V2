using UnityEngine;

internal sealed class P17DeadBugEasy : SupineRetarget
{
    protected override void Adjust(Quaternion[] pose, float dt, float[] trackers, float confidence)
    {
        if (Motion(trackers, 4, out _, out float waist))
        {
            // Marching changes the two hips independently. Quiet upper-body
            // sensors should not make the torso rock on each step.
            float stable = confidence * Mathf.InverseLerp(28f, 12f, waist);
            for (int j = 0; j <= 9; j += 3)
                pose[j] = Quaternion.Slerp(pose[j], rest[j], .80f * stable);
        }
        AnchorSupports(pose, trackers, confidence, handsDown: true, march: true);
    }
}
