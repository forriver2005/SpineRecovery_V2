using UnityEngine;

namespace RingExercise
{
    /// <summary>
    /// 圆环 C · 侧桥三段 · 新手教程.
    /// Plays one side-plank repetition of <see cref="RingExerciseChart"/> on a remapped clock that freezes at six
    /// moments. At steps 1-5 the screen dims with a soft spotlight hole on the element being explained, a cyan ring
    /// pulses around it and a caption card shows; step 6 ("one rep done") shows only its card over a light dim:
    ///   1 centre figure = standard demo   2 three phases   3 follow the light dot (lift)   4 hold   5 lower   6 done
    /// Loop length <see cref="Period"/> = 27.6 s, same timing as the design board.
    /// </summary>
    public class RingExerciseTutorial : MonoBehaviour
    {
        
        [Tooltip("0 = plain dim, 1..5 = dim with the spotlight hole of step 1..5")]
        public SpriteRenderer[] dims = new SpriteRenderer[6];
        public SpriteRenderer[] rings = new SpriteRenderer[5];
        public SpriteRenderer[] cards = new SpriteRenderer[6];

        [Header("Look")]
        public float stepDim = 0.8f;
        public float doneDim = 0.45f;
        public float playDim = 0.35f;
        public float fade = 0.25f;
        public float pulsePeriod = 1.2f;

        // (new duration, chart time at start, chart time at end); equal start/end = freeze
        static readonly float[,] Seg =
        {
            { 0.3f, 0.2f, 0.2f },   // fade in
            { 3.5f, 0.2f, 0.2f },   // step 1
            { 3.5f, 0.2f, 0.2f },   // step 2
            { 1.1f, 0.2f, 1.3f },   // start lifting
            { 3.5f, 1.3f, 1.3f },   // step 3
            { 2.2f, 1.3f, 3.5f },   // finish lift, start hold
            { 3.5f, 3.5f, 3.5f },   // step 4
            { 2.4f, 3.5f, 5.9f },   // finish hold, start lowering
            { 3.5f, 5.9f, 5.9f },   // step 5
            { 0.7f, 5.9f, 6.6f },   // finish lowering
            { 3.0f, 6.6f, 6.6f },   // step 6
            { 0.4f, 6.6f, 6.6f },   // tail
        };
        static readonly int[] StepSegment = { 1, 2, 4, 6, 8, 10 };

        float[] segStart;
        float period;

        public float Period { get { return period; } }

        internal void Build(string exercise)
        {
            for (int i = 0; i < 6; i++)
            {
                dims[i] = Layer("dim" + i);
                cards[i] = Layer("card" + (i + 1), exercise);
                if (i < 5) rings[i] = Layer("ring" + (i + 1));
            }
        }

        SpriteRenderer Layer(string suffix, string exercise = null)
        {
            string name = "sp_tut_" + suffix;
            var info = TutorialLayout.SidePlank[name];
            var layer = new GameObject(name).AddComponent<SpriteRenderer>();
            layer.transform.SetParent(transform, false);
            layer.transform.localPosition = DesignSpace.ToWorld(info.x, info.y);
            layer.sortingOrder = info.order;
            const string dir = "ThreePhaseGuide/";
            if (exercise != null && exercise != "SidePlank")
                layer.sprite = Resources.Load<Sprite>(dir + exercise + "_" + suffix);
            if (layer.sprite == null) layer.sprite = Resources.Load<Sprite>(dir + name);
            return layer;
        }

        internal void Highlight(int phase, float elapsed)
        {
            foreach (var dim in dims) SpriteAlpha.Set(dim, 0);
            foreach (var card in cards) SpriteAlpha.Set(card, 0);
            for (int i = 0; i < rings.Length; i++)
            {
                bool active = phase >= 0 && i == 2 + phase;
                SpriteAlpha.Set(rings[i], active ? .64f - .23f * Pulse(elapsed) : 0);
                rings[i].transform.localScale = Vector3.one;
            }
        }

        void Awake()
        {
            int n = Seg.GetLength(0);
            segStart = new float[n + 1];
            for (int i = 0; i < n; i++) segStart[i + 1] = segStart[i] + Seg[i, 0];
            period = segStart[n];
        }

        public float Sample(float local)
        {
            int seg = 0;
            float chartTime = Seg[Seg.GetLength(0) - 1, 2];
            for (int i = 0; i < Seg.GetLength(0); i++)
            {
                if (local <= segStart[i + 1])
                {
                    float u = Seg[i, 0] <= 0f ? 0f : (local - segStart[i]) / Seg[i, 0];
                    chartTime = Mathf.Lerp(Seg[i, 1], Seg[i, 2], Mathf.Clamp01(u));
                    seg = i;
                    break;
                }
            }


            float dim;
            if (seg == 0) dim = 0f;
            else if (seg == StepSegment[5]) dim = doneDim;
            else dim = System.Array.IndexOf(StepSegment, seg) >= 0 ? stepDim : playDim;

            float pulse = Pulse(local);
            float holeSum = 0f;
            for (int i = 0; i < 6; i++)
            {
                int s = StepSegment[i];
                float h = OnOff(local, segStart[s], segStart[s + 1]);
                SpriteAlpha.Set(cards[i], h);
                if (i < 5)
                {
                    holeSum += h;
                    SpriteAlpha.Set(dims[i + 1], Mathf.Clamp01(dim * h));
                    if (rings[i] != null)
                    {
                        SpriteAlpha.Set(rings[i], h * (1f - 0.4f * pulse));
                        float sc = 1f + 0.06f * pulse;
                        rings[i].transform.localScale = new Vector3(sc, sc, 1f);
                    }
                }
            }
            SpriteAlpha.Set(dims[0], Mathf.Clamp01(dim * Mathf.Max(0f, 1f - holeSum)));
            return chartTime;
        }

        float OnOff(float t, float a, float b)
        {
            if (t < a - fade || t > b - 0.05f + fade) return 0f;
            if (t < a) return (t - (a - fade)) / fade;
            if (t <= b - 0.05f) return 1f;
            return 1f - (t - (b - 0.05f)) / fade;
        }

        /// <summary>0 -> 1 -> 0 over pulsePeriod, ease-in-out (the board's 1.2 s ring pulse).</summary>
        float Pulse(float t)
        {
            float f = Mathf.Repeat(t, pulsePeriod) / pulsePeriod;
            return Ease.InOutSine(f < 0.5f ? f * 2f : (1f - f) * 2f);
        }

    }
}
