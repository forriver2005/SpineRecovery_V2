using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace SpineRecovery.Thresholds
{
    public sealed class ThresholdService : IThresholdService
    {
        public const string ResourceFolder = "ActionThresholds";
        static ThresholdService instance;
        public static ThresholdService Default => instance ??= new ThresholdService(
            Resources.LoadAll<TextAsset>(ResourceFolder).Select(asset => asset.text),
            Path.Combine(Application.persistentDataPath,"Thresholds"), Debug.LogWarning);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetCache() => instance = null;

        readonly Dictionary<string, ThresholdProfile> bundled = new(StringComparer.Ordinal);
        readonly Dictionary<string, ThresholdProfile> loaded = new(StringComparer.Ordinal);
        readonly IReadOnlyList<string> keys;
        readonly string overrides;

        // The catalog depends only on complete export documents. No scene or plan lookup.
        public ThresholdService(IEnumerable<string> documents, string overrideDirectory = null,
            Action<string> onRejected = null)
        {
            overrides = overrideDirectory;
            // Tests reject a bad catalog. In the player isolate invalid actions and
            // quarantine duplicate keys rather than choosing a resource by load order.
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string json in documents)
            {
                Document doc = null;
                try
                {
                    doc = JsonUtility.FromJson<Document>(json);
                    var profile = new ThresholdProfile(doc);
                    if (!seen.Add(profile.ActionKey))
                    {
                        bundled.Remove(profile.ActionKey);
                        throw new InvalidDataException("Duplicate action key " + profile.ActionKey);
                    }
                    bundled.Add(profile.ActionKey,profile);
                }
                catch (Exception e) when (onRejected != null && (e is InvalidDataException || e is ArgumentException))
                {
                    onRejected("Rejected threshold " + doc?.actionKey + " / " + doc?.actionId + " - " + e.Message);
                }
            }
            keys = Array.AsReadOnly(bundled.Keys.OrderBy(k=>k,StringComparer.Ordinal).ToArray());
        }

        public IReadOnlyList<string> GetActions() => keys;
        public bool HasAction(string key) => key != null && bundled.ContainsKey(key);
        public IReadOnlyList<string> GetLevels(string key) => GetProfile(key).LevelIds;
        public IReadOnlyList<string> GetParts(string key) => GetProfile(key).Parts;
        public IThresholdSession CreateSession(string key, bool reflectLateral = false) =>
            GetProfile(key).CreateSession(reflectLateral);

        public ThresholdProfile ValidateOverride(string key,string json) =>
            new ThresholdProfile(JsonUtility.FromJson<Document>(json),bundled[key]);

        public ThresholdProfile GetProfile(string key)
        {
            if (!HasAction(key)) throw new ArgumentException("Unregistered threshold " + key);
            if (loaded.TryGetValue(key,out var cached)) return cached;
            var profile = bundled[key];
            if (overrides != null)
            {
                string path = Path.Combine(overrides,key+".json");
                if (File.Exists(path))
                {
                    try { profile = ValidateOverride(key,File.ReadAllText(path)); }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException ||
                        e is ArgumentException || e is InvalidDataException)
                    {
                        Debug.LogWarning($"Rejected {path}: {e.Message}. Using bundled thresholds.");
                    }
                }
            }
            loaded.Add(key,profile);
            return profile;
        }
    }
}
