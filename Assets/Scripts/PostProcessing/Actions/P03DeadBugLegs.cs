using UnityEngine;

internal sealed class P03DeadBugLegs : SingleLimbReach
{
    internal P03DeadBugLegs() : base(legs: true, release: 2.4f) { }

    // The shin can be horizontal at both ends. Require actual shin travel
    // and a lowered, opening leg, with the other leg still up.
    protected override bool Extended(float reach, float bend, float tilt, float travel, float other) =>
        travel >= 5f && reach > 20f && bend < 55f && other > 28f;

    protected override void Correct(Quaternion[] pose, int side, float deficit, float peakBend)
    {
        int hip = 1 + side, knee = 4 + side;
        var thigh = rig.Joint(knee) - rig.Joint(hip);
        var shin = rig.Joint(7 + side) - rig.Joint(knee);
        // Undo only the extra flexion accompanying the rebound. Recompute
        // the hip swing with the new shin so we don't count the change twice.
        float open = Mathf.Clamp(Vector3.Angle(thigh, shin) - peakBend, 0f, 2f * deficit);
        var straighten = Quaternion.RotateTowards(Quaternion.identity, Quaternion.FromToRotation(shin, thigh), open);
        Rotate(pose, knee, hip, straighten, 1f);
        var leg = thigh + straighten * shin;
        float target = Elevation(thigh + shin) - deficit;
        Rotate(pose, hip, 0, Quaternion.AngleAxis(target - Elevation(leg), Vector3.Cross(leg, up)), 1f);
    }
}
