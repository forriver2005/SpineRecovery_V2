using UnityEngine;

internal sealed class P07LyingCat : ActionPostProcessor
{
    readonly Animator avatar;
    readonly Quaternion[] neutral;
    readonly LyingCatRetarget motion;
    LyingCatContacts contacts;
    internal override Transform FixedHips { get; }

    internal P07LyingCat(Animator avatar, SmplVrmSkinTransfer rig, Quaternion[] neutral, float? waist)
    {
        this.avatar = avatar;
        this.neutral = neutral;
        FixedHips = avatar.GetBoneTransform(HumanBodyBones.Hips);
        motion = new LyingCatRetarget(neutral, rig, waist);
    }

    internal override Quaternion[] CalibrationPose(Quaternion[] pose) => motion.Retarget(pose, 0f);
    internal override void Calibrate(ExpertGrounding ground, Quaternion[] aligned, float[] sensors)
    {
        if (motion.ContactWeight <= 0f) return;
        ground.Apply(neutral);
        contacts = new LyingCatContacts(avatar, ground.Up);
    }

    internal override Quaternion[] LocalPose(Quaternion[] raw, float dt, float? waist, float[] sensors) =>
        motion.Retarget(raw, dt, waist);
    internal override void Restore() => contacts?.Restore();
    internal override void AfterTransfer(SmplVrmSkinTransfer rig, Vector3 up) =>
        contacts?.Align(rig, up, motion.ContactWeight);
}

// P07 only. Solve in the SMPL support frame (+Y up, +Z toward the head).
// Positive signed bend rounds the back. Negative bend extends it.
internal sealed class LyingCatRetarget
{
    readonly Quaternion[] rest, output = new Quaternion[24];
    readonly Vector3[] joints = new Vector3[24];
    readonly Quaternion heading, inverseSpine;
    readonly bool validHold;
    readonly float? waistRest;
    readonly Vector3[] knees = new Vector3[2];
    readonly Vector3[] wrists = new Vector3[2];
    readonly Quaternion[] collar = new Quaternion[2];
    float bend;
    bool initialized;
    internal float ContactWeight { get; private set; }

    static Quaternion Pitch(float degrees) => Quaternion.AngleAxis(degrees, Vector3.right);
    static Quaternion Yaw(float degrees) => Quaternion.AngleAxis(degrees, Vector3.up);
    static Quaternion Spine(Quaternion[] q) => q[3] * q[6] * q[9];

    // Signed twist about the local transverse axis, invariant under q -> -q.
    static float Flexion(Quaternion q) =>
        Mathf.DeltaAngle(0f, 2f * Mathf.Atan2(q.x, q.w) * Mathf.Rad2Deg);

    internal LyingCatRetarget(Quaternion[] neutral, SmplVrmSkinTransfer transfer, float? waistRest = null)
    {
        this.waistRest = waistRest;
        rest = (Quaternion[])neutral.Clone();
        inverseSpine = Quaternion.Inverse(Spine(rest));
        validHold = Support(rest) > .5f;
        for (int i = 0; i < joints.Length; ++i) joints[i] = transfer.RestJoint(i);
        var right = Vector3.ProjectOnPlane(rest[0] * Vector3.right, Vector3.up);
        heading = right.sqrMagnitude < .01f ? Quaternion.identity :
            Quaternion.LookRotation(Vector3.Cross(right, Vector3.up));
        // Keep the calibrated shoulder width and scapular orientation.
        for (int side = 0; side < 2; ++side)
        {
            collar[side] = Quaternion.Slerp(Quaternion.identity, rest[13 + side], .39f);
            var shoulder = Shoulder(side, 0f, 0f);
            knees[side] = Pelvis(0f, 0f) * Offset(0, 1 + side) + ThighDirection(side) * Offset(1 + side, 4 + side).magnitude;
            wrists[side] = shoulder;
        }
    }

    Vector3 Offset(int from, int to) => joints[to] - joints[from];
    Vector3 Knee(int side, Quaternion pelvis)
    {
        var hip = pelvis * Offset(0, 1 + side);
        var target = knees[side];
        var planar = Vector3.ProjectOnPlane(target - hip, Vector3.up);
        float lengthSquared = Offset(1 + side, 4 + side).sqrMagnitude;
        target.y = hip.y - Mathf.Sqrt(Mathf.Max(0f, lengthSquared - planar.sqrMagnitude));
        return target;
    }

    static Vector3 ThighDirection(int side) => new Vector3(side == 0 ? -.12f : .12f, -1f, 0f).normalized;

    // In extension the lower back needs more travel than the upper thorax.
    // Interpolate through neutral without switching the sign of the response.
    // Leave travel on both sides of neutral, sharing flexion across the chain.
    static Quaternion Pelvis(float curve, float tilt) => Pitch(75f + tilt - (curve < 0f ? 1.07f : 1.02f) * curve);
    static Quaternion Lumbar(float curve, float tilt) => Pitch(90f + tilt - (curve < 0f ? .04f : .18f) * curve);
    static Quaternion Middle(float curve, float tilt) => Pitch(92f + tilt + (curve < 0f ? .26f : .14f) * curve);
    static Quaternion Thorax(float curve, float tilt) => Pitch(85f + tilt + .44f * curve);

    Vector3 Shoulder(int side, float curve, float tilt)
    {
        var pelvis = Pelvis(curve, tilt);
        var lumbar = Lumbar(curve, tilt);
        var mid = Middle(curve, tilt);
        var chest = Thorax(curve, tilt);
        return pelvis * Offset(0, 3) + lumbar * Offset(3, 6) + mid * Offset(6, 9)
            + chest * (Offset(9, 13 + side) + collar[side] * Offset(13 + side, 16 + side));
    }

    float ArmLength(int side) =>
        Offset(16 + side, 18 + side).magnitude + Offset(18 + side, 20 + side).magnitude;

    // Adjust the slope of the whole trunk, never the relative lumbar curve,
    // to keep both wrists within reach of their neutral contacts.
    float SupportTilt()
    {
        float tilt = 0f;
        for (int iteration = 0; iteration < 3; ++iteration)
        {
            float error = 0f;
            var pelvis = Pelvis(bend, tilt);
            for (int side = 0; side < 2; ++side)
            {
                Vector3 knee = Knee(side, pelvis);
                Vector3 shoulder = Shoulder(side, bend, tilt);
                Vector3 reach = shoulder - WristTarget(side, knee);
                error += (reach.magnitude - .995f * ArmLength(side)) /
                    Mathf.Max(.25f, shoulder.z - knee.z);
            }
            tilt = Mathf.Clamp(tilt + .5f * Mathf.Rad2Deg * error, -16f, 16f);
        }
        // The fixed VRM spine has a consolidated chest. Keep part of the
        // sagittal displacement instead of cancelling it with shoulder tilt.
        return tilt - .105f * Mathf.Max(0f, bend);
    }

    Vector3 WristTarget(int side, Vector3 knee)
    {
        Vector3 target = wrists[side];
        target.y = knee.y;
        return target;
    }

    static Quaternion Aim(Quaternion basis, Vector3 bone, Vector3 direction) =>
        Quaternion.FromToRotation(basis * bone, direction) * basis;

    void Leg(int side, Quaternion pelvis)
    {
        int hip = 1 + side, knee = hip + 3, ankle = knee + 3;
        float sign = side == 0 ? 1f : -1f;
        var thigh = Aim(Yaw(6f * sign), Offset(hip, knee), Knee(side, pelvis) - pelvis * Offset(0, hip));
        var shin = Aim(Pitch(85f), Offset(knee, ankle), Vector3.back + .022f * Vector3.up - sign * .10f * Vector3.right);
        var foot = Aim(Yaw(-12f * sign) * Pitch(154f), Offset(ankle, ankle + 3),
            Vector3.back + .18f * sign * Vector3.right - .112f * Vector3.up);
        output[hip] = Quaternion.Inverse(pelvis) * thigh;
        output[knee] = Quaternion.Inverse(thigh) * shin;
        var ankleRotation = Quaternion.Inverse(shin) * foot;
        output[ankle] = Quaternion.Slerp(Pitch(.83f * Flexion(ankleRotation)), ankleRotation, .28f);
    }

    // Analytic two-link IK with a posterior elbow pole. Clamp reach before
    // taking the square root so a straight elbow cannot flip or produce NaN.
    void Arm(int side, Quaternion pelvis, Quaternion chest, float tilt)
    {
        int arm = 16 + side, elbow = arm + 2, hand = arm + 4;
        float sign = side == 0 ? 1f : -1f;
        Vector3 reach = WristTarget(side, Knee(side, pelvis)) - Shoulder(side, bend, tilt);
        var upper = Offset(arm, elbow);
        var lower = Offset(elbow, hand);
        // A locked elbow is singular. Bound the flexion instead of letting
        // sub-millimetre changes in reach produce a rapid elbow snap.
        float span = upper.magnitude + lower.magnitude;
        float length = Mathf.Clamp(reach.magnitude, .996f * span, .999f * span);
        float along = (length * length + upper.sqrMagnitude - lower.sqrMagnitude) / (2f * length);
        float across = Mathf.Sqrt(Mathf.Max(0f, upper.sqrMagnitude - along * along));
        var axis = reach.normalized;
        var pole = Vector3.ProjectOnPlane(Vector3.back - sign * .25f * Vector3.right, axis).normalized;
        var basis = Quaternion.AngleAxis(90f * sign, Vector3.forward) * Pitch(90f);
        var humerus = Aim(basis, upper, axis * along + pole * across);
        var forearm = Aim(basis, lower, axis * (length - along) - pole * across);
        var palm = Aim(Yaw(90f * sign), Offset(hand, hand + 2), Vector3.forward - .24f * Vector3.up);
        output[13 + side] = collar[side];
        output[arm] = Quaternion.Inverse(chest * collar[side]) * humerus;
        output[elbow] = Quaternion.Inverse(humerus) * forearm;
        output[hand] = Quaternion.Inverse(forearm) * palm;
    }

    // Let the model take over again when a leg straightens or a supporting
    // limb moves away from its calibrated direction.
    float Support(Quaternion[] pose)
    {
        float weight = 1f;
        for (int side = 0; side < 2; ++side)
        {
            float knee = Flexion(pose[4 + side]);
            weight = Mathf.Min(weight, Mathf.Min(Mathf.InverseLerp(45f, 70f, knee), Mathf.InverseLerp(140f, 115f, knee)));
            var shin = pose[0] * pose[1 + side] * pose[4 + side];
            var restShin = rest[0] * rest[1 + side] * rest[4 + side];
            var arm = pose[0] * Spine(pose) * pose[13 + side] * pose[16 + side];
            var restArm = rest[0] * Spine(rest) * rest[13 + side] * rest[16 + side];
            float drift = Mathf.Max(Quaternion.Angle(shin, restShin), Quaternion.Angle(arm, restArm));
            weight = Mathf.Min(weight, Mathf.InverseLerp(42f, 15f, drift));
            var forearm = arm * pose[18 + side];
            var restForearm = restArm * rest[18 + side];
            weight = Mathf.Min(weight, Mathf.InverseLerp(48f, 20f, Quaternion.Angle(forearm, restForearm)));
        }
        return Mathf.SmoothStep(0f, 1f, weight);
    }

    internal Quaternion[] Retarget(Quaternion[] pose, float seconds, float? waistTilt = null)
    {
        if (!validHold) return pose;
        float support = ContactWeight = Support(pose);
        if (support <= 0f)
        {
            initialized = false;
            return pose;
        }
        // Couple the predicted chain and opposing pelvic tilt. No elapsed
        // exercise time, score, or prerecorded target enters the motion.
        float spine = Flexion(inverseSpine * Spine(pose));
        float pelvisDelta = Flexion(Quaternion.Inverse(rest[0]) * pose[0]);
        float drive = .78f * spine - .44f * pelvisDelta;
        // The neutral rig already has 15 degrees of lumbar flexion. Give
        // extension enough travel to reverse that curve, with a soft limit
        // for large excursions. Keep the rounding response unchanged.
        float target = drive < 0f ? 34f * (float)System.Math.Tanh(drive / 9f) : drive * 2.45f;
        if (waistRest.HasValue && waistTilt.HasValue)
        {
            float waist = waistRest.Value - waistTilt.Value;
            // Never allow a belt tilt to flip the model's direction. Near
            // neutral, both halves of a cat cycle can have the same tilt.
            if (waist * drive > 0f)
            {
                float blend = Mathf.SmoothStep(0f, .3f, Mathf.InverseLerp(1f, 5f, Mathf.Abs(drive)));
                float extra = Mathf.Clamp(1.65f * waist - target, -10f, 10f);
                if (drive > 0f)
                {
                    // Keep the original arch response as a floor. A clear
                    // waist signal can reinforce a small positive prediction.
                    float arch = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.5f, 4f, drive));
                    target += Mathf.Max(0f, extra) * .75f * arch;
                }
                else target += blend * Mathf.Min(0f, extra);
            }
        }
        target = Mathf.Clamp(target, -34f, 32f);
        float alpha = !initialized || seconds >= .2f ? 1f : 1f - Mathf.Exp(-Mathf.Max(0f, seconds) / .065f);
        bend = Mathf.Lerp(bend, target, alpha);
        initialized = true;

        System.Array.Copy(pose, output, output.Length);
        float tilt = SupportTilt();
        var pelvis = Pelvis(bend, tilt);
        var chest = Thorax(bend, tilt);
        output[0] = heading * pelvis;
        var lumbar = Lumbar(bend, tilt);
        var mid = Middle(bend, tilt);
        output[3] = Quaternion.Inverse(pelvis) * lumbar;
        output[6] = Quaternion.Inverse(lumbar) * mid;
        output[9] = Quaternion.Inverse(mid) * chest;
        for (int side = 0; side < 2; ++side)
        {
            Leg(side, pelvis);
            Arm(side, pelvis, chest, tilt);
        }
        if (support < 1f)
            for (int i = 0; i < output.Length; ++i)
                output[i] = Quaternion.Slerp(pose[i], output[i], support);
        return output;
    }
}

// SMPL and the display rig have different chest and limb lengths. Fit the
// displayed support line to the calibrated one after fixed-length FK.
internal sealed class LyingCatContacts
{
    readonly Transform root, leftHand, rightHand, leftKnee, rightKnee;
    readonly Vector3 anchor;
    readonly Transform[] contacts, pivots;
    readonly Vector3[] offsets;
    readonly float separationY;
    Quaternion applied = Quaternion.identity;
    Vector3 Hands => (leftHand.position + rightHand.position) * .5f;
    Vector3 Knees => (leftKnee.position + rightKnee.position) * .5f;

    internal LyingCatContacts(Animator user, Vector3 up)
    {
        root = user.transform;
        leftHand = user.GetBoneTransform(HumanBodyBones.LeftHand);
        rightHand = user.GetBoneTransform(HumanBodyBones.RightHand);
        leftKnee = user.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
        rightKnee = user.GetBoneTransform(HumanBodyBones.RightLowerLeg);
        separationY = Vector3.Dot(Hands - Knees, up);
        anchor = root.InverseTransformPoint((Hands + Knees) * .5f);
        contacts = new[] { leftHand, rightHand, leftKnee, rightKnee };
        pivots = new[] { user.GetBoneTransform(HumanBodyBones.LeftUpperArm),
            user.GetBoneTransform(HumanBodyBones.RightUpperArm),
            user.GetBoneTransform(HumanBodyBones.LeftUpperLeg),
            user.GetBoneTransform(HumanBodyBones.RightUpperLeg) };
        offsets = new Vector3[contacts.Length];
        for (int i = 0; i < contacts.Length; i++)
            offsets[i] = root.InverseTransformPoint(contacts[i].position) - anchor;
    }

    internal void Restore()
    {
        if (root)
            root.localRotation = root.localRotation * Quaternion.Inverse(applied);
        applied = Quaternion.identity;
    }

    internal void Align(SmplVrmSkinTransfer transfer, Vector3 up, float weight)
    {
        if (weight <= 0f) return;
        Vector3 line = Hands - Knees;
        Vector3 horizontal = Vector3.ProjectOnPlane(line, up);
        if (horizontal.sqrMagnitude < 1e-6f) return;
        float angle = Mathf.Asin(Mathf.Clamp(separationY / line.magnitude, -1f, 1f))
            - Mathf.Atan2(Vector3.Dot(line, up), horizontal.magnitude);
        var tilt = Quaternion.AngleAxis(Mathf.Clamp(angle * Mathf.Rad2Deg, -15f, 15f) * weight,
            Vector3.Cross(horizontal, up));
        Vector3 center = root.TransformPoint(anchor);
        var basis = root.localToWorldMatrix;
        applied = Quaternion.Inverse(root.rotation) * tilt * root.rotation;
        root.localRotation *= applied;
        var offset = Vector3.ProjectOnPlane(center - (Hands + Knees) * .5f, up);
        transfer.ShiftRoot(offset * weight);
        // Trim residual planar drift by rotating whole limb chains. Keep
        // palms and shins in their incoming world orientation, never stretch.
        for (int i = 0; i < contacts.Length; i++)
        {
            Transform tip = contacts[i], pivot = pivots[i];
            Quaternion orientation = Quaternion.Inverse(tilt) * tip.rotation;
            Vector3 error = center + basis.MultiplyVector(offsets[i]) - tip.position;
            Vector3 reach = tip.position - pivot.position;
            Vector3 target = reach + Vector3.ProjectOnPlane(error, up);
            var swing = Quaternion.FromToRotation(reach, target);
            pivot.rotation = Quaternion.RotateTowards(Quaternion.identity, swing, 4f * weight) * pivot.rotation;
            tip.rotation = orientation;
        }
    }
}
