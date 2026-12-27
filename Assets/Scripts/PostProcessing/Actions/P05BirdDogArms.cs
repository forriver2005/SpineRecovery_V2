using UnityEngine;

internal sealed class P05BirdDogArms : SingleLimbReach
{
    internal P05BirdDogArms() : base(legs: false, release: 6f) { }

    protected override bool Extended(float reach, float bend, float tilt, float travel, float other) =>
        tilt > 35f && reach > 32f && other < -45f;

    protected override void Correct(Quaternion[] pose, int side, float deficit, float peakBend)
    {
        // Raise the live arm in its own plane. Elbow, forearm twist and
        // wrist motion remain independent of the elevation correction.
        var arm = rig.Joint(20 + side) - rig.Joint(16 + side);
        Rotate(pose, 16 + side, 13 + side, Quaternion.AngleAxis(deficit, Vector3.Cross(arm, up)), 1f);
    }
}
