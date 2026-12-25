using UnityEngine;
using Bone = UnityEngine.HumanBodyBones;

namespace SpineRecovery.Thresholds
{
    // Optional Unity adapter. Avoid large world coordinates for millimetre-scale targets.
    public static class HumanoidPoseReader
    {
        static readonly Bone[] ReferenceBones = {
            Bone.Hips, Bone.Chest, Bone.Neck, Bone.LeftUpperArm, Bone.RightUpperArm,
            Bone.LeftUpperLeg, Bone.RightUpperLeg, Bone.LeftLowerLeg, Bone.RightLowerLeg, Bone.LeftFoot, Bone.RightFoot
        };

        static void Read(Animator avatar, Transform hips, PoseSnapshot pose, Bone bone)
        {
            if (pose.TryGet(bone,out _)) return;
            var t = avatar.GetBoneTransform(bone);
            if (!t && bone == Bone.Chest) t = avatar.GetBoneTransform(Bone.Spine);
            var point = Vector3.zero;
            bool relative = false;
            while (t && t != avatar.transform)
            {
                if (t == hips) relative = true;
                point = t.localRotation * Vector3.Scale(t.localScale,point);
                if (!relative) point += t.localPosition;
                t = t.parent;
            }
            if (t && relative) pose.Set(bone,point);
        }

        static void Sample(Animator avatar, Transform hips, PoseSnapshot pose, Measurement point)
        {
            Read(avatar,hips,pose,point.Reference);
            Read(avatar,hips,pose,point.Joint);
            Read(avatar,hips,pose,point.End);
        }

        // No part selects a full reference sample. For live frames only read the requested point.
        public static bool Fill(Animator avatar, ThresholdProfile profile, PoseSnapshot pose, string part = null)
        {
            pose.Clear();
            if (!avatar || !avatar.isHuman) return false;
            var hips = avatar.GetBoneTransform(Bone.Hips);
            if (!hips) return false;
            if (part != null)
            {
                if (!profile.Points.TryGetValue(part,out var point)) return false;
                Sample(avatar,hips,pose,point);
                return pose.Read(point,out _);
            }
            foreach (var bone in ReferenceBones) Read(avatar,hips,pose,bone);
            foreach (var point in profile.Points.Values) Sample(avatar,hips,pose,point);
            return true;
        }
    }
}
