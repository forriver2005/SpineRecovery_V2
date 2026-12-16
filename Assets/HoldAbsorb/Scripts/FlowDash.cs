using UnityEngine;

namespace HoldAbsorb
{
    /// <summary>
    /// One light streak inside a note trail: CSS stroke-dasharray + animated stroke-dashoffset.
    /// The path runs from startPx to endPx (design px relative to the lane head, y down) and is measured in
    /// 100 path units (SVG pathLength="100"). Dashes of dashLength units repeat every dashPeriod units and
    /// travel from the note back to the tail once per duration. Each dash fades along the trail like the
    /// board's white gradient (0.95 at the head, 0.25 at 60 %, 0 at the tip) and follows the trail group's opacity.
    /// Place this under the trail's stretch group so dashes grow with the trail.
    /// </summary>
    public class FlowDash : MonoBehaviour
    {
        public Vector2 startPx;
        public Vector2 endPx;
        public float widthPx = 3.6f;
        public float dashLength = 12f;
        public float dashPeriod = 50f;
        public float duration = 0.45f;
        public float delay;
        public SpriteRenderer[] dashes = new SpriteRenderer[0];

        CssTrack group;

        void Awake()
        {
            group = GetComponentInParent<CssTrack>();
        }

        public static float Gradient(float u)
        {
            if (u < 0.6f) return Mathf.Lerp(0.95f, 0.25f, u / 0.6f);
            return Mathf.Lerp(0.25f, 0f, (u - 0.6f) / 0.4f);
        }

        internal void Sample(float now, float motionTime)
        {
            float frac = Mathf.Repeat((motionTime - delay) / duration, 1f);
            float groupAlpha = group != null ? group.EffectiveAlpha(now) : 1f;
            Vector2 d = endPx - startPx;
            float length = d.magnitude;
            float angle = Mathf.Atan2(-d.y, d.x) * Mathf.Rad2Deg;

            for (int i = 0; i < dashes.Length; i++)
            {
                SpriteRenderer r = dashes[i];
                if (r == null) continue;
                float s0 = dashPeriod * (i - 1) + dashPeriod * frac;
                float a0 = Mathf.Max(s0, 0f);
                float b0 = Mathf.Min(s0 + dashLength, 100f);
                if (b0 <= a0)
                {
                    r.enabled = false;
                    continue;
                }
                r.enabled = true;
                float mid = (a0 + b0) / 200f;
                Vector2 p = startPx + d * mid;
                r.transform.localPosition = new Vector3(p.x * DesignSpace.PxToUnit, -p.y * DesignSpace.PxToUnit, 0f);
                r.transform.localRotation = Quaternion.Euler(0f, 0f, angle);
                // the dash sprite is 100 x 10 design px
                r.transform.localScale = new Vector3(length * (b0 - a0) / 100f / 100f, widthPx / 10f, 1f);
                Color c = r.color;
                c.a = Gradient(mid) * groupAlpha;
                r.color = c;
            }
        }
    }
}
