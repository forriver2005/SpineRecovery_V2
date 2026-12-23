using UnityEngine;

internal sealed class P12CurlFlat : SupineRetarget
{
    float restElevation, assist, residual;
    Quaternion inverseSpine;

    protected override void LostSupport() => assist = residual = 0f;
    Vector3 Trunk() => .5f * (rig.Joint(16) + rig.Joint(17)) - rig.Joint(3);
    static Quaternion Spine(Quaternion[] pose) => pose[3] * pose[6] * pose[9];

    protected override void CalibrateContacts(Contact[] lowest, Vector3[] points, BoneWeight[] weights)
    {
        restElevation = Elevation(Trunk());
        inverseSpine = Quaternion.Inverse(Spine(rest));
    }

    protected override void Adjust(Quaternion[] pose, float dt, float[] trackers, float confidence)
    {
        rig.CalculatePose(pose);
        var trunk = Trunk();
        float rise = Elevation(trunk) - restElevation;
        // The belt can stay tilted at the bottom of successive curls. Require
        // the spine itself to flex before amplifying any shoulder movement.
        var relative = inverseSpine * Spine(pose);
        float flex = Mathf.DeltaAngle(0f, 2f * Mathf.Atan2(relative.x, relative.w) * Mathf.Rad2Deg);
        float effort = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(4f, 12f, flex));
        float waist = Motion(trackers, 4, out float tilt, out _)
            ? Mathf.InverseLerp(.5f, 4f, tilt) : 0f;
        float target = effort * (9f + 5f * waist) * (float)System.Math.Tanh(Mathf.Max(0f, rise - .5f) / 5f);
        float alpha = dt > 0f && dt < .2f ? 1f - Mathf.Exp(-dt / .08f) : 1f;
        // Limit the added rotation during abrupt changes in the prediction.
        // Leave the model's own timing intact and release faster on descent.
        float next = Mathf.Lerp(assist, target, alpha);
        assist = alpha >= 1f ? next : Mathf.MoveTowards(assist, next, dt * (target > assist ? 42f : 72f));

        // Ease small residual flexion back to the calibrated position.
        // A real extension, twist or lateral bend should remain visible.
        residual = Mathf.Lerp(residual, Mathf.Clamp(flex, 0f, 4f) * (1f - effort), alpha);
        float correction = Mathf.Min(residual, Mathf.Max(0f, flex)) * confidence;
        if (correction > 0f)
        {
            pose[3] *= Quaternion.AngleAxis(-.45f * correction, Vector3.right);
            pose[6] *= Quaternion.AngleAxis(-.35f * correction, Vector3.right);
            pose[9] *= Quaternion.AngleAxis(-.20f * correction, Vector3.right);
        }
        float extra = confidence * assist;
        var axis = Vector3.Cross(trunk, up);
        if (extra > 0f && axis.sqrMagnitude > .01f)
        {
            // Share the extra rotation between pelvis and spine. Preserve
            // both thighs in world space before solving foot support.
            float pelvic = .38f * extra * waist;
            var delta = Quaternion.AngleAxis(pelvic, axis);
            var counter = Quaternion.Inverse(pose[0]) * Quaternion.Inverse(delta) * pose[0];
            pose[0] = delta * pose[0];
            pose[1] = counter * pose[1];
            pose[2] = counter * pose[2];
            float flexion = extra - pelvic;
            Rotate(pose, 3, 0, Quaternion.AngleAxis(.65f * flexion, axis), 1f);
            Rotate(pose, 6, 3, Quaternion.AngleAxis(.35f * flexion, axis), 1f);
        }
        AnchorSupports(pose, trackers, confidence, handsDown: false);
    }
}
