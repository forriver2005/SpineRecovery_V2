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
        public int start, version = 1;
        public string[] parts, mirrors, variants;
        public float snap;
        public Profile loaded;
    }

    static readonly Dictionary<string, Binding> Registry = new Dictionary<string, Binding>
    {
        [Side] = new Binding {
            sourceId = "3", resource = "CoachMotions/SideBridgeThresholds", kind = "ab", start = 44,
            motion = "790ddc6798d0c76f5d1f048eb5668fc32bbf0f18601c77a5cda636142e9f4ab3",
            parts = new[] { "Hips" }, mirrors = Array.Empty<string>(), snap = .0002f,
            variants = new[] { "side_bridge_right", "side_bridge_hold30", "side_bridge_right_hold30" }
        },
        [Hip] = new Binding {
            sourceId = "5", resource = "CoachMotions/HipThrustThresholds", kind = "ab", start = 0,
            motion = "10d61c72e748fa841238005c0c2cb03822ea183e856d736669e6b7d2d7f1c42d",
            parts = new[] { "Hips" }, mirrors = Array.Empty<string>(), snap = .0002f,
            variants = new[] { "hip_thrust_curve", "hip_thrust_hold30" }
        },
        [Crunch] = new Binding {
            sourceId = "6", resource = "CoachMotions/CrunchThresholds", kind = "ab", start = 966, version = 2,
            motion = "0430a93d62582f28b52b86971926ea058705201850f11e29460e45f0e005474c",
            parts = new[] { "Chest" }, mirrors = Array.Empty<string>(), snap = .0002f,
            variants = new[] { "curl_up_hold30" }
        },
        [Dead] = new Binding {
            sourceId = "7", resource = "CoachMotions/DeadBugThresholds", kind = "abb", start = 212,
            motion = "580957a79fc5bde70b0a480cec63a6b80d25bdb889e5a21b1a166ce3ebf4f82f",
            parts = new[] { "RightHand", "LeftUpperLeg" }, mirrors = new[] { "LeftHand", "RightUpperLeg" },
            variants = new[] { "dead_bug_hold30", "dead_bug_star_hold" }, snap = .0002f
        },
        [Bird] = new Binding {
            sourceId = "1", resource = "CoachMotions/BirdDogThresholds", kind = "abb", start = 0,
            motion = "4aa028f02255c93b15bcf76270e9e4dc23f8840003006d17dcf9c7d803181683",
            parts = new[] { "RightHand", "LeftUpperLeg" }, mirrors = new[] { "LeftHand", "RightUpperLeg" },
            variants = new[] { "bird_dog_hold30", "bird_dog_star_hold" }
        },
        [Cat] = new Binding {
            sourceId = "smplx_p07", resource = CatResource, kind = "ab", start = 128, version = 2,
            motion = "c948d5da7bf3cabcb7303587cc0c3aeaac42a63e3a130e8054ff1dd12a369ad3",
            parts = new[] { "Chest" }, mirrors = Array.Empty<string>(),
            variants = new[] { "cat_camel_hold30" }, snap = .0002f
        }
    };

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
            // Preserve the cat source rig's round-off allowance only.
            progress = Mathf.Abs(value - Target) < snap ? Target : value;
            return true;
        }
    }

    public static Profile Parse(string action, string json)
    {
        string key = BaseKey(action) ?? throw new ArgumentException("Unregistered action: " + action);
        var b = Registry[key];
        var doc = JsonUtility.FromJson<Document>(json);
        if (doc == null || doc.schemaVersion != 2 || doc.actionId != b.sourceId ||
            doc.actionVersion != b.version || doc.actionClass != b.kind || doc.motionSha256 != b.motion ||
            doc.startFrame != b.start || doc.segmentIndex != 0 || doc.levels == null || doc.levels.Length == 0 ||
            doc.parts?.Length != b.parts.Length || !new HashSet<string>(doc.parts).SetEquals(b.parts))
            throw new InvalidDataException("Incompatible recording or layout: " + key);

        if (key == Cat && (doc.coachType != "smplx.stable.v1" || doc.sourceStart != 0 ||
            doc.scaleRule != "pelvis-neck + mean(hip-knee-ankle), start of clip, metres" ||
            !(Mathf.Abs(doc.bodyScale - 1.1258178f) < .00001f)))
            throw new InvalidDataException("Incompatible SMPL-X reference or scale");

        var rows = new Dictionary<string, Dictionary<string, Vector3>>(StringComparer.Ordinal);
        var ids = new List<string>();
        foreach (var level in doc.levels)
        {
            string id = Normalize(string.IsNullOrEmpty(level?.levelId) ? level?.name : level.levelId);
            if (string.IsNullOrWhiteSpace(id) || rows.ContainsKey(id))
                throw new InvalidDataException("Missing or duplicate level: " + id);
            var row = new Dictionary<string, Vector3>();
            AddParts(row, level.targets, b.parts);
            AddParts(row, level.mirrorTargets, b.mirrors);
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
