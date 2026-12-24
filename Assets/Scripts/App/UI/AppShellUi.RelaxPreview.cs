using UnityEngine;

namespace SpineRecovery.App
{
    public sealed partial class AppShellUi
    {
        private void ShowRelaxPreview()
        {
            HideAppShell();
            EnsureEventSystem();
            // Loading the next item releases the scene-local camera, UI and avatar together.
            BuildRelaxPreview(new GameObject("SpineRelaxPreview").transform, bootstrap.Training);
        }

        private static void BuildRelaxPreview(Transform root, TrainingSessionService training)
        {
            var canvas = CreateCanvas(root);
            var content = canvas.transform;
            var title = CreateLabel(content, training.PreviewName, Vector2.zero, 36);
            title.fontStyle = FontStyle.Bold;
            if (training.IsRelaxFollow) title.rectTransform.sizeDelta = new Vector2(840, 88);
            title.rectTransform.anchorMin = title.rectTransform.anchorMax = new Vector2(.5f, .9f);
            var caption = CreateLabel(content, "模型预览 · 不计次、不评分", Vector2.zero, 23);
            caption.color = QuestionnaireUi.Muted;
            caption.rectTransform.anchorMin = caption.rectTransform.anchorMax = new Vector2(.5f, .84f);
            var next = CreateButton(content, training.IsRelaxFollow ? "跳过动作" : training.HasNextPreviewSide ? "继续右侧" :
                training.HasNextPrescriptionItem ? "继续下一动作" : "结束预览",
                Vector2.zero, training.ContinueRelaxPreview, 460, 100);
            var buttonRect = (RectTransform)next.transform;
            buttonRect.anchorMin = buttonRect.anchorMax = new Vector2(.5f, .11f);
            next.onClick.AddListener(() => next.interactable = false);

            var camera = new GameObject("PreviewCamera").AddComponent<Camera>();
            camera.transform.SetParent(root, false);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = QuestionnaireUi.PageBackground;
            camera.orthographic = true;
            var prefab = Resources.Load<GameObject>(training.CurrentPlan.gender == "male"
                ? "ReplayAvatars/male" : "ReplayAvatars/female");
            if (prefab == null)
            {
                caption.text = "模型暂时无法显示";
                return;
            }
            var avatar = Instantiate(prefab, root, false);
            avatar.SetActive(true);
            var renderers = avatar.GetComponentsInChildren<SkinnedMeshRenderer>();
            if (renderers.Length == 0)
            {
                caption.text = "模型暂时无法显示";
                return;
            }
            var bounds = renderers[0].bounds;
            foreach (var renderer in renderers) bounds.Encapsulate(renderer.bounds);
            var view = Quaternion.Euler(0f, 160f, 0f);
            camera.transform.SetPositionAndRotation(bounds.center - view * Vector3.forward * (bounds.size.magnitude + 1f), view);
            // Use the portrait aspect even while rotating out of the previous landscape game.
            float aspect = (float)Mathf.Min(Screen.width, Screen.height) / Mathf.Max(1, Screen.width, Screen.height);
            camera.orthographicSize = Mathf.Max(bounds.extents.y / .62f,
                (bounds.extents.x + .35f * bounds.extents.z) / Mathf.Max(.3f, .9f * aspect));
            var light = new GameObject("PreviewLight").AddComponent<Light>();
            light.transform.SetParent(root, false);
            light.type = LightType.Directional;
            light.transform.rotation = view * Quaternion.Euler(30f, -25f, 0f);

            var target = avatar.GetComponentInChildren<Animator>();
            if (target == null || !target.isHuman)
            {
                caption.text = "预览角色无法接收实时姿态";
                return;
            }
            foreach (var renderer in renderers) renderer.updateWhenOffscreen = true;
            var input = new GameObject("Preview patient input");
            input.SetActive(false);
            input.transform.SetParent(root, false);
            input.AddComponent<uOSC.uOscServer>().UseLoopbackInput(FiveImuVmcSession.Port);
            input.AddComponent<EVMC4U.ExternalReceiver>().Model = target.gameObject;
            var font = Resources.Load<TMPro.TMP_FontAsset>("CoachFlow/SourceHanSansSC-Heavy SDF");
            var phase = TutorialUI.Text(content, font, "", Vector2.zero, new Vector2(850, 56), 32);
            var hint = TutorialUI.Text(content, font, "", Vector2.zero, new Vector2(850, 90), 29);
            phase.color = QuestionnaireUi.Accent;
            hint.color = title.color;
            phase.rectTransform.anchorMin = phase.rectTransform.anchorMax = new Vector2(.5f, .78f);
            hint.rectTransform.anchorMin = hint.rectTransform.anchorMax = new Vector2(.5f, .73f);
            var preview = input.AddComponent<RelaxPosePreview>();
            var retry = CreateButton(content, "重新校准", Vector2.zero, preview.Prepare, 360, 84, secondary: true);
            var rect = (RectTransform)retry.transform;
            rect.anchorMin = rect.anchorMax = new Vector2(.5f, .19f);
            retry.gameObject.SetActive(false);
            preview.Configure(target, camera, light, phase, hint, retry, next, training);
            caption.text = training.IsRelaxFollow ? $"自主跟练 · {training.PreviewDose} · 不评分"
                : $"v2 · {training.PreviewDose} · 不计次、不评分";
            if (Application.isPlaying && FindObjectOfType<AudioListener>() == null)
                camera.gameObject.AddComponent<AudioListener>();
            input.SetActive(true);
        }
    }
}
