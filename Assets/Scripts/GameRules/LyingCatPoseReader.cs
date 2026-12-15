using UnityEngine;

/// <summary>Read-only Humanoid muscle measurement; never writes a tracked pose.</summary>
public sealed class LyingCatPoseReader : MonoBehaviour
{
    private HumanPoseHandler handler;
    private Avatar avatar;
    private HumanPose pose;
    public bool Read(Animator animator, out HumanPose result)
    {
        if (handler == null || avatar != animator.avatar)
        {
            handler?.Dispose();
            avatar = animator.avatar;
            handler = new HumanPoseHandler(avatar, animator.transform);
        }
        handler.GetHumanPose(ref pose);
        result = pose;
        return result.muscles != null && result.muscles.Length == HumanTrait.MuscleCount;
    }
    private void OnDestroy() { handler?.Dispose(); handler = null; }
}

// Compare sagittal motion with the recorded direction. Projection avoids dividing by
// the excursion of an individual joint when that joint barely moved in a clip.
internal static class TorsoProgress
{
    public static readonly int Spine = System.Array.IndexOf(HumanTrait.MuscleName, "Spine Front-Back");
    public static readonly int Chest = System.Array.IndexOf(HumanTrait.MuscleName, "Chest Front-Back");

    public static bool HasFlexionRange(float spine, float chest) =>
        spine * spine + chest * chest > .0001f;

    public static float Flexion(float spine, float chest, float spineRange, float chestRange)
    {
        float norm = .45f * spineRange * spineRange + .30f * chestRange * chestRange;
        return norm > .00003f ? (.45f * spine * spineRange + .30f * chest * chestRange) / norm : 0f;
    }
}
