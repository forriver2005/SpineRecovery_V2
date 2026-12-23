using UnityEngine;

internal sealed class P11HipThrust : ActionPostProcessor
{
    readonly Animator avatar;
    readonly Quaternion[] neutral;
    readonly float? waist;
    BridgeWaistMotion motion;
    internal HipThrustHoldGeometry.TargetPose Rest { get; private set; }
    internal float? Excursion => motion?.Excursion;

    internal P11HipThrust(Animator avatar, Quaternion[] neutral, float? waist)
    {
        this.avatar = avatar;
        this.neutral = neutral;
        this.waist = waist;
    }

    internal override void Calibrate(ExpertGrounding ground, Quaternion[] aligned, float[] sensors)
    {
        ground.Apply(neutral);
        if (new HipThrustHoldGeometry().TryMeasurePose(avatar, out var rest) &&
            rest.hasBridgeLift && Mathf.Abs(rest.bodyFrontUp) >= .65f && rest.torsoVertical <= .55f)
            Rest = rest;
        if (waist.HasValue) motion = new BridgeWaistMotion(neutral, waist.Value);
    }

    internal override Quaternion[] LocalPose(Quaternion[] raw, float dt, float? tilt, float[] sensors) =>
        motion?.Apply(raw, dt, tilt, sensors) ?? raw;
}

// P11 only. SolarXR's calibrated waist Y axis points along the trunk.
// Its elevation is independent of heading and of the quaternion sign.
internal sealed class BridgeWaistMotion
{
    readonly Quaternion[] result = new Quaternion[24];
    readonly Quaternion inverseTrunk;
    readonly float waistRest, hipRest;
    float filtered;
    // P11 can lose extension once the lifting phase leaves the model's 64-sample
    // window. Keep a short average of the actual supported pose, never a target height.
    readonly float[] holdPitch = new float[10]; // pelvis through upper spine, including both legs
    Vector3 leftGravity, rightGravity;
    float holdWaist, stableSeconds, holdWeight;
    internal float? Excursion { get; private set; }

    internal BridgeWaistMotion(Quaternion[] neutral, float waist)
    {
        inverseTrunk = Quaternion.Inverse(neutral[0] * neutral[3]);
        hipRest = Hip(neutral);
        waistRest = waist;
    }

    static float Pitch(Quaternion q) => Mathf.DeltaAngle(0f, 2f * Mathf.Atan2(q.x, q.w) * Mathf.Rad2Deg);
    static float Hip(Quaternion[] q) => .5f * (Pitch(q[1]) + Pitch(q[2]));

    static bool TryGravity(float[] trackers, int offset, out Vector3 gravity)
    {
        gravity = default;
        if (trackers?.Length != 20) return false;
        var q = new Quaternion(trackers[offset], trackers[offset+1], trackers[offset+2], trackers[offset+3]);
        float norm = Quaternion.Dot(q, q);
        if (!(norm > .8f && norm < 1.2f)) return false;
        gravity = Quaternion.Inverse(q.normalized) * Vector3.up;
        return true;
    }

    void Stabilize(float dt, float waist, float trunk, float extension, float[] trackers)
    {
        const float settle = .28f, stillDegrees = 1.25f;
        if (!(dt > 0f && dt <= .2f) || waist < 10f || trunk < 4f || extension < 6f ||
            (stableSeconds < settle && (waist < 12f || trunk < 7f || extension < 10f)) ||
            !TryGravity(trackers, 8, out var left) || !TryGravity(trackers, 12, out var right))
        {
            stableSeconds = holdWeight = 0f;
            return;
        }

        // Compare with a fixed sensor reference, not the previous sample. Even
        // very slow lowering must eventually leave the noise band.
        float motion = Mathf.Max(Mathf.Abs(waist - holdWaist),
            Mathf.Max(Vector3.Angle(left, leftGravity), Vector3.Angle(right, rightGravity)));
        if (stableSeconds < settle)
        {
            if (motion > stillDegrees) stableSeconds = 0f;
            // The first quiet sample can be on the way up. Use the settled
            // sensor readings as the reference for releasing this hold.
            if (stableSeconds == 0f || stableSeconds + dt >= settle)
            {
                holdWaist = waist;
                leftGravity = left;
                rightGravity = right;
            }
            float alpha = 1f - Mathf.Exp(-dt / .075f);
            for (int i = 0; i < holdPitch.Length; i++)
            {
                float pitch = Pitch(result[i]);
                holdPitch[i] = stableSeconds == 0f ? pitch : Mathf.LerpAngle(holdPitch[i], pitch, alpha);
            }
            stableSeconds += dt;
            holdWeight = 1f;
            return;
        }

        // Release progressively on a real change in waist or either shin.
        // Keep yaw, lateral movement and upper-body articulation live.
        float weight = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(stillDegrees, 6f, motion));
        holdWeight = Mathf.MoveTowards(holdWeight, weight, dt / .21f);
        if (holdWeight <= 0f)
        {
            stableSeconds = 0f;
            return;
        }
        for (int i = 0; i < holdPitch.Length; i++)
        {
            float delta = Mathf.DeltaAngle(Pitch(result[i]), holdPitch[i]);
            result[i] *= Quaternion.AngleAxis(holdWeight * Mathf.Clamp(delta, -15f, 15f), Vector3.right);
        }
    }

    internal Quaternion[] Apply(Quaternion[] pose, float dt, float? tilt, float[] trackers)
    {
        Excursion = tilt - waistRest;
        float waist = Excursion ?? 0f;
        float trunk = -Pitch(inverseTrunk * (pose[0] * pose[3]));
        float hip = Hip(pose);
        float extension = hip - hipRest;
        float knee = .5f * (Pitch(pose[4]) + Pitch(pose[5]));
        // Require both the sensor and prediction to rise. Never carry a peak
        // through a return, missing sample, strap jump or straight-leg pose.
        if (waist <= 3f || waist > 55f || trunk <= 1f || extension <= 2f ||
            knee < 48f || knee > 135f || Mathf.Abs(Pitch(pose[1]) - Pitch(pose[2])) > 30f)
        {
            filtered = stableSeconds = holdWeight = 0f;
            return pose;
        }
        float gate = Mathf.InverseLerp(3f, 9f, waist) * Mathf.InverseLerp(1f, 5f, trunk);
        float deficit = Mathf.Max(0, waist - trunk - 1f);
        float target = gate * Mathf.Min(7f, Mathf.Min(.70f * deficit, .33f * (extension - 2f)));
        target = Mathf.Min(target, Mathf.Max(0f, 1f - hip));
        float alpha = dt > .2f ? 1f : 1f - Mathf.Exp(-Mathf.Max(0, dt) / .07f);
        filtered = Mathf.Min(target, Mathf.Lerp(filtered, target, alpha));
        System.Array.Copy(pose, result, result.Length);
        if (filtered > .001f) Amplify(pose);
        Stabilize(dt, waist, trunk, extension, trackers);
        return result;
    }

    void Amplify(Quaternion[] pose)
    {
        // Rotate the pelvis and thighs around the hip while preserving upper
        // chest and foot orientations. No translations or bone scaling.
        var pelvis = Quaternion.AngleAxis(-.55f * filtered, Vector3.right);
        var thigh = Quaternion.AngleAxis(filtered, Vector3.right);
        result[0] = pose[0] * pelvis;
        var spine = pose[3] * pose[6];
        result[9] = Quaternion.Inverse(pelvis * spine) * spine * pose[9];
        for (int i = 1; i <= 2; i++)
        {
            result[i] = thigh * pose[i];
            var shin = pose[i] * pose[i+3];
            result[i+6] = Quaternion.Inverse(pelvis * thigh * shin) * shin * pose[i+6];
        }
    }
}
