using UnityEngine;

// P03/P05. Only resist regression from an observed extension. Never generate a
// target from the lesson or use the game clock to decide when to let go.
internal sealed class LeftReachHold : PreviewRetarget
{
    readonly bool leg;
    readonly int root, hinge, end, parent, sensor;
    const float Settle = .15f;
    Vector3 anchor;
    Quaternion direction, flexion;
    float quiet, best, excursion, startHeight;
    bool returning;

    internal LeftReachHold(bool leg)
    {
        this.leg = leg;
        (root, hinge, end, parent, sensor) = leg ? (1, 4, 7, 0, 2) : (16, 18, 20, 13, 0);
    }

    protected override void CalibrateContacts(Contact[] lowest, Vector3[] points, BoneWeight[] weights)
    {
        startHeight = Elevation(rig.Joint(end) - rig.Joint(root));
        LostSupport();
    }

    protected override void LostSupport()
    {
        quiet = excursion = 0f;
        returning = false;
    }

    protected override void Adjust(Quaternion[] pose, float dt, float[] trackers, float confidence)
    {
        if (!(dt > 0f && dt < .2f) || !Gravity(trackers, sensor, out var gravity) ||
            !Motion(trackers, sensor, out float tilt, out float movement) ||
            !Motion(trackers, sensor + 1, out _, out float support))
        {
            LostSupport();
            return;
        }

        rig.CalculatePose(pose);
        var upper = rig.Joint(hinge) - rig.Joint(root);
        var lower = rig.Joint(end) - rig.Joint(hinge);
        float height = Elevation(upper + lower);
        float bend = Vector3.Angle(upper, lower);
        float reach = leg ? startHeight - height : height - startHeight;
        float other = Elevation(rig.Joint(end + 1) - rig.Joint(root + 1));
        if (reach < 8f || support > 25f || (leg ? other < 28f : other > -45f))
        {
            LostSupport();
            return;
        }
        if (returning) return;

        // A shin can be almost horizontal at both ends of a dead bug. Require
        // travel on the way down, an open knee and a visibly extended leg.
        excursion = Mathf.Max(excursion, movement);
        bool extended = leg
            ? excursion >= 5f && height < 25f && bend < 30f && reach > 18f
            : tilt > 50f && height > -28f && reach > 45f;
        float release = leg ? 4f : 7f;
        float travel = Vector3.Angle(anchor, gravity);
        if (quiet < Settle)
        {
            if (!extended) { quiet = 0f; return; }
            if (quiet == 0f || travel > release * .45f)
            {
                anchor = gravity;
                quiet = 0f;
            }
            if (quiet == 0f || reach > best) Remember(pose, reach);
            quiet += dt;
            if (quiet >= Settle) anchor = gravity;
            return;
        }

        // The shin may briefly settle on the way down. Keep following a deeper
        // extension, then measure the entire return from the actual peak.
        if (extended && reach > best)
        {
            Remember(pose, reach);
            anchor = gravity;
            return;
        }
        // Compare against a fixed sensor sample so a slow return accumulates.
        // Do not re-lock halfway back when the shin passes through horizontal.
        if (travel >= release || (leg ? bend >= 52f || height >= 43f : tilt < 42f))
        {
            returning = true;
            return;
        }
        if (reach >= best) return;
        float weight = confidence * Mathf.InverseLerp(release, release * .45f, travel)
            * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 2f, best - reach));
        if (leg) weight *= Mathf.InverseLerp(52f, 44f, bend) * Mathf.InverseLerp(43f, 35f, height);
        var local = Quaternion.Inverse(rig.Global(parent)) * direction;
        pose[root] = Quaternion.Slerp(pose[root], local, weight);
        pose[hinge] = Quaternion.Slerp(pose[hinge], flexion, weight);
    }

    void Remember(Quaternion[] pose, float reach)
    {
        best = reach;
        direction = rig.Global(root);
        flexion = pose[hinge];
    }
}
