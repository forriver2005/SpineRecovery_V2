#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
internal static class CoachPreparationPreview
{
    private static GameObject model;
    private static Material[] materials;

    static CoachPreparationPreview()
    {
        if (Application.isBatchMode) return;
        EditorApplication.delayCall += Show;
        EditorSceneManager.activeSceneChangedInEditMode += (_, _) => EditorApplication.delayCall += Show;
        EditorApplication.playModeStateChanged += state =>
        {
            if (state == PlayModeStateChange.ExitingEditMode) Clear();
            if (state == PlayModeStateChange.EnteredEditMode) Show();
        };
        AssemblyReloadEvents.beforeAssemblyReload += Clear;
    }

    private static void Show()
    {
        Clear();
        Scene scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlayingOrWillChangePlaymode || !scene.isLoaded ||
            !PracticeSessionController.IsCurrentCoachScene(scene.name)) return;

        Camera camera = Camera.main;
        if (camera == null || camera.gameObject.scene != scene) return;
        var profile = LumbarCoachMode.ForScene(scene.name);
        var motion = profile != null ? LumbarCoachMode.LoadPracticePackage(profile) :
            RecordedAlternatingCoachMode.IsRecordedScene(scene.name)
                ? RecordedAlternatingCoachMode.LoadPracticePackage(scene.name)
                : HipThrustCoachMode.LoadPracticePackage();
        if (motion == null) return;

        // Pose a temporary instance of the selected coach. The scene rigs drive scoring in Play mode.
        string path = CoachAvatarPicker.ModelPaths[CoachAvatarPicker.Selection];
        model = Object.Instantiate(Resources.Load<GameObject>(path));
        model.hideFlags = HideFlags.HideAndDontSave;
        materials = CoachAvatarVisual.ApplyStudioMaterials(model);
        var animator = model.GetComponent<Animator>();
        using (var backend = new KeyframeCoachMotionBackend(animator, motion))
            backend.ReturnIdle();

        // Use the same original rig as the lesson without posing the saved scene objects.
        var reference = Object.Instantiate(Resources.Load<GameObject>("ReplayAvatars/female"));
        try
        {
            var source = reference.GetComponent<Animator>();
            if (CoachingActionLibrary.TryGetPracticeViewDirection(source, motion, out var view) &&
                PracticeSessionController.TryGetBodyHeadwardDirection(source, out var target) &&
                PracticeSessionController.TryGetBodyHeadwardDirection(animator, out var actual) &&
                PracticeSessionController.TryCalculateYawAlignmentDegrees(actual, target, Vector3.up, out float yaw))
                model.transform.rotation = Quaternion.Inverse(Quaternion.LookRotation(-view, Vector3.up)) *
                    Quaternion.AngleAxis(yaw, Vector3.up) * model.transform.rotation;
        }
        finally { Object.DestroyImmediate(reference); }

        // Fit the posed mesh rather than the imported T-pose bounds. Keep the scene camera untouched.
        var bounds = new Bounds(animator.GetBoneTransform(HumanBodyBones.Hips).position, Vector3.zero);
        var mesh = new Mesh();
        foreach (var renderer in model.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            renderer.BakeMesh(mesh, true);
            foreach (var vertex in mesh.vertices)
                bounds.Encapsulate(renderer.transform.TransformPoint(vertex));
        }
        Object.DestroyImmediate(mesh);
        Vector3 extent = bounds.extents;
        float distance = extent.z + 1.2f * Mathf.Max(extent.y, extent.x / camera.aspect) /
            Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * 0.5f);
        Vector3 offset = model.transform.position - bounds.center + Vector3.forward * distance;
        model.transform.SetPositionAndRotation(camera.transform.TransformPoint(offset),
            camera.transform.rotation * model.transform.rotation);
    }

    private static void Clear()
    {
        if (model != null) Object.DestroyImmediate(model);
        if (materials == null) return;
        foreach (var material in materials) Object.DestroyImmediate(material);
        materials = null;
    }
}
#endif
