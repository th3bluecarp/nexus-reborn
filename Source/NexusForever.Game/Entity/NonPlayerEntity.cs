using NexusForever.Database.World.Model;
using NexusForever.Game.Abstract.Entity;
using NexusForever.Game.Abstract.Entity.Creature;
using NexusForever.Game.Abstract.Loot.Distribute;
using NexusForever.Game.Abstract.Entity.Movement;
using NexusForever.Game.Abstract.Entity.Stat;
using NexusForever.Game.Abstract.Spell;
using NexusForever.Game.Configuration.Model;
using NexusForever.Game.Static.Entity;
using NexusForever.GameTable.Model;
using NexusForever.Network.World.Entity;
using NexusForever.Network.World.Entity.Model;
using NexusForever.Script;
using NexusForever.Script.Template.Collection;
using NexusForever.Shared.Configuration;

namespace NexusForever.Game.Entity
{
    public class NonPlayerEntity : CreatureEntity, INonPlayerEntity
    {
        public override EntityType Type => EntityType.NonPlayer;

        public IVendorInfo VendorInfo { get; private set; }

        #region Dependency Injection

        public NonPlayerEntity(
            IMovementManager movementManager,
            IEntitySummonFactory entitySummonFactory,
            IStatUpdateManager<IUnitEntity> statUpdateManager,
            ISpellFactory spellFactory,
            ILootDistributor lootDistributor)
            : base(movementManager, entitySummonFactory, statUpdateManager, spellFactory, lootDistributor)
        {
            statUpdateManager.Initialise(this);
        }

        #endregion

        public override void Initialise(ICreatureInfo creatureInfo, EntityModel model)
        {
            base.Initialise(creatureInfo, model);

            // Captured health is a fixed value for this spawn, unless a more explicit client/template or world property fixes BaseHealth.
            // WorldEntity initialises every creature at MaxHealth, so promote the capture to BaseHealth as well as current health.
            EntityStatModel capturedHealth = model.EntityStat.FirstOrDefault(s => s.Stat == (byte)Static.Entity.Stat.Health);
            bool hasFixedHealth = creatureInfo.GetPropertyOverrides().Any(p => p.Property == Property.BaseHealth)
                || model.EntityProperty.Any(p => p.Property == Property.BaseHealth);
            // A capture is one moment of a live creature, so its health may have been taken mid-fight. It only raises the maximum:
            // a captured value below the computed maximum is treated as a wounded creature, not as a smaller health pool.
            if (Type == EntityType.NonPlayer && capturedHealth != null && !hasFixedHealth && capturedHealth.Value > MaxHealth)
            {
                MaxHealth = (uint)capturedHealth.Value;
                Health = MaxHealth;
            }

            if (model.EntityVendor != null)
            {
                CreateFlags |= EntityCreateFlag.HasInteractionPrereq;
                VendorInfo = new VendorInfo(model);
            }
        }

        /// <summary>
        /// Apply the creature's own property overrides, then give an ordinary NPC the health its client overrides stand for.
        /// </summary>
        protected override void ApplyCreaturePropertyOverrides(IEnumerable<ICreatureInfoProperty> overrides)
        {
            base.ApplyCreaturePropertyOverrides(overrides);

            // AiTurrets and other entity types that reuse this class keep the plain rule: a BaseHealth override is the whole health.
            if (Type != EntityType.NonPlayer)
                return;

            float? health = ClientOverrideHealth(overrides, CreatureInfo, CreatureInfo.DifficultyEntry,
                base.CalculateDefaultProperty(Property.BaseHealth), base.CalculateDefaultProperty(Property.Stamina));
            if (health.HasValue)
                SetBaseProperty(Property.BaseHealth, health.Value);
        }

        protected override IEntityModel BuildEntityModel()
        {
            return new NonPlayerEntityModel
            {
                CreatureId        = CreatureId,
                QuestChecklistIdx = QuestChecklistIdx
            };
        }

        /// <summary>
        /// Initialise <see cref="IScriptCollection"/> for <see cref="INonPlayerEntity"/>.
        /// </summary>
        protected override void InitialiseScriptCollection(List<string> names)
        {
            scriptCollection = ScriptManager.Instance.InitialiseOwnedCollection<INonPlayerEntity>(this);
            ScriptManager.Instance.InitialiseEntityScripts<INonPlayerEntity>(scriptCollection, this, names);
        }

        /// <summary>
        /// Calculate default property value for supplied <see cref="Property"/>.
        /// </summary>
        /// <remarks>
        /// Default property values are not sent to the client, they are also calculated by the client and are replaced by any property updates.
        /// </remarks>
        protected override float CalculateDefaultProperty(Property property)
        {
            float value = ApplyCreatureMultipliers(base.CalculateDefaultProperty(property), CreatureInfo, CreatureInfo.DifficultyEntry, property);

            // Only ordinary NPCs get the inferred stamina share. AiTurrets and other entity types that happen to reuse this class stay unchanged.
            if (property == Property.BaseHealth && Type == EntityType.NonPlayer)
            {
                float factor = CreatureStaminaHealthFactor;
                if (factor > 0f)
                {
                    float stamina = ApplyCreatureMultipliers(
                        base.CalculateDefaultProperty(Property.Stamina), CreatureInfo, CreatureInfo.DifficultyEntry, Property.Stamina);
                    value += factor * stamina;
                }
            }

            return value;
        }

        internal static float CreatureStaminaHealthFactor
            => Math.Max(SharedConfiguration.Instance.Get<RealmConfig>()?.CreatureStaminaHealthFactor ?? 14f, 0f);

        /// <summary>
        /// Max health of an ordinary NPC whose BaseHealth or Stamina is overridden by the client's Creature2OverrideProperties table, null
        /// when those overrides do not decide its health.
        /// </summary>
        /// <remarks>
        /// Retail health is BaseHealth plus the stamina share. A client override replaces its own part only and is taken raw, with no
        /// archetype, difficulty or tier multiplier; the other part comes from the level row (<paramref name="levelHealth"/>,
        /// <paramref name="levelStamina"/>) with its multipliers as usual. Null leaves what is already applied: a world
        /// creature_info_property BaseHealth is ours and stays the final health, and with a stamina factor of 0 a BaseHealth override is
        /// the whole health again, as it was before the stamina share existed.
        /// </remarks>
        internal static float? ClientOverrideHealth(IEnumerable<ICreatureInfoProperty> overrides, ICreatureInfo creatureInfo,
            Creature2DifficultyEntry difficulty, float levelHealth, float levelStamina)
        {
            float factor = CreatureStaminaHealthFactor;
            if (factor <= 0f)
                return null;

            ICreatureInfoProperty health = overrides.FirstOrDefault(p => p.Property == Property.BaseHealth);
            if (health is { IsClient: false })
                return null;

            ICreatureInfoProperty stamina = overrides.FirstOrDefault(p => p.Property == Property.Stamina && p.IsClient);
            if (health == null && stamina == null)
                return null;

            float baseHealth = health?.Value ?? ApplyCreatureMultipliers(levelHealth, creatureInfo, difficulty, Property.BaseHealth);
            return baseHealth + factor * HealthStamina(overrides, creatureInfo, difficulty, levelStamina);
        }

        /// <summary>
        /// Stamina that counts towards an ordinary NPC's health: a client Stamina override raw, otherwise the level stamina with its multipliers.
        /// </summary>
        internal static float HealthStamina(IEnumerable<ICreatureInfoProperty> overrides, ICreatureInfo creatureInfo,
            Creature2DifficultyEntry difficulty, float levelStamina)
        {
            ICreatureInfoProperty stamina = overrides.FirstOrDefault(p => p.Property == Property.Stamina && p.IsClient);
            return stamina?.Value ?? ApplyCreatureMultipliers(levelStamina, creatureInfo, difficulty, Property.Stamina);
        }

        internal static float ApplyCreatureMultipliers(float value, ICreatureInfo creatureInfo, Creature2DifficultyEntry difficulty, Property property)
        {
            uint index = (uint)property;
            value *= creatureInfo.ArcheTypeEntry?.UnitPropertyMultiplier[index] ?? 1f;
            value *= difficulty?.UnitPropertyMultiplier[index] ?? 1f;
            value *= creatureInfo.TierEntry?.UnitPropertyMultiplier[index] ?? 1f;
            return value;
        }
    }
}
