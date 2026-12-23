using UnityEngine;

// Shared calibrated support geometry for actions using contact constraints.
internal abstract class PreviewRetarget : ActionPostProcessor
{
    protected SmplVrmSkinTransfer rig;
    protected Quaternion[] rest;
    protected float[] reference;
    protected Vector3 up, restLeg;
    protected readonly int side;
    protected readonly Contact[] feet = new Contact[2], hands = new Contact[2];
    protected Contact pelvis, forearm;
    protected float floor;
    bool ready;

    protected PreviewRetarget(int side = 0) { this.side = side; }

    // A point sampled on the neutral skin, carried along by its dominant bone.
    // This only guides the swing. The actual deformed skin still sets the floor.
    protected struct Contact
    {
        internal int joint;
        internal Vector3 start, offset;
        internal bool Valid => joint > 0 || offset.sqrMagnitude > 0f;
        internal Vector3 At(SmplVrmSkinTransfer rig) => rig.Joint(joint) + rig.Global(joint) * offset;
    }

    // Pose the hand in the contact plane. Calibrate the wrist clearance from
    // this avatar's palm and fingertips instead of sinking the wrist to y=0.
    protected struct Palm
    {
        internal Quaternion orientation, plane;
        internal float clearance;
    }

    internal sealed override void Calibrate(ExpertGrounding ground, Quaternion[] aligned, float[] sensors)
    {
        rig = ground.Transfer;
        reference = sensors;
        up = ground.LocalUp.normalized;
        rest = (Quaternion[])aligned.Clone();
        rig.Apply(rest, Vector3.zero);
        restLeg = Leg();
        var skin = rig.Skin;
        var points = SampleSkin();
        var weights = skin.sharedMesh.boneWeights;
        var lowest = new Contact[24];
        for (int i = 0; i < points.Length; ++i)
        {
            int j = rig.SourceJoint(weights[i].boneIndex0);
            if (j < 0) continue;
            var p = rig.MeshPointToSmpl(points[i]);
            if (lowest[j].Valid && Height(lowest[j].start) <= Height(p)) continue;
            lowest[j] = new Contact { joint = j, start = p,
                offset = Quaternion.Inverse(rig.Global(j)) * (p - rig.Joint(j)) };
        }
        Contact Lower(Contact a, Contact b) =>
            !a.Valid || (b.Valid && Height(b.start) < Height(a.start)) ? b : a;
        pelvis = lowest[0];
        forearm = lowest[18 + side];
        for (int i = 0; i < 2; i++)
        {
            feet[i] = Lower(lowest[7+i], lowest[10+i]);
            hands[i] = Lower(lowest[20+i], lowest[22+i]);
        }
        floor = Height(Lower(pelvis, Lower(lowest[3], lowest[9])).start);
        ready = pelvis.Valid && feet[0].Valid && feet[1].Valid && hands[0].Valid && hands[1].Valid &&
            restLeg.sqrMagnitude > .1f;
        if (ready) CalibrateContacts(lowest, points, weights);
    }

    // Calibration only. Use the same scaled mesh basis as the floor fit.
    protected Vector3[] SampleSkin()
    {
        var mesh = new Mesh();
        try { rig.Skin.BakeMesh(mesh, true); return mesh.vertices; }
        finally
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(mesh);
            else UnityEngine.Object.DestroyImmediate(mesh);
        }
    }

    protected virtual void CalibrateContacts(Contact[] lowest, Vector3[] points, BoneWeight[] weights) { }

    protected float Height(Vector3 v) => Vector3.Dot(up, v);
    protected Vector3 Leg() => .5f * (rig.Joint(7) + rig.Joint(8) - rig.Joint(1) - rig.Joint(2));
    protected float Elevation(Vector3 v) => Mathf.Asin(Mathf.Clamp(Height(v.normalized), -1f, 1f)) * Mathf.Rad2Deg;

    protected Palm FitPalm(int i, Vector3 normal, Vector3[] points, BoneWeight[] weights)
    {
        int wrist = 20 + i;
        Vector3 start = rig.Joint(wrist);
        Vector3 direction = Vector3.ProjectOnPlane(rig.Joint(wrist + 2) - start, normal).normalized;
        if (direction.sqrMagnitude < .5f) return default;
        // Find contact points near the heel and tip of the hand, then level them.
        Vector3 heel = default, tip = default;
        for (int j = 0; j < points.Length; ++j)
        {
            if (rig.SourceJoint(weights[j].boneIndex0) != wrist + 2) continue;
            Vector3 v = rig.MeshPointToSmpl(points[j]) - start;
            float length = Vector3.Dot(v, direction);
            if (length < .065f && (heel == default || Vector3.Dot(v - heel, normal) < 0)) heel = v;
            if (length > .105f && (tip == default || Vector3.Dot(v - tip, normal) < 0)) tip = v;
        }
        if (heel == default || tip == default) return default;
        float pitch = Mathf.Atan2(Vector3.Dot(tip - heel, normal), Vector3.Dot(tip - heel, direction));
        var level = Quaternion.AngleAxis(-pitch * Mathf.Rad2Deg, Vector3.Cross(direction, normal));
        float depth = 0f;
        for (int j = 0; j < points.Length; ++j)
            if (rig.SourceJoint(weights[j].boneIndex0) == wrist + 2)
                depth = Mathf.Max(depth, -Vector3.Dot(level * (rig.MeshPointToSmpl(points[j]) - start), normal));
        return new Palm { orientation = level * rig.Global(wrist), clearance = depth,
            plane = Quaternion.LookRotation(direction, normal) };
    }

    // Rotate the arm as a chain, preserving elbow flexion and bone lengths.
    // Compensate at the wrist so the palm stays parallel to its support.
    protected void PlaceHand(Quaternion[] pose, int i, Quaternion swing, Quaternion orientation, float weight)
    {
        var delta = Quaternion.Slerp(Quaternion.identity, swing, weight);
        Rotate(pose, 16+i, 13+i, delta, 1f);
        var wrist = Quaternion.Inverse(delta * rig.Global(18+i)) * orientation;
        pose[20+i] = Quaternion.Slerp(pose[20+i], wrist, weight);
    }

    // Local gravity is invariant to heading and quaternion sign.
    protected static bool Gravity(float[] values, int sensor, out Vector3 gravity)
    {
        gravity = default;
        if (values?.Length != 20) return false;
        int j = 4 * sensor;
        var q = new Quaternion(values[j], values[j+1], values[j+2], values[j+3]);
        float n = Quaternion.Dot(q, q);
        if (!(n > .8f && n < 1.2f)) return false;
        gravity = Quaternion.Inverse(q.normalized) * Vector3.up;
        return true;
    }

    protected bool Motion(float[] current, int sensor, out float tilt, out float change)
    {
        tilt = change = 0f;
        if (!Gravity(reference, sensor, out var a) || !Gravity(current, sensor, out var b)) return false;
        tilt = (Mathf.Asin(Mathf.Clamp(a.y,-1f,1f)) - Mathf.Asin(Mathf.Clamp(b.y,-1f,1f))) * Mathf.Rad2Deg;
        change = Vector3.Angle(a, b);
        return true;
    }

    // Rotate around the anatomical joint, never scale a bone or translate an individual limb.
    protected Quaternion Swing(Vector3 from, float height, float limit)
    {
        var axis = Vector3.Cross(from, up);
        if (axis.sqrMagnitude < .0001f) return Quaternion.identity;
        float target = Mathf.Asin(Mathf.Clamp(height / from.magnitude, -1f, 1f)) * Mathf.Rad2Deg;
        return Quaternion.AngleAxis(Mathf.Clamp(target - Elevation(from), -limit, limit), axis);
    }

    protected void Rotate(Quaternion[] pose, int joint, int parent, Quaternion swing, float weight)
    {
        var basis = rig.Global(parent);
        pose[joint] = Quaternion.Inverse(basis) * Quaternion.Slerp(Quaternion.identity, swing, weight)
            * basis * pose[joint];
    }

    internal sealed override void GroundedPose(Quaternion[] pose, float dt, float[] trackers)
    {
        if (!ready) return;
        float confidence = Mathf.InverseLerp(60f, 32f, Quaternion.Angle(rest[0], pose[0]));
        if (confidence <= 0f) { LostSupport(); return; }
        Adjust(pose, dt, trackers, confidence);
    }

    protected virtual void LostSupport() { }
    protected abstract void Adjust(Quaternion[] pose, float dt, float[] trackers, float confidence);
}
