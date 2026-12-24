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
    private HumanPose preparationPose;
    private float preparationHip;
    private GroundSampler visualGround;
    internal float PracticeFloor { get; private set; }

    // BakeMesh(true) returns renderer-local vertices. Reuse the buffers and
    // project directly onto the floor normal, without transforming every point.
    internal sealed class GroundSampler : System.IDisposable
    {
        private readonly SkinnedMeshRenderer[] skins;
        private readonly Mesh mesh = new Mesh();
        private readonly List<Vector3> vertices = new List<Vector3>();
        private readonly bool includeHidden;

        // Some games hide the patient mesh while continuing to score its pose.
        internal GroundSampler(SkinnedMeshRenderer patient)
        {
            skins = new[] { patient };
            includeHidden = true;
            mesh.MarkDynamic();
        }

        internal GroundSampler(Animator animator)
        {
            skins = animator.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            mesh.MarkDynamic();
        }

        internal float Height(Vector3 origin, Vector3 up)
        {
            float lowest = float.PositiveInfinity;
            foreach (var skin in skins)
            {
                if (!skin || (!includeHidden && (!skin.enabled || skin.forceRenderingOff))) continue;
                skin.BakeMesh(mesh, true);
                var matrix = skin.transform.localToWorldMatrix;
                Vector3 normal = matrix.transpose.MultiplyVector(up);
                float offset = Vector3.Dot(skin.transform.position - origin, up);
                // Most practice skins have local Y parallel to the floor normal.
                // In that case the native minimum is exact, even for a bent pose.
                if (normal.y > 0f && normal.x * normal.x + normal.z * normal.z < 1e-10f * normal.y * normal.y)
                {
                    mesh.RecalculateBounds();
                    lowest = Mathf.Min(lowest, mesh.bounds.min.y * normal.y + offset);
                    continue;
                }
                mesh.GetVertices(vertices);
                float min = float.PositiveInfinity;
                for (int i = 0; i < vertices.Count; i++)
                    min = Mathf.Min(min, Vector3.Dot(vertices[i], normal));
                lowest = Mathf.Min(lowest, min + offset);
            }
            return lowest;
        }

        public void Dispose()
        {
            if (Application.isPlaying) Object.Destroy(mesh);
            else Object.DestroyImmediate(mesh);
        }
    }

    internal void CapturePreparation(CoachMotionFrame frame)
    {
        frame.ApplyTo(ref preparationPose);
        Vector3 up = transform.parent.up;
        preparationHip = Vector3.Dot(sourceSupport[0].position - transform.parent.position, up);
        PracticeFloor = LowestPoint(sourceSupport, up) - Vector3.Dot(transform.parent.position, up);
        if (visual != null) MatchPreparationHeight();
    }

    private void MatchPreparationHeight()
    {
        visualGround?.Dispose();
        visualGround = new GroundSampler(visual);
        visual.transform.localScale = transform.localScale * scaleRatio;
        visualPose.SetHumanPose(ref preparationPose);
        float bottom = visualGround.Height(visualSupport[0].position, visual.transform.up);
        if (!float.IsInfinity(bottom)) PracticeFloor = preparationHip + bottom;
    }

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
        // Keep the pose driver running but hidden even during the first async load.
        foreach (var mesh in sourceMeshes) mesh.forceRenderingOff = true;
        source.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        sourceSupport = SupportBones.Select(source.GetBoneTransform).ToArray();
        sourceTorso = source.GetBoneTransform(HumanBodyBones.UpperChest) ?? sourceSupport[2];
    }

    internal void SetModel(GameObject prefab)
    {
        if (visual != null)
        {
            visual.gameObject.SetActive(false);
            Destroy(visual.gameObject);
            ReleaseStudioMaterials();
            visualPose.Dispose();
            visual = null;
            visualPose = null;
        }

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
        if (preparationPose.muscles != null) MatchPreparationHeight();
        LateUpdate();
    }

    internal static Material[] ApplyStudioMaterials(GameObject model)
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
        if (preparationPose.muscles != null)
        {
            // On the practice rig GetHumanPose includes the root's local transform,
            // not the camera-facing parent. Never undo its pitch a second time.
            Quaternion inverse = Quaternion.Inverse(transform.localRotation);
            pose.bodyPosition = inverse * (pose.bodyPosition - transform.localPosition / source.humanScale);
            pose.bodyRotation = inverse * pose.bodyRotation;
        }
        else
        {
            pose.bodyPosition = transform.InverseTransformPoint(pose.bodyPosition * source.humanScale) / source.humanScale;
            pose.bodyRotation = Quaternion.Inverse(transform.rotation) * pose.bodyRotation;
        }
        visualPose.SetHumanPose(ref pose);
        if (TrainingActionCatalog.LessonForScene(gameObject.scene.name) == TrainingActionCatalog.SpineRelax)
            SpineRecovery.App.RelaxPosePreview.FitRecordedGrip(visual);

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
        float lift = visualGround != null
            ? PracticeFloor - visualGround.Height(transform.parent.position, up)
            : LowestPoint(sourceSupport, up) - LowestPoint(visualSupport, up);
        if (!float.IsInfinity(lift))
            root.position += Vector3.ProjectOnPlane(hipOffset, up) + up * lift;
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
        visualGround?.Dispose();
        visualPose?.Dispose();
        ReleaseStudioMaterials();
        sourcePose?.Dispose();
    }
}
