using System.Collections.Generic;
using UnityEngine;

namespace CrunchBloom
{
    /// <summary>
    /// Sprite of a clip: its alpha is the product of every <see cref="SvgTrack"/> opacity above it
    /// (SVG group opacity), applied after the tracks have updated.
    /// </summary>
    [RequireComponent(typeof(SpriteRenderer))]
    public class SvgSprite : MonoBehaviour
    {
        public float baseAlpha = 1f;
        SpriteRenderer sr;
        readonly List<SvgTrack> chain = new List<SvgTrack>();

        void Awake()
        {
            sr = GetComponent<SpriteRenderer>();
            for (Transform p = transform; p != null; p = p.parent)
            {
                SvgTrack t = p.GetComponent<SvgTrack>();
                if (t != null) chain.Add(t);
            }
        }

        public void LateUpdate()
        {
            float a = baseAlpha;
            for (int i = 0; i < chain.Count; i++) a *= chain[i].Opacity;
            Color c = sr.color;
            c.a = a;
            sr.color = c;
            sr.enabled = a > 0.002f;
        }
    }
}
