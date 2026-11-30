﻿using NexusForever.Database.World.Model;
using NexusForever.Game.Abstract.Entity;
using NexusForever.Game.Abstract.Loot.Generate;
using NexusForever.Game.Abstract.Loot.Generate.Condition;
using NexusForever.Game.Static.Loot;
using NexusForever.Shared;

namespace NexusForever.Game.Loot.Generate
{
    public class LootGroup : ILootGroup
    {
        // condition is ignored for conditionType None. This sentinel opts only newly generated archive groups into weighted single selection.
        private const uint WeightedSingleSelection = uint.MaxValue;

        public ulong Id { get; private set; }
        public float Probability { get; private set; }
        public uint MinCount { get; private set; }
        public uint MaxCount { get; private set; }
        public LootConditionType ConditionType { get; private set; }
        public uint Condition { get; private set; }

        private readonly List<ILootGenerator> lootGenerators = [];

        #region Dependency Injection

        private readonly IFactory<ILootGroup> lootGroupFactory;
        private readonly IFactory<ILootItem> lootItemFactory;
        private readonly ILootGenerationConditionManager lootGenerationConditionManager;

        public LootGroup(
            IFactory<ILootGroup> lootGroupFactory,
            IFactory<ILootItem> lootItemFactory,
            ILootGenerationConditionManager lootGenerationConditionManager)
        {
            this.lootGroupFactory               = lootGroupFactory;
            this.lootItemFactory                = lootItemFactory;
            this.lootGenerationConditionManager = lootGenerationConditionManager;
        }

        #endregion

        /// <summary>
        /// Initiaise <see cref="ILootGroup"/> from specified model.
        /// </summary>
        /// <remarks>
        /// Also initialises any child loot groups owned by this loot group.
        /// </remarks>
        /// <param name="lootGroupModel">The model containing data for this loot group.</param>
        /// <param name="lootGroupBuilder">The builder used to create and initialise related loot groups.</param>
        public void Initialise(LootGroupModel lootGroupModel, ILootGroupBuilder lootGroupBuilder)
        {
            Id            = lootGroupModel.Id;
            Probability   = lootGroupModel.Probability;
            MinCount      = lootGroupModel.MinCount;
            MaxCount      = lootGroupModel.MaxCount;
            ConditionType = lootGroupModel.ConditionType;
            Condition     = lootGroupModel.Condition;

            foreach (LootGroupModel childLootGroupModel in lootGroupBuilder.GetLootGroupChildren(lootGroupModel.Id))
            {
                ILootGroup childLootGroup = lootGroupFactory.Resolve();
                childLootGroup.Initialise(childLootGroupModel, lootGroupBuilder);
                lootGenerators.Add(childLootGroup);
            }

            foreach (LootItemModel lootItemModel in lootGroupModel.Item)
            {
                ILootItem lootItem = lootItemFactory.Resolve();
                lootItem.Initialise(lootItemModel);
                lootGenerators.Add(lootItem);
            }
        }

        /// <summary>
        /// Determines whether this generator can generate loot.
        /// </summary>
        public bool CanGenerateLoot()
        {
            // Probability is a percentage chance (0-100) for this generator to produce loot
            double roll = Random.Shared.NextDouble() * 100d;
            return roll < Probability;
        }

        /// <summary>
        /// Generates loot and adds it to the specified loot builder.
        /// </summary>
        /// <param name="lootBuilder">The loot builder to add generated loot to.</param>
        /// <param name="players">The players eligible to receive the generated loot.</param>
        public void GenerateLoot(ILootBuilder lootBuilder, IEnumerable<IPlayer> players)
        {
            List<IPlayer> eligiblePlayers = GetEligiblePlayers(players);
            if (eligiblePlayers.Count == 0)
                return;

            if (ConditionType == LootConditionType.None && Condition == WeightedSingleSelection && MinCount == 1u && MaxCount == 1u)
            {
                GenerateWeightedSingleLoot(lootBuilder, eligiblePlayers);
                return;
            }

            List<ILootGenerator> eligibleLootGenerators = lootGenerators
                .Where(g => g.CanGenerateLoot())
                .ToList();

            if (MaxCount != 0 && eligibleLootGenerators.Count > MaxCount)
            {
                // If more than the maximum were selected, remove the lowest probability generators
                // until the maximum count is reached.
                IEnumerable<ILootGenerator> reducedLootGenerators = eligibleLootGenerators
                    .OrderBy(g => g.Probability)
                    .Take(eligibleLootGenerators.Count - (int)MaxCount);

                foreach (ILootGenerator lootGenerator in reducedLootGenerators)
                    eligibleLootGenerators.Remove(lootGenerator);
            }

            if (MinCount != 0 && eligibleLootGenerators.Count < MinCount)
            {
                // If fewer than the minimum were selected, fill the remainder with the highest probability
                // generators not already selected. The minimum count may still not be reached.
                IEnumerable<ILootGenerator> additionalLootGenerators = lootGenerators
                    .Except(eligibleLootGenerators)
                    .OrderByDescending(g => g.Probability)
                    .Take((int)MinCount - eligibleLootGenerators.Count);

                eligibleLootGenerators.AddRange(additionalLootGenerators);
            }

            foreach (ILootGenerator lootGenerator in eligibleLootGenerators)
                lootGenerator.GenerateLoot(lootBuilder, eligiblePlayers);
        }

        private void GenerateWeightedSingleLoot(ILootBuilder lootBuilder, List<IPlayer> eligiblePlayers)
        {
            double totalWeight = lootGenerators.Where(g => g.Probability > 0f).Sum(g => (double)g.Probability);
            if (totalWeight <= 0d)
                return;

            double roll = Random.Shared.NextDouble() * totalWeight;
            foreach (ILootGenerator lootGenerator in lootGenerators.Where(g => g.Probability > 0f))
            {
                roll -= lootGenerator.Probability;
                if (roll >= 0d)
                    continue;

                lootGenerator.GenerateLoot(lootBuilder, eligiblePlayers);
                return;
            }
        }

        private List<IPlayer> GetEligiblePlayers(IEnumerable<IPlayer> players)
        {
            List<IPlayer> eligiblePlayers = [];

            foreach (IPlayer player in players)
                if (PlayerMeetsConditions(player))
                    eligiblePlayers.Add(player);

            return eligiblePlayers;
        }

        private bool PlayerMeetsConditions(IPlayer player)
        {
            if (ConditionType != LootConditionType.None)
            {
                bool result = lootGenerationConditionManager.Meets(player, ConditionType, Condition);
                if (!result)
                    return false;
            }

            return true;
        }
    }
}
