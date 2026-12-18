using UnityEngine;

namespace BridgeWave
{
    /// <summary>
    /// 臀桥 · 曲线跟随 · 新手教程.
    /// Plays the first repetition of <see cref="BridgeWaveGame"/> on a remapped clock that freezes at six moments.
    /// At each freeze the screen dims (a soft spotlight hole is left on the element being explained), a cyan ring
    /// pulses around it and a caption card shows:
    ///   1 the orb is you   2 follow the track   3 collect stars / notes
    ///   4 off the track -> item turns red (a miss is staged here)   5 passed curve darkens   6 rep count +1
    /// The loop lasts <see cref="Period"/> seconds and restarts. Same timing as the design board.
    /// </summary>
    public class BridgeWaveTutorial : MonoBehaviour
    {
        public BridgeWaveGame game;
        public SpriteRenderer warning;
        public float offset;
        [Tooltip("0 = plain dim, 1..6 = dim with the spotlight hole of step 1..6")]
        public SpriteRenderer[] dims = new SpriteRenderer[7];
        public SpriteRenderer[] rings = new SpriteRenderer[6];
        public SpriteRenderer[] cards = new SpriteRenderer[6];

        [Header("Look")]
        public float stepDim = 0.8f;
        public float playDim = 0.35f;
        public float fade = 0.25f;
        public float pulsePeriod = 1.2f;
        [Tooltip("How far below the curve the orb drops in the staged miss (design px)")]
        public float missDropPx = 40f;

        // (new duration, game time at start, game time at end); equal start/end = freeze
        static readonly float[,] Seg =
        {
            { 0.30f, 0.20f, 0.20f },   // fade in
            { 3.50f, 0.20f, 0.20f },   // step 1
            { 3.50f, 0.20f, 0.20f },   // step 2
            { 2.55f, 0.20f, 2.75f },   // lift, first star
            { 3.50f, 2.75f, 2.75f },   // step 3
            { 5.46f, 2.75f, 8.21f },   // hold, lower, staged miss
            { 4.00f, 8.21f, 8.21f },   // step 4
            { 1.09f, 8.21f, 9.30f },   // back on track
            { 3.50f, 9.30f, 9.30f },   // step 5
            { 1.15f, 9.30f, 10.45f },  // count +1
            { 3.50f, 10.45f, 10.45f }, // step 6
            { 0.55f, 10.45f, 10.45f }, // tail
        };
        static readonly int[] StepSegment = { 1, 2, 4, 6, 8, 10 };

        float[] segStart;
        float period, startTime, lastLocal = -1f;
        float devOn, devFull, devHoldEnd, devOff;

        public float Period { get { return period; } }

        void Awake()
        {
            int n = Seg.GetLength(0);
            segStart = new float[n + 1];
            for (int i = 0; i < n; i++) segStart[i + 1] = segStart[i] + Seg[i, 0];
            period = segStart[n];
            devOn = NewOf(7.45f);
            devFull = NewOf(7.85f);
            devHoldEnd = segStart[StepSegment[3] + 1];
            devOff = NewOf(8.75f);
        }

        void OnEnable()
        {
            startTime = DesignSpace.Now;
            lastLocal = -1f;
        }

        /// <summary>Tutorial time of the first moment the game reaches the given game time (on a playing segment).</summary>
        float NewOf(float old)
        {
            for (int i = 0; i < Seg.GetLength(0); i++)
            {
                float o0 = Seg[i, 1], o1 = Seg[i, 2];
                if (o1 > o0 && old >= o0 && old <= o1) return segStart[i] + (old - o0) / (o1 - o0) * Seg[i, 0];
            }
            return 0f;
        }

        float GameTimeAt(float local, out int seg)
        {
            for (seg = 0; seg < Seg.GetLength(0); seg++)
            {
                if (local <= segStart[seg + 1])
                {
                    float u = Seg[seg, 0] <= 0f ? 0f : (local - segStart[seg]) / Seg[seg, 0];
                    return Mathf.Lerp(Seg[seg, 1], Seg[seg, 2], Mathf.Clamp01(u));
                }
            }
            seg = Seg.GetLength(0) - 1;
            return Seg[seg, 2];
        }

        public void Sample(float local)
        {
            if (game == null) return;

            if (local < lastLocal) game.ResetFeedback();          // loop restarted: game time jumps back
            lastLocal = local;

            int seg;
            game.presentationTime = GameTimeAt(local, out seg);

            // staged miss: the orb drops below the curve, then comes back
            {
                float k = 0f;
                if (local >= devOn && local < devFull) k = (local - devOn) / (devFull - devOn);
                else if (local >= devFull && local < devHoldEnd) k = 1f;
                else if (local >= devHoldEnd && local < devOff) k = 1f - (local - devHoldEnd) / (devOff - devHoldEnd);
                offset = -k * missDropPx / (game.bottomY - game.topY);
            }

            // dim level: strong during a step, light while playing, none while fading in
            bool isStep = System.Array.IndexOf(StepSegment, seg) >= 0;
            float dim = seg == 0 ? 0f : (isStep ? stepDim : playDim);

            float holeSum = 0f;
            float pulse = Pulse(local);
            for (int i = 0; i < 6; i++)
            {
                int sIdx = StepSegment[i];
                float h = OnOff(local, segStart[sIdx], segStart[sIdx + 1]);
                holeSum += h;
                SetA(dims[i + 1], dim * h);
                SetA(cards[i], h);
                if (rings[i] != null)
                {
                    SetA(rings[i], h * (1f - 0.4f * pulse));
                    float sc = 1f + 0.06f * pulse;
                    rings[i].transform.localScale = new Vector3(sc, sc, 1f);
                }
            }
            SetA(dims[0], dim * Mathf.Max(0f, 1f - holeSum));
        }

        float OnOff(float t, float a, float b)
        {
            if (t < a - fade || t > b - 0.05f + fade) return 0f;
            if (t < a) return (t - (a - fade)) / fade;
            if (t <= b - 0.05f) return 1f;
            return 1f - (t - (b - 0.05f)) / fade;
        }

        /// <summary>0 -> 1 -> 0 over pulsePeriod, ease-in-out (matches the board's 1.2 s ring pulse).</summary>
        float Pulse(float t)
        {
            float f = Mathf.Repeat(t, pulsePeriod) / pulsePeriod;
            float u = f < 0.5f ? f * 2f : (1f - f) * 2f;
            return Ease.InOutSine(u);
        }

        static void SetA(SpriteRenderer r, float a)
        {
            SpriteAlpha.Set(r, Mathf.Clamp01(a));
        }

        void OnDisable()
        {
            if (game != null) game.presentationTime = -1f;
            offset = 0f;
        }
    }
}
