using UnityEngine;

namespace RingStarMotion
{
    // The delivered 12 s timeline has one 2.6 s approach per quadrant. In play,
    // each real note drives its own copy of that interval, including paired notes.
    internal sealed class RecordedRing
    {
        const float Arrival = 2.60004f;
        readonly Lane[] lanes = new Lane[4];
        readonly CssTrack[] scenery;
        readonly CssTrack shrink, core, burst;
        readonly SpinForever spin;
        readonly Transform background;
        readonly RhythmModeController controller;
        double centerHit = double.NegativeInfinity;

        internal sealed class Lane
        {
            readonly CssTrack[] flight;
            readonly FlowDash[] dashes;
            readonly CssTrack arc, fill, flash, ripple, text;
            readonly GameObject art;
            RhythmNoteView note;
            double start, result = double.NegativeInfinity;
            bool success;

            public Lane(Transform ring, Transform notes, char key)
            {
                art = notes.Find("Lane_" + key).gameObject;
                flight = art.GetComponentsInChildren<CssTrack>(true);
                dashes = art.GetComponentsInChildren<FlowDash>(true);
                arc = Track(ring, "rs_arc_" + key);
                fill = Track(ring, "rs_fill_" + key);
                flash = Track(ring, "rs_flash_" + key);
                ripple = Track(notes, "rs_burst_" + key);
                text = Track(notes, "rs_perfect_" + key);
                foreach (var track in flight)
                    if (track.period == 12f) track.delay = 0;
                foreach (var dash in dashes) dash.delay = Mathf.Repeat(dash.delay, 3f);
            }

            public void Spawn(RhythmNoteView view, double time)
            {
                note = view;
                start = time;
            }

            public void Resolve(bool hit, double time)
            {
                note = null;
                success = hit;
                result = time;
            }

            public float Draw(double time)
            {
                float age = (float)(time - result);
                bool active = note != null && note.gameObject.activeInHierarchy;
                float phase = active ? Arrival * Mathf.Clamp01((float)((time - start) /
                    System.Math.Max(.001, note.HitTime - start))) : -1;
                Sample(phase, age, success);
                return phase;
            }

            // Sample the same artwork from a live note or a guided practice clock.
            internal void Sample(float phase, float age, bool hit)
            {
                float release = age >= 0 && age < 1f ? Arrival + age : 0;
                float t = phase >= 0 ? phase : release;
                art.SetActive(phase >= 0 || (hit && release > 0 && age < .075f));
                if (art.activeSelf)
                {
                    foreach (var track in flight) track.Sample(t);
                    foreach (var dash in dashes) dash.Sample(t);
                }
                fill.Sample(t);
                arc.Sample(t);
                float impact = hit ? release : 0;
                flash.Sample(impact);
                ripple.Sample(impact);
                text.Sample(impact);
            }
        }

        static CssTrack Track(Transform root, string name)
        {
            var track = root.Find(name).GetComponent<CssTrack>();
            track.delay = 0;
            return track;
        }

        internal RecordedRing(RhythmSkinCVisuals owner)
        {
            controller = owner.controller;
            Transform parent = owner.artwork.transform;
            foreach (Transform old in parent) old.gameObject.SetActive(false);
            var root = Object.Instantiate(Resources.Load<GameObject>("RingStar"), parent, false).transform;
            foreach (var r in root.GetComponentsInChildren<SpriteRenderer>(true))
            {
                r.gameObject.layer = owner.gameObject.layer;
                r.sharedMaterial = owner.spriteMaterial;
            }
            background = root.Find("Background");
            scenery = background.GetComponentsInChildren<CssTrack>(true);
            var ring = root.Find("Ring");
            var notes = root.Find("Notes_Hits");
            for (int i=0; i<4; i++) lanes[i] = new Lane(ring, notes, "ABCD"[i]);
            spin = ring.GetComponentInChildren<SpinForever>(true);
            shrink = Track(ring, "rs_shrink");
            core = Track(ring, "rs_core");
            burst = Track(notes, "rs_burst_core");
            notes.Find("rs_perfect_core").gameObject.SetActive(false);
        }

        internal GameObject Spawn(int lane)
        {
            var root = new GameObject("RingStar note");
            lanes[lane].Spawn(root.AddComponent<RhythmNoteView>(), controller.SongTime);
            return root;
        }

        internal void Resolve(RhythmNoteResult result)
        {
            int lane = (int)result.Target;
            if (lane < lanes.Length) lanes[lane].Resolve(result.IsHit, controller.SongTime);
            if (result.IsHit && (lane == 2 || lane == 4)) centerHit = controller.SongTime;
        }

        internal void Draw(float aspect)
        {
            double time = controller.SongTime;
            background.localScale = Vector3.one * Mathf.Max(aspect * 390f / 844f, 844f / (390f * aspect));
            foreach (var track in scenery) track.Sample((float)time);
            spin.Sample((float)time);
            float phase = 0;
            foreach (var lane in lanes) phase = Mathf.Max(phase, lane.Draw(time));
            shrink.Sample(phase);
            float age = (float)(time - centerHit);
            float effect = age >= 0 && age < 1 ? Arrival + age : 0;
            core.Sample(effect == 0 ? phase : effect);
            burst.Sample(effect);
        }
    }
}
