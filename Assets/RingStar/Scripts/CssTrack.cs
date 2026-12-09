using UnityEngine;
using UnityEngine.UI;

namespace RingStar
{
    /// <summary>CSS animation-timing-function values used by the board.</summary>
    public enum CssEase { Linear, EaseOut, EaseInOut }

    /// <summary>
    /// Replays one CSS @keyframes animation (infinite, fill-mode both) on a SpriteRenderer or a UI Graphic.
    /// Each property has its own keys (time = fraction of the period), like CSS: opacity, translate offset
    /// (design px, y down) and uniform scale around the object's pivot (= CSS transform-origin).
    /// Phase = (DesignSpace.Now - delay) / period; a negative delay starts mid-cycle, as in CSS.
    /// </summary>
    [DisallowMultipleComponent]
    public class CssTrack : MonoBehaviour
    {
        public float period = 4f;
        public float delay;
        public CssEase ease = CssEase.Linear;

        public float[] opacityTimes = new float[0];
        public float[] opacityValues = new float[0];
        public float[] offsetTimes = new float[0];
        public Vector2[] offsetValues = new Vector2[0];
        public float[] scaleTimes = new float[0];
        public float[] scaleValues = new float[0];

        SpriteRenderer sprite;
        Graphic graphic;
        RectTransform rect;
        Vector3 basePos;
        Vector2 baseAnchored;
        Vector3 baseScale;

        public void Apply(TrackDef d)
        {
            period = d.period;
            delay = d.delay;
            ease = d.ease;
            opacityTimes = d.opacityTimes;
            opacityValues = d.opacityValues;
            offsetTimes = d.offsetTimes;
            offsetValues = d.offsetValues;
            scaleTimes = d.scaleTimes;
            scaleValues = d.scaleValues;
        }

        void Awake()
        {
            sprite = GetComponent<SpriteRenderer>();
            graphic = GetComponent<Graphic>();
            rect = transform as RectTransform;
            basePos = transform.localPosition;
            baseScale = transform.localScale;
            if (rect != null) baseAnchored = rect.anchoredPosition;
        }

        void LateUpdate()
        {
            float local = DesignSpace.Now - delay;
            float p = local < 0f ? 0f : Mathf.Repeat(local, period) / period;

            if (opacityTimes.Length > 0)
            {
                // CSS opacity keyframes replace the value (they do not multiply a base alpha)
                float a = Evaluate(opacityTimes, opacityValues, p, ease);
                if (sprite != null)
                {
                    Color c = sprite.color;
                    c.a = a;
                    sprite.color = c;
                }
                else if (graphic != null)
                {
                    Color c = graphic.color;
                    c.a = a;
                    graphic.color = c;
                }
            }
            if (offsetTimes.Length > 0)
            {
                Vector2 o = EvaluateVec(offsetTimes, offsetValues, p, ease);
                if (rect != null) rect.anchoredPosition = baseAnchored + new Vector2(o.x, -o.y);
                else transform.localPosition = basePos + new Vector3(o.x * DesignSpace.PxToUnit, -o.y * DesignSpace.PxToUnit, 0f);
            }
            if (scaleTimes.Length > 0)
            {
                transform.localScale = baseScale * Evaluate(scaleTimes, scaleValues, p, ease);
            }
        }

        public static float Evaluate(float[] times, float[] values, float p, CssEase e)
        {
            if (p <= times[0]) return values[0];
            for (int i = 0; i < times.Length - 1; i++)
            {
                if (p <= times[i + 1])
                {
                    float u = (p - times[i]) / Mathf.Max(1e-6f, times[i + 1] - times[i]);
                    return Mathf.LerpUnclamped(values[i], values[i + 1], Timing(e, u));
                }
            }
            return values[values.Length - 1];
        }

        public static Vector2 EvaluateVec(float[] times, Vector2[] values, float p, CssEase e)
        {
            if (p <= times[0]) return values[0];
            for (int i = 0; i < times.Length - 1; i++)
            {
                if (p <= times[i + 1])
                {
                    float u = (p - times[i]) / Mathf.Max(1e-6f, times[i + 1] - times[i]);
                    return Vector2.LerpUnclamped(values[i], values[i + 1], Timing(e, u));
                }
            }
            return values[values.Length - 1];
        }

        /// <summary>CSS timing functions as cubic-bezier curves: ease-out (0,0,.58,1), ease-in-out (.42,0,.58,1).</summary>
        public static float Timing(CssEase e, float x)
        {
            switch (e)
            {
                case CssEase.EaseOut: return CubicBezier(0f, 0f, 0.58f, 1f, x);
                case CssEase.EaseInOut: return CubicBezier(0.42f, 0f, 0.58f, 1f, x);
                default: return x;
            }
        }

        static float CubicBezier(float x1, float y1, float x2, float y2, float x)
        {
            float lo = 0f, hi = 1f, t = x;
            for (int i = 0; i < 24; i++)
            {
                t = 0.5f * (lo + hi);
                float xt = Bez(x1, x2, t);
                if (xt < x) lo = t; else hi = t;
            }
            return Bez(y1, y2, t);
        }

        static float Bez(float a, float b, float t)
        {
            float u = 1f - t;
            return 3f * u * u * t * a + 3f * u * t * t * b + t * t * t;
        }
    }
}
