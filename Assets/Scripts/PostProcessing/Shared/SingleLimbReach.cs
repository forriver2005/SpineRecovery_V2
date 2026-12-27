using UnityEngine;

// P03/P05 alternate sides. Keep a scalar peak per side, never a target pose.
internal abstract class SingleLimbReach : PreviewRetarget
{
    sealed class Limb
    {
        internal float start, bend, travel;
        float quiet, best, retreat, previousMotion, anchorChange;
        Vector3 anchor;
        internal bool correcting;
        internal Quaternion lastRoot, lastHinge;

        internal void Reset() => quiet = travel = retreat = previousMotion = 0f;

        internal float Deficit(SingleLimbReach rule, float reach, float flexion, Vector3 gravity,
            float change, bool extended, float dt)
        {
            float release = rule.release;
            float movement = Vector3.Angle(anchor, gravity);
            if (quiet < Settle)
            {
                if (!extended || movement > rule.settleRadius) quiet = 0f;
                if (!extended) return 0f;
                if (quiet == 0f) anchor = gravity;
            }
            if (quiet == 0f || extended && reach > best)
            {
                best = reach;
                bend = flexion;
                if (quiet >= Settle) { anchor = gravity; anchorChange = change; }
                retreat = previousMotion = 0f;
            }
            if (quiet < Settle)
            {
                quiet += dt;
                if (quiet >= Settle) { anchor = gravity; anchorChange = change; }
                return 0f;
            }
            // Use a fixed reference for slow returns. Confirm on two samples
            // so one noisy packet cannot release a long stationary hold.
            movement = rule.ReturnMotion(movement, anchorChange - change);
            retreat = Mathf.Max(retreat, Mathf.Min(previousMotion, movement));
            previousMotion = movement;
            float weight = Mathf.InverseLerp(release, .4f * release, retreat);
            return Mathf.Clamp(best - reach - .5f, 0f, 36f) * weight;
        }
    }

    readonly Limb[] limbs = { new Limb(), new Limb() };
    readonly bool legs;
    readonly int root, hinge, end, sensor;
    readonly float release, settleRadius;
    const float Settle = .12f;

    protected SingleLimbReach(bool legs, float release, float? settleRadius = null)
    {
        this.legs = legs;
        (root, hinge, end, sensor) = legs ? (1, 4, 7, 2) : (16, 18, 20, 0);
        this.release = release;
        this.settleRadius = settleRadius ?? .45f * release;
    }

    protected virtual float ReturnMotion(float movement, float towardRest) => movement;
    protected abstract bool Extended(float reach, float bend, float tilt, float travel, float other);
    protected abstract void Correct(Quaternion[] pose, int side, float deficit, float peakBend);

    float Angle(int i) => Elevation(rig.Joint(end + i) - rig.Joint(root + i));

    protected override void CalibrateContacts(Contact[] lowest, Vector3[] points, BoneWeight[] weights)
    {
        for (int i = 0; i < 2; ++i) limbs[i].start = Angle(i);
        LostSupport();
    }

    protected override void LostSupport()
    {
        foreach (var limb in limbs)
        {
            limb.Reset();
            limb.correcting = false;
        }
    }

    protected override void Adjust(Quaternion[] pose, float dt, float[] trackers, float confidence)
    {
        if (!(dt > 0f && dt < .2f)) { LostSupport(); return; }
        rig.CalculatePose(pose);
        for (int i = 0; i < 2; ++i)
        {
            var limb = limbs[i];
            int a = root + i, b = hinge + i;
            float reach = legs ? limb.start - Angle(i) : Angle(i) - limb.start;
            float deficit = 0f;
            if (reach < 6f || !Gravity(trackers, sensor + i, out var gravity) ||
                !Motion(trackers, sensor + i, out float tilt, out float change) ||
                !Motion(trackers, sensor + 1 - i, out _, out float support) || support > 25f)
            {
                limb.Reset();
            }
            else
            {
                limb.travel = Mathf.Max(limb.travel, change);
                float bend = Vector3.Angle(rig.Joint(b) - rig.Joint(a), rig.Joint(end + i) - rig.Joint(b));
                bool extended = Extended(reach, bend, tilt, limb.travel, Angle(1 - i));
                deficit = confidence * limb.Deficit(this, reach, bend, gravity, change, extended, dt);
            }

            var rawRoot = pose[a];
            var rawHinge = pose[b];
            if (deficit > 0f) Correct(pose, i, deficit, limb.bend);
            // Bound the transition in both directions, including loss of the
            // support sensor. Unassisted movement bypasses the limiter entirely.
            if (limb.correcting || deficit > 0f)
            {
                float step = (legs ? 125f : 180f) * dt;
                float distance = Quaternion.Angle(limb.lastRoot, pose[a]);
                if (legs) distance = Mathf.Max(distance, Quaternion.Angle(limb.lastHinge, pose[b]));
                if (distance > step)
                {
                    // Hip and knee must finish the transition together.
                    pose[a] = Quaternion.Slerp(limb.lastRoot, pose[a], step / distance);
                    if (legs) pose[b] = Quaternion.Slerp(limb.lastHinge, pose[b], step / distance);
                }
                limb.correcting = Quaternion.Angle(pose[a], rawRoot) > .05f ||
                    Quaternion.Angle(pose[b], rawHinge) > .05f;
            }
            limb.lastRoot = pose[a];
            limb.lastHinge = pose[b];
        }
    }
}
