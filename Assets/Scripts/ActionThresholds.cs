using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

// Only the source recording and its calibrated feature layout are registered here.
// Gameplay variants never get their own copy of a level.
public static class ActionThresholds
{
    public const string Bird = "bird_dog", Cat = "cat_camel";
    public const string Side = "side_bridge", Hip = "hip_thrust", Crunch = "curl_up", Dead = "dead_bug";
    public const string CatResource = "CoachMotions/LyingCatThresholds";
    public const float Target = 1f;

    sealed class Binding
    {
        public string sourceId, resource, motion, kind;
        public int start;
        // Unit axes from the registered SMPL-X bake at startFrame.
        public Vector3 lateral, trunk;
        public float scale;
        public Quaternion Basis => Quaternion.Inverse(Quaternion.FromToRotation(Vector3.right,lateral))
            * Quaternion.LookRotation(trunk,lateral);
        public string[] parts, mirrors, variants;
        public float snap;
        public Profile loaded;
    }

    static readonly Dictionary<string, Binding> Registry = new Dictionary<string, Binding>
    {
        [Side] = new Binding {
            sourceId = "smplx_p08", resource = "CoachMotions/SideBridgeThresholds", kind = "ab", start = 142,
            motion = "5c6c8d187727164baf2bddb312251e6eeb2bc6e88f3da8dacc71a2ca94d388d8", scale = 1.13946497f,
            lateral = new Vector3(-0.282712518f,0.639570323f,-0.714859031f),
            trunk = new Vector3(0.733122994f,0.603357846f,0.313831142f),
            parts = new[] { "Hips" }, mirrors = Array.Empty<string>(), snap = .0002f,
            variants = new[] { "side_bridge_right", "side_bridge_hold30", "side_bridge_right_hold30" }
        },
        [Hip] = new Binding {
            sourceId = "smplx_p11", resource = "CoachMotions/HipThrustThresholds", kind = "ab", start = 138,
            motion = "bf3a441cee986f2fade23b2247e600ef1070c18a1f917a7f118d73d9e8981048", scale = 1.1720283f,
            lateral = new Vector3(0.738447912f,-0.229623897f,-0.634009107f),
            trunk = new Vector3(-0.747888884f,-0.403967723f,-0.526756391f),
            parts = new[] { "Hips" }, mirrors = Array.Empty<string>(), snap = .0002f,
            variants = new[] { "hip_thrust_curve", "hip_thrust_hold30" }
        },
        [Crunch] = new Binding {
            sourceId = "smplx_p10", resource = "CoachMotions/CrunchThresholds", kind = "ab", start = 136,
            motion = "bb1b05f1be7d8268a185ebb1d12e976892cfa2549074ba5e922d75d12d8e318a", scale = 1.16267467f,
            lateral = new Vector3(0.73543135f,-0.165743334f,-0.657015888f),
            trunk = new Vector3(-0.772157468f,-0.340923952f,-0.536231017f),
            parts = new[] { "Chest" }, mirrors = Array.Empty<string>(), snap = .0002f,
            variants = new[] { "curl_up_hold30" }
        },
        [Dead] = new Binding {
            sourceId = "smplx_p01", resource = "CoachMotions/DeadBugThresholds", kind = "abb", start = 116,
            motion = "aa5ddd944ff5345bb6b4a388fa3e679caf097b09b3415561cda77af050fbab50", scale = 1.13455558f,
            lateral = new Vector3(0.430647202f,-0.321646528f,-0.843259449f),
            trunk = new Vector3(-0.901753669f,-0.355888304f,-0.245323942f),
            parts = new[] { "RightHand", "LeftUpperLeg" }, mirrors = new[] { "LeftHand", "RightUpperLeg" },
            variants = new[] { "dead_bug_hold30", "dead_bug_star_hold" }, snap = .0002f
        },
        [Bird] = new Binding {
            sourceId = "smplx_p04", resource = "CoachMotions/BirdDogThresholds", kind = "abb", start = 123,
            motion = "f823eb34302433a21ea58da31547878083211944691944c1f766507076a19263", scale = 1.18061602f,
            lateral = new Vector3(-0.390552672f,0.406689859f,0.825876485f),
            trunk = new Vector3(-0.809692792f,0.232825455f,-0.538692761f),
            parts = new[] { "RightHand", "LeftUpperLeg" }, mirrors = new[] { "LeftHand", "RightUpperLeg" },
            variants = new[] { "bird_dog_hold30", "bird_dog_star_hold" }
        },
        [Cat] = new Binding {
            sourceId = "smplx_p07", resource = CatResource, kind = "ab", start = 139,
            motion = "c948d5da7bf3cabcb7303587cc0c3aeaac42a63e3a130e8054ff1dd12a369ad3", scale = 1.12581778f,
            lateral = new Vector3(0.668791985f,-0.425854516f,-0.609397417f),
            trunk = new Vector3(0.717735685f,0.525875277f,0.456410649f),
            parts = new[] { "Chest" }, mirrors = Array.Empty<string>(),
            variants = new[] { "cat_camel_hold30" }, snap = .0002f
        }
    };

    public static Quaternion SourceBasis(string key) => Registry[key].Basis;

    public static string BaseKey(string action)
    {
        if (string.IsNullOrEmpty(action)) return null;
        if (Registry.ContainsKey(action)) return action;
        string key = TrainingActionCatalog.Find(action)?.Key;
        foreach (var item in Registry)
            if (key == item.Key || Array.IndexOf(item.Value.variants, key) >= 0) return item.Key;
        return null;
    }

    // Plans carry stable IDs. Legacy display aliases are accepted only by JSON
    // parsing and measurement, never as extra choices for unrelated actions.
    public static bool SupportsLevel(string action, string id)
    {
        if (id == "simple" || id == "standard" || id == "hard") return true;
        string key = BaseKey(action);
        return key != null && id != null && Normalize(id) == id && Get(key).Supports(id);
    }

    // Keep one immutable snapshot per action across scene changes. External
    // replacements become visible on next launch, never mid coach/game pair.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetCache()
    {
        foreach (var binding in Registry.Values) binding.loaded = null;
    }

    public static Profile Get(string action)
    {
        string key = BaseKey(action) ?? throw new ArgumentException("Unregistered action: " + action);
        Binding binding = Registry[key];
        if (binding.loaded != null) return binding.loaded;
        string path = Path.Combine(Application.persistentDataPath, "Thresholds", key + ".json");
        if (File.Exists(path))
        {
            try { return binding.loaded = Parse(key, File.ReadAllText(path)); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException ||
                                       e is ArgumentException || e is InvalidDataException)
            {
                Debug.LogWarning($"Rejected {path}: {e.Message}. Using bundled thresholds.");
            }
        }
        var asset = Resources.Load<TextAsset>(binding.resource);
        if (!asset) throw new InvalidDataException("Missing thresholds: " + key);
        return binding.loaded = Parse(key, asset.text);
    }

#pragma warning disable 0649
    [Serializable] sealed class Document
    {
        public int schemaVersion, actionVersion, startFrame, segmentIndex;
        public string actionId, actionClass, motionSha256, coachType, scaleRule;
        public float bodyScale;
        public int sourceStart;
        public string[] parts;
        public Level[] levels;
    }
    [Serializable] sealed class Level
    {
        public string name, levelId;
        public Part[] targets, mirrorTargets;
    }
    [Serializable] sealed class Part { public string part; public Vector3 displacement; }
#pragma warning restore 0649

    static string Normalize(string key) => key switch
    {
        "简单" or "难度 1" => "simple",
        "标准" or "中等" or "难度 2" => "standard",
        "困难" or "难度 3" => "hard",
        _ => key
    };

    public sealed class Profile
    {
        readonly Dictionary<string, Dictionary<string, Vector3>> levels;
        readonly float snap;
        public IReadOnlyList<string> LevelIds { get; }

        internal Profile(Dictionary<string, Dictionary<string, Vector3>> data, List<string> ids, float tolerance)
        {
            levels = data;
            LevelIds = ids.AsReadOnly();
            snap = tolerance;
        }

        public bool Supports(string id) => id != null && levels.ContainsKey(Normalize(id));

        public bool Measure(string id, string part, Vector3 delta, out float progress)
        {
            progress = 0;
            if (id == null || part == null || !levels.TryGetValue(Normalize(id), out var row) ||
                !row.TryGetValue(part, out var d)) return false;
            float value = Vector3.Dot(delta, d) / d.sqrMagnitude;
            if (float.IsNaN(value) || float.IsInfinity(value)) return false;
            // Compensate for floating-point round-off near the recorded endpoint.
            progress = Mathf.Abs(value - Target) < snap ? Target : value;
            return true;
        }
    }

    public static Profile Parse(string action, string json)
    {
        string key = BaseKey(action) ?? throw new ArgumentException("Unregistered action: " + action);
        var b = Registry[key];
        var doc = JsonUtility.FromJson<Document>(json);
        // The same P04 bake was exported left-hand first in v1 and right-hand first in v2.
        // Validate each layout separately. Measurement is keyed by anatomical part.
        bool leftFirst = key == Bird && doc?.actionVersion == 1;
        var primary = leftFirst ? b.mirrors : b.parts;
        var opposite = leftFirst ? b.parts : b.mirrors;
        if (doc == null || doc.schemaVersion != 2 || doc.actionId != b.sourceId ||
            (!leftFirst && doc.actionVersion != 2) || doc.actionClass != b.kind || doc.motionSha256 != b.motion ||
            doc.startFrame != b.start || doc.segmentIndex != 0 || doc.levels == null || doc.levels.Length == 0 ||
            doc.parts?.Length != primary.Length || !new HashSet<string>(doc.parts).SetEquals(primary))
            throw new InvalidDataException("Incompatible recording or layout: " + key);

        if (doc.coachType != "smplx.stable.v1" || doc.sourceStart != 0 ||
            doc.scaleRule != "pelvis-neck + mean(hip-knee-ankle), start of clip, metres" ||
            !(Mathf.Abs(doc.bodyScale - b.scale) < .00001f))
            throw new InvalidDataException("Incompatible SMPL-X reference or scale");

        var rows = new Dictionary<string, Dictionary<string, Vector3>>(StringComparer.Ordinal);
        var ids = new List<string>();
        foreach (var level in doc.levels)
        {
            string id = Normalize(string.IsNullOrEmpty(level?.levelId) ? level?.name : level.levelId);
            if (string.IsNullOrWhiteSpace(id) || rows.ContainsKey(id))
                throw new InvalidDataException("Missing or duplicate level: " + id);
            var row = new Dictionary<string, Vector3>();
            AddParts(row, level.targets, primary);
            AddParts(row, level.mirrorTargets, opposite);
            rows.Add(id, row);
            ids.Add(id);
        }
        foreach (string required in new[] { "simple", "standard", "hard" })
            if (!rows.ContainsKey(required)) throw new InvalidDataException("Missing legacy level: " + required);
        return new Profile(rows, ids, b.snap);
    }

    static void AddParts(Dictionary<string, Vector3> row, Part[] targets, string[] expected)
    {
        if ((targets?.Length ?? 0) != expected.Length) throw new InvalidDataException("Incomplete target set");
        if (targets == null) return;
        foreach (var t in targets)
        {
            if (t == null || Array.IndexOf(expected, t.part) < 0 || row.ContainsKey(t.part) ||
                !(t.displacement.sqrMagnitude > 1e-10f && t.displacement.sqrMagnitude < float.PositiveInfinity))
                throw new InvalidDataException("Invalid or duplicate target: " + t?.part);
            row.Add(t.part, t.displacement);
        }
    }
}
