using System;
using UnityEngine;
using B = UnityEngine.HumanBodyBones;

internal static class GroundPlane
{
    // The stable hold uses all prescribed supports. During motion hands, feet and
    // pelvis can lift freely. The plane normal is never fitted to a lifted limb.
    internal static Vector3 Fit(Animator avatar, SkinnedMeshRenderer skin, string protocol, Vector3 up)
    {
        Vector3 Bone(B b) => avatar.GetBoneTransform(b).position;
        Vector3 hips = Bone(B.Hips), head = Bone(B.Head);
        Vector3 left = Bone(B.LeftUpperArm), right = Bone(B.RightUpperArm);
        Vector3 axis, across;
        Vector3 support = default, hipFromElbow = default;
        float bodySpan = 0f;
        string[][] patches;
        if (protocol is "P04" or "P05" or "P06" or "P07")
        {
            Vector3 lh = Bone(B.LeftHand), rh = Bone(B.RightHand);
            Vector3 lk = Bone(B.LeftLowerLeg), rk = Bone(B.RightLowerLeg);
            axis = lh + rh - lk - rk;
            across = (lh - rh).normalized + (lk - rk).normalized;
            patches = new[] { new[]{"hand_l"}, new[]{"hand_r"}, new[]{"tibia_l"}, new[]{"tibia_r"} };
        }
        else if (protocol is "P08" or "P09" or "P18" or "P19" or "P20" or "P21")
        {
            bool l = protocol is "P08" or "P18" or "P20";
            var elbow = Bone(l ? B.LeftLowerArm : B.RightLowerArm);
            axis = Bone(l ? B.LeftLowerLeg : B.RightLowerLeg) - elbow;
            across = Bone(l ? B.LeftFoot : B.RightFoot) - elbow;
            support = across;
            hipFromElbow = hips - elbow;
            bodySpan = .5f * (left + right - Bone(B.LeftFoot) - Bone(B.RightFoot)).magnitude;
            string s = l ? "_l" : "_r";
            patches = new[] { new[]{"ulna"+s,"radius"+s}, new[]{"hand"+s}, new[]{"tibia"+s},
                new[]{"talus"+s,"calcn"+s,"toes"+s}, new[]{"pelvis","femur"+s} };
        }
        else
        {
            bool tabletop = protocol is "P01" or "P03";
            axis = tabletop ? head - hips : left + right - Bone(B.LeftFoot) - Bone(B.RightFoot);
            across = (left-right).normalized + (Bone(B.LeftUpperLeg)-Bone(B.RightUpperLeg)).normalized;
            patches = tabletop
                ? new[] { new[]{"pelvis"}, new[]{"thorax"}, new[]{"head"} }
                : new[] { new[]{"pelvis"}, new[]{"thorax"}, new[]{"head"},
                    new[]{"talus_l","calcn_l","toes_l"}, new[]{"talus_r","calcn_r","toes_r"} };
        }
        var seed = Vector3.Cross(axis.normalized, across.normalized);
        // On a straight leg the elbow, knee and foot can be nearly collinear.
        // The line between hips still identifies which side faces the mat.
        bool lift = protocol is "P20" or "P21";
        if (lift || protocol is "P18" or "P19")
        {
            bool leftSupport = protocol is "P18" or "P20";
            var lateral = Bone(B.RightUpperLeg) - Bone(B.LeftUpperLeg);
            if (!leftSupport) lateral = -lateral;
            axis = lift ? .5f * (Bone(B.LeftFoot) + Bone(B.RightFoot)) - hips : support;
            seed = Vector3.ProjectOnPlane(lateral.normalized, axis.normalized);
            if (lift)
            {
                // The pelvis is a fixed contact. The ankles are free after calibration.
                bodySpan = 0f;
                seed -= .1f * axis.normalized;
            }
        }
        if (seed.sqrMagnitude < .01f) return up;
        seed.Normalize();
        if (Vector3.Dot(seed, up) < 0) seed = -seed;
        // Reject implausible planes from a collapsed or non-resting calibration.
        if (Vector3.Dot(seed, up) < .5f) return up;
        var bones = skin.bones;
        var weights = skin.sharedMesh.boneWeights;
        var byBone = new int[bones.Length];
        for (int j = 0; j < bones.Length; j++)
            byBone[j] = Array.FindIndex(patches, set => Array.IndexOf(set, bones[j].name) >= 0);
        var mesh = new Mesh();
        Vector3[] vertices;
        try { skin.BakeMesh(mesh, true); vertices = mesh.vertices; }
        finally { if (Application.isPlaying) UnityEngine.Object.Destroy(mesh); else UnityEngine.Object.DestroyImmediate(mesh); }
        var group = new int[vertices.Length];
        var matrix = skin.transform.localToWorldMatrix;
        float span = Mathf.Max(.001f, Vector3.Distance(head, hips));
        for (int i = 0; i < vertices.Length; i++)
        {
            vertices[i] = (matrix.MultiplyPoint3x4(vertices[i]) - hips) / span;
            group[i] = byBone[weights[i].boneIndex0];
        }

        // Minimize squared support clearances above the tangent plane, normalized
        // by trunk length. A weak prior resolves ambiguous or narrow support planes.
        var gaps = new float[patches.Length];
        float Cost(Vector3 n)
        {
            if (Vector3.Dot(n, up) < .5f) return float.PositiveInfinity;
            for (int j=0; j<gaps.Length; j++) gaps[j] = float.PositiveInfinity;
            float min = float.PositiveInfinity;
            for (int i=0; i<vertices.Length; i++)
            {
                float y = Vector3.Dot(n, vertices[i]);
                if (y < min) min = y;
                int j = group[i];
                if (j >= 0 && y < gaps[j]) gaps[j] = y;
            }
            float sum = 0;
            foreach (float y in gaps) sum += (y - min) * (y - min);
            float loss = sum / gaps.Length + .015f * (n - seed).sqrMagnitude;
            // The side-rest support line alone can leave the floor ambiguous.
            if (bodySpan > .001f)
            {
                var line = Vector3.ProjectOnPlane(support, n);
                if (line.sqrMagnitude < .0001f) return float.PositiveInfinity;
                float t = Mathf.Clamp01(Vector3.Dot(hipFromElbow, line) / line.sqrMagnitude);
                float separation = Vector3.Dot(hipFromElbow - t * support, n) / bodySpan;
                // Both side-rest demonstrations put the pelvis approximately
                // one sixth of a shoulder-to-ankle span above the support line.
                float error = separation - 1f / 6f;
                loss += 8f * error * error;
            }
            return loss;
        }
        var best = seed;
        float cost = Cost(best);
        for (float degrees = 12f; degrees > .3f; degrees *= .5f)
        {
            var center = best;
            var tangent = Vector3.ProjectOnPlane(axis, center).normalized;
            for (int j=0; j<8; j++)
            {
                var offset = Quaternion.AngleAxis(45f*j, center) * tangent;
                var candidate = (center + Mathf.Tan(degrees * Mathf.Deg2Rad) * offset).normalized;
                float next = Cost(candidate);
                if (next < cost) { cost = next; best = candidate; }
            }
        }
        return best;
    }
}
