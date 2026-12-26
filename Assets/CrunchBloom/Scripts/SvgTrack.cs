using UnityEngine;

namespace CrunchBloom
{
    /// <summary>Shared clock for every clip animation. Replace with your music / session clock if needed.</summary>
    public static class SvgTime
    {
        public static float Now { get { return Time.timeSinceLevelLoad; } }
    }

    [System.Serializable]
    public class SvgChannel
    {
        [Tooltip("o = opacity, x / y = translate (design px, y down), r = rotate (deg, clockwise), sx / sy = scale")]
        public string name;
        public float[] t;   // 0..1 of the period
        public float[] v;
    }

    /// <summary>
    /// Replays one CSS keyframe animation from the design board: opacity, translate, rotate and scale channels over
    /// 'period' seconds after 'delay', eased per segment with the animation's cubic-bezier timing function.
    /// The GameObject sits on the CSS transform origin (basePos), so rotation / scale pivot like on the board.
    /// Opacity is exposed and multiplied down the hierarchy by <see cref="SvgSprite"/>.
    /// </summary>
    public class SvgTrack : MonoBehaviour
    {
        public float period = 1f;
        public float delay;
        [Tooltip("cubic-bezier(x1, y1, x2, y2); (0,0,1,1) = linear")]
        public Vector4 ease = new Vector4(0f, 0f, 1f, 1f);
        public SvgChannel[] channels = new SvgChannel[0];
        public Vector3 basePos;
        [Tooltip("Static opacity of the element (used when no opacity channel)")]
        public float staticOpacity = 1f;

        public float Opacity { get; private set; }

        SvgChannel co, cx, cy, cr, csx, csy;

        void Awake()
        {
            foreach (SvgChannel c in channels)
            {
                switch (c.name)
                {
                    case "o": co = c; break;
                    case "x": cx = c; break;
                    case "y": cy = c; break;
                    case "r": cr = c; break;
                    case "sx": csx = c; break;
                    case "sy": csy = c; break;
                }
            }
            Opacity = staticOpacity;
            Evaluate(SvgTime.Now);
        }

        void Update() { Evaluate(SvgTime.Now); }

        public void Evaluate(float now)
        {
            if (period <= 0f) return;
            float f = now < delay ? 0f : Mathf.Repeat(now - delay, period) / period;
            Opacity = co != null ? Sample(co, f) : staticOpacity;
            if (cx != null || cy != null)
            {
                float x = cx != null ? Sample(cx, f) : 0f, y = cy != null ? Sample(cy, f) : 0f;
                transform.localPosition = basePos + new Vector3(x * 0.01f, -y * 0.01f, 0f);
            }
            if (cr != null) transform.localRotation = Quaternion.Euler(0f, 0f, -Sample(cr, f));
            if (csx != null || csy != null)
                transform.localScale = new Vector3(csx != null ? Sample(csx, f) : 1f, csy != null ? Sample(csy, f) : 1f, 1f);
        }

        float Sample(SvgChannel c, float f)
        {
            int n = c.t.Length;
            if (n == 0) return 0f;
            if (f <= c.t[0]) return c.v[0];
            for (int i = 0; i < n - 1; i++)
            {
                if (f <= c.t[i + 1])
                {
                    float span = c.t[i + 1] - c.t[i];
                    float u = span <= 0f ? 1f : (f - c.t[i]) / span;
                    return Mathf.LerpUnclamped(c.v[i], c.v[i + 1], CubicBezier(u));
                }
            }
            return c.v[n - 1];
        }

        float CubicBezier(float x)
        {
            if (ease.x == 0f && ease.y == 0f && ease.z == 1f && ease.w == 1f) return x;
            float lo = 0f, hi = 1f, t = x;
            for (int i = 0; i < 24; i++)
            {
                t = (lo + hi) * 0.5f;
                float bx = 3f * (1 - t) * (1 - t) * t * ease.x + 3f * (1 - t) * t * t * ease.z + t * t * t;
                if (bx < x) lo = t; else hi = t;
            }
            t = (lo + hi) * 0.5f;
            return 3f * (1 - t) * (1 - t) * t * ease.y + 3f * (1 - t) * t * t * ease.w + t * t * t;
        }
    }
}
