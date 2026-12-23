using UnityEngine;

internal abstract class SideLiftRetarget : PreviewRetarget
{
    float filteredLift, shoulderTilt, stackWeight, liftWeight;
    bool tracking;
    const float KneeHalfWidth = .066f;
    float ankleHalfWidth = .043f, restBias;
    protected SideLiftRetarget(int side) : base(side) { }

    protected override void LostSupport() => tracking = false;

    protected override void CalibrateContacts(Contact[] lowest, Vector3[] points, BoneWeight[] weights)
    {
        FitFootSpacing(weights);
        if (Gravity(reference, 4, out var waist))
        {
            // A side-lying chest can be tilted toward the feet in the prediction.
            // Use the measured trunk incline, not the side-bridge support angle.
            Vector3 across = rig.Joint(17-side) - rig.Joint(16+side);
            var along = Vector3.ProjectOnPlane(restLeg, up).normalized;
            float shoulder = Mathf.Atan2(Vector3.Dot(across, along), Height(across)) * Mathf.Rad2Deg;
            float incline = Mathf.Asin(Mathf.Clamp(waist.y, -1f, 1f)) * Mathf.Rad2Deg;
            if (Height(across) > .15f)
                // The shoulder line is less constrained when the upper trunk
                // is already propped up. Preserve more of the observed pose.
                shoulderTilt = Mathf.Clamp(shoulder - incline, -12f, 12f) *
                    Mathf.InverseLerp(20f, 0f, Mathf.Abs(incline));
        }
    }

    // The two avatars have different ankle offsets and shoe widths. Sample
    // the stacked pose once, then leave only a small gap between their skins.
    void FitFootSpacing(BoneWeight[] weights)
    {
        restBias = Mathf.Clamp((Height(pelvis.start) - Height(feet[side].start)) *
            Mathf.Rad2Deg / restLeg.magnitude, -14f, 14f);
        var aligned = (Quaternion[])rest.Clone();
        StackLegs(aligned, 1f);
        rig.Apply(aligned, Vector3.zero);
        var along = Leg().normalized;
        var normal = Vector3.ProjectOnPlane(up, along).normalized;
        var points = SampleSkin();
        float top = float.NegativeInfinity, bottom = float.PositiveInfinity;
        float floorPoint = float.PositiveInfinity;
        for (int i = 0; i < points.Length; i++)
        {
            int j = rig.SourceJoint(weights[i].boneIndex0);
            if (j != 7 && j != 8 && j != 10 && j != 11) continue;
            var point = rig.MeshPointToSmpl(points[i]);
            float h = Vector3.Dot(point, normal);
            if (j == 7+side || j == 10+side)
            {
                top = Mathf.Max(top, h);
                floorPoint = Mathf.Min(floorPoint, Height(point));
            }
            else bottom = Mathf.Min(bottom, h);
        }
        rig.Apply(rest, Vector3.zero);
        if (!float.IsFinite(top - bottom) || normal.sqrMagnitude < .5f) return;
        float widening = Mathf.Clamp((top - bottom + .002f) * .5f, -.008f, .035f);
        ankleHalfWidth += widening;
        restBias = Mathf.Clamp((Height(pelvis.start) - floorPoint + widening * Height(normal)) *
            Mathf.Rad2Deg / restLeg.magnitude, -14f, 14f);
    }

    protected override void Adjust(Quaternion[] pose, float dt, float[] trackers, float confidence)
    {
        if (!forearm.Valid) return;
        // Both shanks must agree. A single moving leg, a turn or missing
        // reference should fall back to the model rather than invent a lift.
        if (!Motion(trackers, 2, out float l, out _) || !Motion(trackers, 3, out float r, out _) ||
            !Motion(trackers, 4, out _, out float waist))
        { tracking = false; return; }
        float lift = (l+r) * .5f;
        float support = confidence * Mathf.InverseLerp(35f, 20f, waist);
        float weight = support * Mathf.InverseLerp(16f, 6f, Mathf.Abs(l-r)) *
            Mathf.InverseLerp(48f, 32f, Mathf.Abs(lift)) *
            Mathf.InverseLerp(-10f, -3f, lift);
        if (support <= 0f) { tracking = false; return; }
        float alpha = tracking && dt > 0f && dt <= .2f ? 1f - Mathf.Exp(-dt / .065f) : 1f;
        filteredLift = Mathf.Lerp(filteredLift, Mathf.Max(0f, lift), alpha);
        liftWeight = Mathf.Lerp(liftWeight, weight, alpha);
        // A few noisy samples may reduce lift confidence. Do not abruptly
        // untwist and re-twist both legs on a transient left/right mismatch.
        float paired = support * Mathf.InverseLerp(26f, 15f, Mathf.Abs(l-r));
        stackWeight = tracking && dt > 0f && dt <= .2f
            ? Mathf.MoveTowards(stackWeight, paired, dt / .2f) : paired;
        tracking = true;
        for (int j = 0; j <= 9; j += 3)
            pose[j] = Quaternion.Slerp(pose[j], rest[j], .90f * support);
        // A planted forearm can roll about its length without losing contact.
        float armSupport = Motion(trackers, side, out float armTilt, out _)
            ? support * Mathf.InverseLerp(30f, 10f, Mathf.Abs(armTilt)) : 0f;
        if (armSupport > 0f)
        {
            float hold = .94f * armSupport;
            pose[13+side] = Quaternion.Slerp(pose[13+side], rest[13+side], hold);
            pose[16+side] = Quaternion.Slerp(pose[16+side], rest[16+side], hold);
            pose[18+side] = Quaternion.Slerp(pose[18+side], rest[18+side], hold);
        }
        rig.CalculatePose(pose);
        // Correct the shoulder line at the thorax while preserving arm
        // directions. Do not use the instantaneous leg lift to align the chest.
        var chestAxis = Vector3.Cross(restLeg, up);
        if (chestAxis.sqrMagnitude < .01f) return;
        var chestSwing = Quaternion.AngleAxis(shoulderTilt * support, chestAxis);
        Rotate(pose, 9, 6, chestSwing, 1f);
        for (int i = 16; i <= 17; i++)
            Rotate(pose, i, i-3, Quaternion.Inverse(chestSwing), 1f);
        rig.CalculatePose(pose);
        var elbow = forearm.At(rig);
        var shoulder = rig.Joint(16+side);
        float target = Height(pelvis.At(rig));
        // Solve the elbow and palm separately. Picking the lower of the two
        // as a pivot makes the arm snap when their heights cross.
        var upper = Swing(elbow - shoulder, target - Height(shoulder), 16f);
        Rotate(pose, 16+side, 13+side, upper, armSupport);
        rig.CalculatePose(pose);
        var pivot = rig.Joint(18+side);
        var hand = hands[side].At(rig);
        Rotate(pose, 18+side, 16+side, Swing(hand - pivot, target - Height(pivot), 20f), armSupport);
        var leg = Leg();
        float predicted = Elevation(leg) - Elevation(restLeg);
        float correction = restBias + Mathf.Clamp(.85f * (filteredLift - predicted), -20f, 20f);
        var axis = Vector3.Cross(leg, up);
        if (axis.sqrMagnitude < .01f) return;
        var swing = Quaternion.AngleAxis(correction, axis);
        for (int i = 1; i <= 2; i++) Rotate(pose, i, 0, swing, liftWeight);
        rig.CalculatePose(pose);
        StackLegs(pose, stackWeight);
    }

    void StackLegs(Quaternion[] pose, float weight)
    {
        if (weight <= 0f) return;
        // Keep the measured common elevation. Use one plane for the two legs
        // and feet instead of preserving independent predicted twists.
        var torso = .5f * (rig.Joint(16) + rig.Joint(17)) - rig.Joint(0);
        var heading = Vector3.ProjectOnPlane(-torso, up).normalized;
        float angle = Elevation(Leg()) * Mathf.Deg2Rad;
        if (heading.sqrMagnitude < .5f) return;
        var along = heading * Mathf.Cos(angle) + up * Mathf.Sin(angle);
        var right = Vector3.ProjectOnPlane(side == 0 ? up : -up, along).normalized;
        if (right.sqrMagnitude < .5f) return;
        var forward = Vector3.Cross(right, -along);
        var basis = Quaternion.LookRotation(forward, -along);
        var center = .5f * (rig.Joint(1) + rig.Joint(2));
        var kneeCenter = center + along * .39f + forward * .018f;
        for (int i = 0; i < 2; i++)
        {
            int hip = 1 + i, knee = 4 + i, ankle = 7 + i;
            float sign = i == 0 ? -1f : 1f;
            var thigh = rig.RestJoint(knee) - rig.RestJoint(hip);
            var shin = rig.RestJoint(ankle) - rig.RestJoint(knee);
            var foot = rig.RestJoint(10+i) - rig.RestJoint(ankle);
            var thighGoal = kneeCenter + right * (KneeHalfWidth * sign) - rig.Joint(hip);
            var shinGoal = along * shin.magnitude - forward * .018f + right * ((ankleHalfWidth - KneeHalfWidth) * sign);
            var upper = Quaternion.FromToRotation(basis * thigh, thighGoal) * basis;
            var lower = Quaternion.FromToRotation(basis * shin, shinGoal) * basis;
            var sole = Quaternion.FromToRotation(basis * foot, forward + along * .45f) * basis;
            pose[hip] = Quaternion.Slerp(pose[hip], Quaternion.Inverse(rig.Global(0)) * upper, weight);
            pose[knee] = Quaternion.Slerp(pose[knee], Quaternion.Inverse(upper) * lower, weight);
            pose[ankle] = Quaternion.Slerp(pose[ankle], Quaternion.Inverse(lower) * sole, weight);
        }
    }
}
