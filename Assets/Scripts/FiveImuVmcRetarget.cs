using System;
using System.Collections.Generic;
using EVMC4U;
using UnityEngine;
using uOSC;

// Translate the handoff's SMPL rotations into the authored avatar's VMC coordinates.
internal sealed class FiveImuVmcRetarget
{
    private static readonly HumanBodyBones[] JointToBone =
    {
        HumanBodyBones.Hips, HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg,
        HumanBodyBones.Spine, HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg,
        HumanBodyBones.Chest, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot,
        HumanBodyBones.UpperChest, HumanBodyBones.LeftToes, HumanBodyBones.RightToes,
        HumanBodyBones.Neck, HumanBodyBones.LeftShoulder, HumanBodyBones.RightShoulder,
        HumanBodyBones.Head, HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm,
        HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm, HumanBodyBones.LeftHand,
        HumanBodyBones.RightHand
    };
    private static readonly int[] JointParents =
    {
        -1, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8,
        9, 9, 9, 12, 13, 14, 16, 17, 18, 19, 20, 21
    };
    internal const int JointCount = 24;

    private readonly Animator animator;
    private readonly Transform user, root;
    private readonly Transform[] bones = new Transform[JointToBone.Length];
    private readonly Quaternion[] bindRotations = new Quaternion[JointToBone.Length];
    private readonly Quaternion[] parentBindRotations = new Quaternion[JointToBone.Length];
    private readonly int[] parentJoints = new int[JointToBone.Length];
    private readonly Quaternion[] pose = new Quaternion[JointCount];
    private Vector3 translationOrigin, rootOrigin;

    internal FiveImuVmcRetarget(Animator animator, ExternalReceiver receiver)
    {
        this.animator = animator;
        user = animator.transform;
        root = receiver.RootPositionTransform != null ? receiver.RootPositionTransform : user;
        Quaternion inverseBind = Quaternion.Inverse(user.rotation);
        var mapped = new Dictionary<Transform, int>();
        for (int i = 0; i < bones.Length; i++)
        {
            var bone = bones[i] = animator.GetBoneTransform(JointToBone[i]);
            if (bone == null) continue;
            mapped.Add(bone, i);
            bindRotations[i] = inverseBind * bone.rotation;
            parentBindRotations[i] = inverseBind * bone.parent.rotation;
        }
        for (int i = 0; i < bones.Length; i++)
        {
            parentJoints[i] = -1;
            if (bones[i] == null) continue;
            for (Transform ancestor = bones[i].parent; ancestor != null && ancestor != user; ancestor = ancestor.parent)
            {
                if (!mapped.TryGetValue(ancestor, out int parentJoint)) continue;
                parentJoints[i] = parentJoint;
                break;
            }
        }
    }

    internal Bundle Encode(FiveImuVmcSession.Frame frame, float time, bool firstPose)
    {
        ReadPose(frame);
        var bundle = new Bundle();
        var translation = new Vector3(frame.rootTranslation[0], frame.rootTranslation[1], frame.rootTranslation[2]);
        if (firstPose)
        {
            translationOrigin = translation;
            rootOrigin = root.localPosition;
        }
        var worldOffset = user.rotation * (translation - translationOrigin);
        var rootOffset = root.parent != null ? root.parent.InverseTransformVector(worldOffset) : worldOffset;
        bundle.Add(TransformMessage("/VMC/Ext/Root/Pos", "root", rootOrigin + rootOffset, Quaternion.identity));

        for (int i = 0; i < bones.Length; i++)
        {
            if (bones[i] == null) continue;
            bundle.Add(TransformMessage("/VMC/Ext/Bone/Pos", JointToBone[i].ToString(), bones[i].localPosition, LocalRotation(i)));
        }
        bundle.Add(new Message { address = "/VMC/Ext/OK", values = new object[] { 1 } });
        bundle.Add(new Message { address = "/VMC/Ext/T", values = new object[] { time } });
        return bundle;
    }

    internal bool TryMeasureHeight(FiveImuVmcSession.Frame frame, out float height)
    {
        // Evaluate the accepted calibration pose on this rig without changing its
        // transforms, animation, or live stream. This also works across scenes.
        ReadPose(frame);
        var rotations = new Dictionary<Transform, Quaternion>();
        for (int i = 0; i < bones.Length; i++)
            if (bones[i] != null) rotations[bones[i]] = LocalRotation(i);
        var matrices = new Dictionary<Transform, Matrix4x4>();
        Matrix4x4 World(Transform bone)
        {
            if (matrices.TryGetValue(bone, out var cached)) return cached;
            var local = Matrix4x4.TRS(bone.localPosition,
                rotations.TryGetValue(bone, out var rotation) ? rotation : bone.localRotation, bone.localScale);
            return matrices[bone] = bone.parent == null ? local : World(bone.parent) * local;
        }
        Vector3 Position(HumanBodyBones bone) => World(animator.GetBoneTransform(bone)).MultiplyPoint3x4(Vector3.zero);
        height = 0f;
        foreach (var bone in new[] { HumanBodyBones.Hips, HumanBodyBones.LeftFoot,
            HumanBodyBones.RightFoot, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg })
            if (animator.GetBoneTransform(bone) == null) return false;
        Vector3 foot = Position(HumanBodyBones.LeftFoot), knee = Position(HumanBodyBones.LeftLowerLeg);
        float length = Vector3.Distance(Position(HumanBodyBones.LeftUpperLeg), knee) + Vector3.Distance(knee, foot);
        if (length < .01f) return false;
        height = (Position(HumanBodyBones.Hips).y - (foot.y + Position(HumanBodyBones.RightFoot).y) * .5f) / length;
        return !float.IsNaN(height) && !float.IsInfinity(height);
    }

    private void ReadPose(FiveImuVmcSession.Frame frame)
    {
        for (int i = 0; i < pose.Length; i++)
        {
            int offset = i * 4;
            var local = new Quaternion(frame.joints[offset], frame.joints[offset + 1],
                frame.joints[offset + 2], frame.joints[offset + 3]);
            int parent = JointParents[i];
            pose[i] = parent < 0 ? local : pose[parent] * local;
        }
    }

    private Quaternion LocalRotation(int index)
    {
        int parent = parentJoints[index];
        var parentRotation = parent < 0 ? parentBindRotations[index] : pose[parent] * parentBindRotations[index];
        return Quaternion.Inverse(parentRotation) * (pose[index] * bindRotations[index]);
    }

    private static Message TransformMessage(string address, string name, Vector3 position, Quaternion rotation) =>
        new Message
        {
            address = address,
            values = new object[] { name, position.x, position.y, position.z, rotation.x, rotation.y, rotation.z, rotation.w }
        };
}
