using System.Collections.Immutable;
using System.Numerics;
using Microsoft.Extensions.Logging;
using NexusForever.Database.World.Model;
using NexusForever.Game.Abstract.Entity;
using NexusForever.Game.Abstract.Entity.Creature;
using NexusForever.Game.Abstract.PublicEvent;
using NexusForever.Game.Configuration.Model;
using NexusForever.Game.Static.PublicEvent;
using NexusForever.Shared.Configuration;

namespace NexusForever.Game.PublicEvent
{
    /// <summary>
    /// Drives stages and runtime creatures for a scriptless open-world public event from world data.
    /// </summary>
    public sealed class OpenWorldEventRunner
    {
        private sealed record PendingSpawn(PublicEventObjectiveUnitModel Row, double Seconds);

        private readonly ILogger<OpenWorldEventRunner> log;
        private readonly OpenWorldEventDataManager dataManager;
        private readonly ICreatureInfoManager creatureInfoManager;

        private IPublicEvent publicEvent;
        private ImmutableArray<PublicEventStageModel> stages = [];
        private readonly HashSet<uint> requiredObjectives = [];
        private readonly Dictionary<uint, HashSet<IUnitEntity>> unitsByObjective = [];
        private readonly List<PendingSpawn> pendingSpawns = [];
        private uint currentStage;

        public bool IsActive => publicEvent != null;

        public OpenWorldEventRunner(
            ILogger<OpenWorldEventRunner> log,
            OpenWorldEventDataManager dataManager,
            ICreatureInfoManager creatureInfoManager)
        {
            this.log = log;
            this.dataManager = dataManager;
            this.creatureInfoManager = creatureInfoManager;
        }

        public bool TryInitialise(IPublicEvent owner, bool hasOwnedScripts)
        {
            RealmConfig config;
            try
            {
                config = SharedConfiguration.Instance.Get<RealmConfig>();
            }
            catch (Exception)
            {
                config = null;
            }

            ImmutableArray<PublicEventStageModel> eventStages = dataManager.GetStages(owner.Id);
            if (!OpenWorldEventRunnerRules.ShouldAttach(config?.OpenWorldEventRunner != false, hasOwnedScripts, eventStages.Length))
                return false;

            publicEvent = owner;
            stages = eventStages;
            currentStage = stages[0].Stage;

            foreach (IPublicEventObjective objective in owner.GetTeams().SelectMany(team => team.GetObjectives()))
            {
                if (objective.Status == PublicEventStatus.Active)
                {
                    if (objective.Entry.PublicEventObjectiveCategoryEnum == PublicEventObjectiveCategory.Main)
                        requiredObjectives.Add(objective.Entry.Id);
                    SpawnObjectiveUnits(objective.Entry.Id);
                }
                else if (objective.Entry.PublicEventObjectiveCategoryEnum == PublicEventObjectiveCategory.Optional
                    && objective.Entry.FailureTimeMs > 0u)
                    owner.ActivateObjective(objective.Entry.Id);
            }

            foreach (PublicEventStageModel row in stages)
                requiredObjectives.Add(row.ObjectiveId);

            ActivateStage(currentStage);
            log.LogInformation("Open-world runner attached to public event {EventId} with {StageCount} stage(s).",
                owner.Id, stages.Select(row => row.Stage).Distinct().Count());
            return true;
        }

        public bool IsObjectiveRequired(uint objectiveId) => requiredObjectives.Contains(objectiveId);

        public void OnObjectiveStatus(IPublicEventObjective objective)
        {
            if (!IsActive)
                return;

            if (objective.Status == PublicEventStatus.Active)
                SpawnObjectiveUnits(objective.Entry.Id);
            else
                RemoveLivingObjectiveUnits(objective.Entry.Id);

            if (objective.Status != PublicEventStatus.Succeeded
                || !stages.Any(row => row.Stage == currentStage && row.ObjectiveId == objective.Entry.Id))
                return;

            bool stageComplete = stages
                .Where(row => row.Stage == currentStage)
                .All(row => FindObjective(row.ObjectiveId)?.Status == PublicEventStatus.Succeeded);
            if (!stageComplete)
                return;

            uint? nextStage = OpenWorldEventRunnerRules.NextStage(stages, currentStage);
            if (!nextStage.HasValue)
                return;

            currentStage = nextStage.Value;
            ActivateStage(currentStage);
        }

        public void Update(double lastTick)
        {
            if (!IsActive || pendingSpawns.Count == 0)
                return;

            for (int i = pendingSpawns.Count - 1; i >= 0; i--)
            {
                PendingSpawn pending = pendingSpawns[i] with { Seconds = pendingSpawns[i].Seconds - lastTick };
                if (pending.Seconds > 0d)
                {
                    pendingSpawns[i] = pending;
                    continue;
                }

                pendingSpawns.RemoveAt(i);
                if (FindObjective(pending.Row.ObjectiveId)?.Status == PublicEventStatus.Active)
                    SpawnUnit(pending.Row);
            }
        }

        public void Finalise()
        {
            pendingSpawns.Clear();
            unitsByObjective.Clear();
            requiredObjectives.Clear();
            stages = [];
            publicEvent = null;
        }

        private void ActivateStage(uint stage)
        {
            foreach (PublicEventStageModel row in stages.Where(row => row.Stage == stage))
                publicEvent.ActivateObjective(row.ObjectiveId, row.TargetCount ?? 0u);
        }

        private IPublicEventObjective FindObjective(uint objectiveId)
        {
            return publicEvent.GetTeams()
                .SelectMany(team => team.GetObjectives())
                .FirstOrDefault(objective => objective.Entry.Id == objectiveId);
        }

        private void SpawnObjectiveUnits(uint objectiveId)
        {
            foreach (PublicEventObjectiveUnitModel row in dataManager.GetUnits(objectiveId))
                for (uint i = 0; i < row.Count; i++)
                    SpawnUnit(row);
        }

        private void SpawnUnit(PublicEventObjectiveUnitModel row)
        {
            ICreatureInfo creatureInfo = creatureInfoManager.GetCreatureInfo(row.CreatureId);
            if (creatureInfo == null)
            {
                log.LogError("Public event {EventId} objective {ObjectiveId} names missing creature {CreatureId}.",
                    publicEvent.Id, row.ObjectiveId, row.CreatureId);
                return;
            }

            INonPlayerEntity entity = publicEvent.CreateEntity<INonPlayerEntity>();
            entity.Initialise(creatureInfo);
            entity.SetKillCreditCallback(player => OnUnitKilled(row, entity, player));
            entity.AddToMap(publicEvent.Map, new Vector3(row.X, row.Y, row.Z));
            if (!unitsByObjective.TryGetValue(row.ObjectiveId, out HashSet<IUnitEntity> units))
            {
                units = [];
                unitsByObjective.Add(row.ObjectiveId, units);
            }
            units.Add(entity);
        }

        private void OnUnitKilled(PublicEventObjectiveUnitModel row, IUnitEntity entity, IPlayer player)
        {
            unitsByObjective.GetValueOrDefault(row.ObjectiveId)?.Remove(entity);
            PublicEventStatus status = FindObjective(row.ObjectiveId)?.Status ?? PublicEventStatus.Inactive;
            if (!OpenWorldEventRunnerRules.CanCreditKill(status, publicEvent.HasFinished))
                return;

            IPublicEventObjective objective = FindObjective(row.ObjectiveId);
            int remainingUnits = unitsByObjective.GetValueOrDefault(row.ObjectiveId)?.Count ?? 0;
            int credit = OpenWorldEventRunnerRules.KillCredit(
                objective?.Entry.PublicEventObjectiveTypeEnum ?? PublicEventObjectiveType.KillEventObjectiveUnit,
                remainingUnits);
            if (credit > 0)
                publicEvent.UpdateObjective(player, row.ObjectiveId, credit);
            if (row.RespawnSeconds > 0u && !publicEvent.HasFinished
                && FindObjective(row.ObjectiveId)?.Status == PublicEventStatus.Active)
                pendingSpawns.Add(new PendingSpawn(row, row.RespawnSeconds));
        }

        private void RemoveLivingObjectiveUnits(uint objectiveId)
        {
            if (!unitsByObjective.Remove(objectiveId, out HashSet<IUnitEntity> units))
                return;

            foreach (IUnitEntity entity in units)
                if (entity.IsAlive && entity.InWorld)
                    entity.RemoveFromMap();

            pendingSpawns.RemoveAll(pending => pending.Row.ObjectiveId == objectiveId);
        }
    }
}
