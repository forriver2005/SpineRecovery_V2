using UnityEngine;
using UnityEngine.UI;

namespace SpineRecovery.App
{
    internal sealed class HospitalLogo : MonoBehaviour
    {
        private static Texture2D crest;

        internal static void Place(Transform parent, float x, float y, float size)
        {
#if UNITY_EDITOR
            if (string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("SPINE_PREVIEW_CREST"))) return;
#else
            if (!NativeMobileService.Available) return;
#endif
            var mark = new GameObject("HospitalLogo", typeof(RectTransform), typeof(RawImage));
            mark.transform.SetParent(parent, false);
            QuestionnaireUi.Place((RectTransform)mark.transform, x, y, size, size);
            mark.GetComponent<RawImage>().raycastTarget = false;
            mark.AddComponent<HospitalLogo>();
        }

        private void OnEnable()
        {
            var image = GetComponent<RawImage>();
            image.enabled = false;
#if !UNITY_EDITOR
            if (!NativeMobileService.Call<bool>("showHospitalLogo")) return;
#endif
            if (!crest)
            {
#if UNITY_EDITOR
                var bytes = System.IO.File.ReadAllBytes(System.Environment.GetEnvironmentVariable("SPINE_PREVIEW_CREST"));
#else
                var bytes = System.Convert.FromBase64String(NativeMobileService.Call<string>("hospitalLogo"));
#endif
                var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                if (!texture.LoadImage(bytes, true)) { Destroy(texture); return; }
                texture.filterMode = FilterMode.Trilinear;
                crest = texture;
            }
            image.texture = crest;
            image.enabled = true;
        }
    }
}
