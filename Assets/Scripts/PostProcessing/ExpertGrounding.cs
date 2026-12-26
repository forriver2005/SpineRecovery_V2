using System;
using UnityEngine;

// Calibrate the floor once, then ground the actual skin after FK.
internal sealed class ExpertGrounding : IDisposable
{
    private readonly SmplVrmSkinTransfer transfer;
    private readonly Transform display;
    private readonly AutoGroundRootFromAvatar floor;
    private readonly CoachAvatarVisual.GroundSampler sampler;
    private readonly Quaternion correction;
    private readonly ActionPostProcessor action;
    internal SmplVrmSkinTransfer Transfer => transfer;
    internal Vector3 LocalUp => Quaternion.Inverse(transfer.Skin.transform.rotation) * Up;
    internal HipThrustHoldGeometry.TargetPose BridgeRest => (action as P11HipThrust)?.Rest ?? default;
    internal SideBridgeRetarget SideWave { get; }
    readonly float? sideWaistRest;
    float? sideExcursion;
    internal float? WaistExcursion => SideWave != null ? sideExcursion : (action as P11HipThrust)?.Excursion;
    internal int PoseFrame { get; private set; }
    internal float PoseSeconds { get; private set; }
    // Keep the caller's raw rotations intact throughout avatar transfer.
    private readonly Quaternion[] groundedPose = new Quaternion[24];

    internal Vector3 Up => display != null ? display.up : Vector3.up;
    internal Vector3 Origin => display != null ? display.position :
        Vector3.up * (floor != null ? floor.FloorHeight : 0f);
    internal Quaternion Correction => correction;
    internal float LastShift { get; private set; }

    internal ExpertGrounding(Animator avatar, SmplVrmSkinTransfer target, string protocol, Quaternion[] neutral,
        float? waistRest = null, float[] trackerRest = null)
    {
        transfer = target;
        display = avatar.GetComponentInParent<ViewFollowGroup>(true)?.transform;
        floor = avatar.GetComponentInParent<AutoGroundRootFromAvatar>(true);
        action = ActionPostProcessor.Create(protocol, avatar, transfer, neutral, waistRest);
        SideWave = (action as P08SideBridgeLeft)?.Motion ?? (action as P09SideBridgeRight)?.Motion;
        sideWaistRest = waistRest;
        transfer.Apply(action?.CalibrationPose(neutral) ?? neutral, Vector3.zero, action?.FixedHips);
        var skin = transfer.Skin;
        var basis = skin.transform.rotation;
        var normal = GroundPlane.Fit(avatar, skin, protocol, Up);
        correction = Quaternion.Inverse(basis) * Quaternion.FromToRotation(normal, Up) * basis;
        sampler = new CoachAvatarVisual.GroundSampler(skin);
        PrepareGroundedPose(neutral);
        action?.Calibrate(this, groundedPose, trackerRest);
    }

    private readonly Quaternion[] beforeContact = new Quaternion[24];
    private readonly Quaternion[] displayGlobal = new Quaternion[24];
    private Quaternion meshBasis;

    internal void CopyDisplayPose(float[] values)
    {
        var shift = transfer.DisplayTranslation();
        if (action is P07LyingCat)
            transfer.ContactRotations(meshBasis, beforeContact, displayGlobal);
        values[0] = shift.x;
        values[1] = shift.y;
        values[2] = shift.z;
        for (int i = 0; i < groundedPose.Length; i++)
        {
            var q = action is P07LyingCat
                ? transfer.LocalFromGlobal(displayGlobal, i) : groundedPose[i].normalized;
            int offset = 3 + i * 4;
            values[offset] = q.x;
            values[offset + 1] = q.y;
            values[offset + 2] = q.z;
            values[offset + 3] = q.w;
        }
    }

    internal void Apply(Quaternion[] pose, float seconds = 1f / 30f, float? waistTilt = null,
        float[] trackers = null)
    {
        // The calibrated frame is shared by every protocol. Local joint rules
        // run before the root basis changes, contact rules run in floor axes.
        pose = action?.LocalPose(pose, seconds, waistTilt, trackers) ?? pose;
        if (SideWave != null) sideExcursion = waistTilt - sideWaistRest;
        PoseFrame++;
        PoseSeconds = seconds;
        PrepareGroundedPose(pose);
        action?.GroundedPose(groundedPose, seconds, trackers);
        action?.Restore();
        transfer.Apply(groundedPose, Vector3.zero, action?.FixedHips);
        Vector3 up = Up;
        if (action is P07LyingCat) meshBasis = transfer.BeforeContact(beforeContact);
        action?.AfterTransfer(transfer, up);
        float height = sampler.Height(Origin, up);
        if (float.IsInfinity(height) || float.IsNaN(height)) return;
        LastShift = -height;
        transfer.ShiftRoot(up * LastShift);
    }

    private void PrepareGroundedPose(Quaternion[] pose)
    {
        Array.Copy(pose, groundedPose, groundedPose.Length);
        groundedPose[0] = correction * pose[0];
    }

    public void Dispose()
    {
        action?.Restore();
        sampler.Dispose();
    }

    // Mean of the last half-second of accepted hold frames, with hemisphere
    // correction for equivalent q and -q. Reuse this pose after a scene change.
    internal static Quaternion[] Reference(System.Collections.Generic.IEnumerable<Quaternion[]> hold, Quaternion[] first)
    {
        var result = new Quaternion[first.Length];
        int count = 0;
        foreach (var pose in hold)
        {
            if (Quaternion.Angle(pose[0], first[0]) > 20f) continue;
            count++;
            for (int j=0; j<result.Length; j++)
            {
                var q = pose[j];
                float sign = Quaternion.Dot(q, first[j]) < 0f ? -1f : 1f;
                for (int k=0; k<4; k++) result[j][k] += sign * q[k];
            }
        }
        if (count == 0) return (Quaternion[])first.Clone();
        for (int j=0; j<result.Length; j++) result[j] = result[j].normalized;
        return result;
    }
}
