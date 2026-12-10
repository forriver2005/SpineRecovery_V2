using System.Collections.Generic;
using System.Linq;
using UnityEngine;

// Mirror after the original coach, preview samplers and practice display rotation.
[DefaultExecutionOrder(21000)]
internal sealed class CoachAvatarVisual : MonoBehaviour
{
    private static readonly HumanBodyBones[] SupportBones =
    {
        HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.Head,
        HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm,
        HumanBodyBones.LeftHand, HumanBodyBones.RightHand,
        HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg,
        HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot,
        HumanBodyBones.LeftToes, HumanBodyBones.RightToes
    };

    private Material[] studioMaterials;
    private Animator source;
    private Animator visual;
    private SkinnedMeshRenderer[] sourceMeshes;
    private Transform[] sourceSupport;
    private Transform[] visualSupport;
    private Transform sourceTorso;
    private Transform visualTorso;
    private HumanPoseHandler sourcePose;
    private HumanPoseHandler visualPose;
    private HumanPose pose;
    private float scaleRatio;
    private AnimatorCullingMode originalCulling;

    internal static Animator VisibleAnimator(Animator sourceAnimator)
    {
        var display = sourceAnimator.GetComponent<CoachAvatarVisual>();
        return display != null && display.visual != null ? display.visual : sourceAnimator;
    }

    internal void Initialize(Animator animator)
    {
        source = animator;
        sourceMeshes = source.GetComponentsInChildren<SkinnedMeshRenderer>(true)
            .Where(mesh => !mesh.forceRenderingOff).ToArray();
        sourceSupport = SupportBones.Select(source.GetBoneTransform).ToArray();
        sourceTorso = source.GetBoneTransform(HumanBodyBones.UpperChest) ?? sourceSupport[2];
    }

    internal void SetModel(GameObject prefab)
    {
        bool wasReplacing = visual != null;
        if (visual != null)
        {
            visual.gameObject.SetActive(false);
            Destroy(visual.gameObject);
            ReleaseStudioMaterials();
            visualPose.Dispose();
            visual = null;
            visualPose = null;
        }
        foreach (var mesh in sourceMeshes) mesh.forceRenderingOff = prefab != null;
        if (prefab == null)
        {
            if (wasReplacing) source.cullingMode = originalCulling;
            return;
        }
        if (!wasReplacing) originalCulling = source.cullingMode;
        source.cullingMode = AnimatorCullingMode.AlwaysAnimate;

        // Keep this a sibling so score, replay, camera framing and label queries on
        // the original rig keep finding the same bones and renderers.
        GameObject model = Instantiate(prefab, transform.parent, false);
        model.name = prefab.name.Substring(prefab.name.IndexOf('_') + 1);
        visual = model.GetComponent<Animator>();
        visual.enabled = false;
        int layer = sourceMeshes.Length > 0 ? sourceMeshes[0].gameObject.layer : gameObject.layer;
        foreach (var child in model.GetComponentsInChildren<Transform>(true)) child.gameObject.layer = layer;
        studioMaterials = ApplyStudioMaterials(model);
        model.transform.localScale = transform.localScale;
        scaleRatio = LegLength(source) / LegLength(visual);
        visualSupport = SupportBones.Select(visual.GetBoneTransform).ToArray();
        visualTorso = visual.GetBoneTransform(HumanBodyBones.UpperChest) ?? visualSupport[2];
        sourcePose ??= new HumanPoseHandler(source.avatar, transform);
        visualPose = new HumanPoseHandler(visual.avatar, visual.transform);
        LateUpdate();
    }

    private static Material[] ApplyStudioMaterials(GameObject model)
    {
        var shader = Resources.Load<Shader>("CoachAvatars/CoachStudio");
        var replacements = new Dictionary<Material, Material>();
        foreach (var mesh in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            var slots = mesh.sharedMaterials;
            for (int i = 0; i < slots.Length; i++)
            {
                var original = slots[i];
                // Keep the VRM's transparent cornea and its original blend mode.
                if (original.GetTag("RenderType", false) != "Opaque") continue;
                if (!replacements.TryGetValue(original, out var studio))
                {
                    studio = new Material(shader);
                    studio.CopyPropertiesFromMaterial(original);
                    replacements.Add(original, studio);
                }
                slots[i] = studio;
            }
            mesh.sharedMaterials = slots;
        }
        return replacements.Values.ToArray();
    }

    private void ReleaseStudioMaterials()
    {
        if (studioMaterials == null) return;
        foreach (var material in studioMaterials) Destroy(material);
        studioMaterials = null;
    }

    private static float LegLength(Animator animator)
    {
        Vector3 hip = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg).position;
        Vector3 knee = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg).position;
        Vector3 foot = animator.GetBoneTransform(HumanBodyBones.LeftFoot).position;
        return Vector3.Distance(hip, knee) + Vector3.Distance(knee, foot);
    }

    private void LateUpdate()
    {
        SyncPose();
    }

    internal void SyncPose()
    {
        if (visual == null) return;
        bool visible = source.gameObject.activeInHierarchy &&
            System.Array.Exists(sourceMeshes, mesh => mesh.enabled && mesh.gameObject.activeInHierarchy);
        visual.gameObject.SetActive(visible);
        if (!visible) return;

        Transform root = visual.transform;
        if (root.parent != transform.parent) root.SetParent(transform.parent, false);
        root.SetLocalPositionAndRotation(transform.localPosition, transform.localRotation);
        root.localScale = transform.localScale * scaleRatio;

        sourcePose.GetHumanPose(ref pose);
        // GetHumanPose reports world-space body coordinates, while SetHumanPose
        // takes coordinates relative to the target avatar's root.
        pose.bodyPosition = transform.InverseTransformPoint(pose.bodyPosition * source.humanScale) / source.humanScale;
        pose.bodyRotation = Quaternion.Inverse(transform.rotation) * pose.bodyRotation;
        visualPose.SetHumanPose(ref pose);

        Vector3 up = transform.up;
        // Humanoid retargeting can skew the horizontal trunk axis on a different
        // rig. Preserve the source heading before anchoring hips and floor.
        Vector3 sourceHeadward = sourceTorso.position - sourceSupport[0].position;
        Vector3 visualHeadward = visualTorso.position - visualSupport[0].position;
        Vector3 sourceHeading = Vector3.ProjectOnPlane(sourceHeadward, up);
        Vector3 visualHeading = Vector3.ProjectOnPlane(visualHeadward, up);
        if (sourceHeading.sqrMagnitude > sourceHeadward.sqrMagnitude * .4f &&
            visualHeading.sqrMagnitude > visualHeadward.sqrMagnitude * .4f)
        {
            root.rotation = Quaternion.AngleAxis(
                Vector3.SignedAngle(visualHeading, sourceHeading, up), up) * root.rotation;
        }
        Vector3 hipOffset = sourceSupport[0].position - visualSupport[0].position;
        root.position += Vector3.ProjectOnPlane(hipOffset, up) +
            up * (LowestPoint(sourceSupport, up) - LowestPoint(visualSupport, up));
    }

    private static float LowestPoint(Transform[] bones, Vector3 up)
    {
        float height = float.PositiveInfinity;
        foreach (var bone in bones)
            if (bone != null) height = Mathf.Min(height, Vector3.Dot(bone.position, up));
        return height;
    }

    private void OnDisable()
    {
        if (visual != null) visual.gameObject.SetActive(false);
    }

    private void OnDestroy()
    {
        if (visual != null) Destroy(visual.gameObject);
        visualPose?.Dispose();
        ReleaseStudioMaterials();
        sourcePose?.Dispose();
    }
}
