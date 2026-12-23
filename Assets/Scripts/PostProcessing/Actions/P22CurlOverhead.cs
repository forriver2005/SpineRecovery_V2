using UnityEngine;

internal sealed class P22CurlOverhead : SupineRetarget
{
    float restChest;
    Vector3 Chest() => .5f * (rig.Joint(16) + rig.Joint(17)) - rig.Joint(3);

    protected override void CalibrateContacts(Contact[] lowest, Vector3[] points, BoneWeight[] weights)
        => restChest = Elevation(Chest());

    protected override void Adjust(Quaternion[] pose, float dt, float[] trackers, float confidence)
    {
        AnchorSupports(pose, trackers, confidence, handsDown: false);
        if (!Motion(trackers, 0, out float left, out _) || !Motion(trackers, 1, out float right, out _)) return;
        var chest = Chest();
        float rise = Elevation(chest) - restChest;
        float paired = Mathf.Min(left, right);
        // Require trunk flexion as well as both wrists moving together. A
        // pure arm raise must not generate a curl in a stationary trunk.
        // Use the weaker cue once. Multiplying two steep ramps exaggerates
        // small changes near the start and end of a repetition.
        float agreement = confidence * Mathf.InverseLerp(26f, 10f, Mathf.Abs(left-right));
        float weight = agreement * Mathf.Min(Mathf.InverseLerp(0f, 12f, paired),
            Mathf.InverseLerp(.5f, 4f, rise));
        var axis = Vector3.Cross(chest, up);
        if (weight <= 0f || axis.sqrMagnitude < .01f) return;
        // Distribute the measured waist rise at the pelvis instead of adding
        // it all to lumbar flexion. Counter-rotate both hips to keep feet planted.
        float extra = Mathf.Clamp(Mathf.Min(1.5f * rise, .40f * paired), 0f, 13f);
        float pelvic = Motion(trackers, 4, out float waist, out _)
            ? Mathf.Clamp(1.2f * waist, 0f, Mathf.Min(extra, 10f)) : 0f;
        var delta = Quaternion.AngleAxis(weight * pelvic, axis);
        var inverse = Quaternion.Inverse(pose[0]) * Quaternion.Inverse(delta) * pose[0];
        pose[0] = delta * pose[0];
        pose[1] = inverse * pose[1];
        pose[2] = inverse * pose[2];
        float flexion = Mathf.Min(extra - pelvic, 3f);
        Rotate(pose, 3, 0, Quaternion.AngleAxis(.65f * flexion, axis), weight);
        Rotate(pose, 6, 3, Quaternion.AngleAxis(.35f * flexion, axis), weight);
        // Keep the upper arms with the rising chest instead of independently
        // sweeping them forward. Leave local wrist rotations unchanged.
        for (int i = 0; i < 2; i++)
        {
            pose[13+i] = Quaternion.Slerp(pose[13+i], rest[13+i], .7f * weight);
            pose[16+i] = Quaternion.Slerp(pose[16+i], rest[16+i], .92f * weight);
            pose[18+i] = Quaternion.Slerp(pose[18+i], rest[18+i], .7f * weight);
        }
    }
}
