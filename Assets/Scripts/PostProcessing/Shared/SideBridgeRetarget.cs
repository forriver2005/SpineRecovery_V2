using UnityEngine;

// Map the calibrated bend of a bent-knee side bridge into the
// smaller excursion of the dynamic avatar. No timeline or scoring inputs.
internal sealed class SideBridgeRetarget
{
    // Estimated from the relative excursions in the recordings and dynamic
    // demonstrations. Keep a nonzero response at rest and never amplify motion.
    const float RestGain = .08f;
    const float ActiveGain = .38f;
    const float RestBendDegrees = 2f;
    const float ActiveBendDegrees = 10f;
    const float SmoothingSeconds = .06f;
    const float ResetAfterSeconds = .2f;

    readonly Quaternion[] rest;
    readonly Quaternion[] output = new Quaternion[24];
    bool hasPrevious;
    readonly float sign, leftRest, rightRest;
    readonly int collar, upperArm;
    // Preserve the calibrated anatomical motion before reducing display gain.
    internal float BendDegrees { get; private set; }
    internal bool Left => sign > 0f;

    internal SideBridgeRetarget(Quaternion[] neutral, bool left)
    {
        rest = (Quaternion[])neutral.Clone();
        sign = left ? 1f : -1f;
        leftRest = LateralAngle(rest[1]);
        rightRest = LateralAngle(rest[2]);
        collar = left ? 13 : 14;
        upperArm = left ? 16 : 17;
    }

    // Thigh directions in pelvis space avoid interpreting whole-body roll as lift.
    static float LateralAngle(Quaternion rotation) =>
        Mathf.Asin(Mathf.Clamp((rotation * Vector3.up).x, -1f, 1f)) * Mathf.Rad2Deg;

    internal Quaternion[] Retarget(Quaternion[] pose, float seconds)
    {
        float left = sign * (LateralAngle(pose[1]) - leftRest);
        float right = sign * (LateralAngle(pose[2]) - rightRest);
        float bend = BendDegrees = .5f * (left + right);

        // Leave the calibrated motion envelope smoothly if the user turns,
        // separates the legs or moves the support arm out of position.
        float maxJointChange = Quaternion.Angle(rest[collar], pose[collar]);
        for (int i = 1; i <= 9; ++i)
            maxJointChange = Mathf.Max(maxJointChange, Quaternion.Angle(rest[i], pose[i]));
        float confidence = Mathf.InverseLerp(46f, 26f, maxJointChange) * Mathf.InverseLerp(16f, 6f, Mathf.Abs(left - right)) *
            Mathf.InverseLerp(45f, 23f, Quaternion.Angle(rest[0], pose[0])) *
            Mathf.InverseLerp(45f, 25f, Quaternion.Angle(rest[upperArm], pose[upperArm])) *
            Mathf.InverseLerp(38f, 20f, Mathf.Abs(bend)) *
            Mathf.InverseLerp(-10f, -3f, bend);
        if (confidence <= 0f)
        {
            hasPrevious = false;
            return pose;
        }

        // Near rest, small tilt errors at each link accumulate at the elbow
        // and ankle. Use the same gain for the whole support chain.
        float movement = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(RestBendDegrees, ActiveBendDegrees, bend));
        float gain = Mathf.Lerp(1f, Mathf.Lerp(RestGain, ActiveGain, movement), confidence);
        // Smooth the final rotations together: both the predicted angles and
        // their bend-dependent gain can change on the same sensor sample.
        // Release immediately on invalid support or after a stream break.
        float alpha = hasPrevious && seconds > 0f && seconds < ResetAfterSeconds
            ? 1f - confidence * Mathf.Exp(-seconds / SmoothingSeconds) : 1f;
        for (int i = 0; i < output.Length; ++i)
        {
            // SMPL 0..9 plus the support shoulder. Leave the free arm alone.
            if (i > 9 && i != collar && i != upperArm) { output[i] = pose[i]; continue; }
            var target = Quaternion.Slerp(rest[i], pose[i], gain);
            output[i] = alpha >= 1f ? target : Quaternion.Slerp(output[i], target, alpha);
        }
        hasPrevious = true;
        return output;
    }
}
