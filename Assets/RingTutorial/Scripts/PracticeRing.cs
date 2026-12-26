using UnityEngine;
using Flight = RingStarMotion.RecordedRing.Lane;

namespace RingTutorial
{
    // Use the live note art and timing curves on a private rehearsal board.
    // No notes are registered with the prescription's rhythm controller.
    internal sealed class PracticeRing
    {
        readonly Transform root;
        readonly Transform ring;
        readonly Transform notes;
        readonly SpriteRenderer[] targets = new SpriteRenderer[4];
        readonly Flight[] flights;
        readonly HoldAbsorb.HoldLane[] holds;
        readonly RingStarMotion.CssTrack shrink;
        readonly HoldAbsorb.CssTrack holdShrink;
        readonly Transform spin;

        internal PracticeRing(Transform parent, SpriteRenderer marker, bool hold)
        {
            root = Object.Instantiate(Resources.Load<GameObject>(hold ? "HoldAbsorb" : "RingStar"), parent, false).transform;
            root.Find("Background").gameObject.SetActive(false);
            ring = root.Find("Ring");
            notes = root.Find("Notes_Hits");
            notes.Find("rs_perfect_core").gameObject.SetActive(false);
            notes.Find("rs_burst_core").gameObject.SetActive(false);
            spin = ring.Find("rs_spin");
            if (hold)
            {
                holds = new HoldAbsorb.HoldLane[4];
                holdShrink = ring.Find("rs_shrink").GetComponent<HoldAbsorb.CssTrack>();
            }
            else
            {
                flights = new Flight[4];
                shrink = ring.Find("rs_shrink").GetComponent<RingStarMotion.CssTrack>();
            }
            for (int i = 0; i < 4; i++)
            {
                char key = "ABCD"[i];
                if (hold) holds[i] = new HoldAbsorb.HoldLane(ring, notes, key);
                else flights[i] = new Flight(ring, notes, key);
                var target = new GameObject("Target " + key).AddComponent<SpriteRenderer>();
                target.transform.SetParent(root, false);
                target.transform.localPosition = notes.Find("rs_burst_" + key).localPosition;
                target.sprite = marker.sprite;
                target.sortingOrder = marker.sortingOrder;
                targets[i] = target;
            }
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
                child.gameObject.layer = parent.gameObject.layer;
            Reset();
        }

        internal void Hide() => root.gameObject.SetActive(false);

        internal void Reset()
        {
            root.gameObject.SetActive(true);
            for (int i = 0; i < 4; i++)
            {
                targets[i].enabled = false;
                if (holds != null) holds[i].Hide();
                else flights[i].Sample(-1f, -1f, false);
            }
        }

        internal void Draw(int side, float clock, float approach, float elapsed, float duration,
            bool hand, bool foot, float handAge, float footAge, int lane = -1)
        {
            int arm = side;
            int leg = 3 - side;
            float phase = 2.60004f * approach;
            if (holds != null) holdShrink.Sample(phase);
            else shrink.Sample(phase);
            spin.localRotation = Quaternion.Euler(0, 0, -9 * clock);
            if (lane >= 0) Paint(lane, hand, handAge);
            else
            {
                Paint(arm, hand, handAge);
                Paint(leg, foot, footAge);
            }

            void Paint(int index, bool accepted, float age)
            {
                bool returning = elapsed >= duration;
                if (holds != null)
                {
                    if (returning) holds[index].Hide();
                    else holds[index].Draw(approach,elapsed,duration,accepted);
                }
                else
                {
                    float travel = elapsed < 0 || (age < 0 && elapsed <= .3f) ? phase : -1f;
                    flights[index].Sample(travel,age,age >= 0);
                }

                var marker = targets[index];
                marker.enabled = !returning && elapsed < .55f;
                float pulse = .5f + .5f * Mathf.Cos(clock * 8f);
                marker.transform.localScale = Vector3.one * (.9f + .12f*pulse);
                SpriteAlpha.Set(marker,elapsed < 0 ? .45f + .45f*pulse : .7f + .3f*Mathf.Cos(elapsed*18f));
            }
        }
    }
}
