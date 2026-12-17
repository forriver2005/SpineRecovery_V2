// Auto-generated from the five 圆环 C exercise boards. Design px: 844x390, origin top-left, y down.
using System.Collections.Generic;

namespace RingExercise
{
    /// <summary>
    /// One exercise board. All boards share the ring, background and HUD (BridgeLayout + Sprites/Common);
    /// each has its own figure + label sprites, 13 centre pose frames (Sprites/&lt;key&gt;) and the layout entries below.
    /// </summary>
    public class ExerciseDef
    {
        public string key, title, liftLabel, holdLabel, lowerLabel;
        public Dictionary<string, LayerInfo> overrides;

        public ExerciseDef(string key, string title, string liftLabel, string holdLabel, string lowerLabel, Dictionary<string, LayerInfo> overrides)
        {
            this.key = key; this.title = title; this.liftLabel = liftLabel; this.holdLabel = holdLabel; this.lowerLabel = lowerLabel;
            this.overrides = overrides;
        }

        public LayerInfo Info(string sprite)
        {
            LayerInfo info;
            return overrides.TryGetValue(sprite, out info) ? info : BridgeLayout.Layers[sprite];
        }

        public bool TryInfo(string sprite, out LayerInfo info)
        {
            return overrides.TryGetValue(sprite, out info) || BridgeLayout.Layers.TryGetValue(sprite, out info);
        }
    }

    public static class ExerciseLayout
    {
        public static readonly ExerciseDef[] All =
        {
            new ExerciseDef("HipThrust", "臀桥", "抬起", "保持", "放下", new Dictionary<string, LayerInfo>
            {
                { "rb_lift_ink", new LayerInfo(357.0f, 154.5f, 16) },
                { "rb_hold_ink", new LayerInfo(489.0f, 154.5f, 26) },
                { "rb_lower_ink", new LayerInfo(424.1f, 308.1f, 36) },
                { "rb_pose_00", new LayerInfo(422.0f, 215.0f, 41) },
                { "rb_rays", new LayerInfo(424.0f, 195.0f, 42) }
            }),
            new ExerciseDef("SidePlank", "侧桥", "抬起", "保持", "放下", new Dictionary<string, LayerInfo>
            {
                { "rb_lift_ink", new LayerInfo(357.0f, 150.2f, 16) },
                { "rb_hold_ink", new LayerInfo(489.0f, 150.2f, 26) },
                { "rb_lower_ink", new LayerInfo(424.0f, 308.8f, 36) },
                { "rb_pose_00", new LayerInfo(425.0f, 217.4f, 41) },
                { "rb_rays", new LayerInfo(424.0f, 185.0f, 42) }
            }),
            new ExerciseDef("Cat", "猫式", "拱背", "保持", "还原", new Dictionary<string, LayerInfo>
            {
                { "rb_lift_ink", new LayerInfo(357.0f, 153.8f, 16) },
                { "rb_hold_ink", new LayerInfo(489.0f, 153.8f, 26) },
                { "rb_lower_ink", new LayerInfo(424.0f, 306.7f, 36) },
                { "rb_pose_00", new LayerInfo(423.0f, 222.2f, 41) },
                { "rb_rays", new LayerInfo(424.0f, 185.0f, 42) }
            }),
            new ExerciseDef("Crunch", "卷腹", "卷起", "保持", "放下", new Dictionary<string, LayerInfo>
            {
                { "rb_lift_ink", new LayerInfo(356.9f, 153.6f, 16) },
                { "rb_hold_ink", new LayerInfo(488.9f, 151.7f, 26) },
                { "rb_lower_ink", new LayerInfo(424.0f, 308.1f, 36) },
                { "rb_pose_00", new LayerInfo(424.0f, 219.6f, 41) },
                { "rb_rays", new LayerInfo(424.0f, 185.0f, 42) }
            }),
            new ExerciseDef("BirdDog", "鸟狗", "伸展", "保持", "收回", new Dictionary<string, LayerInfo>
            {
                { "rb_lift_ink", new LayerInfo(355.7f, 153.7f, 16) },
                { "rb_hold_ink", new LayerInfo(488.1f, 154.4f, 26) },
                { "rb_lower_ink", new LayerInfo(424.0f, 310.1f, 36) },
                { "rb_pose_00", new LayerInfo(422.6f, 223.2f, 41) },
                { "rb_rays", new LayerInfo(424.0f, 185.0f, 42) }
            }),
            new ExerciseDef("DeadBug", "死虫", "伸展", "保持", "收回", new Dictionary<string, LayerInfo>
            {
                { "rb_lift_ink", new LayerInfo(355.6f, 155.8f, 16) },
                { "rb_hold_ink", new LayerInfo(487.7f, 155.8f, 26) },
                { "rb_lower_ink", new LayerInfo(423.9f, 311.3f, 36) },
                { "rb_pose_00", new LayerInfo(422.8f, 226.3f, 41) },
                { "rb_rays", new LayerInfo(424.0f, 185.0f, 42) }
            }),
        };
    }
}
