using UnityEngine;

namespace CrunchBloom
{
    /// <summary>Swaps the sprite at the given key times (used for the rep counter's progress ring).</summary>
    [RequireComponent(typeof(SpriteRenderer))]
    public class SvgFrames : MonoBehaviour
    {
        public Sprite[] frames = new Sprite[0];
        public float period = 1f;
        public float delay;
        public float[] keyTimes = new float[0];
        public int[] keyFrames = new int[0];
        SpriteRenderer sr;

        void Awake() { sr = GetComponent<SpriteRenderer>(); }

        void Update() => Evaluate(SvgTime.Now);

        public void Evaluate(float now)
        {
            if (frames.Length == 0 || keyTimes.Length == 0) return;
            float f = now < delay ? 0f : Mathf.Repeat(now - delay, period) / period;
            int idx = keyFrames[0];
            for (int i = 0; i < keyTimes.Length; i++) if (keyTimes[i] <= f) idx = keyFrames[i];
            sr.sprite = frames[Mathf.Clamp(idx, 0, frames.Length - 1)];
        }
    }
}
