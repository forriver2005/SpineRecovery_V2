using UnityEngine;

// P01 only. A straightened shin can be almost horizontal in both the start
// and end pose. Require an extended diagonal in FK as well as a lowered wrist.
internal sealed class P01DeadBug : PreviewRetarget
{
    Vector3 wristAnchor, shinAnchor;
    float quiet, hold;
    bool releasing;
    const float Settle = .12f;
    readonly Limb arm = new Limb(17, 19, 21, 14);
    readonly Limb leg = new Limb(1, 4, 7, 0);

    // Save the proximal rotation in ground space so that small changes in the
    // chest or pelvis cannot lift a stationary limb. The hand and foot stay live.
    sealed class Limb
    {
        readonly int root, hinge, end, parent;
        Quaternion direction, flexion;
        float lowest;

        internal Limb(int root, int hinge, int end, int parent)
        {
            this.root = root;
            this.hinge = hinge;
            this.end = end;
            this.parent = parent;
        }

        internal float Elevation(SmplVrmSkinTransfer rig, Vector3 up) =>
            Vector3.Dot((rig.Joint(end) - rig.Joint(root)).normalized, up);

        internal void Remember(SmplVrmSkinTransfer rig, Quaternion[] pose, float height)
        {
            direction = rig.Global(root);
            flexion = pose[hinge];
            lowest = height;
        }

        internal void Hold(SmplVrmSkinTransfer rig, Quaternion[] pose, float height, float weight)
        {
            if (height <= lowest)
            {
                Remember(rig, pose, height);
                return;
            }
            var local = Quaternion.Inverse(rig.Global(parent)) * direction;
            pose[root] = Quaternion.Slerp(pose[root], local, weight);
            pose[hinge] = Quaternion.Slerp(pose[hinge], flexion, weight);
        }
    }

    protected override void LostSupport()
    {
        quiet = hold = 0f;
        releasing = false;
    }

    protected override void Adjust(Quaternion[] pose, float dt, float[] trackers, float confidence)
    {
        if (!(dt > 0f && dt < .2f) || !Motion(trackers, 1, out _, out float reach) ||
            !Gravity(trackers, 1, out var wrist) || !Gravity(trackers, 2, out var shin))
        {
            LostSupport();
            return;
        }

        rig.CalculatePose(pose);
        float hand = arm.Elevation(rig, up), foot = leg.Elevation(rig, up);
        // Compare to a fixed sample, not the last frame. A slow return must
        // accumulate enough travel to unlock at any sampling rate.
        float motion = Mathf.Max(Vector3.Angle(wristAnchor, wrist), Vector3.Angle(shinAnchor, shin));
        // If the prediction has drifted far during a long hold, blend only
        // the held correction out on release. Never delay an uncorrected rep.
        releasing |= hold > 0f && (motion >= 7f || reach < 55f);
        if (releasing)
        {
            hold = Mathf.MoveTowards(hold, 0f, 7f * dt);
            if (hold <= 0f) { LostSupport(); return; }
        }
        else if (quiet == 0f || motion >= (quiet < Settle ? 2.5f : 7f))
        {
            quiet = 0f;
            if (reach < 55f || hand > .42f || foot > .35f) return;
            wristAnchor = wrist;
            shinAnchor = shin;
            arm.Remember(rig, pose, hand);
            leg.Remember(rig, pose, foot);
            quiet = dt;
            return;
        }
        else
        {
            quiet += dt;
            float target = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(Settle, .22f, quiet))
                * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(7f, 2.5f, motion));
            hold = Mathf.MoveTowards(hold, target, 7f * dt);
        }
        float weight = confidence * hold;
        arm.Hold(rig, pose, hand, weight);
        leg.Hold(rig, pose, foot, weight);
    }
}
