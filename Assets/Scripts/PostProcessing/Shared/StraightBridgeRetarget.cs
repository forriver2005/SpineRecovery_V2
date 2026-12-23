using UnityEngine;

internal abstract class StraightBridgeRetarget : PreviewRetarget
{
    Contact[] thighSurface;
    Palm freePalm;
    protected StraightBridgeRetarget(int side) : base(side) { }

    protected override void CalibrateContacts(Contact[] lowest, Vector3[] points, BoneWeight[] weights)
    {
        int free = 1 - side;
        ThighFrame(free, out _, out var outward);
        freePalm = FitPalm(free, outward, points, weights);
        var samples = new System.Collections.Generic.List<Contact>();
        for (int i = 0; i < points.Length; ++i)
        {
            int j = rig.SourceJoint(weights[i].boneIndex0);
            if (j != 0 && j != 1 + free) continue;
            var point = rig.MeshPointToSmpl(points[i]);
            var delta = point - rig.Joint(1 + free);
            if (Vector3.Dot(delta, outward) < .045f) continue;
            samples.Add(new Contact { joint = j, start = point,
                offset = Quaternion.Inverse(rig.Global(j)) * (point - rig.Joint(j)) });
        }
        thighSurface = samples.ToArray();
        if (freePalm.clearance > 0f && forearm.Valid && thighSurface.Length > 0)
            FitWristClearance(weights);
    }

    // The VRM hand and the SMPL wrist do not share a pivot. Measure the
    // remaining skin gap in the solved hold, once, before live tracking.
    void FitWristClearance(BoneWeight[] weights)
    {
        var hold = (Quaternion[])rest.Clone();
        Adjust(hold, 0f, reference, 1f);
        rig.Apply(hold, Vector3.zero);
        int free = 1 - side;
        ThighFrame(free, out _, out var outward);
        var points = SampleSkin();
        float gap = float.PositiveInfinity;
        for (int i = 0; i < points.Length; i++)
        {
            if (rig.SourceJoint(weights[i].boneIndex0) != 22+free) continue;
            var hand = rig.MeshPointToSmpl(points[i]);
            foreach (var sample in thighSurface)
            {
                var delta = hand - sample.At(rig);
                float height = Vector3.Dot(delta, outward);
                if (delta.sqrMagnitude - height * height < .0004f)
                    gap = Mathf.Min(gap, height);
            }
        }
        rig.Apply(rest, Vector3.zero);
        if (float.IsFinite(gap))
            freePalm.clearance -= Mathf.Clamp(gap - .007f, 0f, .012f);
    }

    void ThighFrame(int i, out Vector3 along, out Vector3 outward)
    {
        var hip = rig.Joint(1+i);
        along = (rig.Joint(4+i) - hip).normalized;
        outward = Vector3.ProjectOnPlane(hip - rig.Joint(2-i), along).normalized;
    }

    protected override void Adjust(Quaternion[] pose, float dt, float[] trackers, float confidence)
    {
        if (!forearm.Valid) return;
        rig.CalculatePose(pose);
        // Use the supporting forearm and the outer foot, not the bent knee.
        // Rotate the support chord onto the mat without changing hip flexion.
        var elbow = forearm.At(rig);
        var hand = hands[side].At(rig);
        var contact = Height(hand) < Height(elbow) ? hand : elbow;
        var chord = feet[side].At(rig) - contact;
        if (chord.sqrMagnitude < .36f) return;
        pose[0] = Quaternion.Slerp(Quaternion.identity, Swing(chord, 0f, 7f), confidence) * pose[0];

        // The free arm follows the upper thigh through both lift and return.
        // Work in the thigh frame so this cannot move the supporting arm or hip.
        int free = 1 - side;
        var palm = freePalm;
        if (palm.clearance <= 0f || thighSurface.Length == 0) return;
        rig.CalculatePose(pose);
        ThighFrame(free, out var along, out var outward);
        if (outward.sqrMagnitude < .5f) return;
        var shoulder = rig.Joint(16+free);
        var reach = rig.Joint(20+free) - shoulder;
        // Sample the surface underneath the hand, including the hip when lowered.
        var hip = rig.Joint(1+free);
        float axial = Vector3.Dot(shoulder - hip, along) + reach.magnitude;
        float radius = 0f;
        foreach (var contactPoint in thighSurface)
        {
            var delta = contactPoint.At(rig) - hip;
            float t = Vector3.Dot(delta, along) - axial;
            float distance = Mathf.Max(0f, Mathf.Abs(t - .065f) - .045f);
            radius = Mathf.Max(radius, Vector3.Dot(delta, outward) - .5f * distance);
        }
        var target = hip + outward * (radius + palm.clearance + .003f);
        var offset = Vector3.ProjectOnPlane(target - shoulder, along);
        float slack = reach.sqrMagnitude - offset.sqrMagnitude;
        if (slack <= 0f) return;
        var desired = offset + along * Mathf.Sqrt(slack);
        var swing = Quaternion.FromToRotation(reach, desired);
        var orientation = Quaternion.LookRotation(along, outward) * Quaternion.Inverse(palm.plane) * palm.orientation;
        PlaceHand(pose, free, Quaternion.RotateTowards(Quaternion.identity, swing, 32f), orientation, confidence);
    }
}
