using System;
using System.Collections.Generic;
using UnityEngine;

// P11 only. The input is the calibrated 24-joint SMPL stream in Unity coordinates.
internal sealed class BridgeContact : IDisposable
{
    readonly SmplVrmSkinTransfer transfer;
    readonly Mesh mesh = new Mesh();
    readonly List<Vector3> vertices = new List<Vector3>(6890);
    readonly int[] groups;
    readonly float[] height = new float[3];
    readonly Vector3[] contact = new Vector3[3];
    readonly Quaternion[] local = new Quaternion[24];
    readonly float restFlexion;

    // Empirical angle limits for the bilateral feet-down expert. These are SMPL
    // local angles, not Unity Humanoid knee angles or lesson progress.
    const float MaxKneeAdjustment = 12f;
    const float MaxHipAdjustment = 7f;
    const float MaxSupportTilt = 8f;

    internal BridgeContact(SmplVrmSkinTransfer transfer, Quaternion[] neutral)
    {
        this.transfer = transfer;
        restFlexion = -MeanTwist(neutral, 1);
        mesh.MarkDynamic();
        var skin = transfer.Skin;
        var weights = skin.sharedMesh.boneWeights;
        var bones = skin.bones;
        groups = new int[weights.Length];
        for (int i = 0; i < groups.Length; ++i)
        {
            string name = bones[weights[i].boneIndex0].name;
            groups[i] = name switch
            {
                "thorax" => 0,
                "talus_l" or "calcn_l" or "toes_l" => 1,
                "talus_r" or "calcn_r" or "toes_r" => 2,
                _ => -1
            };
        }
    }

    // Twist around the sagittal hinge, independent of the quaternion hemisphere.
    static float Twist(Quaternion q) => Mathf.DeltaAngle(0, 2f * Mathf.Atan2(q.x, q.w) * Mathf.Rad2Deg);
    static float MeanTwist(Quaternion[] q, int i) => .5f * (Twist(q[i]) + Twist(q[i + 1]));

    internal void Apply(Quaternion[] source, Quaternion calibration, Vector3 up)
    {
        Array.Copy(source, local, local.Length);
        local[0] = calibration * local[0];
        float flexion = -MeanTwist(source, 1);
        float knee = MeanTwist(source, 4);
        var skin = transfer.Skin;
        Quaternion basis = skin.transform.rotation;
        float facing = Vector3.Dot(basis * (local[0] * Vector3.forward), up);
        // Fade out outside a supine, bent-knee, approximately bilateral pose.
        float weight = Mathf.InverseLerp(.4f, .75f, facing) *
            Mathf.InverseLerp(50f, 75f, knee) * Mathf.InverseLerp(130f, 110f, knee) *
            Mathf.InverseLerp(35f, 15f, Mathf.Abs(Twist(source[4]) - Twist(source[5]))) *
            Mathf.InverseLerp(10f, 18f, restFlexion) * Mathf.InverseLerp(50f, 35f, restFlexion);
        if (weight > 0)
        {
            // Recover part of the missing hip fold at rest. Never add extension
            // beyond the prediction. Preserve the left/right angle differences.
            // The fold tapers off near extension. For an already deeply bent
            // knee the prior fades out instead of adding another full offset.
            float fold = Mathf.Clamp(.4f * (flexion - 9f), 0f, MaxHipAdjustment);
            float bend = Mathf.Clamp((104f - knee) * .65f, 0f, MaxKneeAdjustment);
            Quaternion hip = Quaternion.AngleAxis(-fold * weight, Vector3.right);
            Quaternion shin = Quaternion.AngleAxis(bend * weight, Vector3.right);
            // Cancel the extra knee rotation at the ankle to avoid plantar flexion.
            var ankle = Quaternion.Inverse(shin);
            for (int i = 1; i <= 2; ++i)
            {
                local[i] = hip * source[i];
                local[i + 3] = source[i + 3] * shin;
                local[i + 6] = ankle * source[i + 6];
            }
        }
        transfer.Apply(local, Vector3.zero);
        if (weight <= 0) return;
        // Estimate support from actual back and sole vertices. The pelvis is
        // deliberately free. Final vertical translation belongs to ExpertGrounding.
        for (int i = 0; i < 3; ++i) height[i] = float.PositiveInfinity;
        skin.BakeMesh(mesh, true);
        mesh.GetVertices(vertices);
        var matrix = skin.transform.localToWorldMatrix;
        var normal = matrix.transpose.MultiplyVector(up);
        for (int i = 0; i < groups.Length; ++i)
        {
            int g = groups[i];
            if (g < 0) continue;
            float h = Vector3.Dot(normal, vertices[i]);
            if (h >= height[g]) continue;
            height[g] = h;
            contact[g] = vertices[i];
        }
        for (int i = 0; i < 3; ++i) if (float.IsInfinity(height[i])) return;
        var length = matrix.MultiplyVector(.5f * (contact[1] + contact[2]) - contact[0]);
        var width = matrix.MultiplyVector(contact[2] - contact[1]);
        var n = Vector3.Cross(length, width);
        if (n.sqrMagnitude < 1e-10f) return;
        n.Normalize();
        if (Vector3.Dot(n, up) < 0f) n = -n;
        float angle = Vector3.Angle(n, up);
        if (angle >= 24f) return;
        Quaternion tilt = Quaternion.RotateTowards(Quaternion.identity, Quaternion.FromToRotation(n, up),
            weight * Mathf.InverseLerp(24f, 14f, angle) * MaxSupportTilt);
        local[0] = Quaternion.Inverse(basis) * tilt * basis * local[0];
        transfer.Apply(local, Vector3.zero);
    }

    public void Dispose()
    {
        if (Application.isPlaying) UnityEngine.Object.Destroy(mesh);
        else UnityEngine.Object.DestroyImmediate(mesh);
    }
}
