using UnityEngine;

namespace RingExercise
{
    /// <summary>One ring section (抬起 / 保持 / 放下) and the renderers that animate with it.</summary>
    [System.Serializable]
    public class BridgeSection
    {
        public string name;
        [Tooltip("Active window inside the loop (s)")]
        public float start;
        public float end;
        [Tooltip("Outer progress arc from this SVG angle (deg, clockwise from +x), sweeping clockwise")]
        public float startAngle;
        public float sweep;

        public SpriteRenderer fill;
        public SpriteRenderer track;
        public SpriteRenderer progress;
        public Transform progressMask;
        public SpriteRenderer done;
        public Transform headPivot;
        public SpriteRenderer head;
        public SpriteRenderer ink;
    }

    /// <summary>
    /// Drives the supplied arc, flash and pose animations from the active prescription.
    /// </summary>
    public class RingExerciseChart : MonoBehaviour
    {
        public bool autoPlay = true;
        public float loopLength = 7f;
        public BridgeSection[] sections = new BridgeSection[3];

        [Header("Centre")]
        public Transform disc;
        public SpriteRenderer pose;
        public Sprite[] poseFrames;
        public SpriteRenderer rays;

        [Header("HUD")]
        public Transform combo;

        const float FillRest = 0.16f, FillPeak = 0.72f;
        const float TrackRest = 0.25f, TrackPeak = 0.8f;
        const float InkRest = 0.45f;
        const float Dim = 0.4f;

        Material sweep;
        MaterialPropertyBlock properties;
        Twinkle[] stars;
        FloatBob lanterns;
        SpinForever orbit;
        MeteorLoop meteor;

        void Awake()
        {
            stars = GetComponentsInChildren<Twinkle>(true);
            lanterns = GetComponentInChildren<FloatBob>(true);
            orbit = GetComponentInChildren<SpinForever>(true);
            meteor = GetComponentInChildren<MeteorLoop>(true);
            properties = new MaterialPropertyBlock();
            sweep = new Material(Resources.Load<Shader>("ThreePhase/RingSweep"));
            foreach (var section in sections)
            {
                section.progressMask.gameObject.SetActive(false);
                section.progress.maskInteraction = SpriteMaskInteraction.None;
                section.progress.sharedMaterial = sweep;
            }
        }

        void OnDestroy()
        {
            if (sweep != null) Destroy(sweep);
        }

        public void Render(HipThrustPhaseTimeline.Sample sample, float time)
        {
            foreach (var star in stars) star.Sample(time);
            lanterns.Sample(time);
            orbit.Sample(time);
            meteor.Sample(time);
            float beat = 1f;
            for (int i = 0; i < sections.Length; i++)
            {
                float after = sample.phase == i ? -1f : sample.completedSeconds[i];
                Apply(sections[i], sample.phase == i ? sample.progress : -1f, after);
                if (after >= 0f && after < .35f)
                    beat = Mathf.Max(beat, after < .06f ? Mathf.Lerp(1f, 1.06f, after / .06f)
                        : Mathf.Lerp(1.06f, 1f, Ease.OutQuad((after - .06f) / .29f)));
            }
            disc.localScale = new Vector3(beat, beat, 1f);
            float k = sample.phase switch
            {
                0 => Ease.InOutSine(sample.progress),
                1 => 1f,
                2 => 1f - Ease.InOutSine(sample.progress),
                _ => 0f
            };
            pose.sprite = poseFrames[Mathf.RoundToInt(k * (poseFrames.Length - 1))];
            float glow = 0;
            if (sample.phase == 1 && sample.holdSeconds >= .1f)
                glow = .675f + .325f * Mathf.Cos((sample.holdSeconds - .1f) * 4f * Mathf.PI);
            SpriteAlpha.Set(rays, glow);
        }

        void Apply(BridgeSection sec, float u, float after)
        {
            float level;   // 0 = dark, 1 = fully lit
            if (u >= 0f) level = u;
            else if (after >= 0f && after < Dim) level = 1f - after / Dim;
            else level = 0f;

            SpriteAlpha.Set(sec.fill, Mathf.Lerp(FillRest, FillPeak, level));
            SpriteAlpha.Set(sec.track, Mathf.Lerp(TrackRest, TrackPeak, level));

            // Outer progress arc + riding head
            float p = u >= 0f ? u : 1f;
            float progAlpha = u >= 0f ? 1f : (after >= 0f && after < 0.45f ? 1f - after / 0.45f : 0f);
            SpriteAlpha.Set(sec.progress, progAlpha);
            float theta = sec.startAngle + p * sec.sweep;           // SVG clockwise angle of the leading edge
            // Cut each original arc at the same angle as its leading sprite.
            float angle = theta * Mathf.Deg2Rad;
            sec.progress.GetPropertyBlock(properties);
            properties.SetTexture("_MainTex", sec.progress.sprite.texture);
            properties.SetVector("_Sweep", new Vector4(Mathf.Sin(angle), Mathf.Cos(angle), 0f, 0f));
            sec.progress.SetPropertyBlock(properties);
            if (sec.headPivot != null) sec.headPivot.localRotation = Quaternion.Euler(0f, 0f, -p * sec.sweep);
            float headAlpha = u >= 0f ? Mathf.Clamp01(u * (sec.end - sec.start) / 0.1f) : (after >= 0f && after < 0.3f ? 1f - after / 0.3f : 0f);
            SpriteAlpha.Set(sec.head, headAlpha);

            // Completion flash
            float flash = 0f;
            if (after >= 0f && after < 0.5f) flash = after < 0.04f ? after / 0.04f : 1f - (after - 0.04f) / 0.46f;
            SpriteAlpha.Set(sec.done, flash);

            // Figure + label: brighten with progress, bump on completion
            if (sec.ink != null)
            {
                SpriteAlpha.Set(sec.ink, Mathf.Lerp(InkRest, 1f, level));
                float s = 1f;
                if (after >= 0f && after < 0.4f)
                    s = after < 0.12f ? Mathf.Lerp(1f, 1.08f, after / 0.12f) : Mathf.Lerp(1.08f, 1f, (after - 0.12f) / 0.28f);
                sec.ink.transform.localScale = new Vector3(s, s, 1f);
            }
        }

    }
}
