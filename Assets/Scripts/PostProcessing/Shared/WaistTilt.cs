using UnityEngine;

// Shared calibrated waist input for bridges and lying cat.
internal static class WaistTilt
{
    internal static float? Tilt(FiveImuVmcSession.Frame frame)
    {
        if (frame.protocolId is not ("P11" or "P07" or "P08" or "P09") || frame.layout != "wrists_shanks_waist" ||
            frame.trackerRotations?.Length != 20) return null;
        var q = frame.trackerRotations;
        var waist = new Quaternion(q[16], q[17], q[18], q[19]);
        float norm = Quaternion.Dot(waist, waist);
        if (!(norm > .8f && norm < 1.2f)) return null;
        return -Mathf.Asin(Mathf.Clamp((waist.normalized * Vector3.up).y, -1f, 1f)) * Mathf.Rad2Deg;
    }

    internal static float? Reference(System.Collections.Generic.IEnumerable<float?> hold)
    {
        int count = 0;
        float min = 90f, max = -90f, sum = 0;
        foreach (var sample in hold)
        {
            if (!sample.HasValue) continue;
            min = Mathf.Min(min, sample.Value);
            max = Mathf.Max(max, sample.Value);
            sum += sample.Value;
            count++;
        }
        if (count < 6 || max - min > 6f || Mathf.Abs(sum / count) > 35f) return null;
        return sum / count;
    }
}
