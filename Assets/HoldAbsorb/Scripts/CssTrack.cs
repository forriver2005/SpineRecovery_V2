using UnityEngine;
using UnityEngine.UI;

namespace HoldAbsorb
{
    /// <summary>CSS animation-timing-function values used by the board.</summary>
    public enum CssEase { Linear, EaseOut, EaseInOut }

    /// <summary>
    /// Replays one CSS @keyframes animation (infinite, fill-mode both) on this object.
    /// Each property has its own keys (time = fraction of the period), like CSS: opacity, translate offset
    /// (design px, y down), uniform scale and two-axis scale around the object's pivot (= CSS transform-origin).
    /// Opacity behaves like CSS group opacity: the result is multiplied by the effective opacity of the nearest
    /// CssTrack above this object, so a track without opacity keys simply follows its parent group.
    /// Phase = (DesignSpace.Now - delay) / period; a negative delay starts mid-cycle, as in CSS.
    /// </summary>
    [DisallowMultipleComponent]
    public class CssTrack : MonoBehaviour
    {
        public float period = 4f;
        public float delay;
        public CssEase ease = CssEase.Linear;
        public bool inheritAlpha = true;

        public float[] opacityTimes = new float[0];
        public float[] opacityValues = new float[0];
        public float[] offsetTimes = new float[0];
        public Vector2[] offsetValues = new Vector2[0];
        public float[] scaleTimes = new float[0];
        public float[] scaleValues = new float[0];
        public float[] scaleXYTimes = new float[0];
        public Vector2[] scaleXYValues = new Vector2[0];

        SpriteRenderer sprite;
        Graphic graphic;
        RectTransform rect;
        CssTrack parentTrack;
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
            scaleXYTimes = d.scaleXYTimes;
            scaleXYValues = d.scaleXYValues;
        }

        void Awake()
        {
            sprite = GetComponent<SpriteRenderer>();
            graphic = GetComponent<Graphic>();
            rect = transform as RectTransform;
            parentTrack = transform.parent != null ? transform.parent.GetComponentInParent<CssTrack>() : null;
            basePos = transform.localPosition;
            baseScale = transform.localScale;
            if (rect != null) baseAnchored = rect.anchoredPosition;
        }

        public float Phase(float now)
        {
            float local = now - delay;
            return local < 0f ? 0f : Mathf.Repeat(local, period) / period;
        }

        /// <summary>This track's own opacity at time 'now' (1 when it has no opacity keys).</summary>
        public float OwnAlpha(float now)
        {
            return opacityTimes.Length > 0 ? Evaluate(opacityTimes, opacityValues, Phase(now), ease) : 1f;
        }

        /// <summary>Own opacity times every parent group's opacity (pure function of time, so call order does not matter).</summary>
        public float EffectiveAlpha(float now)
        {
            float a = OwnAlpha(now);
            if (inheritAlpha && parentTrack != null) a *= parentTrack.EffectiveAlpha(now);
            return a;
        }

        internal void Sample(float now, float? groupTime = null)
        {
            float p = Phase(now);

            if (sprite != null || graphic != null)
            {
                // CSS opacity keyframes replace the value (they do not multiply a base alpha)
                float a = OwnAlpha(now);
                if (inheritAlpha && parentTrack != null)
                    a *= parentTrack.EffectiveAlpha(groupTime ?? now);
                if (sprite != null)
                {
                    Color c = sprite.color;
                    c.a = a;
                    sprite.color = c;
                }
                else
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
            if (scaleXYTimes.Length > 0)
            {
                Vector2 s = EvaluateVec(scaleXYTimes, scaleXYValues, p, ease);
                transform.localScale = new Vector3(baseScale.x * s.x, baseScale.y * s.y, baseScale.z);
            }
            else if (scaleTimes.Length > 0)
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
                if (Bez(x1, x2, t) < x) lo = t; else hi = t;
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
