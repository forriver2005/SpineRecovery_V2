using UnityEngine;
using Bone = UnityEngine.HumanBodyBones;

namespace SpineRecovery.Thresholds
{
    // Joint positions in a shared avatar coordinate system. Units must be consistent.
    // Reuse for subsequent frames. CaptureReference copies the measured values.
    public sealed class PoseSnapshot
    {
        readonly Vector3[] positions = new Vector3[(int)Bone.LastBone];
        readonly bool[] present = new bool[(int)Bone.LastBone];

        public void Clear() => System.Array.Clear(present,0,present.Length);
        public void Set(Bone bone, Vector3 position)
        {
            positions[(int)bone] = position;
            present[(int)bone] = position.sqrMagnitude < float.PositiveInfinity;
        }

        public bool TryGet(Bone bone, out Vector3 position)
        {
            position = positions[(int)bone];
            return present[(int)bone];
        }

        internal bool Read(Measurement point, out Vector3 value)
        {
            value = default;
            if (!TryGet(point.Joint,out var joint) || !TryGet(point.Reference,out var origin) ||
                !TryGet(point.End,out var end)) return false;
            value = Vector3.Lerp(joint,end,point.Fraction) - origin;
            return value.sqrMagnitude < float.PositiveInfinity;
        }

        internal bool Reference(out Quaternion toBody, out float scale)
        {
            toBody = default;
            scale = 0;
            if (!TryGet(Bone.Hips,out var hips) || !TryGet(Bone.Chest,out var chest) ||
                !TryGet(Bone.LeftUpperLeg,out var left) || !TryGet(Bone.RightUpperLeg,out var right) ||
                !TryGet(Bone.LeftLowerLeg,out var lk) || !TryGet(Bone.RightLowerLeg,out var rk) ||
                !TryGet(Bone.LeftFoot,out var lf) || !TryGet(Bone.RightFoot,out var rf)) return false;
            if (!TryGet(Bone.Neck,out var neck))
            {
                if (!TryGet(Bone.LeftUpperArm,out var la) || !TryGet(Bone.RightUpperArm,out var ra)) return false;
                neck = .5f*(la+ra);
            }
            scale = Vector3.Distance(hips,neck) + .5f*(Vector3.Distance(left,lk)+Vector3.Distance(lk,lf)+
                Vector3.Distance(right,rk)+Vector3.Distance(rk,rf));
            var trunk = (chest-hips).normalized;
            var lateral = (right-left).normalized;
            if (!(scale>1e-6f && scale<float.PositiveInfinity && Vector3.Cross(trunk,lateral).sqrMagnitude>1e-8f))
                return false;
            toBody = Quaternion.Inverse(Quaternion.LookRotation(trunk,lateral));
            return true;
        }
    }
}
