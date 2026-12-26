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
        private Button retryButton, nextButton;
        private TrainingSessionService training;
        private CoachLessonData.Phase followTarget;
        private SpineFlowTrainingVolume volume;
        private readonly RecordedThresholdPose followPose = new RecordedThresholdPose(ActionThresholds.Relax);
        private bool framed, ready, hugging;
        private int completed;
        private float elapsed, restRemaining;
        private Action retry;
        private bool live;
        private FiveImuVmcSession source;
        private KeyframeCoachMotionBackend demonstration;
        private Animator coach;
        private AudioSource demoVoice;
        private enum Cue { Ready, DrawIn, Hold, Return }
        private Cue cue;
        private Material[] coachMaterials;
        private Pose patientCamera;
        private float patientSize;
        private Quaternion patientLight;

        internal void Configure(Animator target, Camera camera, Light light, TMP_Text status, TMP_Text detail,
            Button retryControl, Button next, TrainingSessionService service)
        {
            avatar = target;
            view = camera;
            keyLight = light;
            phase = status;
            hint = detail;
            retryButton = retryControl;
            nextButton = next;
            training = service;
        }

        // Start runs after the scene-loaded handlers have registered the new pose target.
        private void Start()
        {
            if (training.IsRelaxFollow)
            {
                volume = SpineFlowTrainingSession.GetPlannedTrainingVolume("game", 1, 1);
                followTarget = CoachLessonData.Load("P16").lesson.phases[0];
                source = FiveImuVmcSession.ForScene(gameObject.scene);
                if (ShowDemonstration()) return;
                if (source != null && source.TryBindReceiver() && FiveImuVmcSession.HasCalibration(gameObject.scene))
                {
                    live = true;
                    retryButton.gameObject.SetActive(true);
                    return;
                }
            }
            else if (FiveImuVmcSession.ActionForScene(gameObject.scene.name) == "spine_relax" && ShowDemonstration()) return;
            Prepare();
        }

        private bool ShowDemonstration()
        {
            var motion = Resources.Load<TextAsset>(training.IsRelaxFollow ? "CoachMotions/P16.game" : "CoachMotions/P16.motion");
            if (motion == null) return false;
            CoachMotionPackage package;
            try { package = CoachLessonData.ReadRecording(motion); }
            catch (Exception e) when (e is ArgumentException || e is System.IO.InvalidDataException)
            {
                Debug.LogError($"[CoachLesson] P16: {e.Message}");
                return false;
            }
            // Keep model input bound to the patient throughout the coach-only preview.
            var prefab = Resources.Load<GameObject>(CoachAvatarPicker.ModelPaths[CoachAvatarPicker.Selection]);
            if (prefab == null) return false;
            coach = Instantiate(prefab, transform.parent, false).GetComponent<Animator>();
            demonstration = new KeyframeCoachMotionBackend(coach, package);
            if (!demonstration.IsReady) { ReleaseDemonstration(); return false; }
            coachMaterials = CoachAvatarVisual.ApplyStudioMaterials(coach.gameObject);
            demoVoice = coach.gameObject.AddComponent<AudioSource>();
            demoVoice.volume = .8f;
            avatar.gameObject.SetActive(false);
            demonstration.PlaySegment(0);
            patientCamera = new Pose(view.transform.position, view.transform.rotation);
            patientSize = view.orthographicSize;
            patientLight = keyLight.transform.rotation;
            FramePose(coach);
            phase.text = "教练示范";
            ShowCue(Cue.Ready, "仰卧屈膝，双脚踩地，双臂放在体侧。", "Coach_deadbug_recorded_lesson");
            retryButton.GetComponentInChildren<Text>(true).text = "跳过示范";
            retryButton.gameObject.SetActive(true);
            return true;
        }

        private void ShowCue(Cue next, string caption, string clip = null)
        {
            cue = next;
            hint.text = caption;
            if (clip == null) return;
            demoVoice.clip = VoicePromptManager.LoadCoachClip(clip);
            if (demoVoice.clip != null) demoVoice.Play();
        }

        // Follow the recorded coach's knees, never the patient's live pose.
        internal static float FitRecordedGrip(Animator model)
        {
            Vector3 Bone(HumanBodyBones bone) => model.GetBoneTransform(bone).position;
            var hips = Bone(HumanBodyBones.Hips);
            var knees = (Bone(HumanBodyBones.LeftLowerLeg) + Bone(HumanBodyBones.RightLowerLeg)) * .5f;
            float flexion = Vector3.Dot((knees - hips).normalized, (Bone(HumanBodyBones.Head) - hips).normalized);
            float contact = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.34f, .76f, flexion));
            if (contact > 0f)
            {
                FitGrip(model, true, contact);
                FitGrip(model, false, contact);
            }
            return flexion;
        }

        private void UpdateDemonstrationCue()
        {
            float flexion = FitRecordedGrip(coach);
            if (cue == Cue.Ready && flexion > -.58f)
                ShowCue(Cue.DrawIn, "双手抱住双膝，缓慢向胸前靠近。");
            else if (cue == Cue.DrawIn && flexion > .72f)
                ShowCue(Cue.Hold, "保持抱膝，自然呼吸。", "Coach_birddog_hold");
            else if (cue == Cue.Hold && flexion < .7f)
                ShowCue(Cue.Return, "松开双手，双脚缓慢放回地面。", "Coach_self_practice_return");
            else if (cue == Cue.Return && flexion < -.62f)
                ShowCue(Cue.Ready, "双脚踩地，双臂回到体侧。");
        }

        // Humanoid arm lengths differ. Ease the wrists onto the shins only while
        // the recording is in the hug, preserving the original elbow plane.
        private static void FitGrip(Animator model, bool left, float weight)
        {
            Transform Bone(HumanBodyBones bone) => model.GetBoneTransform(bone);
            var arm = Bone(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
            var elbow = Bone(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
            var hand = Bone(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
            var knee = Bone(left ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg);
            Vector3 shin = Bone(left ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot).position - knee.position;
            Vector3 across = (Bone(HumanBodyBones.LeftUpperLeg).position - Bone(HumanBodyBones.RightUpperLeg).position).normalized;
            Vector3 front = Vector3.Cross(across, shin.normalized).normalized;
            Vector3 contact = knee.position + .09f * shin + shin.magnitude * (.12f * front + (left ? .14f : -.14f) * across);
            Vector3 reach = Vector3.Lerp(hand.position, contact, weight) - arm.position;
            var wristRotation = hand.rotation;

            // Two-bone IK. Locate the elbow along the shoulder-to-wrist axis.
            var upper = elbow.position - arm.position;
            float length = Vector3.Distance(elbow.position, hand.position);
            float along = (upper.sqrMagnitude + reach.sqrMagnitude - length * length) / (2f * reach.magnitude);
            float height = Mathf.Sqrt(Mathf.Max(0, upper.sqrMagnitude - along * along));
            Vector3 bend = Vector3.ProjectOnPlane(upper, reach).normalized;
            arm.rotation = Quaternion.FromToRotation(upper, reach.normalized * along + bend * height) * arm.rotation;
            elbow.rotation = Quaternion.FromToRotation(hand.position - elbow.position,
                arm.position + reach - elbow.position) * elbow.rotation;
            hand.rotation = Quaternion.AngleAxis(-12f * weight, across) * wristRotation;
        }

        private void ReleaseDemonstration()
        {
            demonstration?.Dispose();
            demonstration = null;
            if (demoVoice != null) demoVoice.Stop();
            if (coach != null) Destroy(coach.gameObject);
            if (coachMaterials != null) foreach (var material in coachMaterials) Destroy(material);
            coachMaterials = null;
        }

        private void OnDestroy() => ReleaseDemonstration();

        internal void Prepare()
        {
            if (demonstration != null)
            {
                ReleaseDemonstration();
                avatar.gameObject.SetActive(true);
                view.transform.SetPositionAndRotation(patientCamera.position, patientCamera.rotation);
                view.orthographicSize = patientSize;
                keyLight.transform.rotation = patientLight;
                retryButton.GetComponentInChildren<Text>(true).text = "重新校准";
                retryButton.gameObject.SetActive(false);
                if (training.IsRelaxFollow && source != null && source.TryBindReceiver() &&
                    FiveImuVmcSession.HasCalibration(gameObject.scene))
                {
                    live = true;
                    retryButton.gameObject.SetActive(true);
                    return;
                }
            }
            if (retry != null) { retry(); return; }
            live = ready = hugging = framed = false;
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
                framed = true;
                hint.text = PrescriptionSequence.PreviewHint(selected) ?? "";
                live = true;
                retryButton.gameObject.SetActive(true);
            });
        }

        private void Update()
        {
            if (demonstration != null)
            {
                demonstration.Tick(Time.deltaTime);
                UpdateDemonstrationCue();
                if (demonstration.HasReachedSegmentEnd()) Prepare();
                return;
            }
            if (!live) return;
            if (followTarget != null) UpdateFollow();
            else phase.text = source.HasAppliedPose ? "实时跟随中" : "等待传感器数据";
        }

        internal void ReadProgress(LiveTrainingProgress value)
        {
            value.setIndex = completed / value.targetReps;
            value.completedReps = completed % value.targetReps;
            value.state = !live || !source.HasAppliedPose ? "paused" : restRemaining > 0 ? "resting" : "training";
        }

        private void UpdateFollow()
        {
            if (!source.HasAppliedPose)
            {
                ready = hugging = false;
                phase.text = "等待传感器数据";
                hint.text = "请检查传感器连接，必要时重新校准。";
                return;
            }
            if (!framed) { FrameSupinePose(); framed = true; }
            if (restRemaining > 0f)
            {
                phase.text = $"组间休息 · {Mathf.CeilToInt(restRemaining)} 秒";
                hint.text = "双脚放回地面，双臂回到体侧。";
                restRemaining -= Time.deltaTime;
                return;
            }
            elapsed += Time.deltaTime;
            if (!ready) followPose.Reset();
            if (!CoachLessonEvidence.MeasureRelax(avatar, followTarget, training.CurrentPrescriptionDifficulty,
                    followPose, out bool hug, out bool rest, out string correction))
                ready = hugging = false;
            if (rest)
            {
                ready = true;
                if (hugging)
                {
                    hugging = false;
                    SpineFlowTrainingSession.RecordRelaxProgress(++completed, Mathf.CeilToInt(elapsed));
                    if (completed == volume.TotalRepetitions)
                    {
                        live = false;
                        phase.text = $"跟练完成 · 共 {completed} 次";
                        hint.text = "双脚放回地面，放松休息。";
                        retryButton.gameObject.SetActive(false);
                        nextButton.GetComponentInChildren<Text>().text = training.GameContinueLabel;
                        return;
                    }
                    if (completed % volume.repetitionsPerSet == 0)
                    {
                        ready = false;
                        restRemaining = training.CurrentPrescriptionRestSeconds;
                    }
                }
            }
            else if (ready && hug) hugging = true;
            phase.text = $"第 {completed / volume.repetitionsPerSet + 1}/{volume.sets} 组 · 已完成 {completed % volume.repetitionsPerSet}/{volume.repetitionsPerSet} 次";
            hint.text = !ready ? "仰卧屈膝，双脚踩地，双臂放在体侧。" :
                hugging ? "松开双手，双脚缓慢放回，双臂回到体侧。" :
                rest ? "双手抱住双膝，缓慢靠近胸前。" : correction;
        }

        // Frame the calibrated body once, so the camera stays still during the curl.
        private void FrameSupinePose() => FramePose(avatar);

        private void FramePose(Animator subject)
        {
            Vector3 Bone(HumanBodyBones bone) => subject.GetBoneTransform(bone).position;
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
            if (subject == coach) center += Vector3.ProjectOnPlane(hips - head, Vector3.up) * .18f;
            view.transform.SetPositionAndRotation(center - angle * Vector3.forward * (4f * radius + 1f), angle);
            view.orthographicSize = 1.65f * radius / Mathf.Clamp(view.aspect, .3f, 1f);
            keyLight.transform.rotation = angle * Quaternion.Euler(30f, -25f, 0f);
        }
    }
}
