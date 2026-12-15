/// <summary>Game difficulty changes acceptance, never the prescribed dose or coach clock.</summary>
public static class GameDifficultyPolicy
{
    // The first release intentionally allows a useful but imperfect excursion.
    // All levels still require fresh calibrated input and the correct active limb.
    public static float HitThreshold(string level) => level=="simple"?35f:level=="hard"?60f:45f;
    public static bool IsLeg(RhythmBodyTarget target) => target==RhythmBodyTarget.LeftFoot || target==RhythmBodyTarget.RightFoot;
    public static float LegExtension(string level) => level=="simple"?.40f:level=="hard"?.52f:.45f;
    public static float LegHitThreshold(string level) => level=="simple"?16f:level=="hard"?32f:22f;
    public static float HitThreshold(string level,RhythmBodyTarget target) =>
        IsLeg(target) ? LegHitThreshold(level) : HitThreshold(level);
    public const float LegRestLimit = .39f;
    public const float ThighTolerance = 75f, ShinTolerance = 85f;
    public const float LegPerfectAngle = 32f, LegZeroAngle = 100f;
    public const float LegExtensionStart = .18f, LegExtensionFull = .65f;
    public const float LegRestStart = .80f, LegRestFull = .25f;
    public static float MinimumExtension(string level,RhythmBodyTarget target=RhythmBodyTarget.LeftHand)
    {
        return IsLeg(target) ? LegExtension(level)
            : (level=="simple"?.64f:level=="hard"?.76f:.70f);
    }
    public static float CatHoldExtension(string level) => LumbarCoachMode.ForAction("cat_camel").feedbackEnterMin;
    public static float FollowingThreshold(string level) => level=="simple"?50f:level=="hard"?70f:60f;
    public static float QualifiedPhaseFraction(string level) => level=="simple"?.70f:level=="hard"?.80f:.75f;
    public static float BridgeProgressTolerance(string level) => level=="simple"?.24f:level=="hard"?.16f:.20f;
}
