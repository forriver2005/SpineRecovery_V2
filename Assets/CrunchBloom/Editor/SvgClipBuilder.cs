using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CrunchBloom.EditorTools
{
    /// <summary>
    /// Builds prefabs + demo scenes from the clips exported from the design board (Data/*.json + Sprites/*):
    ///   Tools > Crunch Bloom > Build Game       -> Prefabs/CrunchBloom.prefab, Scenes/CrunchBloom_Demo.unity
    ///   Tools > Crunch Bloom > Build Tutorial   -> Prefabs/CrunchBloomTutorial.prefab, Scenes/CrunchBloomTutorial_Demo.unity
    /// A clip is a tree: nodes (GameObjects, optionally with an SvgTrack and a SpriteMask clip) and sprites
    /// (SpriteRenderer + SvgSprite, or SvgFrames for frame swaps). Design px: 844x390, y down; 1 px = 0.01 unit.
    /// </summary>
    public static class SvgClipBuilder
    {
        const string Root = "Assets/CrunchBloom";
        const float Px = 0.01f;
        public static void BuildBoth() { BuildGame(); BuildTutorial(); }

        [MenuItem("Tools/Crunch Bloom/Build Game")]
        public static void BuildGame() { Build("CrunchBloom", "Game"); }

        [MenuItem("Tools/Crunch Bloom/Build Tutorial")]
        public static void BuildTutorial() { Build("CrunchBloomTutorial", "Tutorial"); }

        static void Build(string clip, string spriteFolder)
        {
            string jsonPath = Root + "/Data/" + clip + ".json";
            if (!File.Exists(jsonPath))
            {
                EditorUtility.DisplayDialog("Crunch Bloom", "Missing " + jsonPath + "\nImport the package that contains this clip first.", "OK");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            string spriteDir = Root + "/Sprites/" + spriteFolder;
            ConfigureSprites(spriteDir);

            Dictionary<string, object> data = (Dictionary<string, object>)Json.Parse(File.ReadAllText(jsonPath));
            GameObject root = new GameObject(clip);
            GameObject origin = new GameObject("DesignOrigin (0,0)");
            origin.transform.SetParent(root.transform, false);
            origin.transform.localPosition = new Vector3(-4.22f, 1.95f, 0f);
            BuildChildren(origin.transform, data, Vector2.zero, spriteDir, null);

            Directory.CreateDirectory(Root + "/Prefabs");
            string prefabPath = Root + "/Prefabs/" + clip + ".prefab";
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            Object.DestroyImmediate(root);
            if (Application.isBatchMode) { AssetDatabase.SaveAssets(); return; }

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            GameObject camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            Camera cam = camGo.AddComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = 1.95f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.047f, 0.055f, 0.18f);
            camGo.transform.position = new Vector3(0f, 0f, -10f);
            PrefabUtility.InstantiatePrefab(prefab);
            Directory.CreateDirectory(Root + "/Scenes");
            string scenePath = Root + "/Scenes/" + clip + "_Demo.unity";
            EditorSceneManager.SaveScene(scene, scenePath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            EditorUtility.DisplayDialog("Crunch Bloom", "Built:\n" + prefabPath + "\n" + scenePath + "\n\nSet the Game view to a landscape phone aspect and press Play.", "OK");
        }

        static void BuildChildren(Transform parent, Dictionary<string, object> node, Vector2 parentPivot, string spriteDir, SpriteMask clip)
        {
            foreach (object o in (List<object>)node["children"])
            {
                Dictionary<string, object> c = (Dictionary<string, object>)o;
                if ((string)c["type"] == "sprite") BuildSprite(parent, c, parentPivot, spriteDir, clip);
                else BuildNode(parent, c, parentPivot, spriteDir, clip);
            }
        }

        static void BuildNode(Transform parent, Dictionary<string, object> n, Vector2 parentPivot, string spriteDir, SpriteMask clip)
        {
            Vector2 st = V2(n["st"]);
            Vector2 pivot = V2(n["pivot"]);
            GameObject go = new GameObject((string)n["name"]);
            go.transform.SetParent(parent, false);
            Vector2 p = st + pivot - parentPivot;
            Vector3 basePos = new Vector3(p.x * Px, -p.y * Px, 0f);
            go.transform.localPosition = basePos;

            float opacity = n.ContainsKey("opacity") && n["opacity"] != null ? F(n["opacity"]) : 1f;
            Dictionary<string, object> tr = n.ContainsKey("track") ? n["track"] as Dictionary<string, object> : null;
            if (tr != null || opacity < 0.999f)
            {
                SvgTrack t = go.AddComponent<SvgTrack>();
                t.basePos = basePos;
                t.staticOpacity = opacity;
                if (tr != null)
                {
                    t.period = F(tr["period"]);
                    t.delay = F(tr["delay"]);
                    List<object> e = (List<object>)tr["ease"];
                    t.ease = new Vector4(F(e[0]), F(e[1]), F(e[2]), F(e[3]));
                    var chans = new List<SvgChannel>();
                    foreach (var kv in (Dictionary<string, object>)tr["ch"])
                    {
                        List<object> keys = (List<object>)kv.Value;
                        var ch = new SvgChannel { name = kv.Key, t = new float[keys.Count], v = new float[keys.Count] };
                        for (int i = 0; i < keys.Count; i++)
                        {
                            List<object> k = (List<object>)keys[i];
                            ch.t[i] = F(k[0]);
                            ch.v[i] = F(k[1]);
                        }
                        chans.Add(ch);
                    }
                    t.channels = chans.ToArray();
                }
            }

            SpriteMask mask = clip;
            if (n.ContainsKey("clip") && n["clip"] != null)
            {
                Dictionary<string, object> cl = (Dictionary<string, object>)n["clip"];
                GameObject mg = new GameObject("Clip");
                mg.transform.SetParent(go.transform, false);
                Vector2 cc = V2(cl["center"]) - pivot;
                mg.transform.localPosition = new Vector3(cc.x * Px, -cc.y * Px, 0f);
                mask = mg.AddComponent<SpriteMask>();
                mask.sprite = LoadSprite(spriteDir, (string)cl["name"]);
                mask.isCustomRangeActive = true;
                mask.backSortingOrder = (int)F(cl["from"]) - 1;   // affects back < order <= front
                mask.frontSortingOrder = (int)F(cl["to"]);
            }
            BuildChildren(go.transform, n, pivot, spriteDir, mask);
        }

        static void BuildSprite(Transform parent, Dictionary<string, object> s, Vector2 parentPivot, string spriteDir, SpriteMask clip)
        {
            string name = (string)s["name"];
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            Vector2 c = V2(s["center"]) - parentPivot;
            go.transform.localPosition = new Vector3(c.x * Px, -c.y * Px, 0f);
            SpriteRenderer r = go.AddComponent<SpriteRenderer>();
            r.sprite = LoadSprite(spriteDir, name);
            r.sortingOrder = (int)F(s["order"]);
            if (clip != null) r.maskInteraction = SpriteMaskInteraction.VisibleInsideMask;
            go.AddComponent<SvgSprite>();

            if (s.ContainsKey("frames") && s["frames"] != null)
            {
                List<object> names = (List<object>)s["frames"];
                Dictionary<string, object> ft = (Dictionary<string, object>)s["frameTrack"];
                SvgFrames f = go.AddComponent<SvgFrames>();
                f.frames = new Sprite[names.Count];
                for (int i = 0; i < names.Count; i++) f.frames[i] = LoadSprite(spriteDir, (string)names[i]);
                f.period = F(ft["period"]);
                f.delay = F(ft["delay"]);
                List<object> keys = (List<object>)ft["keys"];
                f.keyTimes = new float[keys.Count];
                f.keyFrames = new int[keys.Count];
                for (int i = 0; i < keys.Count; i++)
                {
                    List<object> k = (List<object>)keys[i];
                    f.keyTimes[i] = F(k[0]);
                    f.keyFrames[i] = (int)F(k[1]);
                }
            }
        }

        static Sprite LoadSprite(string dir, string name)
        {
            Sprite s = AssetDatabase.LoadAssetAtPath<Sprite>(dir + "/" + name + ".png");
            if (s == null) throw new System.InvalidOperationException("Missing sprite: " + dir + "/" + name + ".png");
            return s;
        }

        static Vector2 V2(object o)
        {
            List<object> l = (List<object>)o;
            return new Vector2(F(l[0]), F(l[1]));
        }

        static float F(object o)
        {
            if (o is double) return (float)(double)o;
            if (o is long) return (long)o;
            if (o is bool) return (bool)o ? 1f : 0f;
            return 0f;
        }

        static void ConfigureSprites(string dir)
        {
            string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { dir });
            try
            {
                for (int i = 0; i < guids.Length; i++)
                {
                    string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                    EditorUtility.DisplayProgressBar("Crunch Bloom", "Importing " + Path.GetFileName(path), (float)i / guids.Length);
                    TextureImporter ti = AssetImporter.GetAtPath(path) as TextureImporter;
                    if (ti == null) continue;
                    bool ok = ti.textureType == TextureImporterType.Sprite && Mathf.Approximately(ti.spritePixelsPerUnit, 200f)
                              && !ti.mipmapEnabled && ti.textureCompression == TextureImporterCompression.Uncompressed;
                    if (ok && AssetDatabase.LoadAssetAtPath<Sprite>(path)) continue;
                    ti.textureType = TextureImporterType.Sprite;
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
                    ti.textureShape = TextureImporterShape.Texture2D;
                    ti.SaveAndReimport();
                    AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        /// <summary>Minimal JSON reader: objects -> Dictionary, arrays -> List, numbers -> double/long.</summary>
        static class Json
        {
            public static object Parse(string s) { int i = 0; return Value(s, ref i); }

            static void Ws(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

            static object Value(string s, ref int i)
            {
                Ws(s, ref i);
                char c = s[i];
                if (c == '{')
                {
                    var d = new Dictionary<string, object>();
                    i++; Ws(s, ref i);
                    if (s[i] == '}') { i++; return d; }
                    while (true)
                    {
                        Ws(s, ref i);
                        string k = Str(s, ref i);
                        Ws(s, ref i); i++; // ':'
                        d[k] = Value(s, ref i);
                        Ws(s, ref i);
                        if (s[i] == ',') { i++; continue; }
                        i++; return d;
                    }
                }
                if (c == '[')
                {
                    var l = new List<object>();
                    i++; Ws(s, ref i);
                    if (s[i] == ']') { i++; return l; }
                    while (true)
                    {
                        l.Add(Value(s, ref i));
                        Ws(s, ref i);
                        if (s[i] == ',') { i++; continue; }
                        i++; return l;
                    }
                }
                if (c == '"') return Str(s, ref i);
                if (string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
                if (string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
                if (string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
                int st = i;
                while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
                string num = s.Substring(st, i - st);
                if (num.IndexOfAny(new[] { '.', 'e', 'E' }) >= 0) return double.Parse(num, CultureInfo.InvariantCulture);
                return long.Parse(num, CultureInfo.InvariantCulture);
            }

            static string Str(string s, ref int i)
            {
                var sb = new StringBuilder();
                i++; // opening quote
                while (s[i] != '"')
                {
                    if (s[i] == '\\')
                    {
                        i++;
                        char e = s[i];
                        if (e == 'u') { sb.Append((char)int.Parse(s.Substring(i + 1, 4), NumberStyles.HexNumber)); i += 4; }
                        else if (e == 'n') sb.Append('\n');
                        else if (e == 't') sb.Append('\t');
                        else sb.Append(e);
                    }
                    else sb.Append(s[i]);
                    i++;
                }
                i++;
                return sb.ToString();
            }
        }
    }
}
