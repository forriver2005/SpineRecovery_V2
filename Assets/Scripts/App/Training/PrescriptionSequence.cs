using System;
using System.Linq;

namespace SpineRecovery.App
{
    // One prescription item owns its coaches, game sets and final questionnaire.
    public static class PrescriptionSequence
    {
        public static bool IsValid(TrainingPlan plan)
        {
            if (plan?.prescriptionOrderId <= 0 || plan?.actions == null ||
                plan.actions.Length < 2 || plan.actions.Length > 420 || plan.actions.Any(a => a == null)) return false;
            var groups = plan.actions.GroupBy(a => a.prescriptionItemId).ToArray();
            if (groups.Length > 10 || !plan.actions.SequenceEqual(groups.SelectMany(g => g))) return false;
            for (int position = 0; position < groups.Length; position++)
            {
                var steps = groups[position].ToArray();
                if (groups[position].Key <= 0 || steps.Any(a => a.prescriptionPosition != position ||
                    a.level != steps[0].level || (a.level != "simple" && a.level != "standard" && a.level != "hard"))) return false;
                var first = TrainingActionCatalog.Find(steps[0].actionId);
                if (first == null) return false;
                bool bilateral = first.Key == "side_bridge" || first.Key == "side_bridge_hold30";
                if (bilateral ? steps.Length < 4 || steps.Length > 42 || steps.Length % 2 != 0 : steps.Length != 2) return false;
                if (bilateral && steps[1].arTaskType == "coach_training")
                {
                    string right = first.Key.EndsWith("hold30") ? "side_bridge_right_hold30" : "side_bridge_right";
                    if (TrainingActionCatalog.Find(steps[1].actionId)?.Key != right) return false;
                    for (int index = 2; index < steps.Length; index++)
                        if (TrainingActionCatalog.Find(steps[index].actionId)?.Key != (index % 2 == 0 ? first.Key : right) || steps[index].arTaskType != "game_training") return false;
                    steps = new[] { steps[0] }.Concat(steps.Skip(2).Where((_, i) => i % 2 == 0))
                        .Concat(new[] { steps[1] }).Concat(steps.Skip(2).Where((_, i) => i % 2 == 1)).ToArray();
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
            }
            return true;
        }
    }
}
