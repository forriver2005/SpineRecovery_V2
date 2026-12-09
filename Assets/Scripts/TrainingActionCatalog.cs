using System;

/// <summary>Packaged coach/game pairs. Preview-only recordings are deliberately excluded.</summary>
public static class TrainingActionCatalog
{
    public sealed class Entry
    {
        public readonly string Key, Name, Coach, Game;
        public readonly string[] Aliases;
        public Entry(string key, string name, string coach, string game, params string[] aliases)
        { Key = key; Name = name; Coach = coach; Game = game; Aliases = aliases; }
    }

    public static readonly Entry[] Entries = {
        new Entry("dead_bug", "死虫", "DeadBugPractice", "DeadBug_RingSkinC_Recorded", "deadbug", "dead_bug_recorded"),
        new Entry("bird_dog", "鸟狗", "BirdDogPractice", "BirdDog_RingSkinC_Recorded", "birddog", "bird_dog_recorded"),
        new Entry("hip_thrust", "臀桥", "HipThrustPractice", "HipThrust_RingBridge_NewScoring", "hipthrust", "hipthrust_newscore"),
        new Entry("side_bridge", "左侧桥", "SideBridgePractice", "SideBridge_RingBridge_Dynamic", "sidebridge", "side_bridge_recorded"),
        new Entry("side_bridge_right", "右侧桥", "SideBridgeOppositePractice", "SideBridgeRight_RingBridge_Dynamic", "sidebridge_right", "rightsidebridge"),
        new Entry("cat_camel", "卧位猫", "CatCamelPractice", "LyingCatPractice_TaikoNight", "lying_cat", "lyingcat", "lying_cat_taiko", "lying_cat_recorded"),
        new Entry("curl_up", "卷腹", "CurlUpPractice", "CrunchPractice_TaikoNight", "crunch", "crunch_taiko", "crunch_recorded"),
        new Entry("hip_thrust_taiko", "臀桥 · 星轨敲鼓", "HipThrustPractice", "HipThrust_TaikoNight_Dynamic", "hipthrust_taiko", "hipthrust_taiko_night"),
        new Entry("hip_thrust_hold30", "臀桥 · 保持", "HipThrustPractice", "HipThrust_RingBridge_Hold30", "hipthrust_hold30"),
        new Entry("side_bridge_hold30", "左侧桥 · 保持", "SideBridgePractice", "SideBridge_RingBridge_Hold30", "sidebridge_hold30"),
        new Entry("side_bridge_right_hold30", "右侧桥 · 保持", "SideBridgeOppositePractice", "SideBridgeRight_RingBridge_Hold30", "sidebridge_right_hold30", "rightsidebridge_hold30"),
        new Entry("dead_bug_hold30", "死虫 · 保持", "DeadBugPractice", "DeadBug_RingBridge_Hold30", "deadbug_hold30"),
        new Entry("bird_dog_hold30", "鸟狗 · 保持", "BirdDogPractice", "BirdDog_RingBridge_Hold30", "birddog_hold30"),
        new Entry("dead_bug_star_hold", "死虫 · 星轨保持", "DeadBugPractice", "DeadBug_RingStar_Hold", "deadbug_star_hold"),
        new Entry("bird_dog_star_hold", "鸟狗 · 星轨保持", "BirdDogPractice", "BirdDog_RingStar_Hold", "birddog_star_hold"),
        new Entry("curl_up_hold30", "卷腹 · 保持", "CurlUpPractice", "Crunch_RingBridge_Hold30", "crunch_hold30"),
        new Entry("cat_camel_hold30", "卧位猫 · 保持", "CatCamelPractice", "LyingCat_RingBridge_Hold30", "lyingcat_hold30"),
        new Entry("hip_thrust_curve", "臀桥 · 曲线", "HipThrustPractice", "BridgeWave_StandardFollow", "hipthrust_curve", "bridgewave")
    };

    public static Entry Find(string action)
    {
        if (string.IsNullOrEmpty(action)) return null;
        if (action.EndsWith("_coach", StringComparison.Ordinal)) action = action.Substring(0, action.Length - 6);
        else if (action.EndsWith("_game", StringComparison.Ordinal)) action = action.Substring(0, action.Length - 5);
        return Array.Find(Entries, entry => entry.Key == action || Array.IndexOf(entry.Aliases, action) >= 0);
    }

    public static Entry ForGame(string scene) => Array.Find(Entries, entry => entry.Game == scene);
    public static Entry ForCoach(string scene)
    {
        scene = SpineFlowTrainingSession.ResolveSceneForGender(scene, false);
        if (scene != null && scene.StartsWith("male", StringComparison.Ordinal)) scene = scene.Substring(4);
        return Array.Find(Entries, entry => entry.Coach == scene);
    }
}
