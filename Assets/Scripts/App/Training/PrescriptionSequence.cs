using System;
using System.Linq;

namespace SpineRecovery.App
{
    // One prescription item owns its coaches, game sets and final questionnaire.
    public static class PrescriptionSequence
    {
        internal static string PreviewKey(string actionId)
        {
            if (string.IsNullOrEmpty(actionId)) return null;
            var key = actionId.EndsWith("_coach", StringComparison.Ordinal) ? actionId.Substring(0, actionId.Length - 6)
                : actionId.EndsWith("_game", StringComparison.Ordinal) ? actionId.Substring(0, actionId.Length - 5) : null;
            return PreviewHint(key) != null ? key : null;
        }

        internal static string PreviewHint(string key) => key switch
        {
            "spine_relax" => "双手抱膝，缓慢将双膝靠近胸前，再放回双脚，双臂回到体侧。完成后点击下方按钮继续。",
            "curl_up_flat" => "双臂自然放在体侧，卷起上背，再缓慢躺回。",
            "dead_bug_legs_easy" => "双腿依次抬到桌面式，再依次放下，交替先抬腿。",
            "side_bridge_straight_left" => "左脚外侧撑地，抬髋至肩髋踝成线，再落髋。",
            "side_bridge_straight_right" => "右脚外侧撑地，抬髋至肩髋踝成线，再落髋。",
            "side_leg_lift_left" => "骨盆贴垫，双腿并拢同时侧抬，再一起放下。",
            "side_leg_lift_right" => "骨盆贴垫，双腿并拢同时侧抬，再一起放下。",
            "curl_up_overhead" => "卷起上背，双臂随上身起落，不向前摆。",
            _ => null
        };

        private static bool ValidPreviewSteps(TrainingAction[] steps, string first)
        {
            bool Pair(int i, string key) =>
                steps[i].actionId == key + "_coach" && steps[i].arTaskType == "coach_training" &&
                steps[i + 1].actionId == key + "_game" && steps[i + 1].arTaskType == "game_training";
            if ((steps.Length != 2 && steps.Length != 4) || !Pair(0, first)) return false;
            if (steps.Length == 2) return true; // Includes previously issued one-sided orders.
            string right = first switch
            {
                "side_bridge_straight_left" => "side_bridge_straight_right",
                "side_leg_lift_left" => "side_leg_lift_right",
                _ => null
            };
            return right != null && Pair(2, right) && steps[1].sets == steps[3].sets &&
                steps[1].reps == steps[3].reps && steps[1].restSeconds == steps[3].restSeconds;
        }

        public static bool TryGetOrderedSteps(TrainingPlan plan, out TrainingAction[] ordered)
        {
            ordered = null;
            if (plan?.prescriptionOrderId <= 0 || plan?.actions == null ||
                plan.actions.Length < 2 || plan.actions.Length > 420 || plan.actions.Any(a => a == null)) return false;
            var groups = plan.actions.GroupBy(a => a.prescriptionItemId).ToArray();
            if (groups.Length > 10 || !plan.actions.SequenceEqual(groups.SelectMany(g => g))) return false;
            var sequence = new TrainingAction[plan.actions.Length];
            int offset = 0;
            for (int position = 0; position < groups.Length; position++)
            {
                var steps = groups[position].ToArray();
                if (groups[position].Key <= 0 || steps.Any(a => a.prescriptionPosition != position ||
                    a.level != steps[0].level)) return false;
                if (!ActionThresholds.SupportsLevel(steps[0].actionId, steps[0].level)) return false;
                // The mobile plan sends the preview pair in AppShell. P16 can already be resolved to its coach.
                string preview = PreviewKey(steps[0].actionId);
                if (preview != null && steps[0].actionId == preview + "_coach")
                {
                    if (!ValidPreviewSteps(steps, preview) ||
                        steps.Any(step => (step.sceneName != "AppShell" &&
                            !(step.actionId == "spine_relax_coach" &&
                              TrainingActionCatalog.LessonForScene(step.sceneName) == TrainingActionCatalog.SpineRelax)) ||
                            !string.IsNullOrEmpty(step.movementVariant) ||
                            step.sets < 1 || step.sets > 20 || step.reps < 1 || step.reps > 100 ||
                            step.holdSeconds != 0 || step.restSeconds < 0 || step.restSeconds > 600)) return false;
                    steps.CopyTo(sequence, offset);
                    offset += steps.Length;
                    continue;
                }
                var first = TrainingActionCatalog.Find(steps[0].actionId);
                if (first == null) return false;
                var movement = steps[0].movementVariant;
                if (steps.Any(step => step.movementVariant != movement)) return false;
                if (!string.IsNullOrEmpty(movement) &&
                    ((first.Coach != "DeadBugPractice" && first.Coach != "BirdDogPractice") ||
                     (movement != "arms_only" && movement != "legs_only" && movement != "combined"))) return false;
                // A custom level must exist in both the prescribed game and its independent lesson.
                var variant = TrainingActionCatalog.LessonForVariant(first.Coach, movement);
                if (variant != null && variant.PrescriptionScene == variant.Scene &&
                    !ActionThresholds.SupportsLevel(variant.ModelAction, steps[0].level)) return false;
                bool bilateral = first.Key == "side_bridge" || first.Key == "side_bridge_hold30";
                if (bilateral ? steps.Length < 4 || steps.Length > 42 || steps.Length % 2 != 0 : steps.Length != 2) return false;
                // Older plans put both coaches first, then alternate left/right games.
                // Normalize them to the same per-side order as current Android plans.
                if (bilateral && steps[1].arTaskType == "coach_training")
                {
                    string right = first.Key.EndsWith("hold30") ? "side_bridge_right_hold30" : "side_bridge_right";
                    if (TrainingActionCatalog.Find(steps[1].actionId)?.Key != right) return false;
                    for (int index = 2; index < steps.Length; index++)
                        if (TrainingActionCatalog.Find(steps[index].actionId)?.Key != (index % 2 == 0 ? first.Key : right) || steps[index].arTaskType != "game_training") return false;
                    steps = steps.Where((_, i) => i % 2 == 0).Concat(steps.Where((_, i) => i % 2 == 1)).ToArray();
                }
                int rightStart = bilateral ? steps.Length / 2 : steps.Length;
                for (int i = 0; i < steps.Length; i++)
                {
                    var action = steps[i];
                    var entry = TrainingActionCatalog.Find(action.actionId);
                    string expectedKey = i >= rightStart
                        ? (first.Key.EndsWith("hold30") ? "side_bridge_right_hold30" : "side_bridge_right") : first.Key;
                    bool coach = i == 0 || i == rightStart;
                    if (entry == null || entry.Key != expectedKey || action.arTaskType != (coach ? "coach_training" : "game_training")) return false;
                    if (coach)
                    {
                        var lesson = TrainingActionCatalog.LessonForScene(action.sceneName);
                        if (lesson != null && lesson.Variant != movement) return false;
                        if (TrainingActionCatalog.ForCoach(action.sceneName) != TrainingActionCatalog.ForCoach(entry.Coach) ||
                            action.sets != 1 || action.reps != (bilateral ? 2 : 4) || action.holdSeconds != 0) return false;
                    }
                    else if ((action.sceneName != entry.Game && action.sceneName != TrainingActionCatalog.VariantGame(entry, movement)) ||
                        action.sets < 1 || action.sets > 20 ||
                        bilateral && action.sets != 1 || action.reps < 1 || action.reps > 100 ||
                        action.holdSeconds < 0 || action.holdSeconds > 600 ||
                        action.restSeconds < 0 || action.restSeconds > 600 || action.restSeconds != steps[1].restSeconds ||
                        action.reps != steps[1].reps || action.holdSeconds != steps[1].holdSeconds) return false;
                }
                steps.CopyTo(sequence, offset);
                offset += steps.Length;
            }
            ordered = sequence;
            return true;
        }
    }
}
