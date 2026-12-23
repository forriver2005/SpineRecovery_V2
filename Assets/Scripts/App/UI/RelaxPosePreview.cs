using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SpineRecovery.App
{
    // Only the model preview view creates this component. Other AppShell pages stay offline.
    internal sealed class RelaxPosePreview : MonoBehaviour
    {
        private Animator avatar;
        private Camera view;
        private Light keyLight;
        private TMP_Text phase, hint;
        private Button retryButton;
        private Action retry;
        private bool live;
        private FiveImuVmcSession source;

        internal void Configure(Animator target, Camera camera, Light light, TMP_Text status, TMP_Text detail, Button retryControl)
        {
            avatar = target;
            view = camera;
            keyLight = light;
            phase = status;
            hint = detail;
            retryButton = retryControl;
        }

        // Start runs after the scene-loaded handlers have registered the new pose target.
        private void Start() => Prepare();

        internal void Prepare()
        {
            if (retry != null) { retry(); return; }
            live = false;
            source = FiveImuVmcSession.ForScene(gameObject.scene);
            if (source == null || !source.TryBindReceiver())
            {
                phase.text = "实时姿态未就绪";
                hint.text = "请重新校准";
                retryButton.gameObject.SetActive(true);
                return;
            }
            var selected = FiveImuVmcSession.ActionForScene(gameObject.scene.name);
            CoachCalibrationPanel.Prepare(this, source, selected, phase, hint, action =>
            {
                retry = action;
                retryButton.gameObject.SetActive(action != null);
            }, () =>
            {
                FrameSupinePose();
                hint.text = PrescriptionSequence.PreviewHint(selected) ?? "";
                live = true;
                retryButton.gameObject.SetActive(true);
            });
        }

        private void Update()
        {
            if (live) phase.text = source.HasAppliedPose ? "实时跟随中" : "等待传感器数据";
        }

        // Frame the calibrated body once, so the camera stays still during the curl.
        private void FrameSupinePose()
        {
            Vector3 Bone(HumanBodyBones bone) => avatar.GetBoneTransform(bone).position;
            Vector3 hips = Bone(HumanBodyBones.Hips);
            Vector3 head = Bone(HumanBodyBones.Head);
            Vector3 across = Bone(HumanBodyBones.LeftUpperArm) - Bone(HumanBodyBones.RightUpperArm);
            Vector3 forward = Vector3.ProjectOnPlane(across, Vector3.up).normalized;
            if (forward.sqrMagnitude < .5f || Mathf.Abs(across.normalized.y) > .7f)
                forward = Vector3.Cross(Vector3.up, head - hips).normalized;
            if (forward.sqrMagnitude < .5f) forward = Vector3.forward;
            Quaternion angle = Quaternion.LookRotation(forward, Vector3.up) * Quaternion.Euler(18f, 18f, 0f);
            float radius = Vector3.Distance(hips, head);
            Vector3 center = hips + Vector3.up * (.27f * radius);
            view.transform.SetPositionAndRotation(center - angle * Vector3.forward * (4f * radius + 1f), angle);
            view.orthographicSize = 1.65f * radius / Mathf.Clamp(view.aspect, .3f, 1f);
            keyLight.transform.rotation = angle * Quaternion.Euler(30f, -25f, 0f);
        }
    }
}
