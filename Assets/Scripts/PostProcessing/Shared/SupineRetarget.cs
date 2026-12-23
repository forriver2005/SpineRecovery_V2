using UnityEngine;

internal abstract class SupineRetarget : PreviewRetarget
{
    protected void AnchorSupports(Quaternion[] pose, float[] trackers, float confidence,
        bool handsDown, bool march = false)
    {
        rig.CalculatePose(pose);
        for (int i = 0; i < 2; i++)
        {
            // Feet stay planted during both curls. In P17 release each foot
            // independently as soon as that shin starts to rise.
            if (Motion(trackers, 2+i, out _, out float shin))
            {
                float contact = confidence * Mathf.InverseLerp(march ? 22f : 18f, 5f, shin);
                var hip = rig.Joint(1+i);
                var point = feet[i].At(rig);
                var target = feet[i].start + up * (floor - Height(feet[i].start));
                var swing = Quaternion.FromToRotation(point - hip, target - hip);
                Rotate(pose, 1+i, 0, Quaternion.RotateTowards(Quaternion.identity, swing, 10f), contact);
            }

            if (!handsDown || !Motion(trackers, i, out _, out float wrist)) continue;
            int arm = 16+i;
            var shoulder = rig.Joint(arm);
            var hand = hands[i].At(rig);
            float hold = confidence * Mathf.InverseLerp(22f, 6f, wrist);
            var palm = hands[i].start + up * (floor - Height(hands[i].start));
            var reach = Quaternion.FromToRotation(hand - shoulder, palm - shoulder);
            Rotate(pose, arm, 13+i, Quaternion.RotateTowards(Quaternion.identity, reach, 16f), hold);
        }
    }
}
