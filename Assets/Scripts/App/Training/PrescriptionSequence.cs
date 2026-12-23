using System;
using System.Linq;

namespace SpineRecovery.App
{
    // One prescription item owns its coaches, game sets and final questionnaire.
    public static class PrescriptionSequence
    {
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
                // V2 results require two mode slots, but P16 has one model-only view.
                if (steps[0].actionId == "spine_relax_coach")
                {
                    if (steps.Length != 2 || steps[1].actionId != "spine_relax_game" ||
                        steps[0].arTaskType != "coach_training" || steps[1].arTaskType != "game_training" ||
                        steps.Any(step => step.sceneName != "AppShell" || !string.IsNullOrEmpty(step.movementVariant) ||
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
                        if (TrainingActionCatalog.ForCoach(action.sceneName) != TrainingActionCatalog.ForCoach(entry.Coach) ||
                            action.sets != 1 || action.reps != (bilateral ? 2 : 4) || action.holdSeconds != 0) return false;
                    }
                    else if (action.sceneName != entry.Game || action.sets < 1 || action.sets > 20 ||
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
