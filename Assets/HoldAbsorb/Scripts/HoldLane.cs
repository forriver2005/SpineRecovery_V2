using UnityEngine;

namespace HoldAbsorb
{
    // The supplied timeline reaches the edge at 2.6 s, then shortens the tail over 1.5 s.
    internal sealed class HoldLane
    {
        const float Contact = 2.60004f;
        readonly Transform head, grow;
        readonly CssTrack[] tracks;
        readonly CssTrack fill, arc, flash, burst, perfect;
        readonly FlowDash[] flow;
        readonly SpriteRenderer[] trailSprites;
        readonly SpriteRenderer glyph;
        readonly float delay;
        double hitTime = double.NegativeInfinity;
        bool wasHit;
        public bool Lit { get; private set; }
        public bool Visible => head.gameObject.activeSelf;
        public bool HeadVisible => Visible && glyph.enabled && glyph.color.a > .01f;
        public float Length { get; private set; }

        public HoldLane(Transform ring, Transform notes, char key)
        {
            head = notes.Find("Lane_" + key);
            grow = head.Find("TrailAxis/TrailGrow");
            tracks = head.GetComponentsInChildren<CssTrack>(true);
            flow = grow.GetComponentsInChildren<FlowDash>(true);
            trailSprites = head.GetComponentsInChildren<SpriteRenderer>(true);
            glyph = head.Find("rs_glyph_" + key).GetComponent<SpriteRenderer>();
            fill = ring.Find("rs_fill_" + key).GetComponent<CssTrack>();
            arc = ring.Find("rs_arc_" + key).GetComponent<CssTrack>();
            flash = ring.Find("rs_flash_" + key).GetComponent<CssTrack>();
            burst = notes.Find("rs_burst_" + key).GetComponent<CssTrack>();
            perfect = notes.Find("rs_perfect_" + key).GetComponent<CssTrack>();
            delay = fill.delay;
        }

        public void Hide()
        {
            head.gameObject.SetActive(false);
            fill.Sample(delay);
            arc.Sample(delay);
            Impact(0);
            wasHit = Lit = false;
            hitTime = double.NegativeInfinity;
            Length = 0;
        }

        void Impact(float t)
        {
            flash.Sample(delay+t);
            burst.Sample(delay+t);
            perfect.Sample(delay+t);
        }

        public void Draw(float approach, float elapsed, float duration, bool hit)
        {
            head.gameObject.SetActive(true);
            bool holding = elapsed >= 0;
            float progress = Mathf.Clamp01(elapsed / duration);
            float time = holding ? Contact + 1.5f * progress : Contact * approach;
            float now = delay + time;
            Lit = holding && hit;
            if (Lit && !wasHit) hitTime = elapsed;
            wasHit = Lit;
            float age = (float)(elapsed - hitTime);
            Impact(Lit && age < 1f ? Contact + age : 0);
            float light = !holding ? time : hit ? Contact : 0;
            fill.Sample(delay + light);
            arc.Sample(delay + light);

            // Stretch only the shortening interval to the prescribed duration.
            // The glyph still vanishes on contact and the streaks run at real speed.
            foreach (var track in tracks)
            {
                float sample = now;
                if (holding && track.gameObject == glyph.gameObject)
                    sample = delay + Contact + Mathf.Min(elapsed, .1f);
                else if (holding && track.period < 12f)
                    sample = delay + Contact + elapsed;
                track.Sample(sample, now);
            }

            // Preserve the delivered proportions at 5 s and extend longer doses.
            float scale = 1f + .4f * (duration - 5f) / (duration + 9f);
            grow.localScale = Vector3.Scale(grow.localScale, new Vector3(scale, 1, 1));
            Length = grow.localScale.x;
            foreach (var dash in flow) dash.Sample(now, holding ? delay + Contact + elapsed : now);
            if (holding && !hit)
                foreach (var sprite in trailSprites)
                    SpriteAlpha.Set(sprite, sprite.color.a * .35f);
        }
    }
}
