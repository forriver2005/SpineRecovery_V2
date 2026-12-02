using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace RingStar.EditorTools
{
    /// <summary>
    /// Menu: Tools > Ring Star > Build Prefab + Demo Scene
    /// 1. Sets every texture in Assets/RingStar/Sprites to Sprite, 200 PPU (2x art, 1 design px = 0.01 unit).
    /// 2. Places every layer from StarLayout and attaches a CssTrack for each entry in StarTimeline.
    /// 3. Saves Prefabs/RingStar.prefab and Scenes/RingStar_Demo.unity.
    /// </summary>
    public static class RingStarBuilder
    {
        const string Root = "Assets/RingStar";
        const string SpriteDir = Root + "/Sprites";
        const string FontDir = Root + "/Fonts";
        const string PrefabPath = Root + "/Prefabs/RingStar.prefab";
        const string ScenePath = Root + "/Scenes/RingStar_Demo.unity";

        [MenuItem("Tools/Ring Star/Build Prefab + Demo Scene")]
        public static void Build()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            ConfigureSprites();

            GameObject root = new GameObject("RingStar");
            Transform bg = Group("Background", root.transform);
            Transform ring = Group("Ring", root.transform);
            Transform notes = Group("Notes_Hits", root.transform);
            Transform hud = Group("HUD_Sprites", root.transform);

            foreach (var kv in StarLayout.Layers)
            {
                string name = kv.Key;
                Transform parent = ring;
                if (name == "rs_bg" || name.StartsWith("rs_sparkle") || name == "rs_star_glow" || name == "rs_meteor" || name == "rs_lanterns") parent = bg;
                else if (name.StartsWith("rs_note") || name.StartsWith("rs_burst") || name.StartsWith("rs_perfect")) parent = notes;
                else if (name.StartsWith("rs_hud")) parent = hud;

                SpriteRenderer r = Place(parent, name, kv.Value);
                TrackDef def;
                if (StarTimeline.Tracks.TryGetValue(name, out def))
                {
                    r.gameObject.AddComponent<CssTrack>().Apply(def);
                    if (def.opacityValues.Length > 0) SetAlpha(r, def.opacityValues[0]);
                }
                if (name == "rs_spin") r.gameObject.AddComponent<SpinForever>();
            }

            BuildHudText(root.transform);

            Directory.CreateDirectory(Root + "/Prefabs");
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Object.DestroyImmediate(root);

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            GameObject camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            Camera cam = camGo.AddComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = 1.95f; // 390 design px tall
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Hex("#0C0E2E");
            camGo.transform.position = new Vector3(0f, 0f, -10f);
            PrefabUtility.InstantiatePrefab(prefab);

            Directory.CreateDirectory(Root + "/Scenes");
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            EditorUtility.DisplayDialog("Ring Star", "Built:\n" + PrefabPath + "\n" + ScenePath +
                "\n\nPress Play: the 4 s note loop and the 10 s ring breathing run exactly as on the design board.", "OK");
        }

        // ------------------------------------------------------------------ import settings

        static void ConfigureSprites()
        {
            string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { SpriteDir });
            try
            {
                for (int i = 0; i < guids.Length; i++)
                {
                    string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                    EditorUtility.DisplayProgressBar("Ring Star", "Importing " + Path.GetFileName(path), (float)i / guids.Length);
                    TextureImporter ti = AssetImporter.GetAtPath(path) as TextureImporter;
                    if (ti == null) continue;
                    bool ok = ti.textureType == TextureImporterType.Sprite
                              && ti.textureShape == TextureImporterShape.Texture2D
                              && Mathf.Approximately(ti.spritePixelsPerUnit, 200f)
                              && !ti.mipmapEnabled
                              && ti.textureCompression == TextureImporterCompression.Uncompressed;
                    if (ok) continue;
                    ti.textureType = TextureImporterType.Sprite;
                    ti.textureShape = TextureImporterShape.Texture2D;
                    ti.spriteImportMode = SpriteImportMode.Single;
                    ti.spritePixelsPerUnit = 200f;
                    ti.mipmapEnabled = false;
                    ti.alphaIsTransparency = true;
                    ti.wrapMode = TextureWrapMode.Clamp;
                    ti.filterMode = FilterMode.Bilinear;
                    ti.npotScale = TextureImporterNPOTScale.None;
                    ti.maxTextureSize = 4096;
                    ti.textureCompression = TextureImporterCompression.Uncompressed;
                    TextureImporterSettings s = new TextureImporterSettings();
                    ti.ReadTextureSettings(s);
                    s.spriteMeshType = SpriteMeshType.FullRect;
                    s.spriteAlignment = (int)SpriteAlignment.Center;
                    ti.SetTextureSettings(s);
                    ti.SaveAndReimport();
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        // ------------------------------------------------------------------ HUD text

        static void BuildHudText(Transform parent)
        {
            GameObject canvasGo = new GameObject("HUD", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(parent, false);
            canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            CanvasScaler scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(844f, 390f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 1f;
            Font fredoka = AssetDatabase.LoadAssetAtPath<Font>(FontDir + "/Fredoka-SemiBold.ttf");
            AddText(canvasGo.transform, "Score", "0,524,180", fredoka, 24, Color.white, 826f, 10f, 260f, 28f);
            Text combo = AddText(canvasGo.transform, "Combo", "128 COMBO", fredoka, 11, Hex("#D8DCFF"), 826f, 36f, 160f, 16f);
            // CSS: animation bump .5s ease-out infinite, transform-origin right center
            CssTrack bump = combo.gameObject.AddComponent<CssTrack>();
            bump.period = 0.5f;
            bump.ease = CssEase.EaseOut;
            bump.scaleTimes = new[] { 0f, 0.4f, 1f };
            bump.scaleValues = new[] { 1.18f, 1f, 1f };
        }

        /// <summary>Right-aligned UI text: 'right' is the right edge, 'top' the top edge (design px).</summary>
        static Text AddText(Transform parent, string name, string text, Font font, int size, Color color, float right, float top, float w, float h)
        {
            GameObject g = new GameObject(name, typeof(RectTransform));
            g.transform.SetParent(parent, false);
            RectTransform rt = (RectTransform)g.transform;
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(1f, 0.5f);
            rt.anchoredPosition = new Vector2(right - DesignSpace.CenterX, -(top + h * 0.5f - DesignSpace.CenterY));
            rt.sizeDelta = new Vector2(w, h);
            Text t = g.AddComponent<Text>();
            t.font = font;
            t.fontSize = size;
            t.color = color;
            t.alignment = TextAnchor.MiddleRight;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            t.text = text;
            return t;
        }

        // ------------------------------------------------------------------ helpers

        static Transform Group(string name, Transform parent)
        {
            GameObject g = new GameObject(name);
            g.transform.SetParent(parent, false);
            return g.transform;
        }

        static SpriteRenderer Place(Transform parent, string sprite, LayerInfo info)
        {
            GameObject g = new GameObject(sprite);
            g.transform.SetParent(parent, false);
            g.transform.localPosition = DesignSpace.ToWorld(info.x, info.y);
            SpriteRenderer r = g.AddComponent<SpriteRenderer>();
            r.sprite = AssetDatabase.LoadAssetAtPath<Sprite>(SpriteDir + "/" + sprite + ".png");
            if (r.sprite == null) Debug.LogError("[RingStar] Missing sprite: " + sprite);
            r.sortingOrder = info.order;
            return r;
        }

        static void SetAlpha(SpriteRenderer r, float a)
        {
            Color c = r.color;
            c.a = a;
            r.color = c;
        }

        static Color Hex(string hex)
        {
            Color c;
            return ColorUtility.TryParseHtmlString(hex, out c) ? c : Color.magenta;
        }
    }
}
