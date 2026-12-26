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
        new Entry("side_bridge", "左侧桥", "SideBridgePractice", "SideBridge_RingBridge_Dynamic", "sidebridge", "side_bridge_recorded"),
        new Entry("side_bridge_right", "右侧桥", "SideBridgeOppositePractice", "SideBridgeRight_RingBridge_Dynamic", "sidebridge_right", "rightsidebridge"),
        new Entry("cat_camel", "卧位猫", "CatCamelPractice", "LyingCatPractice_TaikoNight", "lying_cat", "lyingcat", "lying_cat_taiko", "lying_cat_recorded"),
        new Entry("curl_up", "卷腹", "CurlUpPractice", "CrunchPractice_TaikoNight", "crunch", "crunch_taiko", "crunch_recorded"),
        new Entry("hip_thrust_hold30", "臀桥 · 保持", "HipThrustPractice", "HipThrust_RingBridge_Hold30", "hipthrust_hold30"),
        new Entry("side_bridge_hold30", "左侧桥 · 保持", "SideBridgePractice", "SideBridge_RingBridge_Hold30", "sidebridge_hold30"),
        new Entry("side_bridge_right_hold30", "右侧桥 · 保持", "SideBridgeOppositePractice", "SideBridgeRight_RingBridge_Hold30", "sidebridge_right_hold30", "rightsidebridge_hold30"),
        new Entry("birddog_arms_only_star_dynamic", "鸟狗只动手 · 星轨动态", "BirdDogArmsOnlyPractice", "BirdDogArmsOnly_RingSkinC_Recorded"),
        new Entry("birddog_arms_only_star_hold", "鸟狗只动手 · 星轨保持", "BirdDogArmsOnlyPractice", "BirdDogArmsOnly_RingStar_Hold"),
        new Entry("birddog_legs_only_star_dynamic", "鸟狗只动腿 · 星轨动态", "BirdDogLegsOnlyPractice", "BirdDogLegsOnly_RingSkinC_Recorded"),
        new Entry("birddog_legs_only_star_hold", "鸟狗只动腿 · 星轨保持", "BirdDogLegsOnlyPractice", "BirdDogLegsOnly_RingStar_Hold"),
        new Entry("deadbug_legs_only_star_dynamic", "死虫只动腿 · 星轨动态", "DeadBugLegsOnlyPractice", "DeadBugLegsOnly_RingSkinC_Recorded"),
        new Entry("deadbug_legs_only_star_hold", "死虫只动腿 · 星轨保持", "DeadBugLegsOnlyPractice", "DeadBugLegsOnly_RingStar_Hold"),
        new Entry("dead_bug_star_hold", "死虫 · 星轨保持", "DeadBugPractice", "DeadBug_RingStar_Hold", "deadbug_star_hold"),
        new Entry("dead_bug_hold30", "死虫 · 三段保持", "DeadBugPractice", "DeadBug_RingC_ThreePhaseHold", "deadbug_hold30"),
        new Entry("bird_dog_star_hold", "鸟狗 · 星轨保持", "BirdDogPractice", "BirdDog_RingStar_Hold", "birddog_star_hold"),
        new Entry("bird_dog_hold30", "鸟狗 · 三段保持", "BirdDogPractice", "BirdDog_RingC_ThreePhaseHold", "birddog_hold30"),
        new Entry("crunch_bloom", "卷腹 · 花开花合", "CurlUpPractice", "Crunch_Bloom"),
        new Entry("curl_up_hold30", "卷腹 · 保持", "CurlUpPractice", "Crunch_RingBridge_Hold30", "crunch_hold30"),
        new Entry("cat_camel_hold30", "卧位猫 · 保持", "CatCamelPractice", "LyingCat_RingBridge_Hold30", "lyingcat_hold30"),
        new Entry("hip_thrust_curve", "臀桥 · 曲线", "HipThrustPractice", "BridgeWave_StandardFollow", "hipthrust_curve", "bridgewave", "hip_thrust", "hipthrust", "hipthrust_newscore", "hip_thrust_taiko", "hipthrust_taiko", "hipthrust_taiko_night")
    };

    public static Entry Find(string action)
    {
        if (string.IsNullOrEmpty(action)) return null;
        if (action.EndsWith("_coach", StringComparison.Ordinal)) action = action.Substring(0, action.Length - 6);
        else if (action.EndsWith("_game", StringComparison.Ordinal)) action = action.Substring(0, action.Length - 5);
        return Array.Find(Entries, entry => entry.Key == action || Array.IndexOf(entry.Aliases, action) >= 0);
    }

    public static Entry ForGame(string scene) => Array.Find(Entries, entry => entry.Game == scene);

    // Resolve the game scene without changing the prescription item or its dose.
    internal static string VariantGame(Entry entry, string variant)
    {
        if (entry == null) return null;
        var lesson = LessonForVariant(entry.Coach, variant);
        if (lesson == null) return entry.Game;
        var suffix = entry.Key switch
        {
            "bird_dog" or "dead_bug" => "_star_dynamic",
            "bird_dog_star_hold" or "dead_bug_star_hold" => "_star_hold",
            _ => null
        };
        return suffix == null ? entry.Game : Find(lesson.ModelAction + suffix)?.Game ?? entry.Game;
    }

    internal sealed class LimbLesson
    {
        internal readonly string Scene, MaleScene, BaseScene, Variant, ModelAction, Title, Introduction;
        internal string Protocol => FiveImuVmcSession.ProtocolFor(ModelAction);

        // Keep the shipped prescription path until this particular course is bundled.
        // The model and game already accept the variant independently of the demo.
        internal string PrescriptionScene => CoachLessonData.IsBundled(Protocol) ? Scene : BaseScene;
        internal LimbLesson(string scene, string baseScene, string variant, string modelAction,
            string title, string introduction)
        {
            Scene = scene;
            MaleScene = "male" + scene;
            BaseScene = baseScene;
            Variant = variant;
            ModelAction = modelAction;
            Title = title;
            Introduction = introduction;
        }
    }

    internal static readonly LimbLesson SpineRelax = new LimbLesson("SpineRelaxPractice", "AppShell", null, "spine_relax",
        "脊柱放松", "仰卧屈膝，双脚踩地，双臂放在体侧。双手抱住双膝，缓慢靠近胸前。保持自然呼吸，再松手放回双脚。");

    private static readonly LimbLesson[] LimbLessons =
    {
        SpineRelax,
        new LimbLesson("BirdDogArmsOnlyPractice", "BirdDogPractice", "arms_only", "birddog_arms_only",
            "鸟狗式 · 只动手", "双手双膝撑地。跟随教练交替向前伸出一只手，再收回。双膝保持支撑。"),
        new LimbLesson("BirdDogLegsOnlyPractice", "BirdDogPractice", "legs_only", "birddog_legs_only",
            "鸟狗式 · 只动腿", "双手双膝撑地。跟随教练交替向后伸出一条腿，再收回。双手保持支撑。"),
        new LimbLesson("DeadBugLegsOnlyPractice", "DeadBugPractice", "legs_only", "deadbug_legs_only",
            "死虫式 · 只动腿", "仰卧，双臂朝上，大腿竖直，小腿放平。跟随教练交替放下一条腿，再收回。双臂保持原位。")
    };

    internal static LimbLesson LessonForScene(string scene)
    {
        foreach (var lesson in LimbLessons)
            if (scene == lesson.Scene || scene == lesson.MaleScene) return lesson;
        return null;
    }

    internal static LimbLesson LessonForModelAction(string action) =>
        Array.Find(LimbLessons, lesson => lesson.ModelAction == action);

    internal static LimbLesson LessonForVariant(string baseScene, string variant)
    {
        foreach (var lesson in LimbLessons)
            if (variant != null && baseScene == lesson.BaseScene && variant == lesson.Variant) return lesson;
        return null;
    }

    public static Entry ForCoach(string scene)
    {
        scene = LessonForScene(scene)?.BaseScene ?? scene;
        scene = SpineFlowTrainingSession.ResolveSceneForGender(scene, false);
        if (scene != null && scene.StartsWith("male", StringComparison.Ordinal)) scene = scene.Substring(4);
        return Array.Find(Entries, entry => entry.Coach == scene);
    }
}
