using System.Collections.Immutable;
using NexusForever.Database;
using NexusForever.Database.World;
using NexusForever.Database.World.Model;

namespace NexusForever.Game.PublicEvent
{
    /// <summary>
    /// Immutable public-event runner data, loaded once for the lifetime of the world server.
    /// </summary>
    public sealed class OpenWorldEventDataManager
    {
        private readonly ImmutableDictionary<uint, ImmutableArray<PublicEventStageModel>> stagesByEvent;
        private readonly ImmutableDictionary<uint, ImmutableArray<PublicEventObjectiveUnitModel>> unitsByObjective;

        public OpenWorldEventDataManager(IDatabaseManager databaseManager)
        {
            WorldDatabase database = databaseManager.GetDatabase<WorldDatabase>();
            stagesByEvent = database.GetPublicEventStages()
                .GroupBy(row => row.EventId)
                .ToImmutableDictionary(
                    group => group.Key,
                    group => group.OrderBy(row => row.Stage).ThenBy(row => row.ObjectiveId).ToImmutableArray());
            unitsByObjective = database.GetPublicEventObjectiveUnits()
                .GroupBy(row => row.ObjectiveId)
                .ToImmutableDictionary(
                    group => group.Key,
                    group => group.OrderBy(row => row.CreatureId).ToImmutableArray());
        }

        public ImmutableArray<PublicEventStageModel> GetStages(uint eventId)
            => stagesByEvent.GetValueOrDefault(eventId, []);

        public ImmutableArray<PublicEventObjectiveUnitModel> GetUnits(uint objectiveId)
            => unitsByObjective.GetValueOrDefault(objectiveId, []);
    }
}
