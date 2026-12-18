using MetaSpine.UI;
using UnityEngine;
using UnityEngine.UI;

namespace BridgeWave
{
    // Sample the same preview rig as gameplay, using the lesson's remapped clock.
    internal sealed class CurveLessonCoach
    {
        readonly Animator rig;
        readonly Camera camera;
        readonly HipThrustPhaseTimeline timeline;
        readonly string state;
        readonly AnimatorStateInfo previous;
        readonly bool wasEnabled, cameraWasEnabled;
        readonly float speed;
        readonly AnimatorCullingMode culling;
        readonly MetaSpineScreen panel;
        internal Animator Rig => rig;

        internal CurveLessonCoach(GameWorkoutScene owner, Transform parent)
        {
            if (owner.bridgeWave != null)
            {
                var preview = owner.bridgeWave.coachPreview;
                rig = preview.animator;
                camera = preview.previewCamera;
                timeline = owner.bridgeWave.game.standardTrack.source;
                state = "hipthrust_routine";
            }
            else
            {
                rig = owner.taiko.PreviewAnimator;
                var framing = System.Array.Find(Object.FindObjectsOfType<HipThrustPreviewFraming>(true), x => x.avatar == rig);
                camera = framing.previewCamera;
                timeline = owner.taiko.PhaseTimeline;
                state = owner.taiko.RoutineStateName;
            }
            cameraWasEnabled = camera.enabled;
            wasEnabled = rig.enabled;
            speed = rig.speed;
            culling = rig.cullingMode;
            rig.enabled = true;
            previous = rig.GetCurrentAnimatorStateInfo(0);
            rig.speed = 0f;
            rig.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            var template = Resources.Load<MetaSpineScreen>("MetaSpineGame/MS_Game_Hold");
            var rect = Object.Instantiate(template.Get<RectTransform>("CoachPanel"), parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one * .5f;
            rect.anchoredPosition = new Vector2(610, 75);
            rect.localScale = Vector3.one * .88f;
            panel = rect.gameObject.AddComponent<MetaSpineScreen>();
            var raw = panel.Get<RawImage>("Raw_CoachRender");
            var fitter = raw.gameObject.AddComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            fitter.aspectRatio = (float)camera.targetTexture.width / camera.targetTexture.height;
            panel.SetRenderTexture("Raw_CoachRender", camera.targetTexture);
        }

        internal void Sample(BridgeWaveGame track)
        {
            float t = track.presentationTime;
            float lift = track.restBefore;
            float hold = lift + track.liftTime;
            float lower = hold + track.holdTime;
            float end = lower + track.lowerTime;
            int phase = t < lift || t >= end ? -1 : t < hold ? 0 : t < lower ? 1 : 2;
            float progress = phase switch
            {
                0 => Mathf.InverseLerp(lift, hold, t),
                1 => Mathf.InverseLerp(hold, lower, t),
                2 => Mathf.InverseLerp(lower, end, t),
                _ => 0f
            };
            var c = timeline.cycles[0];
            float frame = phase switch
            {
                0 => Mathf.Lerp(c.liftStartFrame, c.holdStartFrame, progress),
                1 => Mathf.Lerp(c.holdStartFrame, c.lowerStartFrame, progress),
                2 => Mathf.Lerp(c.lowerStartFrame, c.lowerEndFrame, progress),
                _ => t < lift ? c.liftStartFrame : c.lowerEndFrame
            };
            Pose(frame, phase, progress, "抬起", "放下");
        }

        internal void SampleHold(HipThrustPhaseTimeline.Sample sample, RingExercise.BridgeSection[] sections, bool returned, int cycle)
        {
            var c = timeline.cycles[cycle];
            float peak = HipThrustHold30Timeline.PeakFrame(timeline, cycle);
            float frame = sample.phase switch
            {
                0 => Mathf.Lerp(c.liftStartFrame, peak, sample.progress),
                1 => peak,
                2 => Mathf.Lerp(c.lowerStartFrame, c.lowerEndFrame, sample.progress),
                _ => returned ? c.lowerEndFrame : c.liftStartFrame
            };
            Pose(frame, sample.phase, sample.progress, sections[0].name, sections[2].name);
        }

        void Pose(float frame, int phase, float progress, string liftLabel, string lowerLabel)
        {
            camera.enabled = true;
            rig.Play(state, 0, frame / (timeline.sourceClip.frameRate * timeline.sourceClip.length));
            rig.Update(0);
            panel.SetPhase("Tab_Lift", TrainingPhase.Extend, phase == 0, liftLabel);
            panel.SetPhase("Tab_Hold", TrainingPhase.Hold, phase == 1, "保持");
            panel.SetPhase("Tab_Lower", TrainingPhase.Return, phase == 2, lowerLabel);
            panel.SetPhase("Bar_Phase", phase == 0 ? TrainingPhase.Extend : phase == 1 ?
                TrainingPhase.Hold : phase == 2 ? TrainingPhase.Return : TrainingPhase.Prepare);
            panel.SetProgress("Bar_Phase", progress);
        }

        internal void Restore()
        {
            if (camera != null) camera.enabled = cameraWasEnabled;
            if (rig == null) return;
            if (previous.fullPathHash != 0 && rig.isActiveAndEnabled)
            {
                rig.Play(previous.fullPathHash, 0, previous.normalizedTime);
                rig.Update(0);
            }
            rig.speed = speed;
            rig.cullingMode = culling;
            rig.enabled = wasEnabled;
        }
    }
}
