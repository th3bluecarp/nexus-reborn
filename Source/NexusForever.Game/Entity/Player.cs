using System.Numerics;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using NexusForever.Database;
using NexusForever.Database.Auth;
using NexusForever.Database.Character;
using NexusForever.Database.Character.Model;
using NexusForever.Game.Abstract;
using NexusForever.Game.Abstract.Account;
using NexusForever.Game.Abstract.Achievement;
using NexusForever.Game.Abstract.Entity;
using NexusForever.Game.Abstract.Entity.Creature;
using NexusForever.Game.Abstract.Entity.Movement;
using NexusForever.Game.Abstract.Entity.Stat;
using NexusForever.Game.Abstract.Guild;
using NexusForever.Game.Abstract.Housing;
using NexusForever.Game.Abstract.Map;
using NexusForever.Game.Abstract.Map.Instance;
using NexusForever.Game.Abstract.Map.Lock;
using NexusForever.Game.Abstract.Matching.Match;
using NexusForever.Game.Abstract.Matching.Queue;
using NexusForever.Game.Abstract.Pvp;
using NexusForever.Game.Abstract.Trade;
using NexusForever.Game.Abstract.Reputation;
using NexusForever.Game.Abstract.Spell;
using NexusForever.Game.Achievement;
using NexusForever.Game.Character;
using NexusForever.Game.Chat;
using NexusForever.Game.Configuration.Model;
using NexusForever.Game.Guild;
using NexusForever.Game.Housing;
using NexusForever.Game.Map;
using NexusForever.Game.Prerequisite;
using NexusForever.Game.Reputation;
using NexusForever.Game.Static;
using NexusForever.Game.Static.Chat;
using NexusForever.Game.Static.Entity;
using NexusForever.Game.Static.Guild;
using NexusForever.Game.Static.PublicEvent;
using NexusForever.Game.Static.PVP;
using NexusForever.Game.Abstract.Quest;
using NexusForever.Game.Static.Quest;
using NexusForever.Game.Static.RBAC;
using NexusForever.Game.Static.Reputation;
using NexusForever.Game.Static.Setting;
using NexusForever.Game.Static.Combat;
using NexusForever.Game.Static.Option;
using NexusForever.Game.Static.Spell;
using NexusForever.GameTable;
using NexusForever.GameTable.Model;
using NexusForever.Network.Internal;
using NexusForever.Network.Internal.Message.Player;
using NexusForever.Network.Session;
using NexusForever.Network.World.Entity;
using NexusForever.Network.World.Entity.Model;
using NexusForever.Network.World.Message.Model;
using NexusForever.Network.World.Message.Model.Chat;
using NexusForever.Network.World.Message.Model.Info;
using NexusForever.Network.World.Message.Model.Pregame;
using NexusForever.Network.World.Message.Model.Pet;
using NexusForever.Network.World.Message.Model.Pvp;
using NexusForever.Network.World.Message.Model.Housing;
using NexusForever.Network.World.Message.Model.Shared;
using NexusForever.Network.World.Message.Static;
using NexusForever.Script;
using NexusForever.Script.Template;
using NexusForever.Shared;
using NexusForever.Shared.Configuration;
using NexusForever.Shared.Game;
using NexusForever.Shared.Game.Events;
using NLog;
using Path = NexusForever.Game.Static.PlayerPath.Path;

namespace NexusForever.Game.Entity
{
    public class Player : UnitEntity, IPlayer
    {
        /// <summary>
        /// Determines which fields need saving for <see cref="IPlayer"/> when being saved to the database.
        /// </summary>
        [Flags]
        public enum PlayerSaveMask
        {
            None        = 0x0000,
            Location    = 0x0001,
            Path        = 0x0002,
            Costume     = 0x0004,
            InputKeySet = 0x0008,
            Flags       = 0x0020,
            Innate      = 0x0080,
            Sex         = 0x0100,
            Race        = 0x0200
        }

        private static readonly ILogger log = LogManager.GetCurrentClassLogger();

        // TODO: move this to the config file
        private const double SaveDuration = 60d;

        public override EntityType Type => EntityType.Player;

        public IAccount Account { get; private set; }
        public bool IsManagedPartyBot { get; set; }

        public Abstract.Identity Identity { get; private set; }

        public ulong CharacterId { get => Identity.Id; }

        public string Name { get; private set; }

        public Sex Sex
        {
            get => sex;
            set
            {
                sex = value;
                saveMask |= PlayerSaveMask.Sex;

                SetVisualEmit(true);
            }
        }

        private Sex sex;

        public Race Race
        {
            get => race;
            set
            {
                race = value;
                saveMask |= PlayerSaveMask.Race;

                SetVisualEmit(true);
            }
        }

        private Race race;

        public Class Class { get; private set; }

        public CharacterFlag Flags
        {
            get => flags;
            set
            {
                flags = value;
                saveMask |= PlayerSaveMask.Flags;
            }
        }
        private CharacterFlag flags;

        public Path Path
        {
            get => path;
            set
            {
                path = value;
                PathActivatedTime = DateTime.UtcNow;
                saveMask |= PlayerSaveMask.Path;
            }
        }
        private Path path;

        public DateTime PathActivatedTime { get; private set; }

        public InputSets InputKeySet
        {
            get => inputKeySet;
            set
            {
                inputKeySet = value;
                saveMask |= PlayerSaveMask.InputKeySet;
            }
        }
        private InputSets inputKeySet;

        public override uint Level
        {
            get => base.Level;
            set
            {
                base.Level = value;

                CalculateDefaultProperties();
                SetBaseCharacterProperties();
            }
        }

        public DateTime CreateTime { get; private set; }
        public double TimePlayedTotal { get; private set; }
        public double TimePlayedLevel { get; private set; }
        public double TimePlayedSession { get; private set; }

        /// <summary>
        /// Guid of the <see cref="IWorldEntity"/> that currently being controlled by the <see cref="IPlayer"/>.
        /// </summary>
        public uint? ControlGuid { get; private set; }

        /// <summary>
        /// Guid of the <see cref="IPetEntity"/> currently summoned by the <see cref="IPlayer"/>.
        /// </summary>
        public uint? VanityPetGuid { get; set; }

        /// <summary>
        /// Id of the primary group that <see cref="IPlayer"/> is associated with.
        /// </summary>
        public ulong GroupAssociation { get; set; }

        public bool IsSitting => currentChairGuid != null;
        private uint? currentChairGuid;

        /// <summary>
        /// Returns if <see cref="IPlayer"/> has premium signature subscription.
        /// </summary>
        public bool SignatureEnabled => Account.RbacManager.HasPermission(Permission.Signature);

        public PvPFlag PvPFlags
        {
            get => pvpFlags;
            set
            {
                pvpFlags = value;

                EnqueueToVisible(new ServerUnitPvpStateChange
                {
                    UnitId = Guid,
                    State  = pvpFlags
                });
            }
        }

        private PvPFlag pvpFlags;

        public IGameSession Session { get; private set; }

        public bool IsOnline { get; private set; }

        /// <summary>
        /// Returns if <see cref="IPlayer"/>'s client is currently in a loading screen.
        /// </summary>
        public bool IsLoading { get; set; } = true;

        // On the first map add, base.OnAddToMap discovers every already-active entity in range before
        // SendPacketsAfterAddToMap sends ServerPlayerCreate. The client must know its player state before
        // it receives creates for other entities; a cold map used to hide this because only this player
        // existed until the queued creature spawns were processed.
        private bool initialPlayerCreateSent;

        public IInventory Inventory { get; private set; }
        public ICurrencyManager CurrencyManager { get; }
        public IPathManager PathManager { get; private set; }
        public ITitleManager TitleManager { get; private set; }
        public ISpellManager SpellManager { get; private set; }
        public ICostumeManager CostumeManager { get; private set; }
        public IPetCustomisationManager PetCustomisationManager { get; private set; }
        public ICharacterKeybindingManager KeybindingManager { get; private set; }
        public IDatacubeManager DatacubeManager { get; private set; }
        public IPathMissionManager PathMissionManager { get; private set; }
        public IChallengeManager ChallengeManager { get; private set; }
        public ITradeskillManager TradeskillManager { get; private set; }
        public IArchiveManager ArchiveManager { get; private set; }
        public IMailManager MailManager { get; private set; }
        public IZoneMapManager ZoneMapManager { get; private set; }
        public IQuestManager QuestManager { get; private set; }
        public ICharacterAchievementManager AchievementManager { get; private set; }
        public ISupplySatchelManager SupplySatchelManager { get; private set; }
        public IXpManager XpManager { get; private set; }
        public IReputationManager ReputationManager { get; private set; }
        public IGuildManager GuildManager { get; }
        public IResidenceManager ResidenceManager { get; }
        public ICinematicManager CinematicManager { get; private set; }
        public ICharacterEntitlementManager EntitlementManager { get; private set; }
        public ILogoutManager LogoutManager { get; private set; }
        public IAppearanceManager AppearanceManager { get; private set; }
        public IResurrectionManager ResurrectionManager { get; private set; }

        public IVendorInfo SelectedVendorInfo { get; set; } // TODO unset this when too far away from vendor
        public IDuel Duel { get; set; }
        public IPlayerTrade Trade { get; set; }
        public float VendorBuyMultiplier { get; set; } = 1f;
        public float VendorSellMultiplier { get; set; } = 1f;
        public float XpBoost { get; set; }

        private readonly Dictionary<Faction, float> reputationOverrides = [];

        /// <summary>
        /// Set or clear (null) a temporary reputation amount with a faction, used for disposition instead of the real one (ReputationModify disguises).
        /// </summary>
        public void SetReputationOverride(Faction factionId, float? amount)
        {
            if (amount.HasValue)
                reputationOverrides[factionId] = amount.Value;
            else
                reputationOverrides.Remove(factionId);
        }

        /// <summary>
        /// Returns if a temporary reputation amount is set for the faction or one of its parents.
        /// </summary>
        public bool HasReputationOverride(Faction factionId)
        {
            for (IFactionNode node = FactionManager.Instance.GetFaction(factionId); node != null; node = node.Parent)
                if (reputationOverrides.ContainsKey(node.FactionId))
                    return true;
            return false;
        }
        public bool IgnoreDuelRequests { get; set; }
        public CombatLogOptions CombatLogDisables { get; set; }
        public bool CombatLogDisableOthers { get; set; }

        /// <summary>
        /// Returns if the supplied combat log entry broadcast by the supplied entity is filtered out by this player's combat log options.
        /// </summary>
        public bool IsCombatLogFiltered(ServerCombatLog combatLog, IWorldEntity source)
        {
            if (CombatLogDisableOthers && source is IPlayer other && other != this)
                return true;

            if (CombatLogDisables == 0 || combatLog?.CombatLog == null)
                return false;

            CombatLogOptions option = combatLog.CombatLog.Type switch
            {
                CombatLogType.Absorption or CombatLogType.HealingAbsorption => CombatLogOptions.DisableAbsorption,
                CombatLogType.CCState or CombatLogType.CCStateBreak => CombatLogOptions.DisableCCState,
                CombatLogType.Damage or CombatLogType.DamageShields or CombatLogType.Reflect or CombatLogType.MultiHit
                    or CombatLogType.MultiHitShields or CombatLogType.Lifesteal => CombatLogOptions.DisableDamage,
                CombatLogType.Deflect => CombatLogOptions.DisableDeflect,
                CombatLogType.DelayDeath => CombatLogOptions.DisableDelayDeath,
                CombatLogType.Dispel => CombatLogOptions.DisableDispel,
                CombatLogType.FallingDamage => CombatLogOptions.DisableFallingDamage,
                CombatLogType.Heal or CombatLogType.MultiHeal => CombatLogOptions.DisableHeal,
                CombatLogType.Immune => CombatLogOptions.DisableImmunity,
                CombatLogType.Interrupted => CombatLogOptions.DisableInterrupted,
                CombatLogType.ModifyInterruptArmor => CombatLogOptions.DisableInterruptArmor,
                CombatLogType.Transference => CombatLogOptions.DisableTransference,
                CombatLogType.VitalModifier => CombatLogOptions.DisableVitalModifier,
                CombatLogType.Death => CombatLogOptions.DisableDeath,
                _ => 0
            };

            return option != 0 && (CombatLogDisables & option) != 0;
        }

        private bool forceSave;
        private UpdateTimer saveTimer = new(SaveDuration);
        private PlayerSaveMask saveMask;

        private Dictionary<Property, Dictionary<ItemSlot, /*value*/float>> itemProperties = new();

        private UpdateTimer relocationTimer = new(TimeSpan.FromSeconds(1));

        #region Dependency Injection

        private readonly IInternalMessagePublisher messagePublisher;
        private readonly IEntityFactory entityFactory;
        private readonly IMatchingManager matchingManager;
        private readonly IMatchManager matchManager;
        private readonly ICreatureInfoManager creatureInfoManager;

        private readonly IStatUpdateManager<IPlayer> statUpdateManager;

        public Player(
            IMovementManager movementManager,
            IEntitySummonFactory entitySummonFactory,
            IStatUpdateManager<IPlayer> statUpdateManager,
            ISpellFactory spellFactory,
            IInternalMessagePublisher messagePublisher,
            IEntityFactory entityFactory,
            ICreatureInfoManager creatureInfoManager,
            IMatchingManager matchingManager,
            IMatchManager matchManager,
            ICurrencyManager currencyManager,
            IResurrectionManager resurrectionManager,
            IQuestManager questManager,
            IGuildManager guildManager,
            IResidenceManager residenceManager)
            : base(movementManager, entitySummonFactory, statUpdateManager, spellFactory)
        {
            this.messagePublisher    = messagePublisher;

            // TODO: can this be replaced by IEntitySummonFactory?
            this.entityFactory       = entityFactory;
            this.creatureInfoManager = creatureInfoManager;
            this.matchingManager     = matchingManager;
            this.matchManager        = matchManager;

            this.statUpdateManager   = statUpdateManager;

            // managers
            CurrencyManager     = currencyManager;
            ResurrectionManager = resurrectionManager;
            QuestManager        = questManager;
            GuildManager        = guildManager;
            ResidenceManager    = residenceManager;
        }

        #endregion

        /// <summary>
        /// Initialise <see cref="IPlayer"/> from supplied <see cref="IGameSession"/> and <see cref="CharacterModel"/>.
        /// </summary>
        public void Initialise(IGameSession session, IAccount account, CharacterModel model)
        {
            ActivationRange   = BaseMap.DefaultVisionRange;

            Session           = session;

            Account           = account;
            Identity          = new Abstract.Identity { Id = model.Id, RealmId = RealmContext.Instance.RealmId };
            Name              = model.Name;
            sex               = (Sex)model.Sex;
            race              = (Race)model.Race;
            Class             = (Class)model.Class;
            path              = (Path)model.ActivePath;
            if (model.Bind != null)
            {
                bindPointId   = model.Bind.BindPointId;
                bindWorldId   = model.Bind.WorldId;
                bindPosition  = new Vector3(model.Bind.X, model.Bind.Y, model.Bind.Z);
                bindExists    = true;
            }
            PathActivatedTime = model.PathActivatedTimestamp;
            InputKeySet       = (InputSets)model.InputKeySet;
            Faction1          = (Faction)model.FactionId;
            Faction2          = (Faction)model.FactionId;
            flags             = (CharacterFlag)model.Flags;

            CreateTime        = model.CreateTime;
            TimePlayedTotal   = model.TimePlayedTotal;
            TimePlayedLevel   = model.TimePlayedLevel;

            statUpdateManager.Initialise(this);

            foreach (CharacterStatModel statModel in model.Stat)
                stats.Add((Static.Entity.Stat)statModel.Stat, new StatValue(statModel));

            SetStat(Static.Entity.Stat.Sheathed, 1u);

            // temp
            SetStat(Static.Entity.Stat.Dash, 200F);
            // sprint
            SetStat(Static.Entity.Stat.Resource0, 500f);

            CalculateDefaultProperties();
            SetBaseCharacterProperties();

            // Login already restores the other transient movement/class resources above. Restore the shared
            // spell resource too so characters created while the Focus seed rows were missing can cast again.
            float focusPool = GetPropertyValue(Property.BaseFocusPool);
            if (focusPool > 0f && Focus <= 0f)
                Focus = focusPool;

            MaxInterruptArmour = 0;

            scriptCollection = ScriptManager.Instance.InitialiseOwnedCollection<IPlayer>(this);
            ScriptManager.Instance.InitialiseEntityScripts<IPlayer>(scriptCollection, this, null);

            // managers
            EntitlementManager      = new CharacterEntitlementManager(this, model);
            Account.RewardPropertyManager.Initialise(this);

            CostumeManager          = new CostumeManager(this, model);
            Inventory               = new Inventory(this, model);
            CurrencyManager.Initialise(this, model);
            PathManager             = new PathManager(this, model);
            TitleManager            = new TitleManager(this, model);
            SpellManager            = new SpellManager(this, model);
            PetCustomisationManager = new PetCustomisationManager(this, model);
            KeybindingManager       = new CharacterKeybindingManager(this, model);
            DatacubeManager         = new DatacubeManager(this, model);
            PathMissionManager      = new PathMissionManager(this, model);
            ChallengeManager        = new ChallengeManager(this, model);
            TradeskillManager       = new TradeskillManager(this, model);
            ArchiveManager          = new ArchiveManager(this, model);
            MailManager             = new MailManager(this, model);
            ZoneMapManager          = new ZoneMapManager(this, model);
            QuestManager.Initialise(this, model);
            AchievementManager      = new CharacterAchievementManager(this, model);
            SupplySatchelManager    = new SupplySatchelManager(this, model);
            XpManager               = new XpManager(this, model);
            ReputationManager       = new ReputationManager(this, model);
            GuildManager.Initialise(this, model);
            ResidenceManager.Initialise(this);
            CinematicManager        = new CinematicManager(this);

            LogoutManager           = new LogoutManager(this);
            LogoutManager.OnTimerFinished += Logout;

            AppearanceManager       = new AppearanceManager(this, model);
            ResurrectionManager.Initalise(this);

            // do dependant stat balance after all stats and properties have been set
            SetDependantStatBalance(true);
            foreach (IPropertyValue property in GetProperties())
                DependantStatBalance(property);

            PlayerManager.Instance.AddPlayer(this);
        }

        private void SetBaseCharacterProperties()
        {
            var baseProperties  = CharacterManager.Instance.GetCharacterBaseProperties();
            var classProperties = CharacterManager.Instance.GetCharacterClassBaseProperties(Class);

            foreach (IPropertyModifier propertyValue in baseProperties.Concat(classProperties))
                SetBaseProperty(propertyValue.Property, propertyValue.GetValue(Level));
        }

        private readonly HashSet<uint> combatPets = [];

        /// <summary>
        /// Track a summoned combat pet so the client pet frame is cleared when it goes away.
        /// </summary>
        public void AddCombatPet(uint guid)
        {
            combatPets.Add(guid);
        }

        /// <summary>
        /// Guids of the combat pets currently summoned by the player.
        /// </summary>
        public IReadOnlyCollection<uint> GetCombatPets()
        {
            return combatPets;
        }

        public override void OnUnsummon(IWorldEntity entity)
        {
            base.OnUnsummon(entity);

            if (combatPets.Remove(entity.Guid))
                Session.EnqueueMessageEncrypted(new ServerPetDespawned
                {
                    PetUnitId = entity.Guid
                });
        }

        public override void Update(double lastTick)
        {
            LogoutManager.Update(lastTick);

            // don't process world updates while logout is finalising
            if (LogoutManager.State is LogoutState.Logout or LogoutState.Finished)
                return;

            base.Update(lastTick);

            // the challenger's update drives a duel
            if (Duel?.Challenger == this)
                Duel.Update(lastTick);

            // and the initiator's a trade
            if (Trade?.Initiator == this)
                Trade.Update(lastTick);

            TitleManager.Update(lastTick);
            SpellManager.Update(lastTick);
            CostumeManager.Update(lastTick);
            Inventory.Update(lastTick);
            QuestManager.Update(lastTick);
            PathMissionManager.Update(lastTick);
            ChallengeManager.Update(lastTick);
            ResurrectionManager.Update(lastTick);

            relocationTimer.Update(lastTick);
            if (relocationTimer.HasElapsed)
            {
                messagePublisher.PublishAsync(new PlayerPositionUpdatedMessage
                {
                    Identity = Identity.ToInternalIdentity(),
                    Position = new Network.Internal.Message.Shared.Position
                    {
                        X = Position.X,
                        Y = Position.Y,
                        Z = Position.Z
                    }
                }).FireAndForgetAsync();

                relocationTimer.Reset(false);
            }

            saveTimer.Update(lastTick);
            if (saveTimer.HasElapsed || forceSave)
            {
                forceSave = false;

                double timeSinceLastSave = GetTimeSinceLastSave();
                TimePlayedSession += timeSinceLastSave;
                TimePlayedLevel += timeSinceLastSave;
                TimePlayedTotal += timeSinceLastSave;

                Save();
            }
        }

        public override void Dispose()
        {
            base.Dispose();
            QuestManager.Dispose();
        }

        /// <summary>
        /// Save <see cref="IPlayer"/> to database, invoke supplied <see cref="Action"/> once save is complete.
        /// </summary>
        /// <remarks>
        /// This is a delayed save, <see cref="AuthContext"/> changes are saved first followed by <see cref="CharacterContext"/> changes.
        /// Packets for session will not be handled until save is complete.
        /// </remarks>
        public void Save(Action callback = null)
        {
            // the models are built (and the dirty flags cleared) when each save is started, so a change set the database rejects is committed
            // row by row (SavePartial) and only the rejected rows are lost, a save that still fails (database unreachable after the retries) loses
            // its changes, so a failure must never go unnoticed
            Task authSave = ObserveSave(DatabaseManager.Instance.GetDatabase<AuthDatabase>().SavePartial(Save, SaveOwner("account")), "account");
            Session.Events.EnqueueEvent(new TaskEvent(authSave,
            () =>
            {
                Task characterSave = ObserveSave(DatabaseManager.Instance.GetDatabase<CharacterDatabase>().SavePartial(Save, SaveOwner("character")), "character");
                Session.Events.EnqueueEvent(new TaskEvent(characterSave,
                () =>
                {
                    callback?.Invoke();
                    Session.CanProcessIncomingPackets = true;
                    saveTimer.Resume();
                }));
            }));

            saveTimer.Reset(false);

            // prevent packets from being processed until asynchronous player save task is complete
            Session.CanProcessIncomingPackets = false;
        }

        /// <summary>
        /// Save <see cref="IPlayer"/> to database.
        /// </summary>
        /// <remarks>
        /// This is an instant save, <see cref="AuthContext"/> changes are saved first followed by <see cref="CharacterContext"/> changes.
        /// The returned <see cref="Task"/> completes once both saves have finished, a failure is logged instead of thrown.
        /// </remarks>
        public async Task SaveDirect()
        {
            try
            {
                await DatabaseManager.Instance.GetDatabase<AuthDatabase>().SavePartial(Save, SaveOwner("account"));
                await DatabaseManager.Instance.GetDatabase<CharacterDatabase>().SavePartial(Save, SaveOwner("character"));
                log.Info($"Direct save of character {Name}({CharacterId}) completed.");
            }
            catch (Exception e)
            {
                log.Error(e, $"Direct save of character {Name}({CharacterId}) FAILED, unsaved changes are lost.");
            }
        }

        private string SaveOwner(string stage)
        {
            return $"the {stage} data of character {Name}({CharacterId})";
        }

        /// <summary>
        /// Log a failure of the supplied database save, a faulted <see cref="TaskEvent"/> is otherwise silently ignored.
        /// </summary>
        private Task ObserveSave(Task save, string stage)
        {
            save.ContinueWith(t => log.Error(t.Exception?.GetBaseException(), $"Save of the {stage} data of character {Name}({CharacterId}) FAILED, the changes it carried are lost."),
                TaskContinuationOptions.OnlyOnFaulted);
            return save;
        }

        /// <summary>
        /// Save database changes for <see cref="Player"/> to <see cref="AuthContext"/>.
        /// </summary>
        public void Save(AuthContext context)
        {
            Account.Save(context);
        }

        /// <summary>
        /// Save database changes for <see cref="Player"/> to <see cref="CharacterContext"/>.
        /// </summary>
        private ushort bindPointId;
        private ushort bindWorldId;
        private Vector3 bindPosition;
        private bool bindExists;
        private bool bindDirty;

        /// <summary>
        /// Bind the player to the transmat terminal at the supplied position, Recall returns here.
        /// </summary>
        public void SetBindPoint(ushort bindPointId, ushort worldId, Vector3 position)
        {
            this.bindPointId = bindPointId;
            bindWorldId      = worldId;
            bindPosition     = position;
            bindDirty        = true;
        }

        /// <summary>
        /// Return the bound world and position, false when the player never bound.
        /// </summary>
        public bool TryGetBindPoint(out ushort worldId, out Vector3 position)
        {
            worldId  = bindWorldId;
            position = bindPosition;
            return bindExists || bindDirty;
        }

        private void SaveBind(CharacterContext context)
        {
            if (!bindDirty)
                return;

            var bind = new CharacterBindModel
            {
                Id          = CharacterId,
                BindPointId = bindPointId,
                WorldId     = bindWorldId,
                X           = bindPosition.X,
                Y           = bindPosition.Y,
                Z           = bindPosition.Z
            };

            if (!bindExists)
                context.Add(bind);
            else
            {
                EntityEntry<CharacterBindModel> bindEntity = context.Attach(bind);
                bindEntity.Property(p => p.BindPointId).IsModified = true;
                bindEntity.Property(p => p.WorldId).IsModified     = true;
                bindEntity.Property(p => p.X).IsModified           = true;
                bindEntity.Property(p => p.Y).IsModified           = true;
                bindEntity.Property(p => p.Z).IsModified           = true;
            }

            bindExists = true;
            bindDirty  = false;
        }

        public void Save(CharacterContext context)
        {
            SaveBind(context);

            var model = new CharacterModel
            {
                Id = CharacterId
            };

            EntityEntry<CharacterModel> entity = context.Attach(model);

            if (saveMask != PlayerSaveMask.None)
            {
                if ((saveMask & PlayerSaveMask.Location) != 0)
                {
                    model.LocationX = Position.X;
                    entity.Property(p => p.LocationX).IsModified = true;

                    model.LocationY = Position.Y;
                    entity.Property(p => p.LocationY).IsModified = true;

                    model.LocationZ = Position.Z;
                    entity.Property(p => p.LocationZ).IsModified = true;

                    model.RotationX = Rotation.X;
                    entity.Property(p => p.RotationX).IsModified = true;

                    model.RotationY = Rotation.Y;
                    entity.Property(p => p.RotationY).IsModified = true;

                    model.RotationZ = Rotation.Z;
                    entity.Property(p => p.RotationZ).IsModified = true;

                    model.WorldId = (ushort)Map.Entry.Id;
                    entity.Property(p => p.WorldId).IsModified = true;

                    model.WorldZoneId = (ushort)(Zone?.Id ?? 0);
                    entity.Property(p => p.WorldZoneId).IsModified = true;
                }

                if ((saveMask & PlayerSaveMask.Path) != 0)
                {
                    model.ActivePath = (uint)Path;
                    entity.Property(p => p.ActivePath).IsModified = true;
                    model.PathActivatedTimestamp = PathActivatedTime;
                    entity.Property(p => p.PathActivatedTimestamp).IsModified = true;
                }

                if ((saveMask & PlayerSaveMask.InputKeySet) != 0)
                {
                    model.InputKeySet = (sbyte)InputKeySet;
                    entity.Property(p => p.InputKeySet).IsModified = true;
                }

                if ((saveMask & PlayerSaveMask.Flags) != 0)
                {
                    model.Flags = (uint)Flags;
                    entity.Property(p => p.Flags).IsModified = true;
                }

                if ((saveMask & PlayerSaveMask.Sex) != 0)
                {
                    model.Sex = (byte)Sex;
                    entity.Property(p => p.Sex).IsModified = true;                    
                }

                if ((saveMask & PlayerSaveMask.Race) != 0)
                {
                    model.Race = (byte)Race;
                    entity.Property(p => p.Race).IsModified = true;
                }

                saveMask = PlayerSaveMask.None;
            }

            model.TimePlayedLevel = (uint)TimePlayedLevel;
            entity.Property(p => p.TimePlayedLevel).IsModified = true;
            model.TimePlayedTotal = (uint)TimePlayedTotal;
            entity.Property(p => p.TimePlayedTotal).IsModified = true;

            model.IsOnline = IsOnline;
            entity.Property(p => p.IsOnline).IsModified = true;

            if (!IsOnline)
            {
                model.LastOnline = DateTime.UtcNow;
                entity.Property(p => p.LastOnline).IsModified = true;
            }

            foreach (IStatValue stat in stats.Values)
                stat.SaveCharacter(CharacterId, context);

            Inventory.Save(context);
            CurrencyManager.Save(context);
            PathManager.Save(context);
            TitleManager.Save(context);
            CostumeManager.Save(context);
            PetCustomisationManager.Save(context);
            KeybindingManager.Save(context);
            SpellManager.Save(context);
            DatacubeManager.Save(context);
            PathMissionManager.Save(context);
            ChallengeManager.Save(context);
            TradeskillManager.Save(context);
            ArchiveManager.Save(context);
            MailManager.Save(context);
            ZoneMapManager.Save(context);
            QuestManager.Save(context);
            AchievementManager.Save(context);
            SupplySatchelManager.Save(context);
            XpManager.Save(context);
            ReputationManager.Save(context);
            GuildManager.Save(context);
            EntitlementManager.Save(context);
            AppearanceManager.Save(context);
        }

        protected override IEntityModel BuildEntityModel()
        {
            return new PlayerEntityModel
            {
                Id        = CharacterId,
                RealmId   = RealmContext.Instance.RealmId,
                Name      = Name,
                Race      = Race,
                Class     = Class,
                Sex       = Sex,
                Bones     = AppearanceManager.GetBones()
                    .Select(b => b.BoneValue)
                    .ToList(),
                Title     = TitleManager.ActiveTitleId,
                GuildIds  = GuildManager
                    .Select(g => g.Id)
                    .ToList(),
                GuildName = GuildManager.GuildAffiliation?.Name,
                GuildType = GuildManager.GuildAffiliation?.Type ?? GuildType.None,
                PvPFlag   = PvPFlags,

                // We use Group 1 as the "dominant group"
                GroupId   = GroupAssociation
            };
        }

        public override void OnAddToMap(IBaseMap map, uint guid, Vector3 vector)
        {
            // this must come before OnAddToMap
            // the client UI initialises the Holomark checkboxes during OnDocumentReady
            SendCharacterFlagsUpdated();

            base.OnAddToMap(map, guid, vector);

            // resummon vanity pet if it existed before teleport
            if (pendingTeleport?.VanityPetId != null)
            {
                ICreatureInfo creatureInfo = creatureInfoManager.GetCreatureInfo(pendingTeleport.VanityPetId.Value);
                if (creatureInfo != null)
                {
                    // TODO: this should really be replaced with EntitySummonFactory
                    var pet = entityFactory.CreateEntity<IPetEntity>();
                    pet.Initialise(this, creatureInfo);
                    pet.AddToMap(map, Position);
                }
            }

            SendPacketsAfterAddToMap();

            if (!IsAlive)
            {
                if (pendingTeleport.Resurrect)
                    Map.Resurrect(ResurrectionType.WakeHere, this);
                else
                    OnDeath(null);
            }

            if (PreviousMap == null)
                OnLogin();

            messagePublisher.PublishAsync(new PlayerWorldUpdatedMessage
            {
                Identity    = Identity.ToInternalIdentity(),
                WorldId     = Map.Entry.Id
            }).FireAndForgetAsync();
        }

        /// <summary>
        /// Invoked when <see cref="IPlayer"/> is relocated.
        /// </summary>
        protected override void OnRelocate(Vector3 vector)
        {
            base.OnRelocate(vector);
            saveMask |= PlayerSaveMask.Location;

            ZoneMapManager.OnRelocate(vector);

            if (!relocationTimer.IsTicking)
                relocationTimer.Resume();
        }

        protected override void OnZoneUpdate()
        {
            if (Zone != null)
            {
                uint tutorialId = AssetManager.Instance.GetTutorialIdForZone(Zone.Id);
                if (tutorialId > 0)
                {
                    Session.EnqueueMessageEncrypted(new ServerTutorial
                    {
                        TutorialId = tutorialId
                    });
                }

                // EnterZone names any level of the WorldZone hierarchy. The map reports the most specific area, so entering a
                // child of (for example) zone 380 must also satisfy an objective for zone 380.
                var enteredZones = new HashSet<uint>();
                for (WorldZoneEntry enteredZone = Zone; enteredZone != null && enteredZones.Add(enteredZone.Id);
                    enteredZone = enteredZone.ParentZoneId != 0u ? GameTableManager.Instance.WorldZone.GetEntry(enteredZone.ParentZoneId) : null)
                    QuestManager.ObjectiveUpdate(QuestObjectiveType.EnterZone, enteredZone.Id, 1);
                PathMissionManager.OnZoneUpdate(Zone);
                ChallengeManager.OnZoneUpdate(Zone);
                // communicator calls gated on a zone (InSubZone prerequisites) fire when the player walks into it,
                // not only on world entry
                QuestManager.CheckPrerequisiteCommunicators();
            }

            ZoneMapManager.OnZoneUpdate();

            messagePublisher.PublishAsync(new PlayerWorldZoneUpdatedMessage
            {
                Identity    = Identity.ToInternalIdentity(),
                WorldZoneId = (ushort)Zone?.Id,
            }).FireAndForgetAsync();
        }

        private void SendPacketsAfterAddToMap()
        {
            DateTime start = DateTime.UtcNow;

            SendInGameTime();
            PathManager.SendInitialPackets();
            BuybackManager.Instance.SendBuybackItems(this);

            ResidenceManager.SendHousingBasics();
            Session.EnqueueMessageEncrypted(new ServerHousingNeighbours());
            Session.EnqueueMessageEncrypted(new ServerInstanceSettings() { ClientEntitySendUpdateInterval = 125 });

            SetControl(this);

            CostumeManager.SendInitialPackets();
            Account.CostumeManager.SendInitialPackets();

            if (PreviousMap == null)
            {
                var playerCreate = new ServerPlayerCreate
                {
                    ItemProficiencies = GetItemProficiencies(),
                    FactionData       = new ServerPlayerCreate.Faction
                    {
                        FactionId          = Faction1, // This does not do anything for the player's "main" faction. Exiles/Dominion
                        FactionReputations = ReputationManager
                            .Select(r => new ServerPlayerCreate.Faction.FactionReputation
                            {
                                FactionId = r.Id,
                                Value     = r.Amount
                            })
                            .ToList()
                    },
                    ActiveCostumeIndex    = CostumeManager.CostumeIndex ?? -1,
                    InputKeySet           = (uint)InputKeySet,
                    CharacterEntitlements = EntitlementManager
                        .Select(e => new ServerPlayerCreate.CharacterEntitlement
                        {
                            Entitlement = e.Type,
                            Count       = e.Amount
                        })
                        .ToList(),
                    TradeskillMaterials   = SupplySatchelManager.BuildNetworkPacket(),
                    Xp                    = XpManager.TotalXp,
                    RestBonusXp           = XpManager.RestBonusXp
                };

                foreach (ICurrency currency in CurrencyManager)
                    playerCreate.Money[(byte)currency.Id - 1] = currency.Amount;

                foreach (IItem item in Inventory
                    .Where(b => b.Location != InventoryLocation.Ability)
                    .SelectMany(i => i))
                {
                    playerCreate.Inventory.Add(new InventoryItem
                    {
                        Item   = item.Build(),
                        Reason = ItemUpdateReason.NoReason
                    });
                }

                playerCreate.SpecIndex = SpellManager.ActiveActionSet;
                Session.EnqueueMessageEncrypted(playerCreate);
                initialPlayerCreateSent = true;

                // the rune window reads slots from the rune update, not from the item itself
                foreach (IItem item in Inventory
                    .Where(b => b.Location != InventoryLocation.Ability)
                    .SelectMany(i => i)
                    .Where(i => i.RuneData != 0u))
                {
                    Session.EnqueueMessageEncrypted(new ServerItemRunesUpdate
                    {
                        ItemGuid = item.Guid,
                        RuneData = item.RuneData,
                        Runes    = item.Runes.ToList()
                    });
                }
            }

            TitleManager.SendTitles();
            SpellManager.SendInitialPackets();
            PetCustomisationManager.SendInitialPackets();
            DatacubeManager.SendInitialPackets();
            PathMissionManager.SendInitialPackets();
            ChallengeManager.SendInitialPackets();
            TradeskillManager.SendInitialPackets();
            MailManager.SendInitialPackets();
            ZoneMapManager.SendInitialPackets();
            Account.CurrencyManager.SendInitialPackets();
            QuestManager.SendInitialPackets();
            ArchiveManager.SendInitialPackets();
            AchievementManager.SendInitialPackets(null);
            Account.RewardPropertyManager.SendInitialPackets();
            ResurrectionManager.SendInitialPackets();

            Session.EnqueueMessageEncrypted(new ServerPhaseVisibilityWorldLocation
            {
                PhasesIPerceive = 1,
                PhasesThatPerceiveMe = 1
            });

            // AddVisible still records both sides of vision during the first map add, but defers the
            // network creates until ServerPlayerCreate has initialised the client-side player.
            if (PreviousMap == null)
                foreach (IGridEntity entity in visibleEntities.Values)
                    if (entity != this)
                        SendVisibleEntityPackets(entity);

            log.Trace($"Player {Name} took {(DateTime.UtcNow - start).TotalMilliseconds}ms to send packets after add to map.");
        }

        public ItemProficiency GetItemProficiencies()
        {
            //TODO: Store proficiencies in DB table and load from there. Do they change ever after creation? Perhaps something for use on custom servers?
            ClassEntry classEntry = GameTableManager.Instance.Class.GetEntry((ulong)Class);
            return (ItemProficiency)classEntry.StartingItemProficiencies;
        }

        protected override void OnRemoveFromMap()
        {
            PathMissionManager?.OnRemoveFromMap();
            DestroyDependents();
            base.OnRemoveFromMap();
        }

        /// <summary>
        /// A quest NPC whose visibility prerequisite fails stays in view while the player carries a quest only it turns in:
        /// Sergeant Kormak (16664) hides once He's the Brains is done, but Technical Difficulties and DRED Reckoning still hand
        /// in to him and his later copy (21263) does not take them (SEMANTICS: quest receivers stay visible).
        /// </summary>
        private bool ReceivesActiveQuest(IWorldEntity entity)
        {
            uint[] received = entity.CreatureInfo?.Entry?.QuestIdReceive;
            if (received == null)
                return false;

            foreach (IQuest quest in QuestManager.GetActiveQuests())
            {
                if (quest.State is not (QuestState.Accepted or QuestState.Achieved))
                    continue;
                if (System.Array.IndexOf(received, (uint)quest.Id) >= 0)
                    return true;
            }
            return false;
        }

        private readonly HashSet<(ushort QuestId, byte ObjectiveIndex, uint EntityGuid)> talkToVisibilityOverrides = [];

        /// <summary>
        /// A creature named by an open TalkTo objective must remain visible even when a lost script step makes its normal
        /// visibility prerequisite fail.
        /// </summary>
        private bool IsOpenTalkToTarget(IWorldEntity entity)
        {
            foreach (IQuest quest in QuestManager.GetActiveQuests())
            {
                if (quest.State != QuestState.Accepted)
                    continue;

                foreach (IQuestObjective objective in quest)
                {
                    if (objective.ObjectiveInfo.Type != QuestObjectiveType.TalkTo
                        || objective.IsComplete() || !quest.IsObjectiveActive(objective.Index)
                        || objective.ObjectiveInfo.Data != entity.CreatureId)
                        continue;

                    if (talkToVisibilityOverrides.Add((quest.Id, objective.Index, entity.Guid)))
                        log.Debug($"Keeping creature {entity.CreatureId} entity {entity.EntityId} visible for open TalkTo objective {objective.ObjectiveInfo.Id} of quest {quest.Id} despite its visibility prerequisite.");
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Returns if <see cref="IGridEntity"/> can see supplied <see cref="IGridEntity"/>.
        /// </summary>
        protected override bool CanSeeEntity(IGridEntity entity)
        {
            bool? canSeeMe = entity.InvokeScriptCollection<bool, ICanSeeMeScript>(c => c.CanSeeMe(this));
            if (canSeeMe != null && !canSeeMe.Value)
                return false;

            // creatures that move as the story progresses (e.g. a quest giver who relocates to a camp after a quest)
            // have a visibility prerequisite, unhandled prerequisite types leave the entity visible
            if (entity is IWorldEntity worldEntity
                && worldEntity.CreatureInfo?.PrerequisiteVisibilityEntry != null
                && !PrerequisiteManager.Instance.Meets(this, worldEntity.CreatureInfo.PrerequisiteVisibilityEntry.Id, new PrerequisiteParameters { UnhandledResult = true, EvaluatedUnit = worldEntity })
                && !ReceivesActiveQuest(worldEntity)
                && !IsOpenTalkToTarget(worldEntity))
                return false;

            // story NPCs that moved on in retail through server phasing that is lost: hide the earlier copy once the quest that sends
            // the player after them has been taken (the later copy has its own visibility prerequisite in the client data)
            if (entity is IWorldEntity movedEntity && MovedStoryNpcs.TryGetValue(movedEntity.CreatureId, out ushort movedAfterQuest)
                && QuestManager.GetQuestState(movedAfterQuest) is QuestState.Accepted or QuestState.Achieved or QuestState.Completed)
                return false;

            return base.CanSeeEntity(entity);
        }

        /// <summary>
        /// Creature2 id of an earlier copy of a story NPC to the quest after which it is hidden.
        /// </summary>
        private static readonly Dictionary<uint, ushort> MovedStoryNpcs = new()
        {
            // hub Deadeye Brightland, Northern Wilds: Calm Before the Storm (3670) sends the player to him at Camp Icefury (12959)
            { 11063u, 3670 }
        };

        /// <summary>
        /// Add tracked <see cref="IGridEntity"/> that is in vision range.
        /// </summary>
        protected override void AddVisible(IGridEntity entity)
        {
            base.AddVisible(entity);

            if (PreviousMap == null && !initialPlayerCreateSent && entity != this)
                return;

            SendVisibleEntityPackets(entity);
        }

        private void SendVisibleEntityPackets(IGridEntity entity)
        {
            if (entity is IWorldEntity worldEntity)
            {
                Session.EnqueueMessageEncrypted(worldEntity.BuildCreatePacket(IsLoading));
                // scientist scan targets and settler depots are marked once the client has the unit
                PathMissionManager?.OnEntityVisible(worldEntity);
            }

            if (entity is IPlayer playerEntity)
                Session.EnqueueMessageEncrypted(new ServerSetUnitPathType
                {
                    UnitId = playerEntity.Guid,
                    Path = playerEntity.Path
                });

            if (entity == this)
            {
                Session.EnqueueMessageEncrypted(new ServerPlayerChanged
                {
                    Guid = entity.Guid,
                    Unknown1 = 1
                });
            }

            if (entity is IUnitEntity unitEntity && unitEntity.InCombat)
            {
                Session.EnqueueMessageEncrypted(new ServerUnitEnteredCombat
                {
                    UnitId = unitEntity.Guid,
                    InCombat = unitEntity.InCombat
                });
            }
        }

        /// <summary>
        /// Send every visible world entity again so the client re-evaluates state it only checks on unit creation,
        /// such as interaction prerequisites on the player's path (settler resources need the Settler path).
        /// </summary>
        public void ResendVisibleEntities()
        {
            foreach (IGridEntity entity in visibleEntities.Values.ToList())
            {
                if (entity == this || entity is IPlayer || entity is not IWorldEntity)
                    continue;

                RemoveVisible(entity);
                AddVisible(entity);
            }
        }

        /// <summary>
        /// Remove tracked <see cref="IGridEntity"/> that is no longer in vision range.
        /// </summary>
        protected override void RemoveVisible(IGridEntity entity)
        {
            base.RemoveVisible(entity);

            if (entity is IWorldEntity && entity != this)
            {
                Session.EnqueueMessageEncrypted(new ServerEntityDestroy
                {
                    Guid     = entity.Guid,
                    Unknown0 = true
                });
            }
        }

        protected override void AddVisible(uint gridX, uint gridZ)
        {
            base.AddVisible(gridX, gridZ);
            Map.GridAddVisiblePlayer(gridX, gridZ);
        }

        protected override void RemoveVisible(uint gridX, uint gridZ)
        {
            base.RemoveVisible(gridX, gridZ);
            Map.GridRemoveVisiblePlayer(gridX, gridZ);
        }

        /// <summary>
        /// Set the <see cref="IWorldEntity"/> that currently being controlled by the <see cref="IPlayer"/>.
        /// </summary>
        public void SetControl(IWorldEntity entity)
        {
            if (ControlGuid != null)
            {
                IWorldEntity control = Map.GetEntity<IWorldEntity>(ControlGuid.Value);
                if (control != null)
                    control.ControllerGuid = null;
            }

            ControlGuid = entity?.Guid;

            if (ControlGuid != null)
            {
                entity.ControllerGuid = Guid;

                Session.EnqueueMessageEncrypted(new ServerMovementControl
                {
                    Ticket    = 1,
                    Immediate = true,
                    UnitId    = ControlGuid.Value
                });
            }
            // not before the player is on a map: at character select the client reports it as an unhandled message (an error box)
            else if (Map != null)
                Session.EnqueueMessageEncrypted(new ServerMovementControlRemove());
        }

        private void Logout()
        {
            OnLogout();
            Cleanup();
        }

        private void Cleanup()
        {
            log.Trace($"Cleanup for character {Name}({CharacterId})...");

            PlayerManager.Instance.RemovePlayer(this);
            CleanupManager.Instance.AddPlayer(this);

            log.Trace($"Waiting to cleanup character {Name}({CharacterId})...");

            Session.Events.EnqueueEvent(new TimeoutPredicateEvent(TimeSpan.FromSeconds(15), CanCleanup,
                () =>
            {
                try
                {
                    log.Trace($"Cleanup for character {Name}({CharacterId}) has started...");

                    Save(() =>
                    {
                        if (Map != null)
                            RemoveFromMap();

                        messagePublisher.PublishAsync(new PlayerLoggedOutMessage
                        {
                            Identity = Identity.ToInternalIdentity()
                        }).FireAndForgetAsync();

                        Dispose();
                    });
                }
                finally
                {
                    CleanupManager.Instance.RemovePlayer(this);
                    log.Trace($"Cleanup for character {Name}({CharacterId}) has completed.");

                    LogoutManager.State = LogoutState.Finished;
                }
            }));
        }

        private bool CanCleanup()
        {
            return pendingTeleport == null;
        }

        private void OnLogin()
        {
            scriptCollection.Invoke<IPlayerScript>(s => s.OnLogin());

            string motd = RealmContext.Instance.Motd;
            if (motd?.Length > 0)
                GlobalChatManager.Instance.SendMessage(Session, motd, "MOTD", ChatChannelType.Realm);

            GuildManager.OnLogin();

            ShutdownManager.Instance.OnLogin(this);

            matchingManager.OnLogin(this);
            matchManager.OnLogin(this);

            IsOnline = true;
            forceSave = true;

            messagePublisher.PublishAsync(new PlayerLoggedInMessage
            {
                Identity  = Identity.ToInternalIdentity(),
                AccountId = Account.Id
            }).FireAndForgetAsync();
        }

        private void OnLogout()
        {
            GuildManager.OnLogout();

            matchingManager.OnLogout(this);
            matchManager.OnLogout(this);

            IsOnline = false;

            scriptCollection.Invoke<IPlayerScript>(s => s.OnLogout());
        }

        /// <summary>
        /// Returns if <see cref="IPlayer"/> can teleport.
        /// </summary>
        public bool CanTeleport() => pendingTeleport == null && !pendingLocalTeleport;

        private PendingTeleport pendingTeleport;
        private bool pendingLocalTeleport;

        /// <summary>
        /// Teleport <see cref="IPlayer"/> to supplied location.
        /// </summary>
        public void TeleportTo(ushort worldId, float x, float y, float z, IMapLock mapLock = null, TeleportReason reason = TeleportReason.Relocate)
        {
            WorldEntry entry = GameTableManager.Instance.World.GetEntry(worldId);
            if (entry == null)
                throw new ArgumentException($"{worldId} is not a valid world id!");

            TeleportTo(entry, new Vector3(x, y, z), mapLock, reason);
        }

        /// <summary>
        /// Teleport <see cref="IPlayer"/> to supplied location.
        /// </summary>
        public void TeleportTo(WorldEntry entry, Vector3 position, IMapLock mapLock = null, TeleportReason reason = TeleportReason.Relocate)
        {
            TeleportTo(new MapPosition
            {
                Info = new MapInfo
                {
                    Entry   = entry,
                    MapLock = mapLock
                },
                Position = position
            }, reason);
        }

        /// <summary>
        /// Teleport <see cref="IPlayer"/> to supplied location.
        /// </summary>
        public void TeleportTo(IMapPosition mapPosition, TeleportReason reason = TeleportReason.Relocate)
        {
            if (!CanTeleport())
            {
                SendGenericError(GenericError.InstanceTransferPending);
                return;
            }

            if (DisableManager.Instance.IsDisabled(DisableType.World, mapPosition.Info.Entry.Id))
            {
                SendSystemMessage($"Unable to teleport to world {mapPosition.Info.Entry.Id} because it is disabled.");
                return;
            }

            // store vanity pet summoned before teleport so it can be summoned again after being added to the new map
            uint? vanityPetId = null;
            if (VanityPetGuid != null)
            {
                IPetEntity pet = GetVisible<IPetEntity>(VanityPetGuid.Value);
                vanityPetId = pet?.CreatureId;
            }

            pendingTeleport = new PendingTeleport
            {
                Reason      = reason,
                MapPosition = mapPosition,
                VanityPetId = vanityPetId,
                Resurrect   = reason == TeleportReason.EndMatch && !IsAlive
            };

            SetControl(null);

            IMapPosition source = null;
            if (Map != null)
            {
                source = new MapPosition
                {
                    Info = new MapInfo
                    {
                        Entry   = Map.Entry,
                        MapLock = (Map as IMapInstance)?.MapLock
                    },
                    Position = Position
                };
            }

            MapManager.Instance.AddToMap(this, source, mapPosition, OnAddToMap, OnTeleportToFailed, OnTeleportToFailed);

            log.Trace($"Teleporting {Name}({CharacterId}) to map: {mapPosition.Info.Entry.Id}, instance: {mapPosition.Info.MapLock?.InstanceId ?? null}.");
        }

        /// <summary>
        /// Show loading screen for supplied <see cref="IMapPosition"/>.
        /// </summary>
        public void ShowLoadingScreen(IMapPosition position)
        {
            IsLoading = true;

            Session.EnqueueMessageEncrypted(new ServerChangeWorld
            {
                WorldId  = (ushort)position.Info.Entry.Id,
                Position = new Position(position.Position)
            });
        }

        /// <summary>
        /// Teleport <see cref="IPlayer"/> to supplied location.
        /// </summary>
        public void TeleportToLocal(Vector3 position, bool showLoadingScreen = true, Action<Vector3> callback = null)
        {
            if (!CanTeleport())
            {
                SendGenericError(GenericError.InstanceTransferPending);
                return;
            }

            pendingLocalTeleport = true;

            if (showLoadingScreen)
                Session.EnqueueMessageEncrypted(new ServerLoadingScreen());

            // a relocate that throws (grid action errors) must not leave the teleport pending forever: every later
            // teleport would be refused with "You have a pending teleport!" until relog
            Map.EnqueueRelocate(this, position, (vector) =>
            {
                OnRelocate(vector);
                OnTeleportToLocal(vector);
                callback?.Invoke(vector);
            }, ex =>
            {
                log.Warn(ex, $"Local teleport of {Name}({CharacterId}) to {position} failed, clearing the pending teleport.");
                pendingLocalTeleport = false;
                SetControl(this);
            });

            log.Trace($"Teleporting {Name}({CharacterId}) to location {position.X}, {position.Y}, {position.Z}.");
        }

        private void OnTeleportToLocal(Vector3 position)
        {
            SetControl(null);

            MovementManager.SetPosition(position, false);
            MovementManager.BroadcastNetworkEntityCommands();

            SetControl(this);

            if (VanityPetGuid != null)
            {
                IPetEntity pet = Map?.GetEntity<IPetEntity>(VanityPetGuid.Value);
                pet?.RelocateOnMap(position);
            }

            pendingLocalTeleport = false;
            log.Trace($"Teleport of {Name}({CharacterId}) to {position} complete.");

            // a teleport inside one map area raises no zone update; zone entry communicator calls still need a look
            QuestManager.CheckPrerequisiteCommunicators();
        }

        /// <summary>
        /// Invoked when <see cref="IPlayer"/> teleport fails.
        /// </summary>
        private void OnTeleportToFailed(GenericError error)
        {
            if (Map != null)
            {
                SendGenericError(error);
                pendingTeleport = null;

                SetControl(this);

                log.Trace($"Error {error} occured during teleport for {Name}({CharacterId})!");
            }
            else
            {
                // player failed prerequisites to enter map on login
                // can not proceed, disconnect the client with a message
                Session.EnqueueMessageEncrypted(new ServerForceKick
                {
                    Reason = ForceKickReason.WorldDisconnect
                });

                log.Trace($"Error {error} occured during teleport for {Name}({CharacterId}), client will be disconnected!");
            }
        }

        private void OnTeleportToFailed(Exception ex)
        {
            Session.EnqueueMessageEncrypted(new ServerForceKick
            {
                Reason = ForceKickReason.WorldDisconnect
            });

            log.Trace(ex, $"Exception occured during teleport for {Name}({CharacterId}), client will be disconnected!");
        }

        /// <summary>
        /// Invoked when <see cref="IPlayer""/> has finished loading and is ready to enter world.
        /// </summary>
        private bool dailyLoginChecked;

        public void OnEnteredWorld()
        {
            // right before the loading screen is removed we can now send the actual network entity commands
            // this ensures there is no desync between the client and server caused by loading
            foreach (IGridEntity item in visibleEntities.Values)
                if (item is IWorldEntity we && we.MovementManager.RequiresSynchronisation)
                    we.MovementManager.SendNetworkEntityCommands(Session);

            Session.EnqueueMessageEncrypted(new ServerPlayerEnteredWorld());

            pendingTeleport = null;
            IsLoading = false;

            // units are created while loading, before the client knows the player's path, and the client only checks
            // path prerequisites (settler resources) when a unit is created, so send them again now
            ResendVisibleEntities();

            // the first world entry of the session counts the daily login, after loading ends: items created while
            // loading are not sent to the client and only showed after a relog
            if (!dailyLoginChecked)
            {
                dailyLoginChecked = true;
                Account.DailyLoginManager.OnEnteredWorld(this);
            }

            // communicator offers whose prerequisites were met while the player was away or in another world
            QuestManager.CheckPrerequisiteCommunicators();
        }

        /// <summary>
        /// Used to send the current in game time to this player
        /// </summary>
        private void SendInGameTime()
        {
            uint lengthOfInGameDayInSeconds = SharedConfiguration.Instance.Get<RealmConfig>().LengthOfInGameDay;
            if (lengthOfInGameDayInSeconds == 0u)
                lengthOfInGameDayInSeconds = (uint)TimeSpan.FromHours(3.5d).TotalSeconds; // Live servers were 3.5h per in game day

            double timeOfDay = DateTime.UtcNow.Subtract(DateTime.UnixEpoch).TotalSeconds / lengthOfInGameDayInSeconds % 1;

            Session.EnqueueMessageEncrypted(new ServerTimeOfDay
            {
                TimeOfDay   = (uint)(timeOfDay * TimeSpan.FromDays(1).TotalSeconds),
                LengthOfDay = lengthOfInGameDayInSeconds
            });
        }

        /// <summary>
        /// Make <see cref="IPlayer"/> sit on provided <see cref="IWorldEntity"/>.
        /// </summary>
        public void Sit(IWorldEntity chair)
        {
            if (IsSitting)
                Unsit();

            currentChairGuid = chair.Guid;

            // TODO: Emit interactive state from the entity instance itself
            chair.EnqueueToVisible(new ServerUnitInUse
            {
                UnitId = chair.Guid,
                InUse  = true
            }, true);
            EnqueueToVisible(new ServerUnitSetChair
            {
                UnitId      = Guid,
                UnitIdChair = chair.Guid,
                WaitForUnit = false
            }, true);
        }

        /// <summary>
        /// Remove <see cref="IPlayer"/> from the <see cref="IWorldEntity"/> it is sitting on.
        /// </summary>
        public void Unsit()
        {
            if (!IsSitting)
                return;

            IWorldEntity currentChair = GetVisible<IWorldEntity>(currentChairGuid.Value);
            if (currentChair == null)
                throw new InvalidOperationException();

            // TODO: Emit interactive state from the entity instance itself
            currentChair.EnqueueToVisible(new ServerUnitInUse
            {
                UnitId = currentChair.Guid,
                InUse  = false
            }, true);
            EnqueueToVisible(new ServerUnitSetChair
            {
                UnitId      = Guid,
                UnitIdChair = 0,
                WaitForUnit = false
            }, true);

            currentChairGuid = null;
        }

        /// <summary>
        /// Send <see cref="GenericError"/> to <see cref="IPlayer"/>.
        /// </summary>
        public void SendGenericError(GenericError error)
        {
            Session.EnqueueMessageEncrypted(new ServerGenericError
            {
                Error = error
            });
        }

        /// <summary>
        /// Send message to <see cref="IPlayer"/> using the <see cref="ChatChannel.System"/> channel.
        /// </summary>
        /// <param name="text"></param>
        public void SendSystemMessage(string text)
        {
            Session.EnqueueMessageEncrypted(new ServerChat
            {
                Channel = new Channel
                {
                    ChatChannelId = ChatChannelType.System
                },
                From = new Network.World.Message.Model.Shared.Identity
                {
                    Id = 0,
                    RealmId = 0,
                },
                Text = text
            });
        }

        /// <summary>
        /// Returns whether this <see cref="IPlayer"/> is allowed to summon or be added to a mount.
        /// </summary>
        public bool CanMount()
        {
            return PlatformGuid == null && pendingTeleport == null;
        }

        /// <summary>
        /// Dismounts this <see cref="IPlayer"/> from a vehicle that it's attached to
        /// </summary>
        public void Dismount()
        {
            if (PlatformGuid == null)
                return;

            IVehicleEntity vehicle = GetVisible<IVehicleEntity>(PlatformGuid.Value);
            vehicle?.PassengerRemove(this);
        }

        /// <summary>
        /// Remove all entities associated with the <see cref="IPlayer"/>
        /// </summary>
        private void DestroyDependents()
        {
            Duel?.Cancel();
            Trade?.Abort();

            // vehicle will be removed if player is the last passenger
            Dismount();

            if (VanityPetGuid != null)
            {
                IPetEntity pet = GetVisible<IPetEntity>(VanityPetGuid.Value);
                pet?.RemoveFromMap();
                VanityPetGuid = null;
            }

            RemoveControlUnit();

            // TODO: Remove pets, scanbots
        }

        private void RemoveControlUnit()
        {
            if (ControlGuid == null || ControlGuid == Guid)
                return;

            IWorldEntity controlled = Map.GetEntity<IWorldEntity>(ControlGuid.Value);
            controlled?.RemoveFromMap();
            SetControl(this);
        }

        /// <summary>
        /// Returns the time in seconds that has past since the last <see cref="IPlayer"/> save.
        /// </summary>
        public double GetTimeSinceLastSave()
        {
            return SaveDuration - saveTimer.Time;
        }

        /// <summary>
        /// Return <see cref="Disposition"/> between <see cref="IPlayer"/> and <see cref="Faction"/>.
        /// </summary>
        public override Disposition GetDispositionTo(Faction factionId, bool primary = true)
        {
            IFactionNode targetFaction = FactionManager.Instance.GetFaction(factionId);
            if (targetFaction == null)
                throw new ArgumentException($"Invalid faction {factionId}!");

            // find disposition based on reputation level
            Disposition? dispositionFromReputation = GetDispositionFromReputation(targetFaction);
            if (dispositionFromReputation.HasValue)
                return dispositionFromReputation.Value;

            return base.GetDispositionTo(factionId, primary);
        }

        private Disposition? GetDispositionFromReputation(IFactionNode node)
        {
            if (node == null)
                return null;

            // a disguise's temporary standing wins over the real one
            if (reputationOverrides.TryGetValue(node.FactionId, out float overrideAmount))
                return FactionNode.GetDisposition(FactionNode.GetFactionLevel(overrideAmount));

            // check if current node has required reputation
            IReputation reputation = ReputationManager.GetReputation(node.FactionId);
            if (reputation != null)
                return FactionNode.GetDisposition(FactionNode.GetFactionLevel(reputation.Amount));

            // check if parent node has required reputation
            return GetDispositionFromReputation(node.Parent);
        }

        /// <summary>
        /// Add a new <see cref="CharacterFlag"/>.
        /// </summary>
        public void SetFlag(CharacterFlag flag)
        {
            Flags |= flag;
            SendCharacterFlagsUpdated();
        }

        /// <summary>
        /// Remove an existing <see cref="CharacterFlag"/>.
        /// </summary>
        public void RemoveFlag(CharacterFlag flag)
        {
            Flags &= ~flag;
            SendCharacterFlagsUpdated();
        }

        /// <summary>
        /// Returns if supplied <see cref="CharacterFlag"/> exists.
        /// </summary>
        public bool HasFlag(CharacterFlag flag)
        {
            return (Flags & flag) != 0;
        }

        /// <summary>
        /// Send <see cref="ServerCharacterFlagsUpdated"/> to client.
        /// </summary>
        public void SendCharacterFlagsUpdated()
        {
            Session.EnqueueMessageEncrypted(new ServerCharacterFlagsUpdated
            {
                Flags = flags
            });
        }

        /// <summary>
        /// Add or update <see cref="IItemVisual"/>.
        /// </summary>
        /// <remarks>
        /// Checks for <see cref="IItemVisual"/> from <see cref="ICostume"/> if equipped for the same <see cref="ItemSlot"/> and replace if necessary.
        /// </remarks>
        public override void AddVisual(IItemVisual visual)
        {
            if (CostumeManager.CostumeIndex.HasValue)
            {
                IItemVisual costumeVisual = CostumeManager.GetItemVisual(CostumeManager.CostumeIndex.Value, visual.Slot);
                if (costumeVisual != null && costumeVisual.DisplayId.HasValue)
                    visual = costumeVisual;
            }

            base.AddVisual(visual);
        }

        protected override ServerEntityVisualUpdate BuildVisualUpdate()
        {
            // TODO: note sure if this should be handled better? Should Race and Sex be on the world entity?
            // when emitting a visual update, include player specific properties
            ServerEntityVisualUpdate update = base.BuildVisualUpdate();
            update.Race = (byte)Race;
            update.Sex  = (byte)Sex;
            return update;
        }

        /// <summary>
        /// Add a <see cref="Property"/> modifier given a <see cref="ItemSlot"/> and value.
        /// </summary>
        public void AddItemProperty(Property property, ItemSlot itemSlot, float value)
        {
            if (itemProperties.TryGetValue(property, out Dictionary<ItemSlot, float> itemDict))
            {
                if (itemDict.ContainsKey(itemSlot))
                    itemDict[itemSlot] = value;
                else
                    itemDict.Add(itemSlot, value);
            }
            else
            {
                itemProperties.Add(property, new Dictionary<ItemSlot, float>
                {
                    { itemSlot, value }
                });
            }

            CalculateProperty(property);
        }

        /// <summary>
        /// Remove a <see cref="Property"/> modifier by a item that is currently affecting this <see cref="IPlayer"/>.
        /// </summary>
        public void RemoveItemProperty(Property property, ItemSlot itemSlot)
        {
            if (itemProperties.TryGetValue(property, out Dictionary<ItemSlot, float> itemDict))
                itemDict.Remove(itemSlot);

            CalculateProperty(property);
        }

        /// <summary>
        /// Calculate the primary value for <see cref="Property"/>.
        /// </summary>
        protected override void CalculatePropertyValue(IPropertyValue propertyValue)
        {
            base.CalculatePropertyValue(propertyValue);

            if (itemProperties.TryGetValue(propertyValue.Property, out Dictionary<ItemSlot, float> properties))
                foreach (float values in properties.Values)
                    propertyValue.Value += values;
        }

        /// <summary>
        /// Invoked when <see cref="IPlayer"/> has a <see cref="Property"/> updated.
        /// </summary>
        protected override void OnPropertyUpdate(IPropertyValue propertyValue)
        {
            messagePublisher.PublishAsync(new PlayerPropertyUpdatedMessage
            {
                Identity = Identity.ToInternalIdentity(),
                Property = propertyValue.Property,
                Value    = propertyValue.Value
            }).FireAndForgetAsync();
        }

        /// <summary>
        /// Invoked when <see cref="IWorldEntity"/> has a <see cref="Stat"/> updated.
        /// </summary>
        protected override void OnStatUpdate(IStatValue statValue, float previousValue)
        {
            messagePublisher.PublishAsync(new PlayerStatUpdatedMessage
            {
                Identity = Identity.ToInternalIdentity(),
                Stat     = statValue.Stat,
                Value    = statValue.Value
            }).FireAndForgetAsync();
        }

        /// <summary>
        /// Determine if this <see cref="IPlayer"/> can attack supplied <see cref="IUnitEntity"/>.
        /// </summary>
        public override bool CanAttack(IUnitEntity target)
        {
            // duelists fight each other whatever their faction and flags
            if (target is IPlayer duelist && Duel != null && Duel.IsActive && Duel.Involves(duelist) && duelist != this)
                return IsAlive && duelist.IsAlive;

            // players only fight players when both are flagged for PvP
            if (target is IPlayer player && player != this)
            {
                if (player.PvPFlags == PvPFlag.Disabled || PvPFlags == PvPFlag.Disabled)
                    return false;
            }

            return base.CanAttack(target);
        }

        /// <summary>
        /// Modify the health of this <see cref="IPlayer"/> by the supplied amount.
        /// </summary>
        /// <remarks>
        /// If the <see cref="DamageType"/> is <see cref="DamageType.Heal"/> amount is added to current health otherwise subtracted.
        /// </remarks>
        public override void ModifyHealth(uint amount, DamageType? type, IUnitEntity source)
        {
            // a duel ends at 1 health instead of a death
            bool duelDefeat = type is not (DamageType.Heal or null)
                && amount >= Health
                && Health > 0u
                && Duel != null
                && Duel.IsActive
                && source is IPlayer duelist
                && duelist != this
                && Duel.Involves(duelist);
            if (duelDefeat)
                amount = Health - 1u;

            base.ModifyHealth(amount, type, source);

            if (duelDefeat)
                Duel?.Defeat(this);

            if (type == DamageType.Heal)
                Map.PublicEventManager.UpdateStat(this, PublicEventStat.HealingReceived, amount);
            else if (type != null)
                Map.PublicEventManager.UpdateStat(this, PublicEventStat.DamageReceived, amount);

            Session.EnqueueMessageEncrypted(new ServerPlayerHealthUpdate
            {
                UnitId = Guid,
                Health = Health,
                Mask   = type switch
                {
                    DamageType.Fall      => UpdateHealthMask.FallDamage,
                    DamageType.Suffocate => UpdateHealthMask.SuffocateDamage,
                    _                    => UpdateHealthMask.None
                }
            });

            if (Health > 0 && DeathState != null)
                OnResurrection(source);
        }

        protected override void OnDeath(IUnitEntity killer)
        {
            base.OnDeath(killer);

            Dismount();
            RemoveControlUnit();

            // not when a character that logged out dead is put back into its death state
            if (!IsLoading)
                Inventory.ApplyDeathDurabilityLoss();

            UpdateRangeChecks();

            Map.PublicEventManager.UpdateStat(this, PublicEventStat.Deaths, 1);
            Map.OnDeath(this);
        }

        protected override void RewardKiller(IPlayer player)
        {
            // TODO: handle PvP rewards
        }

        protected void OnResurrection(IUnitEntity resurrector)
        {
            DeathState = null;
            RemoveControlUnit();

            UpdateRangeChecks();
        }
    }
}
