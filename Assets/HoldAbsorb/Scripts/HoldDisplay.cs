using UnityEngine;

namespace HoldAbsorb
{
    [DefaultExecutionOrder(450)]
    internal sealed class HoldDisplay : MonoBehaviour
    {
        HipThrustRingBridgeView view;
        RecordedActionHoldScoring scoring;
        readonly HoldLane[] lanes = new HoldLane[4];
        Transform sky;
        CssTrack[] scenery;
        CssTrack shrink, core;
        SpinForever spin;
        HipThrustHold30Timeline timeline;
        int index;

        internal static void Install(HipThrustRingBridgeView view)
        {
            var action = view.transport.RuleScoring?.recordedAction;
            if (action == null || !action.IsLimbAction) return;
            var old = view.transport.GetComponent<RingStarHoldPresentation>();
            if (old != null) old.enabled = false;
            view.renderPhaseChart = false;
            var display = view.gameObject.AddComponent<HoldDisplay>();
            display.view = view;
            display.scoring = action;
            var parent = view.artwork.transform;
            var material = parent.Find("Background/rb_bg").GetComponent<SpriteRenderer>().sharedMaterial;
            foreach (Transform child in parent) child.gameObject.SetActive(false);
            var root = Instantiate(Resources.Load<GameObject>("HoldAbsorb"), parent, false).transform;
            foreach (var child in root.GetComponentsInChildren<Transform>(true))
                child.gameObject.layer = parent.gameObject.layer;
            foreach (var sprite in root.GetComponentsInChildren<SpriteRenderer>(true))
                if (sprite.maskInteraction == SpriteMaskInteraction.None) sprite.sharedMaterial = material;
            display.sky = root.Find("Background");
            display.scenery = display.sky.GetComponentsInChildren<CssTrack>(true);
            var ring = root.Find("Ring");
            var notes = root.Find("Notes_Hits");
            display.spin = ring.GetComponentInChildren<SpinForever>(true);
            display.shrink = ring.Find("rs_shrink").GetComponent<CssTrack>();
            display.core = ring.Find("rs_core").GetComponent<CssTrack>();
            notes.Find("rs_perfect_core").gameObject.SetActive(false);
            notes.Find("rs_burst_core").gameObject.SetActive(false);
            for (int i=0; i<4; i++)
                display.lanes[i] = new HoldLane(ring, notes, "ABCD"[i]);
        }

        void LateUpdate()
        {
            if (!view.artwork.activeInHierarchy) return;
            var transport = view.transport;
            if (transport.IsPaused) return;
            float aspect = view.presentationCamera.aspect;
            sky.localScale = Vector3.one * Mathf.Max(3.9f * aspect / 8.44f, 8.44f / (3.9f * aspect));
            double time = transport.IsRunning ? transport.Elapsed : 0;
            foreach (var track in scenery) track.Sample((float)time);
            spin.Sample((float)time);
            if (timeline != transport.Hold30Timeline || !transport.IsRunning)
            {
                timeline = transport.Hold30Timeline;
                index = 0;
                foreach (var lane in lanes) lane.Hide();
            }

            float approach = 0;
            if (timeline != null && transport.IsRunning)
            {
                var reps = timeline.Repetitions;
                while (index < reps.Length && time >= reps[index].lower)
                {
                    foreach (var lane in lanes) lane.Hide();
                    index++;
                }
                if (index < reps.Length && time >= reps[index].start)
                {
                    var rep = reps[index];
                    approach = Mathf.Clamp01((float)((time - rep.start) / (rep.top - rep.start)));
                    float elapsed = (float)(time - rep.top);
                    float duration = (float)(rep.lower - rep.top);
                    Draw(scoring.firstTargets[rep.cycle % scoring.firstTargets.Length], approach, elapsed, duration);
                    Draw(scoring.secondTargets[rep.cycle % scoring.secondTargets.Length], approach, elapsed, duration);
                }
            }
            shrink.Sample(approach < 1 ? 2.6f * approach : 0);
            core.Sample((float)time);
        }

        void Draw(RhythmBodyTarget target, float approach, float elapsed, float duration)
        {
            bool hit = view.transport.RuleScoring.InputFresh && scoring.TryLimbHit(target, out _);
            lanes[(int)target].Draw(approach, elapsed, duration, hit);
        }
    }
}
