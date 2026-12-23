using UnityEngine;

// P04 only. Assist the left reach and right leg when the other wrist is planted.
internal sealed class P04BirdDog : PreviewRetarget
{
    float armLift, thighLift, kneeExtension;

    protected override void LostSupport() => armLift = thighLift = kneeExtension = 0f;

    protected override void Adjust(Quaternion[] pose, float dt, float[] trackers, float confidence)
    {
        if (!(dt > 0f && dt < .2f) || !Motion(trackers, 0, out float reach, out _) ||
            !Motion(trackers, 1, out _, out float support) ||
            !Motion(trackers, 3, out _, out float shin) || support >= 25f || reach <= 5f)
        {
            LostSupport();
            return;
        }

        rig.CalculatePose(pose);
        var forward = Vector3.ProjectOnPlane(rig.Joint(9) - rig.Joint(0), up).normalized;
        if (forward.sqrMagnitude < .5f) { LostSupport(); return; }
        var arm = rig.Joint(20) - rig.Joint(16);
        var thigh = rig.Joint(5) - rig.Joint(2);
        var calf = rig.Joint(8) - rig.Joint(5);
        float bend = Vector3.Angle(thigh, calf);
        // The shank can return to horizontal at full reach. An open knee
        // also corroborates the diagonal when the shin alone is ambiguous.
        float active = Mathf.Max(Mathf.InverseLerp(4f, 18f, shin), Mathf.InverseLerp(74f, 40f, bend));
        float weight = confidence * active * Mathf.InverseLerp(22f, 8f, support)
            * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(15f, 56f, reach));

        // At near-vertical support the arm's horizontal projection is unreliable.
        // Swing forward along the torso, without dragging the supporting arm.
        float target = Mathf.Clamp(reach - 76f, -60f, -4f);
        // A large correction needs comparable travel from both sensors.
        float limit = Mathf.Lerp(30f, 62f, Mathf.InverseLerp(15f, 36f, shin));
        float lift = Mathf.Clamp(target - Elevation(arm), 0f, limit);

        // Lift the thigh and open the knee together. Leave an already level
        // leg alone, and never rotate a folded support leg as a rigid unit.
        float deficit = Mathf.Max(0f, 4f - Elevation(thigh + calf));
        float extension = Mathf.Min(Mathf.Clamp(bend - 12f, 0f, 28f), 1.4f * deficit);
        float hip = Mathf.Min(deficit + .5f * extension, 36f);
        float legWeight = weight * Mathf.InverseLerp(86f, 61f, bend);

        // Limit only the additive correction. Keep live joint motion intact.
        armLift = Mathf.MoveTowards(armLift, weight * lift, (weight * lift < armLift ? 120f : 90f) * dt);
        thighLift = Mathf.MoveTowards(thighLift, legWeight * hip, 64f * dt);
        kneeExtension = Mathf.MoveTowards(kneeExtension, legWeight * extension, 55f * dt);
        var axis = Vector3.Cross(forward, up);
        Rotate(pose, 16, 13, Quaternion.AngleAxis(armLift, axis), 1f);
        Rotate(pose, 2, 0, Quaternion.AngleAxis(thighLift, -axis), 1f);
        var straighten = Quaternion.FromToRotation(calf, thigh);
        Rotate(pose, 5, 2, Quaternion.RotateTowards(Quaternion.identity, straighten, kneeExtension), 1f);
    }
}
