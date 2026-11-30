using System.Numerics;
using NexusForever.Game.Abstract.Combat;
using NexusForever.Game.Abstract.Entity;
using NexusForever.Game.Abstract.Entity.Movement;
using NexusForever.Game.Abstract.Entity.Stat;
using NexusForever.Game.Abstract.Loot.Distribute;
using NexusForever.Game.Abstract.Spell;
using NexusForever.Game.Configuration;
using NexusForever.Network.World.Message.Model;

namespace NexusForever.Game.Entity
{
    /// <summary>
    /// An <see cref="ICreatureEntity"/> is an extension to <see cref="IUnitEntity"/> which contains logic specific to non player controlled combat entities.
    /// </summary>
    public abstract class CreatureEntity : UnitEntity, ICreatureEntity
    {
        #region Dependency Injection

        private readonly ILootDistributor lootDistributor;

        public CreatureEntity(
            IMovementManager movementManager,
            IEntitySummonFactory entitySummonFactory,
            IStatUpdateManager statUpdateManager,
            ISpellFactory spellFactory,
            ILootDistributor lootDistributor)
            : base(movementManager, entitySummonFactory, statUpdateManager, spellFactory)
        {
            this.lootDistributor = lootDistributor;
        }

        #endregion

        // Players in vision, kept only so a moving creature can check its own range against them (OnRelocate). Not allocated
        // until the first player comes into vision.
        private List<IPlayer> visiblePlayers;
        private long nextMovingRangeCheck;

        // a moving creature checks its own range at most this often, about 2 m of travel for a fast patrol
        private const long MovingRangeCheckInterval = 250L;

        /// <summary>
        /// Add tracked <see cref="IGridEntity"/> that is in vision range.
        /// </summary>
        protected override void AddVisible(IGridEntity entity)
        {
            if (entity is IPlayer player)
                (visiblePlayers ??= []).Add(player);

            base.AddVisible(entity);
        }

        /// <summary>
        /// Remove tracked <see cref="IGridEntity"/> that is no longer in vision range.
        /// </summary>
        protected override void RemoveVisible(IGridEntity entity)
        {
            if (entity is IPlayer player)
                visiblePlayers?.Remove(player);

            base.RemoveVisible(entity);
        }

        /// <summary>
        /// Invoked when <see cref="ICreatureEntity"/> is relocated.
        /// </summary>
        /// <remarks>
        /// A relocate only makes the entities in vision check the mover against their own range, so a creature that walked up to
        /// a player who stood still never noticed them: a patrol did not pull, and a player it had passed once stayed "in range"
        /// for good. A moving creature with a range check (proximity aggro of CombatAI, script range events) now also checks
        /// its own range against the players in its vision, through the same CheckEntityInRange that a moving player triggers,
        /// so the rules are the scripts' own (OnEnterRange, OnExitRange). With no player in vision this is one comparison.
        /// </remarks>
        protected override void OnRelocate(Vector3 vector)
        {
            base.OnRelocate(vector);

            if (visiblePlayers == null || visiblePlayers.Count == 0 || !RangeCheck.HasValue || Map == null)
                return;

            long now = Environment.TickCount64;
            if (now < nextMovingRangeCheck || !PatrolConfig.MovingCreatureAggro)
                return;

            nextMovingRangeCheck = now + MovingRangeCheckInterval;

            // backwards and bounds checked: a script reacting to a player in range may change who is in vision
            for (int i = visiblePlayers.Count - 1; i >= 0; i--)
                if (i < visiblePlayers.Count)
                    CheckEntityInRange(visiblePlayers[i]);
        }

        protected override void GenerateRewards(IUnitEntity killer)
        {
            base.GenerateRewards(killer);

            lootDistributor.Distribute(this);
        }

        /// <summary>
        /// A creature's range check (proximity aggro, script range events) also needs the unit near its own height. Distances
        /// here are horizontal (MathsExtensions.GetDistance leaves Y out), so a Darkspur Bruiser standing 35 m under a ledge was
        /// "8.6 m" from a player fighting on it, joined that fight and climbed through the air (Darkspur Payback, 2026-11-24).
        /// The limit is the check's own range, at least 15 m (SEMANTICS: creatures notice their own level).
        /// </summary>
        protected override bool IsInRange(IGridEntity target)
        {
            if (!base.IsInRange(target))
                return false;

            float heightLimit = MathF.Max(RangeCheck ?? 0f, 15f);
            return MathF.Abs(Position.Y - target.Position.Y) <= heightLimit;
        }

        /// <summary>
        /// Set target to supplied <see cref="IUnitEntity"/>.
        /// </summary>
        /// <remarks>
        /// A null target will clear the current target.
        /// </remarks>
        public override void SetTarget(IWorldEntity target, uint threat = 0)
        {
            base.SetTarget(target, threat);

            if (target is IPlayer player)
            {
                // plays aggro sound at client, maybe more??
                player.Session.EnqueueMessageEncrypted(new ServerEntityAggroSwitch
                {
                    UnitId   = Guid,
                    TargetId = TargetGuid.Value
                });
            }
        }

        /// <summary>
        /// Invoked when <see cref="ICreatureEntity"/> is targeted by another <see cref="IUnitEntity"/>.
        /// </summary>
        public override void OnTargeted(IUnitEntity source)
        {
            base.OnTargeted(source);

            // client only processes threat list message if the source matches the current target
            if (InCombat && source is IPlayer player)
                ThreatManager.SendThreatList(player.Session);
        }

        /// <summary>
        /// Invoked when a new <see cref="IHostileEntity"/> is added to the threat list.
        /// </summary>
        public override void OnThreatAddTarget(IHostileEntity hostile)
        {
            ThreatManager.BroadcastThreatList();
            base.OnThreatAddTarget(hostile);
        }

        /// <summary>
        /// Invoked when an existing <see cref="IHostileEntity"/> is removed from the threat list.
        /// </summary>
        public override void OnThreatRemoveTarget(IHostileEntity hostile)
        {
            ThreatManager.BroadcastThreatList();
            base.OnThreatRemoveTarget(hostile);
        }

        /// <summary>
        /// Invoked when an existing <see cref="IHostileEntity"/> is update on the threat list.
        /// </summary>
        public override void OnThreatChange(IHostileEntity hostile)
        {
            ThreatManager.BroadcastThreatList();
            base.OnThreatChange(hostile);
        }
    }
}
