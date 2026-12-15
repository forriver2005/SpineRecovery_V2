using UnityEngine;
using UnityEngine.UI;

namespace SpineRecovery.App
{
    internal sealed class HospitalLogo : MonoBehaviour
    {
        private static Texture2D schoolTexture, hospitalTexture;
        private RawImage school, hospital;
        private enum Layout { Right, Center, Corners }
        private Layout layout;
        private float right, top, size;

        internal static void PlaceFooter(Transform parent) =>
            Create(parent, Layout.Center, QuestionnaireUi.DesignWidth, 12, 48);

        internal static void PlaceHeader(Transform parent) =>
            Create(parent, Layout.Corners, QuestionnaireUi.DesignWidth - 20, 10, 36);

        internal static void Place(Transform parent, float x, float y, float size) =>
            Create(parent, Layout.Right, x + size, y, size);

        private static void Create(Transform parent, Layout layout, float right, float top, float size)
        {
            var group = new GameObject("InstitutionMarks", typeof(RectTransform));
            group.SetActive(false);
            group.transform.SetParent(parent, false);
            var marks = group.AddComponent<HospitalLogo>();
            marks.layout = layout;
            marks.right = right;
            marks.top = top;
            marks.size = size;
            marks.school = CreateMark(group.transform, "BeihangLogo");
            marks.hospital = CreateMark(group.transform, "HospitalLogo");
            group.SetActive(true);
        }

        private static RawImage CreateMark(Transform parent, string name)
        {
            var image = new GameObject(name, typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
            image.transform.SetParent(parent, false);
            image.raycastTarget = false;
            return image;
        }

        private void OnEnable()
        {
#if UNITY_EDITOR
            var path = System.Environment.GetEnvironmentVariable("SPINE_PREVIEW_CREST");
            bool showHospital = !string.IsNullOrEmpty(path);
            if (!schoolTexture) schoolTexture = Load(System.IO.File.ReadAllBytes(System.IO.Path.Combine(
                Application.dataPath, "../NativeAndroid/mobileData/src/main/res/drawable-nodpi/beihang.png")));
            if (showHospital && !hospitalTexture) hospitalTexture = Load(System.IO.File.ReadAllBytes(path));
#else
            if (!NativeMobileService.Available) { school.enabled = hospital.enabled = false; return; }
            bool showHospital = NativeMobileService.Call<bool>("showHospitalLogo");
            if (!schoolTexture) schoolTexture = Load(System.Convert.FromBase64String(NativeMobileService.Call<string>("beihangLogo")));
            if (showHospital && !hospitalTexture) hospitalTexture = Load(System.Convert.FromBase64String(NativeMobileService.Call<string>("hospitalLogo")));
#endif
            school.texture = schoolTexture;
            school.enabled = schoolTexture != null;
            hospital.texture = hospitalTexture;
            hospital.enabled = showHospital && hospitalTexture != null;

            float gap = layout == Layout.Center ? 16f : 8f;
            float width = hospital.enabled ? size * 2 + gap : size;
            float left = layout == Layout.Center ? (right - width) / 2f : right - width;
            if (layout == Layout.Corners)
            {
                left = QuestionnaireUi.DesignWidth - right;
                width = right - left;
            }
            QuestionnaireUi.Place((RectTransform)transform, left, top, width, size);
            QuestionnaireUi.Place(school.rectTransform, 0, 0, size, size);
            QuestionnaireUi.Place(hospital.rectTransform, width - size, 0, size, size);
        }

        private static Texture2D Load(byte[] bytes)
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true);
            if (!texture.LoadImage(bytes, true)) { Destroy(texture); return null; }
            texture.filterMode = FilterMode.Trilinear;
            return texture;
        }
    }
}
