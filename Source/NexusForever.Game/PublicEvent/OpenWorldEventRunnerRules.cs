using NexusForever.Database.World.Model;
using NexusForever.Game.Static.PublicEvent;

namespace NexusForever.Game.PublicEvent
{
    /// <summary>
    /// Pure decisions used by <see cref="OpenWorldEventRunner"/> and its focused command-line checks.
    /// </summary>
    public static class OpenWorldEventRunnerRules
    {
        public static bool ShouldAttach(bool enabled, bool hasOwnedScripts, int stageRowCount)
            => enabled && !hasOwnedScripts && stageRowCount > 0;

        public static uint? NextStage(IEnumerable<PublicEventStageModel> stages, uint currentStage)
            => stages.Select(row => row.Stage)
                .Where(stage => stage > currentStage)
                .Distinct()
                .Order()
                .Cast<uint?>()
                .FirstOrDefault();

        public static bool CanCreditKill(PublicEventStatus objectiveStatus, bool eventFinished)
            => objectiveStatus == PublicEventStatus.Active && !eventFinished;
    }
}
