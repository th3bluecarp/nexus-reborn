using NexusForever.Game.Abstract.Quest;
using Microsoft.Extensions.DependencyInjection;
using NexusForever.Shared;
using System.Numerics;
using Newtonsoft.Json.Linq;
using NexusForever.Database.World.Model;
using NexusForever.Game.Abstract.Chat;
using NexusForever.Game.Abstract.Entity;
using NexusForever.Game.Abstract.Entity.Creature;
using NexusForever.Game.Abstract.Entity.Movement;
using NexusForever.Game.Abstract.Entity.Movement.Command;
using NexusForever.Game.Abstract.Loot;
using NexusForever.Game.Abstract.Map;
using NexusForever.Game.Abstract.Reputation;
using NexusForever.Game.Chat;
using NexusForever.Game.Configuration.Model;
using NexusForever.Game.Loot;
using NexusForever.Game.CSI;
using NexusForever.Game.Entity.Movement;
using NexusForever.Game.Map.Search;
using NexusForever.Game.Prerequisite;
using NexusForever.Game.Reputation;
using NexusForever.Game.Spell;
using NexusForever.Game.Static.Spell;
using NexusForever.Game.Static.Chat;
using NexusForever.Game.Static.Entity;
using NexusForever.Game.Static.PublicEvent;
using NexusForever.Game.Static.Quest;
using NexusForever.Game.Static.Reputation;
using NexusForever.GameTable;
using NexusForever.GameTable.Model;
using NexusForever.GameTable.Static;
using NexusForever.Network.Message;
using NexusForever.Network.World.Entity;
using NexusForever.Network.World.Message.Model;
using NexusForever.Network.World.Message.Model.Shared;
using NexusForever.Network.World.Message.Model.Spell;
using NexusForever.Script;
using NexusForever.Script.Template;
using NexusForever.Script.Template.Collection;
using NexusForever.Shared.Configuration;

namespace NexusForever.Game.Entity
{
    public abstract class WorldEntity : GridEntity, IWorldEntity
    {
        public abstract EntityType Type { get; }
        public EntityCreateFlag CreateFlags { get; set; }

        public Vector3 Rotation
        {
            get => MovementManager.GetRotation();
            set => MovementManager.SetRotation(value, false);
        }

        public WorldZoneEntry Zone { get; private set; }
        public uint EntityId { get; protected set; }

        public ICreatureInfo CreatureInfo
        {
            get => creatureInfo;
            set
            {
                creatureInfo = value;
                SetVisualEmit(true);
            }
        }

        private ICreatureInfo creatureInfo;

        /// <summary>
        /// World database model this entity was spawned from, null for entities created at runtime (summons, scripts).
        /// </summary>
        protected EntityModel SpawnModel { get; private set; }

        public uint CreatureId => CreatureInfo?.Entry.Id ?? 0u;

        public Creature2DisplayInfoEntry CreatureDisplayEntry
        {
            get => creatureDisplayEntry;
            set
            {
                creatureDisplayEntry = value;
                SetVisualEmit(true);
            }
        }

        public uint DisplayInfoId => CreatureDisplayEntry?.Id ?? 0u;

        private Creature2DisplayInfoEntry creatureDisplayEntry;

        public Creature2OutfitInfoEntry CreatureOutfitEntry
        {
            get => creatureOutfitEntry;
            set
            {
                creatureOutfitEntry = value;
                SetVisualEmit(true);
            }
        }

        private Creature2OutfitInfoEntry creatureOutfitEntry;

        public ushort OutfitInfoId => (ushort)(CreatureOutfitEntry?.Id ?? 0u);

        public Faction Faction1 { get; set; }
        public Faction Faction2 { get; set; }

        public byte QuestChecklistIdx { get; private set; }

        public ulong ActivePropId { get; private set; }
        public ushort WorldSocketId { get; private set; }

        public EntitySplineModel Spline { get; private set; }

        public Vector3 LeashPosition { get; protected set; }
        public float LeashRange { get; protected set; } = 15f;
        public IMovementManager MovementManager { get; private set; }

        public virtual uint Health
        {
            get => GetStatInteger(Static.Entity.Stat.Health) ?? 0u;
            protected set
            {
                SetStat(Static.Entity.Stat.Health, Math.Clamp(value, 0u, MaxHealth)); // TODO: Confirm MaxHealth is actually the maximum health would be at.
                EnqueueToVisible(new ServerEntityHealthUpdate
                {
                    UnitId = Guid,
                    Health = Health
                });
            }
        }

        public uint MaxHealth
        {
            get => (uint)GetPropertyValue(Property.BaseHealth);
            set => SetBaseProperty(Property.BaseHealth, value);
        }

        public uint Shield
        {
            get => GetStatInteger(Static.Entity.Stat.Shield) ?? 0u;
            set => SetStat(Static.Entity.Stat.Shield, Math.Clamp(value, 0u, MaxShieldCapacity)); // TODO: Handle overshield
        }

        public uint MaxShieldCapacity
        {
            get => (uint)GetPropertyValue(Property.ShieldCapacityMax);
            set => SetBaseProperty(Property.ShieldCapacityMax, value);
        }

        [Vital(Vital.Endurance)]
        public float Endurance
        {
            get => GetStatFloat(Static.Entity.Stat.Resource0) ?? 0u;
            set
            {
                float newVal = Math.Clamp(value, 0f, GetPropertyValue(Property.ResourceMax0));
                SetStat(Static.Entity.Stat.Resource0, newVal);
            }
        }

        [Vital(Vital.Focus)]
        public float Focus
        {
            get => GetStatFloat(Static.Entity.Stat.Focus) ?? 0u;
            set 
            {
                float newVal = Math.Clamp(value, 0f, GetPropertyValue(Property.BaseFocusPool));
                SetStat(Static.Entity.Stat.Focus, newVal);
            }
        }

        [Vital(Vital.Dash)]
        public float Dash
        {
            get => GetStatFloat(Static.Entity.Stat.Dash) ?? 0f;
            set
            {
                // TODO: Validate prior to setting
                float newVal = Math.Clamp(value, 0f, GetPropertyValue(Property.ResourceMax7));
                SetStat(Static.Entity.Stat.Dash, newVal);
            }
        }

        [Vital(Vital.Resource1)]
        [Vital(Vital.KineticEnergy)]
        [Vital(Vital.Volatility)]
        [Vital(Vital.Actuator)]
        [Vital(Vital.Actuator2)]
        public float Resource1
        {
            get => GetStatFloat(Static.Entity.Stat.Resource1) ?? 0f;
            set
            {
                // TODO: Validate prior to setting
                float newVal = Math.Clamp(value, 0f, GetPropertyValue(Property.ResourceMax1));
                SetStat(Static.Entity.Stat.Resource1, newVal);
            }
        }

        [Vital(Vital.Resource3)]
        [Vital(Vital.SuitPower)]
        public float Resource3
        {
            get => GetStatFloat(Static.Entity.Stat.Resource3) ?? 0f;
            set
            {
                // TODO: Validate prior to setting
                float newVal = Math.Clamp(value, 0f, GetPropertyValue(Property.ResourceMax3));
                SetStat(Static.Entity.Stat.Resource3, newVal);
            }
        }

        [Vital(Vital.Resource4)]
        [Vital(Vital.SpellSurge)]
        public float Resource4
        {
            get => GetStatFloat(Static.Entity.Stat.Resource4) ?? 0f;
            set
            {
                // TODO: Validate prior to setting
                float newVal = Math.Clamp(value, 0f, GetPropertyValue(Property.ResourceMax4));
                SetStat(Static.Entity.Stat.Resource4, newVal);
            }
        }

        [Vital(Vital.InterruptArmor)]
        public float InterruptArmour
        {
            get => (float)(GetStatInteger(Static.Entity.Stat.InterruptArmour) ?? 0f);
            set => SetStat(Static.Entity.Stat.InterruptArmour, (uint)value);
        }

        public int MaxInterruptArmour
        {
            get => (int)GetPropertyValue(Property.InterruptArmorThreshold);
            set => SetBaseProperty(Property.InterruptArmorThreshold, value);
        }

        public virtual uint Level
        {
            get => GetStatInteger(Static.Entity.Stat.Level) ?? 1u;
            set => SetStat(Static.Entity.Stat.Level, value);
        }

        public bool Sheathed
        {
            get => Convert.ToBoolean(GetStatInteger(Static.Entity.Stat.Sheathed) ?? 0u);
            set => SetStat(Static.Entity.Stat.Sheathed, Convert.ToUInt32(value));
        }

        /// <summary>
        /// The current stand state for the <see cref="IWorldEntity"/>.
        /// </summary>
        /// <remarks>
        /// To set the stand state, see <see cref="SetStandState(StandState, uint)"/> or <see cref="Emote(uint)"/>.
        /// </remarks>
        public StandState StandState => (StandState)(GetStatInteger(Static.Entity.Stat.StandState) ?? 0u);

        /// <summary>
        /// Collection of guids currently targeting this <see cref="IWorldEntity"/>.
        /// </summary>
        public IEnumerable<uint> TargetingGuids => targetingGuids;

        private readonly HashSet<uint> targetingGuids = new();

        /// <summary>
        /// Guid of the <see cref="IPlayer"/> currently controlling this <see cref="IWorldEntity"/>.
        /// </summary>
        public uint? ControllerGuid
        {
            get => controllerGuid;
            set
            {
                controllerGuid = value;
                MovementManager.ServerControl = value == null;
            }
        }

        private uint? controllerGuid;

        /// <summary>
        /// Guid of the <see cref="IWorldEntity"/> the <see cref="IWorldEntity"/> is a passenger on.
        /// </summary>
        public uint? PlatformGuid
        {
            get => MovementManager.GetPlatform();
            private set => MovementManager.SetPlatform(value);
        }

        /// <summary>
        /// Guid of the <see cref="IWorldEntity"/> that summoned this <see cref="IWorldEntity"/>.
        /// </summary>
        public uint? SummonerGuid { get; set; }

        /// <summary>
        /// An entity factory to summon child entities.
        /// </summary>
        /// <remarks>
        /// Any entities summoned by this <see cref="IWorldEntity"/> will be removed when this <see cref="IWorldEntity"/> is removed.
        /// </remarks>
        public IEntitySummonFactory SummonFactory { get; private set; }

        /// <summary>
        /// Collection of guids currently passengers on this <see cref="IWorldEntity"/>.
        /// </summary>
        public IEnumerable<uint> PlatformPassengerGuids => platformPassengerGuids;
        private readonly HashSet<uint> platformPassengerGuids = new();

        protected readonly Dictionary<Static.Entity.Stat, IStatValue> stats = [];
        private readonly HashSet<Static.Entity.Stat> dirtyStats = [];

        private readonly Dictionary<Property, IPropertyValue> properties = new ();
        private readonly HashSet<Property> dirtyProperties = new();
        private bool invokeStatBalance = false;

        private bool emitVisual;
        private readonly Dictionary<ItemSlot, IItemVisual> itemVisuals = new();

        /// <summary>
        /// Properties whose client Creature2OverrideProperties value is NOT applied to world database spawns.
        /// </summary>
        /// <remarks>
        /// MoveSpeedMultiplier (924 creatures override it, 98 of them to 0) was held back in batch 14 because the chase and leash
        /// code multiplies it into a spline speed and a spline with no speed throws. Batch 16 added the cannot move rule
        /// (<see cref="IMovementManager.CanMove"/>, CombatAI), so it is applied now; Realm:CreatureMoveSpeedOverrideOnDatabaseSpawns
        /// false holds it back again. World creature_info_property rows are ours and are never held back by this list, and
        /// creatures created at runtime get every override as before.
        /// </remarks>
        private static HashSet<Property> ClientOverridesNotAppliedToDatabaseSpawns => clientOverridesNotAppliedToDatabaseSpawns.Value;

        // read at the first database spawn, when the configuration is loaded
        private static readonly Lazy<HashSet<Property>> clientOverridesNotAppliedToDatabaseSpawns = new(() =>
            (SharedConfiguration.Instance.Get<RealmConfig>()?.CreatureMoveSpeedOverrideOnDatabaseSpawns ?? true)
                ? new HashSet<Property>()
                : new HashSet<Property> { Property.MoveSpeedMultiplier });

        private static bool CreatureOverridesOnDatabaseSpawns
            => SharedConfiguration.Instance.Get<RealmConfig>()?.CreatureOverridesOnDatabaseSpawns ?? true;

        #region Dependency Injection

        public WorldEntity(
            IMovementManager movementManager,
            IEntitySummonFactory summonFactory)
        {
            MovementManager = movementManager;
            MovementManager.Initialise(this);

            SummonFactory = summonFactory;
            SummonFactory.Initialise(this);
        }

        #endregion

        /// <summary>
        /// Initialise <see cref="IWorldEntity"/> with supplied <see cref="ICreatureInfo"/>.
        /// </summary>
        public virtual void Initialise(ICreatureInfo creatureInfo)
        {
            CreatureInfo         = creatureInfo;
            CreatureDisplayEntry = creatureInfo.GetDisplayInfoEntry();
            CreatureOutfitEntry  = creatureInfo.GetOutfitInfoEntry();
            Faction1             = creatureInfo.Entry.FactionId;
            Faction2             = creatureInfo.Entry.FactionId;

            SetStat(Static.Entity.Stat.Level, creatureInfo.GetLevel());

            foreach (ICreatureInfoStat stat in creatureInfo.GetStatOverrides())
                stats.Add(stat.Stat, new StatValue(stat));

            CalculateDefaultProperties();

            ApplyCreaturePropertyOverrides(creatureInfo.GetPropertyOverrides());

            // TODO: handle this better
            Health = MaxHealth;
            Shield = MaxShieldCapacity;

            InitialiseScriptCollection(null);
        }

        /// <summary>
        /// Initialise <see cref="IWorldEntity"/> from an existing database model.
        /// </summary>
        public virtual void Initialise(ICreatureInfo creatureInfo, EntityModel model)
        {
            CreatureInfo         = creatureInfo;
            SpawnModel           = model;
            EntityId             = model.Id;
            Rotation             = new Vector3(model.Rx, model.Ry, model.Rz);
            CreatureDisplayEntry = GameTableManager.Instance.Creature2DisplayInfo.GetEntry(model.DisplayInfo);
            CreatureOutfitEntry  = GameTableManager.Instance.Creature2OutfitInfo.GetEntry(model.OutfitInfo);
            // some world database spawns have no faction, fall back to the creature's faction from the game table
            Faction1             = model.Faction1 != 0 ? (Faction)model.Faction1 : creatureInfo.Entry.FactionId;
            Faction2             = model.Faction2 != 0 ? (Faction)model.Faction2 : creatureInfo.Entry.FactionId;
            QuestChecklistIdx    = model.QuestChecklistIdx;
            ActivePropId         = model.ActivePropId;
            WorldSocketId        = model.WorldSocketId;
            Spline               = model.EntitySpline;

            if (model.Mode != null)
                MovementManager.SetMode(model.Mode.Value);

            foreach (EntityStatModel statModel in model.EntityStat)
                stats.Add((Static.Entity.Stat)statModel.Stat, new StatValue(statModel));

            // the creature's own overrides go between the defaults and the spawn's own rows, so a spawn row wins over a creature row
            bool creatureOverrides = (creatureInfo.GetPropertyOverrides().Any() || creatureInfo.GetStatOverrides().Any())
                && CreatureOverridesOnDatabaseSpawns;

            if (creatureOverrides)
                foreach (ICreatureInfoStat stat in creatureInfo.GetStatOverrides())
                    if (!stats.ContainsKey(stat.Stat))
                        stats.Add(stat.Stat, new StatValue(stat));

            CalculateDefaultProperties();

            if (creatureOverrides)
            {
                float defaultHealth = GetPropertyValue(Property.BaseHealth);

                ApplyCreaturePropertyOverrides(creatureInfo.GetPropertyOverrides()
                    .Where(p => !p.IsClient || !ClientOverridesNotAppliedToDatabaseSpawns.Contains(p.Property))
                    .ToList());

                // Our code treats a unit without health as dead (it cannot be targeted or used), which retail did not for objects whose
                // client BaseHealth override is 0. A database spawn left with no health by the creature's overrides keeps its default health.
                if (GetPropertyValue(Property.BaseHealth) < 1f && defaultHealth >= 1f)
                    SetBaseProperty(Property.BaseHealth, defaultHealth);
            }

            foreach (EntityPropertyModel propertyModel in model.EntityProperty)
                SetBaseProperty(propertyModel.Property, propertyModel.Value);

            // TODO: handle this better
            Health = MaxHealth;
            Shield = MaxShieldCapacity;

            List<string> scriptNames = model.EntityScript
                .Select(e => e.ScriptName)
                .ToList();
            InitialiseScriptCollection(scriptNames.Count > 0 ? scriptNames : null);

            if (model.EntityEmote != null)
                Emote(model.EntityEmote.EmoteId);
        }

        /// <summary>
        /// Apply the creature's own property overrides (client Creature2OverrideProperties and world creature_info_property) over the defaults.
        /// </summary>
        protected virtual void ApplyCreaturePropertyOverrides(IEnumerable<ICreatureInfoProperty> overrides)
        {
            foreach (ICreatureInfoProperty property in overrides)
                SetBaseProperty(property.Property, property.Value);
        }

        /// <summary>
        /// Initialise <see cref="IScriptCollection"/> for <see cref="IWorldEntity"/>.
        /// </summary>
        protected override void InitialiseScriptCollection(List<string> names)
        {
            scriptCollection = ScriptManager.Instance.InitialiseOwnedCollection<IWorldEntity>(this);
            ScriptManager.Instance.InitialiseEntityScripts<IWorldEntity>(scriptCollection, this, names);
        }

        /// <summary>
        /// Invoked when <see cref="IWorldEntity"/> is added to <see cref="IBaseMap"/>.
        /// </summary>
        public override void OnAddToMap(IBaseMap map, uint guid, Vector3 vector)
        {
            LeashPosition = vector;
            MovementManager.SetPosition(vector, false);

            base.OnAddToMap(map, guid, vector);

            UpdateZone(vector);

            if (SummonerGuid.HasValue)
            {
                IWorldEntity summoner = map.GetEntity<IWorldEntity>(SummonerGuid.Value);
                summoner?.OnSummon(this);
            }
        }

        /// <summary>
        /// Invoked when <see cref="IWorldEntity"/> is removed from <see cref="IBaseMap"/>.
        /// </summary>
        protected override void OnRemoveFromMap()
        {
            foreach (uint platformPassengerGuid in platformPassengerGuids.ToList())
            {
                IWorldEntity worldEntity = Map.GetEntity<IWorldEntity>(platformPassengerGuid);
                if (worldEntity == null)
                    continue;

                worldEntity.SetPlatform(null);
                worldEntity.MovementManager.SetPosition(Position, false);
                worldEntity.MovementManager.SetRotation(Rotation, false);
            }

            SummonFactory.Unsummon();
            if (SummonerGuid.HasValue)
            {
                IWorldEntity summoner = Map.GetEntity<IWorldEntity>(SummonerGuid.Value);
                summoner?.OnUnsummon(this);
            }

            base.OnRemoveFromMap();
        }

        /// <summary>
        /// Invoked when <see cref="IWorldEntity"/> is relocated.
        /// </summary>
        protected override void OnRelocate(Vector3 vector)
        {
            base.OnRelocate(vector);
            UpdateZone(vector);
        }

        private void UpdateZone(Vector3 vector)
        {
            uint? worldAreaId = Map.File.GetWorldAreaId(vector);
            if (worldAreaId.HasValue && Zone?.Id != worldAreaId)
            {
                Zone = GameTableManager.Instance.WorldZone.GetEntry(worldAreaId.Value);
                if (Zone != null)
                {
                    OnZoneUpdate();
                    scriptCollection?.Invoke<IWorldEntityScript>(s => s.OnEnterZone(this, Zone.Id));
                }
            }
        }

        /// <summary>
        /// Invoked each world tick with the delta since the previous tick occurred.
        /// </summary>
        public override void Update(double lastTick)
        {
            base.Update(lastTick);
            MovementManager.Update(lastTick);

            if (emitVisual)
            {
                EnqueueToVisible(BuildVisualUpdate(), true);
                SetVisualEmit(false);
            }

            if (dirtyProperties.Count != 0)
            {
                EnqueueToVisible(BuildPropertyUpdates(), true);
                dirtyProperties.Clear();
            }

            if (dirtyStats.Count != 0)
            {
                BroadcastStatUpdates();
                dirtyStats.Clear();
            }
        }

        protected abstract IEntityModel BuildEntityModel();

        public virtual ServerEntityCreate BuildCreatePacket(bool isLoading)
        {
            var entityCreatePacket = new ServerEntityCreate
            {
                Guid         = Guid,
                Type         = Type,
                EntityModel  = BuildEntityModel(),
                CreateFlags  = CreateFlags,
                Stats        = stats.Values
                    .Select(s => new StatValueInitial
                    {
                        Stat  = s.Stat,
                        Type  = s.Type,
                        Value = s.Value,
                        Data  = s.Data
                    })
                    .ToList(),
                Time         = MovementManager.GetTime(),
                Commands     = (isLoading && MovementManager.RequiresSynchronisation ? MovementManager.GetInitialNetworkEntityCommands() : MovementManager.GetNetworkEntityCommands()).ToList(),
                VisibleItems = itemVisuals
                    .Select(v => v.Value.Build())
                    .ToList(),
                Properties   = properties.Values
                    .Select(p => p.Build())
                    .ToList(),
                Faction1     = Faction1,
                Faction2     = Faction2,
                DisplayInfo  = DisplayInfoId,
                OutfitInfo   = OutfitInfoId,
            };

            // Plugs should not have this portion of the packet set by this Class. The Plug Class should set it itself.
            // This is in large part due to the way Plugs are tied either to a DecorId OR Guid. Other entities do not have the same issue.
            if (!(this is IPlugEntity))
            {
                if (ActivePropId > 0 || WorldSocketId > 0)
                {
                    entityCreatePacket.WorldPlacementData = new ServerEntityCreate.WorldPlacement
                    {
                        Type         = 1,
                        ActivePropId = ActivePropId,
                        SocketId     = WorldSocketId
                    };
                }
            }

            return entityCreatePacket;
        }

        // TODO: research the difference between a standard activation and cast activation

        /// <summary>
        /// Invoked when <see cref="IWorldEntity"/> is activated.
        /// </summary>
        public virtual void OnActivate(IPlayer activator)
        {
            // objects without an activation spell (the arkship portals 73741/73745) are handled by their scripts
            scriptCollection?.Invoke<IWorldEntityScript>(s => s.OnActivate(activator));

            // a unit used without an activation spell still counts for the path missions (a Pioneering League Supplies crate of
            // an INFRASTRUCTURE mission, a datacube, a holdout console): the spell path reaches them through OnActivateSuccess
            if (CreatureInfo?.Entry != null)
                activator.PathMissionManager.OnActivate(CreatureInfo.Entry.Id, AssetManager.Instance.GetTargetGroupsForCreatureId(CreatureInfo.Entry.Id));
        }

        /// <summary>
        /// Invoked when <see cref="WorldEntity"/> is cast activated.
        /// </summary>
        public virtual void OnActivateCast(IPlayer activator, uint interactionId)
        {
            // Handle CSI
            uint spell4Id = SelectActivateSpell(activator);

            if (spell4Id == 0)
            {
                // no activation spell (the arkship portals 73741/73745): a direct activation, handled by the entity scripts
                OnActivate(activator);
                // a quest target without an activation spell (Fiery Vengeance's slaver shacks, burned in retail by a grenade
                // spell the quest granted) is used directly: the use is the success (SEMANTICS: direct activation of quest targets)
                // a path mission gadget target (Fire in the Hole's canimid burrows, sealed in retail with Burrow Busters) the same way
                if (ActiveQuestActivateTarget(activator).IsTarget || IsActiveQuestChecklistTarget(activator)
                    || (CreatureInfo?.Entry != null && activator.PathMissionManager.IsGadgetTarget(CreatureInfo.Entry.Id, AssetManager.Instance.GetTargetGroupsForCreatureId(CreatureInfo.Entry.Id))))
                    OnActivateSuccess(activator);
                return;
            }

            // someone else is using it, or it is cooling down (SetBusy effect)
            if (this is IUnitEntity { IsBusy: true })
            {
                activator.Session.EnqueueMessageEncrypted(new ServerSpellCastResult
                {
                    ClientSpellCastUniqueId = interactionId,
                    Spell4Id                = spell4Id,
                    CastResult              = CastResult.TargetIsNotUseable
                });
                return;
            }

            SpellParameters parameters = new SpellParameters
            {
                PrimaryTargetId        = Guid,
                ClientSideInteraction  = new ClientSideInteraction(activator, this, interactionId),
                CastTimeOverride       = (int)CreatureInfo.Entry.ActivateSpellCastTime,
                UserInitiatedSpellCast = true
            };
            activator.CastSpell(spell4Id, parameters);
        }

        /// <summary>
        /// Returns the activation spell this entity casts for the activator: the first one whose prerequisite is met, else the last
        /// one before an empty slot (0 when the creature has none).
        /// </summary>
        private uint SelectActivateSpell(IPlayer activator)
        {
            uint spell4Id = 0;
            for (int i = 0; i < CreatureInfo.Entry.Spell4IdActivate.Length; i++)
            {
                if (spell4Id > 0u || i == CreatureInfo.Entry.Spell4IdActivate.Length)
                    break;

                if (CreatureInfo.Entry.PrerequisiteIdActivateSpells[i] > 0 && PrerequisiteManager.Instance.Meets(activator, CreatureInfo.Entry.PrerequisiteIdActivateSpells[i]))
                    spell4Id = CreatureInfo.Entry.Spell4IdActivate[i];

                if (spell4Id == 0u && CreatureInfo.Entry.Spell4IdActivate[i] == 0u && i > 0)
                    spell4Id = CreatureInfo.Entry.Spell4IdActivate[i - 1];
            }

            return spell4Id;
        }

        /// <summary>
        /// Invoked when <see cref="IWorldEntity"/>'s activate succeeds.
        /// </summary>
        public virtual void OnActivateSuccess(IPlayer activator, uint spell4Id = 0u)
        {
            // checked before the updates below complete the objective
            (bool questTarget, bool receivesTargetQuest) = ActiveQuestActivateTarget(activator, spell4Id);
            // settler resource nodes are used up when gathered and come back on the respawn timer, as in retail
            bool settlerResource = CreatureInfo?.Entry != null && activator.PathMissionManager.IsSettlerResource(CreatureInfo.Entry.Id);

            // transmat terminals bind the player, Recall - Transmat returns here
            if (CreatureInfo?.Entry != null && CreatureInfo.Entry.BindPointId != 0u && Map != null)
                activator.SetBindPoint((ushort)CreatureInfo.Entry.BindPointId, (ushort)Map.Entry.Id, activator.Position);

            if (CreatureInfo?.Entry != null)
            {
                // activate spells with a QuestAdvanceObjective effect give that quest its credit, the updates below would count it again
                using IDisposable suppressed = activator.QuestManager.SuppressObjectiveUpdates(ActivateSpellQuests(activator, spell4Id));

                activator.PathMissionManager.OnActivate(CreatureInfo.Entry.Id, AssetManager.Instance.GetTargetGroupsForCreatureId(CreatureInfo.Entry.Id));
                activator.ChallengeManager.OnActivate(CreatureInfo.Entry.Id, AssetManager.Instance.GetTargetGroupsForCreatureId(CreatureInfo.Entry.Id));
                activator.QuestManager.ObjectiveUpdate(QuestObjectiveType.ActivateEntity, CreatureInfo.Entry.Id, 1u);
                activator.QuestManager.ObjectiveUpdate(QuestObjectiveType.GatheResource, CreatureInfo.Entry.Id, 1u);
                activator.QuestManager.ObjectiveUpdate(QuestObjectiveType.SucceedCSI, CreatureInfo.Entry.Id, 1u);
                // a type 10 step that names the creature itself (Greenbough Guardian's Firestorm Flingatrons, smashed in retail by
                // a summoned Witch Giant whose script is lost) counts each use of one
                activator.QuestManager.ObjectiveUpdate(QuestObjectiveType.Unknown10, CreatureInfo.Entry.Id, 1u);
                // A Data-less checklist with neither a Data nor reward-pane group falls back to the creature named in its text.
                // Keep creature matching separate from reward groups because their numeric id namespaces can overlap.
                if (activator.QuestManager is QuestManager questManager)
                {
                    questManager.TextChecklistObjectiveUpdate(QuestObjectiveType.Unknown10, CreatureInfo.Entry.Id, QuestChecklistIdx);
                    questManager.TextChecklistObjectiveUpdate(QuestObjectiveType.ActivateTargetGroupChecklist, CreatureInfo.Entry.Id, QuestChecklistIdx);
                }

                foreach (uint targetGroupId in AssetManager.Instance.GetTargetGroupsForCreatureId(CreatureInfo.Entry.Id))
                {
                    activator.QuestManager.ObjectiveUpdate(QuestObjectiveType.ActivateTargetGroup, targetGroupId, 1u); // Updates the objective, but seems to disable all the other targets. TODO: Investigate
                    // Unknown10 objectives name a target group of creatures to use, such as the Dominion cannons in Shellshock! (3487),
                    // a checklist like type 14
                    activator.QuestManager.ObjectiveUpdate(QuestObjectiveType.Unknown10, targetGroupId, QuestChecklistIdx);
                    // checklist objectives name the target group of their units and set the unit's checklist bit
                    activator.QuestManager.ObjectiveUpdate(QuestObjectiveType.ActivateTargetGroupChecklist, targetGroupId, QuestChecklistIdx);
                    // Data-less checklist objectives put that target group in the reward pane instead.
                    activator.QuestManager.RewardPaneObjectiveUpdate(QuestObjectiveType.Unknown10, targetGroupId, QuestChecklistIdx);
                    activator.QuestManager.RewardPaneObjectiveUpdate(QuestObjectiveType.ActivateTargetGroupChecklist, targetGroupId, QuestChecklistIdx);
                    activator.QuestManager.RewardPaneObjectiveUpdate(QuestObjectiveType.VirtualCollect, targetGroupId, 1u);
                    // rescue objectives (Unknown28) name the cage to open in their reward pane target group
                    activator.QuestManager.RewardPaneObjectiveUpdate(QuestObjectiveType.Unknown28, targetGroupId, 1u);
                    // ActivateEntity objectives with no target (Rescue Exile Prisoners) name the creatures to use in the reward pane group
                    activator.QuestManager.RewardPaneObjectiveUpdate(QuestObjectiveType.ActivateEntity, targetGroupId, 1u, CreatureInfo.Entry.Id, spell4Id);

                    // the used entity can already be off the map when a client-side interaction finishes (a looted corpse,
                    // a despawned item): the player's map runs the public event
                    activator.Map?.PublicEventManager.UpdateObjective(activator, PublicEventObjectiveType.ActivateTargetGroup, targetGroupId, 1);
                    activator.Map?.PublicEventManager.UpdateObjective(activator, PublicEventObjectiveType.ActivateTargetGroupChecklist, targetGroupId, QuestChecklistIdx);
                }
            }

            scriptCollection?.Invoke<IWorldEntityScript>(s => s.OnActivateSuccess(activator));

            // transports whose flight was a lost server script: using them takes the player to where the next step happens
            if (CreatureInfo?.Entry != null && ScriptedTransports.TryGetValue(CreatureInfo.Entry.Id, out uint locationId)
                && GameTableManager.Instance.WorldLocation2.GetEntry(locationId) is WorldLocation2Entry location)
                activator.TeleportTo((ushort)location.WorldId, location.Position0, location.Position1, location.Position2);

            // discoveries: what retail spawned under the marker is lost, uncovering one pays out a salvage roll at the player's level
            if (CreatureInfo?.Entry != null && DiscoveryIndicators.Contains(CreatureInfo.Entry.Id) && this is IUnitEntity indicator && Map != null)
            {
                uint? lootId = GetDiscoveryLootId(activator.Level);
                if (lootId != null)
                    Map.LootManager.GenerateItemLoot(activator, lootId.Value);
                indicator.Despawn(DiscoveryRespawnDelay);
            }

            // settler minfrastructure: the repaired object takes the broken one's place for a while
            if (CreatureInfo?.Entry != null && RepairedMinfrastructure.TryGetValue(CreatureInfo.Entry.Id, out uint repairedId)
                && this is IUnitEntity broken && Map != null)
                RepairMinfrastructure(broken, repairedId);

            // control panels whose door was opened by a lost server script: using the panel opens or closes the door near it
            if (CreatureInfo?.Entry != null && ControlledDoors.TryGetValue(CreatureInfo.Entry.Id, out (uint Door, float Range) controlled) && Map != null)
            {
                var doorCheck = new SearchCheckRange<IDoorEntity>();
                doorCheck.Initialise(Position, controlled.Range);
                foreach (IDoorEntity door in Map.Search(Position, controlled.Range, doorCheck).Where(d => d.CreatureId == controlled.Door).ToList())
                {
                    if (door.IsOpen)
                        door.CloseDoor();
                    else
                        door.OpenDoor();
                }
            }

            // Quest creatures (trapped survivors, cages, cannons) go away once used and come back on the respawn timer when
            // their activate spells give no rule of their own. A target that receives the same quest must remain for its turn-in
            // (The Tower's Master Control Panel). Spells with a DespawnUnit effect remove the object themselves and spells that
            // clear SetBusy after a delay mean a reusable object, both are left to the data.
            if ((questTarget || settlerResource) && this is IUnitEntity unit && unit is not IPlayer && !ActivateSpellsHandleUse()
                && !receivesTargetQuest
                && !ScriptedTransports.ContainsKey(CreatureInfo.Entry.Id))
                unit.Despawn();
        }

        /// <summary>
        /// Creature2 id of a transport object to the WorldLocation2 it takes the player to. Retail flew the player with server
        /// scripts that are lost; the destination is the receiver location of the quest that ends there.
        /// </summary>
        /// <summary>
        /// Discovery - Tier 1 to 4 - Indicator, the sparkling "Discovery" markers.
        /// </summary>
        private static readonly HashSet<uint> DiscoveryIndicators = [11254u, 11255u, 11256u, 11257u];

        /// <summary>
        /// How long an uncovered discovery marker stays away (invented, the respawn delay brought it back after a minute).
        /// </summary>
        private static readonly TimeSpan DiscoveryRespawnDelay = TimeSpan.FromMinutes(30);

        /// <summary>
        /// Item loot id of a salvage table at the highest level not above supplied level, picked at random among the item types
        /// (salvage loot ids are 3000000 plus the client Salvage id, see data/salvage.sql).
        /// </summary>
        private uint? GetDiscoveryLootId(uint level)
        {
            SalvageEntry[] entries = GameTableManager.Instance.Salvage.Entries
                .Where(e => e.Level > 0u && e.Level <= Math.Max(5u, level) && Map.LootManager.HasItemLoot(3000000u + e.Id))
                .ToArray();
            if (entries.Length == 0)
                return null;

            uint best = entries.Max(e => e.Level);
            SalvageEntry[] candidates = entries.Where(e => e.Level == best).ToArray();
            return 3000000u + candidates[Random.Shared.Next(candidates.Length)].Id;
        }

        private static void RepairMinfrastructure(IUnitEntity broken, uint repairedId)
        {
            ICreatureInfo info = LegacyServiceProvider.Provider.GetService<ICreatureInfoManager>().GetCreatureInfo(repairedId);
            if (info == null)
                return;

            IWorldEntity repaired = LegacyServiceProvider.Provider.GetService<IEntityFactory>().CreateWorldEntity(broken.Type);
            repaired.Initialise(info);
            repaired.Rotation = broken.Rotation;
            if (repaired is IUnitEntity unit)
                unit.DespawnAfter(MinfrastructureDuration);

            repaired.AddToMap(broken.Map, broken.Position); // with OnAddToMap, see BaseMap.UpdateDelayedAdds
            broken.Despawn(MinfrastructureDuration);
        }

        /// <summary>
        /// Creature2 id of a control panel to the door creature it opens and the search range. The script that linked them is lost.
        /// </summary>
        private static readonly Dictionary<uint, (uint Door, float Range)> ControlledDoors = new()
        {
            // Barrier Control Panel at the Dominion ships, Camp Icefury, Northern Wilds: the Icefury Fence Door (the red force field)
            // blocks the ships that More Important Than Revenge (3963) sends the player into
            { 12653u, (16799u, 30f) }
        };

        /// <summary>
        /// Settler minfrastructure: Creature2 id of a broken or unbuilt object to its repaired version. Retail swapped them with a lost
        /// server script; the pairs are matched by name (Broken Banner Exile to Exile Banner and so on). Only the broken objects are
        /// placed in the world.
        /// </summary>
        private static readonly Dictionary<uint, uint> RepairedMinfrastructure = new()
        {
            { 26293u, 26287u }, // Broken Banner Dominion
            { 26306u, 26305u }, // Broken Banner Exile
            { 26311u, 26312u }, // Broken Banner Chua
            { 26320u, 26321u }, // Broken Science Bot
            { 27372u, 26639u }, // Broken Fence (Rowsdower)
            { 27380u, 27381u }, // Broken Fence (Rowsdower/Draken)
            { 27383u, 27382u }, // Broken Fence (Rowsdower/Chua)
            { 30180u, 26639u }, // Broken Fence (Kurg)
            { 38997u, 27381u }, // Broken Fence (Warpig/Draken)
            { 27384u, 27385u }, // Broken Shrine (Draken)
            { 27406u, 27405u }, // Broken Vigilant Church Statue
            { 27472u, 27473u }, // Sleeping Bag (Closed)
            { 27391u, 61373u }, // Exhausted Firepit (Brown Rock)
            { 34127u, 61373u }, // Exhausted Firepit (Gray Rock)
            { 38145u, 61373u }, // Exhausted Fire (Celestion)
            { 31438u, 31439u }, // Untended Blue Cup Flowers
            { 33857u, 33858u }, // Untended Yellow Flowers
            { 31535u, 31536u }, // Empty Flower Pot
            { 33765u, 31536u }, // Empty Flower Pot 1
            { 33760u, 33761u }, // Empty Bowl
            { 31544u, 31545u }, // Unbuilt Furniture (bed) Exile
            { 62692u, 62689u }, // Unbuilt Furniture (bed) Dom
            { 33749u, 33750u }, // Unbuilt Pipe
            { 35253u, 35254u }, // Broken Totem 1 (Draken)
            { 35257u, 35258u }, // Broken Totem 2 (Draken)
            { 35259u, 35260u }, // Broken Totem 3 (Draken)
            { 35524u, 35525u }, // Malgrave unbuilt shrine
            { 36227u, 36229u }, // Unbuilt Draken Feast Table
            { 39140u, 39143u }, // Protostar Generator (Broken)
            { 38504u, 38491u }, // Unbuilt Street Lamp DOM
            { 46500u, 46499u }, // Unbuilt Street Lamp Exile
            { 48671u, 48674u }, // Unbuilt Tent Aurin
            { 52972u, 52973u }, // Unbuilt Wayfinder Pylon
            { 58440u, 58443u }, // Unbuilt Wayfinder Pylon 1 Deradune
            { 58441u, 58444u }, // Unbuilt Wayfinder Pylon 2 Deradune
            { 58442u, 58445u }, // Unbuilt Wayfinder Pylon 3 Deradune
            { 58457u, 58455u }, // Unbuilt Wayfinder Pylon 1 and 2 Ellevar
            { 58458u, 58456u }, // Unbuilt Wayfinder Pylon Vigilant Heart Ellevar
            { 52975u, 52982u }, // Unbuilt Mile Marker Kritons Command
            { 58513u, 58514u }, // Unbuilt Mile Marker to Tempest and Kriton
            { 58533u, 58534u }, // Unbuilt Mile Marker to Kara and SA
            { 58546u, 58547u }, // Unbuilt Mile Marker to Skywatch
            { 58553u, 58554u }, // Unbuilt Mile Marker to Gildgrass
            { 58569u, 58570u }, // Unbuilt Mile Marker to Fort
            { 55026u, 55028u }, // Bunker-in-a-Box Exile
            { 55027u, 55029u }, // Bunker-in-a-Box DOM
            { 63152u, 63194u }, // Camp-in-a-Box
            { 56350u, 56351u }, // Warplot Broken Med Station
            { 56393u, 56394u }, // Warplot Broken Buff Station
            { 56301u, 56286u }, // Warplot Broken Turret
            { 65205u, 65201u }, // Shade's Eve Topiary Uncut
            { 65342u, 65343u }, // Occult Items
            { 67605u, 67610u }, // Halonian Flora Purple
            { 67606u, 67611u }, // Halonian Flora Blue Green
            { 67607u, 67612u }, // Halonian Flora Pink
            { 56418u, 55028u }, // Bunker-in-a-Box Mk 2 Exile
            { 56477u, 55029u }, // Bunker-in-a-Box Mk 2 DOM
            { 51480u, 39143u }, // Unbuilt Generator
            { 56084u, 39143u }, // Unbuilt Generator
            { 34130u, 16579u }, // Destroyed Exile Medical Station, the working Settler Medical Station (Settler Health Boost)
            { 34129u, 16579u }, // Destroyed Dominion Medical Station
            { 33880u, 33878u }, // Unbuilt Furniture (dining set) Exile Aurin, Aurin Table
            // matched by model rather than name (2026-10-21): the same mesh grown, repaired or built
            { 31445u, 34304u }, // Untended Purple Glowbulbs, Nurtured Plant (the grown model of the same _grow mesh)
            { 34145u, 34589u }, // Ruined Dock, Aurin Dock platform
            { 56442u, 56434u }, // Warplot Broken Sniper Turret, Settler Sniper Turret: Shielded
            { 31442u, 31439u }, // Flower Bed Exile (dirt mound), Well-Kept Blue Cup Flowers
            { 33861u, 30453u }, // Fallow Patch Exile (dirt mound), Veggie Carrot Sprout
            { 48886u, 63194u }, // Unbuilt Outpost, Camp-in-a-Box tent
            { 48923u, 63194u }, // Unbuilt Outpost Exile, Camp-in-a-Box tent
            { 65684u, 63194u }, // Unbuilt Rescue HQ Exile, Camp-in-a-Box tent
            { 65685u, 63194u }, // Unbuilt Rescue HQ, Camp-in-a-Box tent
            { 58748u, 58754u }, // Strip Mining Gear Tier 1, Mining Explosives Tier 1
            { 58767u, 58754u }, // Strip Mining Gear Exile Tier 1
            { 59891u, 59897u }, // Strip Mining Gear Tier 2, Mining Explosives Tier 2
            { 59894u, 59897u }, // Strip Mining Gear Exile Tier 2
            { 59892u, 59898u }, // Strip Mining Gear Tier 3, Mining Explosives Tier 3
            { 59895u, 59898u }, // Strip Mining Gear Exile Tier 3
            { 59893u, 59899u }, // Strip Mining Gear Tier 4, Mining Explosives Tier 4
            { 59896u, 59899u }, // Strip Mining Gear Exile Tier 4
            { 62949u, 62952u }, // Strip Mining Gear Tier 5, Mining Explosives Tier 5
            { 62948u, 62952u }, // Strip Mining Gear Exile Tier 5
        };

        /// <summary>
        /// How long a repaired minfrastructure object stands before the broken one comes back (invented, retail is unknown).
        /// </summary>
        private static readonly TimeSpan MinfrastructureDuration = TimeSpan.FromMinutes(15);

        private static readonly Dictionary<uint, uint> ScriptedTransports = new()
        {
            // Unusual Rock below the Direct Survivors to Camp vista, Northern Wilds: its Northern Wilds Platform Activate spell raised
            // a platform up the cliff in retail, the platform is not in the client data, so it lifts the player to the vista point (8912)
            { 12946u, 8912u },
            // Ship Controls on the Dominion ships at Camp Icefury, Northern Wilds: More Important Than Revenge (3963)
            // is turned in to Deadeye Brightland at WorldLocation2IdReceiver 12354 (world 51)
            { 27196u, 12354u },
            // Navigation Controls in Levian Bay: A Daring Escape (5866) is turned in at WorldLocation2IdReceiver 45329 (world 22)
            { 46980u, 45329u },
            // Ship Controls in Crimson Isle: no quest ends off the island, the next quest First Impressions (6811, needs Last
            // Resistance 5594) starts at Artemis Zin in Ellevar, next to location 45329, where Levian Bay players land too
            { 39962u, 45329u },
            // Portal to Celestion in Everstar Grove: The Path to Celestion (6844) is turned in at 23560 (world 51)
            { 32269u, 23560u },
            // Transport to Everstar Grove in Northern Wilds: Treasures within Treasures (10101) is turned in at 41641 (world 990)
            { 70172u, 41641u }
        };

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<uint, bool> activateSpellHandlesUse = new();
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<uint, ushort[]> activateSpellQuests = new();

        /// <summary>
        /// Returns if one of the activate spells removes the object (DespawnUnit) or frees it again later (SetBusy clear).
        /// </summary>
        /// <summary>
        /// Returns the quests the creature's activate spells advance with a QuestAdvanceObjective effect, those spells give the credit themselves.
        /// </summary>
        private IEnumerable<ushort> ActivateSpellQuests(IPlayer activator, uint usedSpell)
        {
            // only the spell this use actually runs gives credit: Power Restoration's generator controls (19022) carry a success CSI spell
            // and a fail spell that advances the quest's shock counter, and the fail spell's quest used to suppress the success credit
            if (usedSpell == 0u)
                usedSpell = SelectActivateSpell(activator);
            return CreatureInfo.Entry.Spell4IdActivate
                .Where(s => s != 0u && (usedSpell == 0u || s == usedSpell))
                .SelectMany(s => activateSpellQuests.GetOrAdd(s, id => GameTableManager.Instance.Spell4Effects.Entries
                    .Where(e => e.SpellId == id && e.EffectType == SpellEffectType.QuestAdvanceObjective)
                    // Suppress the generic activation fallback only when the spell handler can really apply this effect.
                    // Some retail rows point at a missing objective and otherwise swallow the only usable quest credit.
                    .Where(e => e.DataBits00 <= ushort.MaxValue
                        && GameTableManager.Instance.Quest2.GetEntry(e.DataBits00) is Quest2Entry quest
                        && e.DataBits01 < (uint)quest.Objectives.Length
                        && quest.Objectives[e.DataBits01] != 0u)
                    .Select(e => (ushort)e.DataBits00)
                    .ToArray()))
                .Distinct();
        }

        private bool ActivateSpellsHandleUse()
        {
            foreach (uint spell4Id in CreatureInfo.Entry.Spell4IdActivate.Where(s => s != 0u))
            {
                bool handles = activateSpellHandlesUse.GetOrAdd(spell4Id, id => GameTableManager.Instance.Spell4Effects.Entries
                    .Any(e => e.SpellId == id
                        && (e.EffectType == SpellEffectType.DespawnUnit
                            || (e.EffectType == SpellEffectType.SetBusy && e.DataBits00 == 0u))));
                if (handles)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Returns if an accepted quest of the activator has an unfinished checklist objective naming a target group this entity belongs to.
        /// </summary>
        private bool IsActiveQuestChecklistTarget(IPlayer activator)
        {
            if (CreatureInfo?.Entry == null)
                return false;

            uint creatureId = CreatureInfo.Entry.Id;
            var targetGroups = AssetManager.Instance.GetTargetGroupsForCreatureId(creatureId);
            return activator.QuestManager.GetActiveQuests()
                .Where(quest => quest.State == QuestState.Accepted)
                .SelectMany(quest => quest)
                .Any(objective => !objective.IsComplete()
                    && (objective.ObjectiveInfo.Type is QuestObjectiveType.ActivateTargetGroupChecklist or QuestObjectiveType.Unknown10)
                    && (targetGroups.Contains(objective.ObjectiveInfo.Data)
                        || objective.ObjectiveInfo.Data == 0u
                            && (targetGroups.Contains(objective.ObjectiveInfo.Entry.TargetGroupIdRewardPane)
                                || objective.ObjectiveInfo.Entry.TargetGroupIdRewardPane == 0u
                                    && objective.ObjectiveInfo.TextCreatureId == creatureId)));
        }

        /// <summary>
        /// Returns whether activating this entity progresses an unfinished objective of one of the activator's accepted quests,
        /// and whether the entity receives the same quest.
        /// </summary>
        private (bool IsTarget, bool IsReceiver) ActiveQuestActivateTarget(IPlayer activator, uint usedSpell = 0u)
        {
            if (CreatureInfo?.Entry == null)
                return (false, false);

            uint creatureId = CreatureInfo.Entry.Id;
            var targetGroups = AssetManager.Instance.GetTargetGroupsForCreatureId(creatureId);
            bool isTarget = false;
            bool isReceiver = false;

            foreach (IQuest quest in activator.QuestManager.GetActiveQuests())
            {
                if (quest.State != QuestState.Accepted)
                    continue;

                foreach (IQuestObjective objective in quest)
                {
                    if (objective.IsComplete())
                        continue;

                    QuestObjectiveEntry entry = objective.ObjectiveInfo.Entry;
                    bool matches = false;
                    switch (objective.ObjectiveInfo.Type)
                    {
                        case QuestObjectiveType.ActivateEntity:
                        case QuestObjectiveType.ActivateEntity2:
                        case QuestObjectiveType.SucceedCSI:
                        // a gather node (the Fallen Trees of A Fiery Escape are HarvestUnits with no health) is used directly
                        case QuestObjectiveType.GatheResource:
                            if (objective.ObjectiveInfo.Data == creatureId || (targetGroups.Contains(objective.ObjectiveInfo.Data)
                                && GameTableManager.Instance.Creature2.GetEntry(objective.ObjectiveInfo.Data) == null))
                                matches = true;
                            // judged on the raw table Data: QuestObjectiveInfo swaps in the creature named in the text, which made the Tempest
                            // Refuge residents (raw Data 28755 is a spell, text names creature 20404) stop counting through their reward pane group
                            if (objective.ObjectiveInfo.Type == QuestObjectiveType.ActivateEntity && (objective.ObjectiveInfo.Data == 0u || objective.ObjectiveInfo.Data == entry.TargetGroupIdRewardPane
                                    || (GameTableManager.Instance.Creature2.GetEntry(entry.Data) == null && GameTableManager.Instance.TargetGroup.GetEntry(entry.Data) == null))
                                && targetGroups.Contains(entry.TargetGroupIdRewardPane))
                                matches = true;
                            // Helping Hand's raw Data 54204 is both a Creature2 id and the activation spell shared by its
                            // patient variants. The reward-pane group identifies which users of that spell are quest targets.
                            if (objective.ObjectiveInfo.Type == QuestObjectiveType.ActivateEntity
                                && targetGroups.Contains(entry.TargetGroupIdRewardPane)
                                && usedSpell != 0u && usedSpell == entry.Data)
                                matches = true;
                            break;
                        // checklist objectives (types 10 and 14: Skeech huts, Dominion cannons) are not listed, their units stay and the
                        // client gates them on their checklist bit
                        case QuestObjectiveType.ActivateTargetGroup:
                            if (targetGroups.Contains(entry.Data))
                                matches = true;
                            break;
                        // a type 10 step whose Data is this creature (not a group) is used directly
                        case QuestObjectiveType.Unknown10:
                            if (entry.Data == creatureId)
                                matches = true;
                            break;
                        case QuestObjectiveType.VirtualCollect:
                            if (targetGroups.Contains(entry.TargetGroupIdRewardPane))
                                matches = true;
                            break;
                    }

                    if (!matches)
                        continue;

                    isTarget = true;
                    if (CreatureInfo.Entry.QuestIdReceive.Contains((uint)quest.Id))
                        isReceiver = true;
                }
            }

            return (isTarget, isReceiver);
        }

        /// <summary>
        /// Invoked when <see cref="IWorldEntity"/>'s activation fails.
        /// </summary>
        public virtual void OnActivateFail(IPlayer activator)
        {
            scriptCollection?.Invoke<IWorldEntityScript>(s => s.OnActivateFail(activator));
        }

        /// <summary>
        /// Return a collection of <see cref="IItemVisual"/> for <see cref="IWorldEntity"/>.
        /// </summary>
        public IEnumerable<IItemVisual> GetVisuals()
        {
            return itemVisuals.Values;
        }

        /// <summary>
        /// Set <see cref="IWorldEntity"/> to broadcast all <see cref="IItemVisual"/> on next world update.
        /// </summary>
        public void SetVisualEmit(bool status)
        {
            // don't broadcast visual changes if not in world, visuals will be sent with creation packet.
            if (!InWorld)
                return;

            emitVisual = status;
        }

        /// <summary>
        /// Add or update <see cref="IItemVisual"/> at <see cref="ItemSlot"/> with supplied data.
        /// </summary>
        public void AddVisual(ItemSlot slot, ushort displayId, ushort colourSetId = 0, uint dyeData = 0)
        {
            AddVisual(new ItemVisual
            {
                Slot        = slot,
                DisplayId   = displayId,
                ColourSetId = colourSetId,
                DyeData     = dyeData
            });
        }

        /// <summary>
        /// Add or update <see cref="IItemVisual"/>.
        /// </summary>
        public virtual void AddVisual(IItemVisual visual)
        {
            if (!itemVisuals.ContainsKey(visual.Slot))
                itemVisuals.Add(visual.Slot, visual);
            else
                itemVisuals[visual.Slot] = visual;

            SetVisualEmit(true);
        }

        /// <summary>
        /// Remove <see cref="IItemVisual"/> at supplied <see cref="ItemSlot"/>.
        /// </summary>
        public void RemoveVisual(ItemSlot slot)
        {
            itemVisuals.Remove(slot);
            SetVisualEmit(true);
        }

        protected virtual ServerEntityVisualUpdate BuildVisualUpdate()
        {
            return new ServerEntityVisualUpdate
            {
                UnitId      = Guid,
                CreatureId  = CreatureId,
                DisplayInfo = DisplayInfoId,
                OutfitInfo  = OutfitInfoId,
                ItemVisuals = itemVisuals.Values
                    .Select(v => v.Build())
                    .ToList()
            };
        }

        /// <summary>
        /// Return a collection of <see cref="IPropertyValue"/> for <see cref="IWorldEntity"/>.
        /// </summary>
        public IEnumerable<IPropertyValue> GetProperties()
        {
            return properties.Values;
        }

        /// <summary>
        /// Get <see cref="IPropertyValue"/> for <see cref="IWorldEntity"/> <see cref="Property"/>.
        /// </summary>
        /// <remarks>
        /// If <see cref="Property"/> doesn't exist it will be created with the default value specified in the GameTable.
        /// </remarks>
        public IPropertyValue GetProperty(Property property)
        {
            if (!properties.TryGetValue(property, out IPropertyValue propertyValue))
            {
                propertyValue = new PropertyValue(property, CalculateDefaultProperty(property));
                properties.Add(property, propertyValue);
            }

            return propertyValue;
        }

        /// <summary>
        /// Calculate default property value for supplied <see cref="Property"/>.
        /// </summary>
        /// <remarks>
        /// Default property values are not sent to the client, they are also calculated by the client and are replaced by any property updates.
        /// </remarks>
        protected virtual float CalculateDefaultProperty(Property property)
        {
            UnitProperty2Entry entry = GameTableManager.Instance.UnitProperty2.GetEntry((uint)property);
            if (entry == null)
                return 0f;

            float value = entry.DefaultValue;
            if ((entry.Flags & UnitPropertyFlags.Static) != 0)
                return value;

            if (Type == EntityType.Pet)
                return value;

            // TODO: client also includes mentor level
            uint level = Level;
            /*if (MentorLevel.HasValue)
                level = MentorLevel.Value;
            else
                level = Level;*/

            Property levelProperty = property;
            if (property >= Property.MoveSpeedMultiplier)
            {
                // final row is used for anything above property 100
                level = (uint)GameTableManager.Instance.CreatureLevel.Entries.Length;

                // creature level entry only has 100 columns for properties, wrap around for higher values
                levelProperty = (Property)(property - Property.MoveSpeedMultiplier);
            }

            CreatureLevelEntry levelEntry = GameTableManager.Instance.CreatureLevel.GetEntry(level);
            if (levelEntry == null)
                return entry.DefaultValue;

            return levelEntry.UnitPropertyValue[(uint)levelProperty];
        }

        protected void CalculateDefaultProperties()
        {
            foreach (Property property in Enum.GetValues<Property>())
                SetBaseProperty(property, CalculateDefaultProperty(property));
        }

        /// <summary>
        /// Returns the base value for <see cref="IWorldEntity"/> <see cref="Property"/>.
        /// </summary>
        public float GetPropertyBaseValue(Property property)
        {
            return GetProperty(property).BaseValue;
        }

        /// <summary>
        /// Returns the primary value for <see cref="IWorldEntity"/> <see cref="Property"/>.
        /// </summary>
        public float GetPropertyValue(Property property)
        {
            return GetProperty(property).Value;
        }

        /// <summary>
        /// Sets the base value and calculate primary value for <see cref="Property"/>.
        /// </summary>
        public void SetBaseProperty(Property property, float value)
        {
            IPropertyValue propertyValue = GetProperty(property);
            propertyValue.BaseValue = value;

            CalculateProperty(propertyValue);
        }

        /// <summary>
        /// Calculate the primary value for <see cref="Property"/>.
        /// </summary>
        public void CalculateProperty(Property property)
        {
            IPropertyValue propertyValue = GetProperty(property);
            CalculateProperty(propertyValue);
        }

        /// <summary>
        /// Calculate the primary value for <see cref="Property"/> and set delayed emit.
        /// </summary>
        private void CalculateProperty(IPropertyValue propertyValue)
        {
            if (propertyValue == null)
                throw new ArgumentNullException(nameof(propertyValue));

            #if DEBUG
            float previousValue = propertyValue.Value;
            #endif

            CalculatePropertyValue(propertyValue);
            SetPropertyEmit(propertyValue.Property);

            DependantStatBalance(propertyValue);

            OnPropertyUpdate(propertyValue);

            #if DEBUG
            if (this is IPlayer player && !player.IsLoading)
                player.SendSystemMessage($"Property {propertyValue.Property} changing, base: {propertyValue.BaseValue}, previous: {previousValue}, new: {propertyValue.Value}.");
            #endif
        }

        /// <summary>
        /// Calculate the primary value for <see cref="Property"/>.
        /// </summary>
        protected virtual void CalculatePropertyValue(IPropertyValue propertyValue)
        {
            propertyValue.Value = propertyValue.BaseValue;
        }

        /// <summary>
        /// Set <see cref="IWorldEntity"/> to broadcast <see cref="Property"/> on next world update.
        /// </summary>
        public void SetPropertyEmit(Property property)
        {
            // don't broadcast property changes if not in world, properties will be sent with creation packet.
            if (!InWorld)
                return;

            dirtyProperties.Add(property);
        }

        protected void SetDependantStatBalance(bool value)
        {
            invokeStatBalance = value;
        }

        protected void DependantStatBalance(IPropertyValue propertyValue)
        {
            if (!invokeStatBalance)
                return;

            switch (propertyValue.Property)
            {
                case Property.BaseHealth:
                    if (propertyValue.Value < Health)
                        Health = MaxHealth;
                    break;
                case Property.ShieldCapacityMax:
                    if (propertyValue.Value < Shield)
                        Shield = MaxShieldCapacity;
                    break;
                case Property.InterruptArmorThreshold:
                    if (propertyValue.Value < InterruptArmour)
                        InterruptArmour = MaxInterruptArmour;
                    break;
            }
        }

        /// <summary>
        /// Invoked when <see cref="IWorldEntity"/> has a <see cref="Property"/> updated.
        /// </summary>
        protected virtual void OnPropertyUpdate(IPropertyValue propertyValue)
        {
            // deliberately empty
        }

        /// <summary>
        /// Used to build the <see cref="ServerEntityPropertiesUpdate"/> from all modified <see cref="Property"/>.
        /// </summary>
        private IWritable BuildPropertyUpdates()
        {
            return new ServerEntityPropertiesUpdate()
            {
                UnitId     = Guid,
                Properties = dirtyProperties
                    .Select(p => properties[p].Build())
                    .ToList()
            };
        }

        /// <summary>
        /// Return the <see cref="float"/> value of the supplied <see cref="Stat"/>.
        /// </summary>
        protected float? GetStatFloat(Static.Entity.Stat stat)
        {
            StatAttribute attribute = EntityManager.Instance.GetStatAttribute(stat);
            if (attribute?.Type != StatType.Float)
                throw new ArgumentException();

            if (!stats.TryGetValue(stat, out IStatValue statValue))
                return null;

            return statValue.Value;
        }

        /// <summary>
        /// Return the <see cref="uint"/> value of the supplied <see cref="Stat"/>.
        /// </summary>
        protected uint? GetStatInteger(Static.Entity.Stat stat)
        {
            StatAttribute attribute = EntityManager.Instance.GetStatAttribute(stat);
            if (attribute?.Type is not StatType.Integer and not StatType.Data)
                throw new ArgumentException();

            if (!stats.TryGetValue(stat, out IStatValue statValue))
                return null;

            return (uint)statValue.Value;
        }

        /// <summary>
        /// Return the <see cref="uint"/> value of the supplied <see cref="Stat"/> as an <see cref="Enum"/>.
        /// </summary>
        public T? GetStatEnum<T>(Static.Entity.Stat stat) where T : struct, Enum
        {
            uint? value = GetStatInteger(stat);
            if (value == null)
                return null;

            return (T)Enum.ToObject(typeof(T), value.Value);
        }

        /// <summary>
        /// Set <see cref="Stat"/> to the supplied <see cref="float"/> value.
        /// </summary>
        protected void SetStat(Static.Entity.Stat stat, float value)
        {
            StatAttribute attribute = EntityManager.Instance.GetStatAttribute(stat);
            if (attribute?.Type != StatType.Float)
                throw new ArgumentException();

            float previousValue = 0f;
            if (stats.TryGetValue(stat, out IStatValue statValue))
            {
                previousValue   = statValue.Value;
                statValue.Value = value;
            }
            else
            {
                statValue = new StatValue(stat, value);
                stats.Add(stat, statValue);
            }

            if (attribute.SendUpdate)
                SetStatEmit(stat);

            OnStatUpdate(statValue, previousValue);
        }

        /// <summary>
        /// Set <see cref="Stat"/> to the supplied <see cref="uint"/> value.
        /// </summary>
        protected void SetStat(Static.Entity.Stat stat, uint value, uint data = 0u)
        {
            StatAttribute attribute = EntityManager.Instance.GetStatAttribute(stat);
            if (attribute?.Type is not StatType.Integer and not StatType.Data)
                throw new ArgumentException();

            float previousValue = 0f;
            if (stats.TryGetValue(stat, out IStatValue statValue))
            {
                previousValue   = statValue.Value;
                statValue.Value = value;
                if (attribute.Type == StatType.Data)
                    statValue.Data = data;
            }
            else
            {
                if (attribute.Type == StatType.Data)
                    statValue = new StatValue(stat, value, data);
                else
                    statValue = new StatValue(stat, value);

                stats.Add(stat, statValue);
            }

            if (attribute.SendUpdate)
                SetStatEmit(stat);

            OnStatUpdate(statValue, previousValue);
        }

        /// <summary>
        /// Set <see cref="IWorldEntity"/> to broadcast <see cref="Static.Entity.Stat"/> on next world update.
        /// </summary>
        private void SetStatEmit(Static.Entity.Stat stat)
        {
            // don't broadcast stat changes if not in world, stats will be sent with creation packet.
            if (!InWorld)
                return;

            dirtyStats.Add(stat);
        }

        private void BroadcastStatUpdates()
        {
            foreach (Static.Entity.Stat stat in dirtyStats)
            {
                if (!stats.TryGetValue(stat, out IStatValue statValue))
                    return;

                if (statValue.Type == StatType.Float)
                {
                    EnqueueToVisible(new ServerEntityStatUpdateFloat
                    {
                        UnitId = Guid,
                        Stat   = new StatValueUpdate
                        {
                            Stat  = statValue.Stat,
                            Type  = statValue.Type,
                            Value = statValue.Value
                        }
                    }, true);
                }
                else
                {
                    EnqueueToVisible(new ServerEntityStatUpdateInteger
                    {
                        UnitId = Guid,
                        Stat   = new StatValueUpdate
                        {
                            Stat  = statValue.Stat,
                            Type  = statValue.Type,
                            Value = statValue.Value
                        }
                    }, true);
                }
            }
        }

        /// <summary>
        /// Invoked when <see cref="IWorldEntity"/> has a <see cref="Stat"/> updated.
        /// </summary>
        protected virtual void OnStatUpdate(IStatValue statValue, float previousValue)
        {
            // deliberately empty
        }

        /// <summary>
        /// Set <see cref="Stat"/> to the supplied <see cref="Enum"/> value.
        /// </summary>
        protected void SetStat<T>(Static.Entity.Stat stat, T value) where T : Enum, IConvertible
        {
            SetStat(stat, value.ToUInt32(null));
        }

        /// <summary>
        /// Get the current value of the <see cref="Stat"/> mapped to <see cref="Vital"/>.
        /// </summary>
        public float GetVitalValue(Vital vital)
        {
            return EntityManager.Instance.GetVitalGetter(vital)?.Invoke(this) ?? 0f;
        }

        /// <summary>
        /// Set the stat value for the provided <see cref="Vital"/>.
        /// </summary>
        public void SetVital(Vital vital, float value)
        {
            var vitalHandler = EntityManager.Instance.GetVitalSetter(vital);
            if (vitalHandler == null)
                return;

            vitalHandler.Invoke(this, value);
        }

        /// <summary>
        /// Modify the current stat value for the <see cref="Vital"/>.
        /// </summary>
        public void ModifyVital(Vital vital, float value)
        {
            var vitalHandler = EntityManager.Instance.GetVitalSetter(vital);
            if (vitalHandler == null)
                return;

            vitalHandler.Invoke(this, GetVitalValue(vital) + value);
        }

        /// <summary>
        /// Enqueue broadcast of <see cref="IWritable"/> to all visible <see cref="IPlayer"/>'s in range.
        /// </summary>
        public void EnqueueToVisible(IWritable message, bool includeSelf = false)
        {
            foreach (IGridEntity entity in visibleEntities.Values)
            {
                if (entity is not IPlayer player)
                    continue;

                if (!includeSelf && (Guid == entity.Guid || ControllerGuid == entity.Guid))
                    continue;

                if (message is ServerCombatLog combatLog && player.IsCombatLogFiltered(combatLog, this))
                    continue;

                player.Session.EnqueueMessageEncrypted(message);
            }
        }

        /// <summary>
        /// Set primary faction to supplied <see cref="Faction"/>.
        /// </summary>
        public void SetFaction(Faction factionId)
        {
            Faction1 = factionId;

            EnqueueToVisible(new ServerEntityFaction
            {
                UnitId  = Guid,
                Faction = factionId
            });
        }

        /// <summary>
        /// Set temporary faction to supplied <see cref="Faction"/>.
        /// </summary>
        public void SetTemporaryFaction(Faction factionId)
        {
            if (Faction1 != Faction2)
                throw new InvalidOperationException();

            Faction2 = Faction1;
            SetFaction(factionId);
        }

        /// <summary>
        /// Remove temporary faction and revert to primary faction.
        /// </summary>
        public void RemoveTemporaryFaction()
        {
            if (Faction1 == Faction2)
                throw new InvalidOperationException();

            SetFaction(Faction2);
            Faction2 = Faction1;
        }

        /// <summary>
        /// Return <see cref="Disposition"/> between <see cref="IWorldEntity"/> and <see cref="Faction"/>.
        /// </summary>
        public virtual Disposition GetDispositionTo(Faction factionId, bool primary = true)
        {
            IFactionNode targetFaction = FactionManager.Instance.GetFaction(factionId);
            if (targetFaction == null)
                throw new ArgumentException($"Invalid faction {factionId}!");

            // find disposition based on faction friendships
            Disposition? dispositionFromFactionTarget = GetDispositionFromFactionFriendship(targetFaction, primary ? Faction1 : Faction2);
            if (dispositionFromFactionTarget.HasValue)
                return dispositionFromFactionTarget.Value;

            IFactionNode invokeFaction = FactionManager.Instance.GetFaction(primary ? Faction1 : Faction2);
            Disposition? dispositionFromFactionInvoker = GetDispositionFromFactionFriendship(invokeFaction, factionId);
            if (dispositionFromFactionInvoker.HasValue)
                return dispositionFromFactionInvoker.Value;

            // TODO: client does a few more checks, might not be 100% accurate

            // default to neutral if we have no disposition from other sources
            return Disposition.Neutral;
        }

        private Disposition? GetDispositionFromFactionFriendship(IFactionNode node, Faction factionId)
        {
            if (node == null)
                return null;

            // check if current node has required friendship
            FactionLevel? level = node.GetFriendshipFactionLevel(factionId);
            if (level.HasValue)
                return FactionNode.GetDisposition(level.Value);

            // check if parent node has required friendship
            return GetDispositionFromFactionFriendship(node.Parent, factionId);
        }

        private IChatMessageBuilder BuildNpcChat(string text, ChatChannelType type)
        {
            return new ChatMessageBuilder
            {
                Type     = type,
                Text     = text,
                Guid     = Guid,
                // TODO: should this be based on the players session language?
                FromName = GameTableManager.Instance.TextEnglish.GetEntry(CreatureInfo.Entry.LocalizedTextIdName)
            };
        }

        /// <summary>
        /// Broadcast NPC say chat message to to <see cref="IPlayer"/> in supplied range.
        /// </summary>
        public void NpcSay(string text, float range = 155f)
        {
            if (CreatureInfo == null)
                return;

            Talk(BuildNpcChat(text, ChatChannelType.NPCSay), range);
        }

        /// <summary>
        /// Broadcast NPC yell chat message to to <see cref="IPlayer"/> in supplied range.
        /// </summary>
        public void NpcYell(string text, float range = 310f)
        {
            if (CreatureInfo == null)
                return;

            Talk(BuildNpcChat(text, ChatChannelType.NPCYell), range);
        }

        /// <summary>
        /// Broadcast chat message built from <see cref="IChatMessageBuilder"/> to <see cref="IPlayer"/> in supplied range.
        /// </summary>
        public void Talk(IChatMessageBuilder builder, float range, IPlayer exclude = null)
        {
            if (Map == null)
                throw new InvalidOperationException();

            var check = new SearchCheckRange<IPlayer>();
            check.Initialise(Position, range);

            IEnumerable<IPlayer> players = Map.Search(Position, range, check)
                .Where(e => e != exclude);

            IWritable message = builder.Build();
            foreach (IPlayer player in players)
                player.Session.EnqueueMessageEncrypted(message);
        }

        /// <summary>
        /// Invoked when <see cref="IWorldEntity"/> is targeted by another <see cref="IUnitEntity"/>.
        /// </summary>
        /// <remarks>
        /// While any entity can be targeted, only <see cref="IUnitEntity"/> can target.
        /// </remarks>
        public virtual void OnTargeted(IUnitEntity source)
        {
            targetingGuids.Add(source.Guid);
        }

        /// <summary>
        /// Invoked when <see cref="IWorldEntity"/> is untargeted by another <see cref="IUnitEntity"/>.
        /// </summary>
        public virtual void OnUntargeted(IUnitEntity source)
        {
            targetingGuids.Remove(source.Guid);
        }

        /// <summary>
        /// Set platform to suppled <see cref="IWorldEntity"/> with optional position and rotation offsets.
        /// </summary>
        public void SetPlatform(IWorldEntity entity, Vector3 position = default, Vector3 rotation = default)
        {
            if (PlatformGuid != null)
            {
                IWorldEntity platform = Map.GetEntity<IWorldEntity>(PlatformGuid.Value);
                platform?.RemovePlatformPassenger(this);

                MovementManager.SetPosition(Position, false);
                MovementManager.SetRotation(Rotation, false);
            }

            PlatformGuid = entity?.Guid;

            if (entity != null)
            {
                entity.AddPlatformPassenger(this);

                MovementManager.SetPosition(position, false);
                MovementManager.SetRotation(rotation, false);
            }
        }

        /// <summary>
        /// Add <see cref="IWorldEntity"/> as a passenger on this <see cref="IWorldEntity"/>.
        /// </summary>
        public void AddPlatformPassenger(IWorldEntity passenger)
        {
            platformPassengerGuids.Add(passenger.Guid);
        }

        /// <summary>
        /// Remove <see cref="IWorldEntity"/> as a passenger on this <see cref="IWorldEntity"/>.
        /// </summary>
        public void RemovePlatformPassenger(IWorldEntity passenger)
        {
            platformPassengerGuids.Remove(passenger.Guid);
        }

        /// <summary>
        /// Invoked when <see cref="IWorldEntity"/> summons another <see cref="IWorldEntity"/>.
        /// </summary>
        public virtual void OnSummon(IWorldEntity entity)
        {
            SummonFactory.TrackSummon(entity);
            scriptCollection.Invoke<IWorldEntityScript>(s => s.OnSummon(entity));
        }

        /// <summary>
        /// Invoked when <see cref="IWorldEntity"/> unsummons another <see cref="IWorldEntity"/>.
        /// </summary>
        public virtual void OnUnsummon(IWorldEntity entity)
        {
            SummonFactory.UntrackSummon(entity);
            scriptCollection.Invoke<IWorldEntityScript>(s => s.OnUnsummon(entity));
        }

        /// <summary>
        /// Invoked when an <see cref="IEntityCommand"/> has finialised for <see cref="IWorldEntity"/>.
        /// </summary>
        public virtual void OnEntityCommandFinalise(IEntityCommand command)
        {
            InvokeScriptCollection<IWorldEntityScript>(s => s.OnEntityCommandFinalise(command));
        }

        /// <summary>
        /// Set the emote id for this <see cref="IWorldEntity"/>.
        /// </summary>
        /// <remarks>
        /// If no emote id is provided, the stand state will be set to <see cref="StandState.Stand"/>.
        /// </remarks>
        /// <param name="emoteId">The emote id to set.</param>
        public void Emote(uint emoteId)
        {
            if (emoteId == 0)
            {
                SetStandState(StandState.Stand);
                return;
            }

            EmotesEntry entry = GameTableManager.Instance.Emotes.GetEntry(emoteId);
            if (entry == null)
                return;

            if (entry.ChangesStandState)
                SetStandState(entry.StandState, emoteId);
        }

        /// <summary>
        /// Set the stand state for this <see cref="IWorldEntity"/>.
        /// </summary>
        /// <param name="standState">The stand state id to set.</param>
        /// <param name="emoteId">The emote id to use if <paramref name="standState"/> is <see cref="StandState.Emote"/>.</param>
        public void SetStandState(StandState standState, uint emoteId = 0u)
        {
            SetStat(Static.Entity.Stat.StandState, (uint)standState, emoteId);

            EnqueueToVisible(new ServerEntityStandState
            {
                Guid       = Guid,
                StandState = standState,
                EmoteId    = emoteId
            });
        }
    }
}
