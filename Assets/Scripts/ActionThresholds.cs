using System;
using SpineRecovery.Thresholds;
using UnityEngine;

// Compatibility adapter for existing plans and scenes. New callers use the
// stable action key with ThresholdService directly.
public static class ActionThresholds
{
    public const string Bird = "bird_dog", Cat = "cat_camel";
    public const string Side = "side_bridge", Hip = "hip_thrust", Crunch = "curl_up", Dead = "dead_bug";
    public const string Relax = "spine_relax", DeadLegs = "dead_bug_legs_only";
    public const string BirdArms = "bird_dog_arms_only", BirdLegs = "bird_dog_legs_only";
    public const string CatResource = ThresholdService.ResourceFolder + "/" + Cat;
    public const float Target = ThresholdProfile.Target;

    public static string BaseKey(string action)
    {
        if (string.IsNullOrEmpty(action)) return null;
        var key = TrainingActionCatalog.Find(action)?.Key ?? TrainingActionCatalog.LessonForScene(action)?.ModelAction ?? action;
        if (key.EndsWith("_coach",StringComparison.Ordinal)) key = key.Substring(0,key.Length-6);
        else if (key.EndsWith("_game",StringComparison.Ordinal)) key = key.Substring(0,key.Length-5);
        key = key switch
        {
            "P03" or "deadbug_legs_only" or "deadbug_legs_only_star_dynamic" or "deadbug_legs_only_star_hold" => DeadLegs,
            "P05" or "birddog_arms_only" or "birddog_arms_only_star_dynamic" or "birddog_arms_only_star_hold" => BirdArms,
            "P06" or "birddog_legs_only" or "birddog_legs_only_star_dynamic" or "birddog_legs_only_star_hold" => BirdLegs,
            "P16" => Relax,
            "side_bridge_right" or "side_bridge_hold30" or "side_bridge_right_hold30" => Side,
            "hip_thrust_curve" or "hip_thrust_hold30" => Hip,
            "curl_up_hold30" or "crunch_bloom" => Crunch,
            "dead_bug_hold30" or "dead_bug_star_hold" => Dead,
            "bird_dog_hold30" or "bird_dog_star_hold" => Bird,
            "cat_camel_hold30" => Cat,
            _ => key
        };
        return ThresholdService.Default.HasAction(key) ? key : null;
    }

    public static bool SupportsLevel(string action, string id)
    {
        // Preview-only plans also carry the standard three difficulty IDs.
        if (id == "simple" || id == "standard" || id == "hard") return true;
        string key = BaseKey(action);
        return key != null && System.Linq.Enumerable.Contains(Get(key).LevelIds,id);
    }

    public static Quaternion SourceBasis(string key) => Get(key).SourceBasis;
    public static ThresholdProfile Parse(string action, string json) =>
        ThresholdService.Default.ValidateOverride(BaseKey(action) ?? throw new ArgumentException(action),json);

#if UNITY_EDITOR
    public static ThresholdProfile VerificationOverride { get; set; }
#endif

    public static ThresholdProfile Get(string action)
    {
        var key = BaseKey(action) ?? throw new ArgumentException("Unregistered action: " + action);
#if UNITY_EDITOR
        if (VerificationOverride?.ActionKey == key) return VerificationOverride;
#endif
        return ThresholdService.Default.GetProfile(key);
    }
}
