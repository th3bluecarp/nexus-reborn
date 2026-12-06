using System.Collections.Immutable;
using System.Numerics;
using SpellInit = NexusForever.Network.World.Message.Model.Shared.SpellInit;
using Microsoft.Extensions.DependencyInjection;
using NexusForever.Game.Abstract.Map;
using NexusForever.Game.Abstract.Map.Instance;
using NexusForever.Game.Configuration.Model;
using NexusForever.Shared.Configuration;
using NexusForever.Shared.Game;
using NexusForever.Game.Abstract.Combat;
using NexusForever.Game.Abstract.Entity;
using NexusForever.Game.Abstract.Entity.Movement;
using NexusForever.Game.Abstract.Entity.Stat;
using NexusForever.Game.Abstract.Group;
using NexusForever.Game.Abstract.Spell;
using NexusForever.Game.Abstract.Spell.Event;
using NexusForever.Game.Abstract.Spell.Info;
using NexusForever.Game.Abstract.Spell.Proc;
using NexusForever.Game.Abstract.Spell.Target;
using NexusForever.Game.Combat;
using NexusForever.Game.Combat.CrowdControl;
using NexusForever.Game.Prerequisite;
using NexusForever.Game.Spell;
using NexusForever.Game.Spell.Event;
using NexusForever.Game.Static;
using NexusForever.Game.Static.Entity;
using NexusForever.Game.Static.PublicEvent;
using NexusForever.Game.Static.Quest;
using NexusForever.Game.Static.Reputation;
using NexusForever.Game.Static.Spell;
using NexusForever.GameTable;
using NexusForever.GameTable.Model;
using NexusForever.Network.World.Combat;
using NexusForever.Network.World.Message.Model;
using NexusForever.Network.World.Message.Model.Shared;
using NexusForever.Network.World.Message.Static;
using NexusForever.Script;
using NexusForever.Script.Template;
using NexusForever.Script.Template.Collection;
using NexusForever.Shared;

namespace NexusForever.Game.Entity
{
    public abstract class UnitEntity : WorldEntity, IUnitEntity
    {
        private Action<IPlayer> killCreditCallback;

        public void SetKillCreditCallback(Action<IPlayer> callback)
        {
            killCreditCallback = callback;
        }
        private static readonly NLog.ILogger combatLog = NLog.LogManager.GetLogger("Combat");
        private static readonly NLog.ILogger log = NLog.LogManager.GetCurrentClassLogger();

        public float HitRadius { get; protected set; } = 1f;

        /// <summary>
        /// Guid of the <see cref="IUnitEntity"/> currently targeted.
        /// </summary>
        public uint? TargetGuid { get; private set; }

        /// <summary>
        /// Determines whether or not this <see cref="IUnitEntity"/> is alive.
        /// </summary>
        public bool IsAlive => Health > 0u && deathState == null;

        protected EntityDeathState? DeathState
        {
            get => deathState;
            set
            {
                deathState = value;

                if (deathState is null or EntityDeathState.JustDied)
                {
                    EnqueueToVisible(new ServerEntityDeathState
                    {
                        UnitId    = Guid,
                        Dead      = !IsAlive,
                        Reason    = 0, // client does nothing with this value
                        RezHealth = IsAlive ? Health : 0u
                    }, true);
                }
            }
        }

        private EntityDeathState? deathState;

        /// <summary>
        /// Determines whether or not this <see cref="IUnitEntity"/> is in combat.
        /// </summary>
        public bool InCombat
        {
            get => inCombat;
            private set
            {
                if (inCombat == value)
                    return;

                inCombat = value;

                EnqueueToVisible(new ServerUnitEnteredCombat
                {
                    UnitId   = Guid,
                    InCombat = value
                }, true);
            }
        }

        private bool inCombat;

        public IThreatManager ThreatManager { get; private set; }
        public IProcManager ProcManager { get; private set; }
        public ICrowdControlManager CrowdControlManager { get; private set; }

        private IStatUpdateManager statUpdateManager;

        private readonly List<ISpell> pendingSpells = [];
        private readonly Dictionary<uint, ISpell> spells = [];
        private readonly ISpellEventManager detachedSpellEvents = new SpellEventManager();

        private readonly Dictionary<Property, Dictionary</*spell4Id*/uint, ISpellPropertyModifier>> spellProperties = [];

        #region Dependency Injection

        private readonly ISpellFactory spellFactory;

        public UnitEntity(IMovementManager movementManager,
            IEntitySummonFactory entitySummonFactory,
            IStatUpdateManager statUpdateManager,
            ISpellFactory spellFactory)
            : base(movementManager, entitySummonFactory)
        {
            this.statUpdateManager = statUpdateManager;
            this.spellFactory      = spellFactory;

            // TODO: find a better way to initialise unit managers...
            ThreatManager = new ThreatManager(this);
            ProcManager   = LegacyServiceProvider.Provider.GetService<IProcManager>();
            ProcManager.Initialise(this);
            CrowdControlManager = LegacyServiceProvider.Provider.GetService<ICrowdControlManager>();
            CrowdControlManager.Initialise(this);

            InitialiseHitRadius();
        }

        #endregion

        public override void Dispose()
        {
            base.Dispose();

            detachedSpellEvents.CancelEvents();

            foreach (ISpell spell in spells.Values)
                spell.Dispose();
        }

        private void InitialiseHitRadius()
        {
            if (CreatureInfo?.ModelEntry != null)
                HitRadius = CreatureInfo.ModelEntry.HitRadius * CreatureInfo.Entry.ModelScale;
        }

        public override void Update(double lastTick)
        {
            base.Update(lastTick);

            UpdatePendingDeath();

            // new spells can be added during updates
            // we need a pending queue to prevent issues with iterating over the spell dictionary
            foreach (ISpell spell in pendingSpells)
                spells.Add(spell.CastingId, spell);

            pendingSpells.Clear();

            // Long-lived periodic proxy effects are deliberately not owned by the initiating cast. Updating
            // them here lets an instant HoT/DoT cast finish and be recast while its bounded ticks continue.
            try
            {
                detachedSpellEvents.Update(lastTick);
            }
            catch (Exception ex)
            {
                log.Error(ex, $"Detached periodic spell timeline of {Guid} (creature {CreatureId}) failed and was cancelled.");
                detachedSpellEvents.CancelEvents();
            }

            foreach (ISpell spell in spells.Values)
            {
                try
                {
                    spell.Update(lastTick);
                    spell.LateUpdate(lastTick);
                }
                catch (Exception ex)
                {
                    // a spell that throws from its update would throw again every tick and end every later update of this
                    // entity (cooldowns, quests, missions) for good: it is finished instead
                    log.Error(ex, $"Spell cast {spell.CastingId} of {Guid} (creature {CreatureId}) failed to update and was finished.");
                    try
                    {
                        spell.Finish();
                    }
                    catch (Exception finishException)
                    {
                        log.Error(finishException, $"Spell cast {spell.CastingId} of {Guid} could not be finished.");
                    }
                    spells.Remove(spell.CastingId);
                    continue;
                }

                if (spell.IsFinished)
                    spells.Remove(spell.CastingId);
            }

            CrowdControlManager.Update(lastTick);

            statUpdateManager.Update(lastTick);

            if (expireTimer != null)
            {
                expireTimer.Update(lastTick);
                if (expireTimer.HasElapsed)
                {
                    expireTimer = null;
                    if (Map != null && !PendingRemoval)
                        RemoveFromMap();
                }
            }

            if (respawnTimer != null)
            {
                respawnTimer.Update(lastTick);
                if (respawnTimer.HasElapsed)
                {
                    respawnTimer = null;
                    Respawn();
                }
            }

            ProcManager.Update(lastTick);
        }

        public override ServerEntityCreate BuildCreatePacket(bool initialCommands)
        {
            ServerEntityCreate entityCreate = base.BuildCreatePacket(initialCommands);

            foreach (ISpell spell in spells.Values)
            {
                SpellInit spellInit = spell.BuildSpellInit();
                entityCreate.SpellInitData.Add(spellInit);
            }

            // TODO
            // entityCreate.CurrentSpellUniqueId

            return entityCreate;
        }

        /// <summary>
        /// Initialise <see cref="IScriptCollection"/> for <see cref="IUnitEntity"/>.
        /// </summary>
        protected override void InitialiseScriptCollection(List<string> names)
        {
            scriptCollection = ScriptManager.Instance.InitialiseOwnedCollection<IUnitEntity>(this);
            ScriptManager.Instance.InitialiseEntityScripts<IUnitEntity>(scriptCollection, this, names);
        }

        /// <summary>
        /// Remove tracked <see cref="IGridEntity"/> that is no longer in vision range.
        /// </summary>
        protected override void RemoveVisible(IGridEntity entity)
        {
            if (entity.Guid == TargetGuid)
                SetTarget((IWorldEntity)null);

            ThreatManager.RemoveHostile(entity.Guid);

            base.RemoveVisible(entity);
        }

        /// <summary>
        /// Add a <see cref="Property"/> modifier given a Spell4Id and <see cref="ISpellPropertyModifier"/> instance.
        /// </summary>
        public void AddSpellModifierProperty(ISpellPropertyModifier spellModifier, uint spell4Id)
        {
            if (spellProperties.TryGetValue(spellModifier.Property, out Dictionary<uint, ISpellPropertyModifier> spellDict))
            {
                if (spellDict.ContainsKey(spell4Id))
                    spellDict[spell4Id] = spellModifier;
                else
                    spellDict.Add(spell4Id, spellModifier);
            }
            else
            {
                spellProperties.Add(spellModifier.Property, new Dictionary<uint, ISpellPropertyModifier>
                {
                    { spell4Id, spellModifier }
                });
            }

            CalculateProperty(spellModifier.Property);
        }

        /// <summary>
        /// Remove a <see cref="Property"/> modifier by a Spell that is currently affecting this <see cref="IUnitEntity"/>.
        /// </summary>
        public void RemoveSpellProperty(Property property, uint spell4Id)
        {
            if (spellProperties.TryGetValue(property, out Dictionary<uint, ISpellPropertyModifier> spellDict))
                spellDict.Remove(spell4Id);

            CalculateProperty(property);
        }

        /// <summary>
        /// Return all <see cref="IPropertyModifier"/> for this <see cref="IUnitEntity"/>'s <see cref="Property"/>
        /// </summary>
        private IEnumerable<ISpellPropertyModifier> GetSpellPropertyModifiers(Property property)
        {
            return spellProperties.ContainsKey(property) ? spellProperties[property].Values : Enumerable.Empty<ISpellPropertyModifier>();
        }

        protected override void CalculatePropertyValue(IPropertyValue propertyValue)
        {
            base.CalculatePropertyValue(propertyValue);

            // Run through spell adjustments first because they could adjust base properties
            // dataBits01 appears to be some form of Priority or Math Operator
            foreach (ISpellPropertyModifier spellModifier in GetSpellPropertyModifiers(propertyValue.Property)
                .OrderByDescending(s => s.Priority))
            {
                foreach (IPropertyModifier alteration in spellModifier.Alterations)
                {
                    // TODO: Add checks to ensure we're not modifying FlatValue and Percentage in the same effect?
                    switch (alteration.ModType)
                    {
                        case ModType.FlatValue:
                        case ModType.LevelScale:
                            propertyValue.Value += alteration.GetValue(Level);
                            break;
                        case ModType.Percentage:
                            propertyValue.Value *= alteration.GetValue();
                            break;
                    }
                }
            }

            if (propertyValue.Property == Property.InterruptArmorThreshold)
                propertyValue.Value += CrowdControlManager.GetTemporaryInterruptArmour();
        }

        /// Checks if this <see cref="IUnitEntity"/> is currently casting a spell.
        /// </summary>
        /// <returns></returns>
        public bool IsCasting()
        {
            foreach (ISpell spell in spells.Values)
                if (spell.IsCasting)
                    return true;

            return false;
        }

        /// <summary>
        /// Return <see cref="ISpell"/> with the supplied casting id.
        /// </summary>
        public ISpell GetSpell(uint castingId)
        {
            return spells.TryGetValue(castingId, out ISpell spell) ? spell : null;
        }

        /// <summary>
        /// Return <see cref="ISpell"/> with the supplied spell id.
        /// </summary>
        public ISpell GetSpellBySpellId(uint spellId)
        {
            return spells.Values.FirstOrDefault(s => s.Spell4Id == spellId);
        }

        /// <summary>
        /// Return <see cref="ISpell"/> with the supplied base spell id.
        /// </summary>
        public ISpell GetSpellByBaseSpellId(uint baseSpellId)
        {
            return spells.Values.FirstOrDefault(s => s.Parameters.SpellInfo.BaseInfo.Entry.Id == baseSpellId);
        }

        public void EnqueueDetachedSpellEvent(ISpellEvent spellEvent)
        {
            detachedSpellEvents.EnqueueEvent(spellEvent);
        }

        /// <summary>
        /// Return a collection of <see cref="ISpell"/> that are part of the supplied spell group id.
        /// </summary>
        public IEnumerable<ISpell> GetSpellsByGroupId(uint spellGroupId)
        {
            foreach (ISpell spell in spells.Values)
                if (spell.Parameters.SpellInfo.SpellGroups.Contains(spellGroupId))
                    yield return spell;
        }

        private readonly HashSet<uint> stealthSources = [];
        private readonly HashSet<uint> invulnerableSources = [];

        /// <summary>
        /// Returns if the unit is busy (SetBusy effect), busy objects cannot be activated.
        /// </summary>
        public bool IsBusy { get; private set; }

        /// <summary>
        /// Changes every time the busy state is set, so a delayed clear can tell whether it still owns the state.
        /// </summary>
        public uint BusyToken { get; private set; }

        /// <summary>
        /// Creature AI does not act before this time (UTC), set by NpcExecutionDelay spell effects.
        /// </summary>
        public DateTime ExecutionDelayUntil { get; set; }

        /// <summary>
        /// Set or clear the busy state.
        /// </summary>
        public void SetBusy(bool busy)
        {
            IsBusy = busy;
            BusyToken++;
        }

        /// <summary>
        /// Returns if the unit takes no damage, from at least one active invulnerability effect.
        /// </summary>
        public bool IsInvulnerable => invulnerableSources.Count > 0;

        /// <summary>
        /// Add or remove an invulnerability source from the spell with the supplied casting id.
        /// </summary>
        public void SetInvulnerable(uint castingId, bool invulnerable)
        {
            if (invulnerable)
                invulnerableSources.Add(castingId);
            else
                invulnerableSources.Remove(castingId);
        }

        /// <summary>
        /// Stance used by the creature AI when this unit is a combat pet.
        /// </summary>
        public NexusForever.Game.Static.Pet.PetStance PetStance { get; set; } = NexusForever.Game.Static.Pet.PetStance.Assist;

        /// <summary>
        /// Returns if the unit is stealthed by at least one active stealth effect.
        /// </summary>
        public bool IsStealthed => stealthSources.Count > 0;

        /// <summary>
        /// Add a stealth source from the spell with the supplied casting id.
        /// </summary>
        public void AddStealth(uint castingId)
        {
            bool wasStealthed = IsStealthed;
            stealthSources.Add(castingId);
            if (!wasStealthed)
                OnStealthChange(false);
        }

        /// <summary>
        /// Remove the stealth source from the spell with the supplied casting id.
        /// </summary>
        public void RemoveStealth(uint castingId)
        {
            if (stealthSources.Remove(castingId) && !IsStealthed)
                OnStealthChange(true);
        }

        /// <summary>
        /// End every stealth effect on the unit, for example when it attacks.
        /// </summary>
        public void BreakStealth()
        {
            if (!IsStealthed)
                return;

            foreach (ISpell spell in GetSpellsByEffect(SpellEffectType.Stealth).ToList())
                spell.Finish();

            // stealth from spells cast by someone else (or already finished) still has to go
            if (IsStealthed)
            {
                stealthSources.Clear();
                OnStealthChange(true);
            }
        }

        private void OnStealthChange(bool exiting)
        {
            if (exiting)
                CreateFlags &= ~EntityCreateFlag.IsStealthed;
            else
                CreateFlags |= EntityCreateFlag.IsStealthed;

            EnqueueToVisible(new ServerCombatLog
            {
                CombatLog = new CombatLogStealth
                {
                    UnitId   = Guid,
                    BExiting = exiting
                }
            }, true);
        }

        /// <summary>
        /// Return active <see cref="ISpell"/>s cast by this unit that have the supplied unit as a target.
        /// </summary>
        public IEnumerable<ISpell> GetSpellsAffecting(IUnitEntity target)
        {
            foreach (ISpell spell in spells.Values)
                if (!spell.IsCasting && !spell.IsFinished && spell.GetTarget(target) != null)
                    yield return spell;
        }

        /// <summary>
        /// Return a collection of <see cref="ISpell"/> that are applying the supplied <see cref="SpellEffectType"/> to entity.
        /// </summary>
        public IEnumerable<ISpell> GetSpellsByEffect(SpellEffectType type)
        {
            foreach (ISpell spell in spells.Values)
            {
                ISpellTargetInfo target = spell.GetTarget(this);
                if (target == null)
                    continue;

                if (target.GetEffectsByType(type).Any())
                    yield return spell;
            }
        }

        /// <summary>
        /// Check if this <see cref="IUnitEntity"/> has a spell active with the provided <see cref="Spell4Entry"/> Id
        /// </summary>
        public bool HasSpell(uint spell4Id, out ISpell spell, bool isCasting = false)
        {
            spell = spells.Values.FirstOrDefault(i => i.IsCasting == isCasting && !i.IsFinished && i.Spell4Id == spell4Id);
            return spell != null;
        }

        /// <summary>
        /// Check if this <see cref="IUnitEntity"/> has a spell active with the provided <see cref="CastMethod"/>
        /// </summary>
        public bool HasSpell(CastMethod castMethod, out ISpell spell)
        {
            spell = spells.Values.FirstOrDefault(i => !i.IsCasting && !i.IsFinished && i.CastMethod == castMethod);
            return spell != null;
        }

        /// <summary>
        /// Check if this <see cref="IUnitEntity"/> has a spell active with the provided <see cref="Func"/> predicate.
        /// </summary>
        public bool HasSpell(Func<ISpell, bool> predicate, out ISpell spell)
        {
            spell = spells.Values.FirstOrDefault(predicate);
            return spell != null;
        }

        /// <summary>
        /// Cast a <see cref="ISpell"/> with the supplied spell id and <see cref="ISpellParameters"/>.
        /// </summary>
        public void CastSpell<T>(T spell4Id, ISpellParameters parameters) where T : Enum
        {
            CastSpell(spell4Id.As<T, uint>(), parameters);
        }

        /// <summary>
        /// Cast a <see cref="ISpell"/> with the supplied spell id and <see cref="ISpellParameters"/>.
        /// </summary>
        public void CastSpell(uint spell4Id, ISpellParameters parameters)
        {
            if (parameters == null)
                throw new ArgumentNullException();

            Spell4Entry spell4Entry = GameTableManager.Instance.Spell4.GetEntry(spell4Id);
            if (spell4Entry == null)
                throw new ArgumentOutOfRangeException();

            CastSpell(spell4Entry.Spell4BaseIdBaseSpell, (byte)spell4Entry.TierIndex, parameters);
        }

        /// <summary>
        /// Cast a <see cref="ISpell"/> with the supplied spell base id, tier and <see cref="ISpellParameters"/>.
        /// </summary>
        public void CastSpell(uint spell4BaseId, byte tier, ISpellParameters parameters)
        {
            if (parameters == null)
                throw new ArgumentNullException();

            ISpellBaseInfo spellBaseInfo = LegacyServiceProvider.Provider.GetService<ISpellInfoManager>().GetSpellBaseInfo(spell4BaseId);
            if (spellBaseInfo == null)
                throw new ArgumentOutOfRangeException();

            ISpellInfo spellInfo = spellBaseInfo.GetSpellInfo(tier);
            if (spellInfo == null)
                throw new ArgumentOutOfRangeException();

            parameters.SpellInfo = spellInfo;
            CastSpell(parameters);
        }

        /// <summary>
        /// Cast a <see cref="ISpell"/> with the supplied <see cref="ISpellParameters"/>.
        /// </summary>
        public void CastSpell(ISpellParameters parameters)
        {
            if (!IsAlive)
                return;

            if (parameters == null)
                throw new ArgumentNullException();

            if (DisableManager.Instance.IsDisabled(DisableType.BaseSpell, parameters.SpellInfo.BaseInfo.Entry.Id))
            {
                if (this is IPlayer player)
                    player.SendSystemMessage($"Unable to cast base spell {parameters.SpellInfo.BaseInfo.Entry.Id} because it is disabled.");
                return;
            }

            if (DisableManager.Instance.IsDisabled(DisableType.Spell, parameters.SpellInfo.Entry.Id))
            {
                if (this is IPlayer player)
                    player.SendSystemMessage($"Unable to cast spell {parameters.SpellInfo.Entry.Id} because it is disabled.");
                return;
            }

            if (parameters.UserInitiatedSpellCast)
            {
                if (this is IPlayer player)
                    player.Dismount();
            }

            CastMethod castMethod = (CastMethod)parameters.SpellInfo.BaseInfo.Entry.CastMethod;
            if (parameters.ClientSideInteraction != null)
                castMethod = CastMethod.ClientSideInteraction;

            ISpell spell = spellFactory.CreateSpell(castMethod);
            if (spell == null)
                throw new ArgumentNullException();

            spell.Initialise(this, parameters);
            if (!spell.Cast())
                return;

            // Don't store spell if it failed to initialise
            if (spell.IsFailed)
                return;

            pendingSpells.Add(spell);
        }

        /// <summary>
        /// Cancel any <see cref="ISpell"/>'s that are interrupted by movement.
        /// </summary>
        public void CancelSpellsOnMove()
        {
            foreach (ISpell spell in spells.Values)
                if (spell.IsMovingInterrupted() && spell.IsCasting)
                    spell.CancelCast(CastResult.CasterMovement);
        }

        /// <summary>
        /// Cancel an <see cref="ISpell"/> based on its casting id.
        /// </summary>
        /// <param name="castingId">Casting ID of the spell to cancel</param>
        public void CancelSpellCast(uint castingId)
        {
            ISpell spell = spells.Values.SingleOrDefault(s => s.CastingId == castingId);
            spell?.CancelCast(CastResult.SpellCancelled);
        }

        /// <summary>
        /// Returns an active <see cref="ISpell"/> that is affecting this <see cref="IUnitEntity"/>
        /// </summary>
        public ISpell GetActiveSpell(Func<ISpell, bool> func)
        {
            return spells.Values.FirstOrDefault(func);
        }

        /// <summary>
        /// Determine if this <see cref="IUnitEntity"/> can attack supplied <see cref="IUnitEntity"/>.
        /// </summary>
        public virtual bool CanAttack(IUnitEntity target)
        {
            if (!IsAlive)
                return false;

            if (!target.IsValidAttackTarget(this) || !IsValidAttackTarget(target))
                return false;

            return GetDispositionTo(target.Faction1) < Disposition.Friendly;
        }

        /// <summary>
        /// Returns whether or not this <see cref="IUnitEntity"/> is an attackable target for supplied <see cref="IUnitEntity"/>.
        /// </summary>
        public virtual bool IsValidAttackTarget(IUnitEntity attacker)
        {
            // TODO: Expand on this. There's bound to be flags or states that should prevent an entity from being attacked.
            return (this is IPlayer or INonPlayerEntity);
        }

        /// <summary>
        /// Deal damage to this <see cref="IUnitEntity"/> from the supplied <see cref="IUnitEntity"/>.
        /// </summary>
        private readonly List<(uint EffectId, uint Remaining, uint Mask)> absorbs = [];

        /// <summary>
        /// Add an absorb pool from a spell effect, damage of a type in the mask is taken from it before shield and health.
        /// </summary>
        public void AddAbsorb(uint effectId, uint amount, uint damageTypeMask)
        {
            RemoveAbsorb(effectId);
            if (amount > 0u)
                absorbs.Add((effectId, amount, damageTypeMask));
        }

        /// <summary>
        /// Remove the absorb pool added by supplied spell effect.
        /// </summary>
        public void RemoveAbsorb(uint effectId)
        {
            absorbs.RemoveAll(a => a.EffectId == effectId);
        }

        /// <summary>
        /// Take as much of supplied damage as the absorb pools allow, oldest first, and return the amount absorbed.
        /// </summary>
        public uint ConsumeAbsorb(DamageType damageType, uint damage)
        {
            uint bit      = damageType is >= DamageType.Physical and <= DamageType.Magic ? 1u << ((int)damageType - 1) : 0u;
            uint absorbed = 0u;
            for (int i = 0; i < absorbs.Count && damage > 0u; i++)
            {
                (uint effectId, uint remaining, uint mask) = absorbs[i];
                if (mask != 0u && (bit == 0u || (mask & bit) == 0u))
                    continue;

                uint take = Math.Min(remaining, damage);
                absorbed += take;
                damage   -= take;
                absorbs[i] = (effectId, remaining - take, mask);
            }

            absorbs.RemoveAll(a => a.Remaining == 0u);
            return absorbed;
        }

        private readonly List<(uint EffectId, uint CasterGuid, uint Category, uint OtherGuid, float Multiplier)> personalModifiers = [];

        /// <summary>
        /// Add a damage or healing multiplier from a PersonalDmgHealMod effect, <paramref name="otherGuid"/> is the unit it applies against (0 for any unit).
        /// </summary>
        public void AddPersonalModifier(uint effectId, uint casterGuid, uint category, uint otherGuid, float multiplier)
        {
            RemovePersonalModifier(effectId, casterGuid);
            personalModifiers.Add((effectId, casterGuid, category, otherGuid, multiplier));
        }

        /// <summary>
        /// Remove the multiplier added by supplied spell effect and caster.
        /// </summary>
        public void RemovePersonalModifier(uint effectId, uint casterGuid)
        {
            personalModifiers.RemoveAll(m => m.EffectId == effectId && m.CasterGuid == casterGuid);
        }

        /// <summary>
        /// Product of the multipliers of supplied category that apply against supplied unit.
        /// </summary>
        public float GetPersonalModifier(uint category, uint otherGuid)
        {
            float multiplier = 1f;
            foreach ((uint EffectId, uint CasterGuid, uint Category, uint OtherGuid, float Multiplier) modifier in personalModifiers)
                if (modifier.Category == category && (modifier.OtherGuid == 0u || modifier.OtherGuid == otherGuid))
                    multiplier *= modifier.Multiplier;
            return multiplier;
        }

        private readonly List<(uint EffectId, uint CasterGuid, Spell4EffectsEntry Entry)> spellModifiers = [];

        /// <summary>
        /// ModifySpell and ModifySpellEffect effects active on this unit, they change the unit's own spells.
        /// </summary>
        public IEnumerable<Spell4EffectsEntry> SpellModifiers => spellModifiers.Select(m => m.Entry);

        /// <summary>
        /// Add a ModifySpell or ModifySpellEffect effect, until removed.
        /// </summary>
        public void AddSpellModifier(uint effectId, uint casterGuid, Spell4EffectsEntry entry)
        {
            RemoveSpellModifier(effectId, casterGuid);
            spellModifiers.Add((effectId, casterGuid, entry));
        }

        /// <summary>
        /// Remove the modifier added by supplied spell effect and caster.
        /// </summary>
        public void RemoveSpellModifier(uint effectId, uint casterGuid)
        {
            spellModifiers.RemoveAll(m => m.EffectId == effectId && m.CasterGuid == casterGuid);
        }

        private readonly List<(uint EffectId, uint CasterGuid, SpellEffectType Type)> effectImmunities = [];

        /// <summary>
        /// Make this unit immune to effects of supplied type from other units, until removed.
        /// </summary>
        public void AddEffectImmunity(uint effectId, uint casterGuid, SpellEffectType type)
        {
            RemoveEffectImmunity(effectId, casterGuid);
            effectImmunities.Add((effectId, casterGuid, type));
        }

        /// <summary>
        /// Remove the immunity added by supplied spell effect and caster.
        /// </summary>
        public void RemoveEffectImmunity(uint effectId, uint casterGuid)
        {
            effectImmunities.RemoveAll(i => i.EffectId == effectId && i.CasterGuid == casterGuid);
        }

        /// <summary>
        /// Returns if this unit is immune to effects of supplied type from other units.
        /// </summary>
        public bool IsImmuneToEffect(SpellEffectType type)
        {
            return effectImmunities.Exists(i => i.Type == type);
        }

        private readonly List<(uint EffectId, uint CasterGuid, uint EntryId, uint Mode, uint Spell4Id, uint DelayMs, uint PrerequisiteId, uint CooldownMs)> deathTriggers = [];
        private readonly Dictionary<uint, DateTime> deathTriggerCooldowns = [];
        private DateTime deathPreventedUntil;
        private (DateTime At, IUnitEntity Killer)? pendingDeath;
        private bool forcedDeath;

        /// <summary>
        /// Default time between two triggers of a DelayDeath effect that has no lockout of its own (invented, stops a permanent effect making the unit unkillable).
        /// </summary>
        private const uint DefaultDeathTriggerCooldownMs = 30000u;

        /// <summary>
        /// Add a DelayDeath trigger: when damage would kill this unit, <paramref name="spell4Id"/> is cast and death is held off for <paramref name="delayMs"/>.
        /// </summary>
        /// <remarks>
        /// Mode 0 and 1 cheat death (the unit stays at 1 health or more), mode 2 casts the spell and dies once the delay ends.
        /// </remarks>
        public void AddDeathTrigger(uint effectId, uint casterGuid, uint entryId, uint mode, uint spell4Id, uint delayMs, uint prerequisiteId, uint cooldownMs)
        {
            RemoveDeathTrigger(effectId, casterGuid);
            deathTriggers.Add((effectId, casterGuid, entryId, mode, spell4Id, delayMs, prerequisiteId, cooldownMs));
        }

        /// <summary>
        /// Remove the DelayDeath trigger added by supplied spell effect and caster.
        /// </summary>
        public void RemoveDeathTrigger(uint effectId, uint casterGuid)
        {
            deathTriggers.RemoveAll(t => t.EffectId == effectId && t.CasterGuid == casterGuid);
        }

        /// <summary>
        /// Called when damage would kill this unit, returns true if death is held off.
        /// </summary>
        private bool TryDelayDeath(IUnitEntity killer)
        {
            DateTime now = DateTime.UtcNow;
            if (now < deathPreventedUntil)
                return true;

            foreach ((uint EffectId, uint CasterGuid, uint EntryId, uint Mode, uint Spell4Id, uint DelayMs, uint PrerequisiteId, uint CooldownMs) trigger in deathTriggers.ToArray())
            {
                if (deathTriggerCooldowns.TryGetValue(trigger.EntryId, out DateTime ready) && now < ready)
                    continue;

                if (trigger.PrerequisiteId != 0u && this is IPlayer player && !PrerequisiteManager.Instance.Meets(player, trigger.PrerequisiteId))
                    continue;

                if (trigger.CooldownMs > 0u || trigger.PrerequisiteId == 0u)
                    deathTriggerCooldowns[trigger.EntryId] = now.AddMilliseconds(trigger.CooldownMs > 0u ? trigger.CooldownMs : DefaultDeathTriggerCooldownMs);

                // dying spells need a moment to be cast before the unit dies
                deathPreventedUntil = now.AddMilliseconds(trigger.Mode == 2u ? Math.Max(trigger.DelayMs, 250u) : trigger.DelayMs);
                if (trigger.Mode == 2u)
                    pendingDeath = (deathPreventedUntil, killer);

                if (trigger.Spell4Id != 0u)
                    CastSpell(trigger.Spell4Id, new SpellParameters
                    {
                        PrimaryTargetId = Guid,
                        IsProxy         = true
                    });
                return true;
            }

            return false;
        }

        /// <summary>
        /// Kill this unit once the delay of a dying DelayDeath trigger is over.
        /// </summary>
        private void UpdatePendingDeath()
        {
            if (pendingDeath == null || DateTime.UtcNow < pendingDeath.Value.At)
                return;

            IUnitEntity killer = pendingDeath.Value.Killer;
            pendingDeath = null;
            if (!IsAlive)
                return;

            forcedDeath = true;
            ModifyHealth(Health, DamageType.Physical, killer);
            forcedDeath = false;
        }

        public void TakeDamage(IUnitEntity attacker, IDamageDescription damageDescription)
        {
            if (!IsAlive || !attacker.IsAlive || attacker == this)
                return;

            // Spell4Effects carries the intended per-effect threat multiplier (for example the level-1 Engineer
            // Zap damage is 2.0 and level-6 Particle Ejector is 1.35). Preserve zero-threat effects and clamp bad
            // table/runtime values instead of silently treating every attack as ordinary raw-damage threat.
            float threatMultiplier = float.IsFinite(damageDescription.ThreatMultiplier)
                ? Math.Max(0f, damageDescription.ThreatMultiplier)
                : 1f;
            int threat = (int)Math.Min(Math.Round(damageDescription.RawDamage * threatMultiplier), int.MaxValue / 2d);
            if (threat > 0)
                ThreatManager.UpdateThreat(attacker, threat);

            Shield -= damageDescription.ShieldAbsorbAmount;
            ModifyHealth(damageDescription.AdjustedDamage, damageDescription.DamageType, attacker);

            if (attacker is IPlayer || this is IPlayer)
                combatLog.Debug($"{attacker.Guid} (creature {attacker.CreatureId}, level {attacker.Level}) hit {Guid} (creature {CreatureId}, level {Level}) for {damageDescription.AdjustedDamage} (raw {damageDescription.RawDamage}, shield {damageDescription.ShieldAbsorbAmount}, {damageDescription.CombatResult}), health now {Health}/{MaxHealth}.");
        }

        /// <summary>
        /// Modify the health of this <see cref="IUnitEntity"/> by the supplied amount.
        /// </summary>
        /// <remarks>
        /// If the <see cref="DamageType"/> is <see cref="DamageType.Heal"/> amount is added to current health otherwise subtracted.
        /// </remarks>
        public virtual void ModifyHealth(uint amount, DamageType? type, IUnitEntity source)
        {
            long newHealth = Health;
            if (type is DamageType.Heal or null)
                newHealth += amount;
            else
                newHealth -= amount;

            if (newHealth <= 0 && Health > 0u && !forcedDeath && TryDelayDeath(source))
                newHealth = 1;

            Health = (uint)Math.Clamp(newHealth, 0u, MaxHealth);

            scriptCollection?.Invoke<IUnitScript>(s => s.OnHealthChange(source, amount, type));

            if (Health == 0)
                OnDeath(source);
        }

        private enum CombatLine
        {
            EnterCombat,
            Death,
            Kill
        }

        /// <summary>
        /// Creatures say one of their Creature2ActionText lines when they enter combat, die or kill a player, at the chance the data gives.
        /// </summary>
        private void SayCombatLine(CombatLine line)
        {
            if (this is IPlayer || CreatureInfo?.Entry == null || CreatureInfo.Entry.Creature2ActionTextId == 0u)
                return;

            Creature2ActionTextEntry entry = GameTableManager.Instance.Creature2ActionText.GetEntry(CreatureInfo.Entry.Creature2ActionTextId);
            if (entry == null)
                return;

            (float chance, uint[] texts) = line switch
            {
                CombatLine.EnterCombat => (entry.ChanceToSayOnEnterCombat, new[] { entry.LocalizedTextIdOnEnterCombat00, entry.LocalizedTextIdOnEnterCombat01, entry.LocalizedTextIdOnEnterCombat02, entry.LocalizedTextIdOnEnterCombat03 }),
                CombatLine.Death       => (entry.ChanceToSayOnDeath, new[] { entry.LocalizedTextIdOnDeath00, entry.LocalizedTextIdOnDeath01, entry.LocalizedTextIdOnDeath02, entry.LocalizedTextIdOnDeath03 }),
                _                      => (entry.ChanceToSayOnKill, new[] { entry.LocalizedTextIdOnKill00, entry.LocalizedTextIdOnKill01, entry.LocalizedTextIdOnKill02, entry.LocalizedTextIdOnKill03 })
            };

            uint[] lines = texts.Where(t => t != 0u).ToArray();
            if (lines.Length == 0 || Random.Shared.NextDouble() * 100d >= chance)
                return;

            string text = GameTableManager.Instance.TextEnglish.GetEntry(lines[Random.Shared.Next(lines.Length)]);
            // a few entries hold test labels (OnEnterCombat00) instead of lines
            if (!string.IsNullOrWhiteSpace(text) && text.Contains(' '))
                NpcSay(text);
        }

        protected virtual void OnDeath(IUnitEntity killer)
        {
            DeathState = EntityDeathState.JustDied;

            SayCombatLine(CombatLine.Death);
            if (this is IPlayer && killer is UnitEntity killerUnit && killerUnit is not IPlayer)
                killerUnit.SayCombatLine(CombatLine.Kill);

            foreach (ISpell spell in spells.Values)
            {
                if (spell.IsCasting)
                    spell.CancelCast(CastResult.CasterCannotBeDead);
            }

            GenerateRewards(killer);
            ScheduleRespawn();

            ThreatManager.ClearThreatList();
            MovementManager.Finalise();

            // death ends every stun, root and the like; a state left behind would still refuse casts after resurrection
            CrowdControlManager.RemoveAllCCEffects("death");

            scriptCollection?.Invoke<IUnitScript>(s => s.OnDeath());

            deathState = EntityDeathState.Dead;
        }

        private UpdateTimer respawnTimer;
        private UpdateTimer expireTimer;

        /// <summary>
        /// Remove this unit from the map after supplied time, with no respawn (temporary objects such as repaired minfrastructure).
        /// </summary>
        public void DespawnAfter(TimeSpan delay)
        {
            expireTimer = new UpdateTimer(delay);
        }

        /// <summary>
        /// Schedule a fresh copy of this creature to replace it at its spawn position, open world database spawns only.
        /// </summary>
        private void ScheduleRespawn()
        {
            TimeSpan? delay = GetRespawnDelay();
            if (delay.HasValue)
                respawnTimer = new UpdateTimer(delay.Value);
        }

        private TimeSpan? GetRespawnDelay()
        {
            // the arkship (tutorial) instance is shared by every novice of a faction and lives until the server restarts, so its
            // creatures respawn like the open world; content, PvP and housing instances are short lived and keep their kills
            // (2026-11-01: the Virtual Battle Beasts stayed corpses after the first character killed them, nothing to kill for the next)
            if (this is IPlayer || SpawnModel == null || (Map is IMapInstance && Map is not ITutorialMapInstance))
                return null;

            RespawnConfig config = SharedConfiguration.Instance.Get<RealmConfig>()?.Respawn ?? new RespawnConfig();
            if (!config.Enable)
                return null;

            return TimeSpan.FromSeconds(config.DelaySeconds);
        }

        private IWorldEntity CreateRespawnEntity()
        {
            IWorldEntity entity = LegacyServiceProvider.Provider.GetService<IEntityFactory>().CreateWorldEntity((EntityType)SpawnModel.Type);
            entity.Initialise(CreatureInfo, SpawnModel);
            return entity;
        }

        private void Respawn()
        {
            IBaseMap map = Map;
            if (map == null || PendingRemoval)
                return;

            IWorldEntity entity = CreateRespawnEntity();
            RemoveFromMap();
            entity.AddToMap(map, new Vector3(SpawnModel.X, SpawnModel.Y, SpawnModel.Z)); // with OnAddToMap, see BaseMap.UpdateDelayedAdds
        }

        /// <summary>
        /// Remove this unit from the map without killing it, world database spawns come back after the respawn delay.
        /// </summary>
        public void Despawn()
        {
            Despawn(null);
        }

        /// <summary>
        /// Remove this unit from the map without killing it, a world database spawn comes back after supplied delay.
        /// </summary>
        public void Despawn(TimeSpan? respawnDelay)
        {
            IBaseMap map = Map;
            if (this is IPlayer || map == null || PendingRemoval)
                return;

            // the map owns the respawn from here, the pending corpse respawn (if any) goes with this entity
            TimeSpan? delay = GetRespawnDelay() != null ? respawnDelay ?? GetRespawnDelay() : null;
            if (delay.HasValue)
                map.EnqueueAdd(CreateRespawnEntity(), new Vector3(SpawnModel.X, SpawnModel.Y, SpawnModel.Z), delay.Value);

            respawnTimer = null;
            RemoveFromMap();
        }

        protected virtual void GenerateRewards(IUnitEntity killer)
        {
            foreach (uint targetGroupId in AssetManager.Instance.GetTargetGroupsForCreatureId(CreatureId))
                Map.PublicEventManager.UpdateObjective(PublicEventObjectiveType.KillTargetGroup, targetGroupId, 1);

            // reward public event kill stat to player that landed the killing blow
            if (killer is IPlayer killerPlayer)
                Map.PublicEventManager.UpdateStat(killerPlayer, PublicEventStat.Kills, 1);

            IPlayer directCreditPlayer = killer as IPlayer;
            if (directCreditPlayer == null && killer?.SummonerGuid is uint killingSummoner)
                directCreditPlayer = GetVisible<IUnitEntity>(killingSummoner) as IPlayer;
            if (directCreditPlayer != null)
                killCreditCallback?.Invoke(directCreditPlayer);

            var rewarded = new HashSet<IPlayer>();
            // the killing blow always counts: a target that never fought back (training dummies, passive creatures) has no
            // threat list, and quest kill credit used to come only from the threat list (2026-11-01, found by the quest bot)
            if (killer is IPlayer killingPlayer)
                rewarded.Add(killingPlayer);
            else if (killer?.SummonerGuid is uint killerSummoner && GetVisible<IUnitEntity>(killerSummoner) is IPlayer killerPetOwner)
                rewarded.Add(killerPetOwner);
            foreach (IHostileEntity hostile in ThreatManager)
            {
                IUnitEntity entity = GetVisible<IUnitEntity>(hostile.HatedUnitId);
                if (entity is IPlayer hostilePlayer)
                    rewarded.Add(hostilePlayer);
                // a pet's kills count for its owner
                else if (entity?.SummonerGuid is uint summonerGuid && GetVisible<IUnitEntity>(summonerGuid) is IPlayer petOwner)
                    rewarded.Add(petOwner);
            }

            // group members close by share the kill (quest credit and XP)
            IGroupManager groupManager = LegacyServiceProvider.Provider.GetService<IGroupManager>();
            foreach (IPlayer player in rewarded.ToList())
            {
                if (player.GroupAssociation == 0ul || groupManager == null)
                    continue;

                IGroup group = groupManager.GetGroup(player.GroupAssociation);
                if (group == null)
                    continue;

                foreach (IGroupMember member in group)
                {
                    IPlayer memberPlayer = PlayerManager.Instance.GetPlayer(member.Identity);
                    if (memberPlayer != null && memberPlayer.Map == Map && memberPlayer.IsAlive
                        && Vector3.Distance(memberPlayer.Position, Position) <= GroupRewardRange)
                        rewarded.Add(memberPlayer);
                }
            }

            foreach (IPlayer player in rewarded)
                RewardKiller(player);
        }

        /// <summary>
        /// Group members within this distance of a kill share its credit.
        /// </summary>
        private const float GroupRewardRange = 100f;

        /// <summary>
        /// A kill this close to a marker entity of a type 9 target group counts for that group.
        /// </summary>
        private const float AreaMarkerRange = 60f;

        /// <summary>
        /// A kill this close to a kill objective's map indicator counts for an area marker group whose markers are not on the map.
        /// </summary>
        private const float AreaMarkerIndicatorRange = 100f;

        protected virtual void RewardKiller(IPlayer player)
        {
            player.QuestManager.ObjectiveUpdate(QuestObjectiveType.KillCreature, CreatureId, 1u);
            player.QuestManager.ObjectiveUpdate(QuestObjectiveType.KillCreature2, CreatureId, 1u);
            // GatheResource objectives (destroy a Fallen Tree) name a harvest node creature; without tradeskills, destroying it counts
            player.QuestManager.ObjectiveUpdate(QuestObjectiveType.GatheResource, CreatureId, 1u);
            player.TradeskillManager.OnKill(CreatureId);
            player.PathMissionManager.OnKill(CreatureId, AssetManager.Instance.GetTargetGroupsForCreatureId(CreatureId));
            player.ChallengeManager.OnKill(CreatureId, AssetManager.Instance.GetTargetGroupsForCreatureId(CreatureId));

            foreach (uint targetGroupId in AssetManager.Instance.GetTargetGroupsForCreatureId(CreatureId))
            {
                player.QuestManager.ObjectiveUpdate(QuestObjectiveType.KillTargetGroup, targetGroupId, 1u);
                player.QuestManager.ObjectiveUpdate(QuestObjectiveType.KillTargetGroups, targetGroupId, 1u);
                player.QuestManager.RewardPaneObjectiveUpdate(QuestObjectiveType.KillRewardTargetGroup, targetGroupId, CreatureId);
                player.QuestManager.RewardPaneObjectiveUpdate(QuestObjectiveType.VirtualCollect, targetGroupId, 1u);
            }

            // area marker groups (TargetGroup type 9): a hostile killed within AreaMarkerRange of one of the group's marker entities
            // counts for the group (SEMANTICS: area marker target groups; retail's rule is unknown)
            foreach ((uint targetGroupId, ImmutableList<uint> markerIds) in AssetManager.Instance.AreaMarkerTargetGroups)
            {
                if (markerIds.Contains(CreatureId))
                    continue;
                bool nearMarker = markerIds.Any(markerId => GetVisibleCreature<IWorldEntity>(markerId)
                    .Any(marker => Vector3.DistanceSquared(marker.Position, Position) <= AreaMarkerRange * AreaMarkerRange));
                if (!nearMarker
                    && AssetManager.Instance.AreaMarkerIndicatorLocations.TryGetValue(targetGroupId, out ImmutableList<uint> indicatorIds))
                {
                    // no marker of the group on the map: the kill objective's own map indicator stands in for it
                    nearMarker = indicatorIds
                        .Select(id => GameTableManager.Instance.WorldLocation2.GetEntry(id))
                        .Any(location => location != null && location.WorldId == Map?.Entry.Id
                            && Vector3.DistanceSquared(new Vector3(location.Position0, location.Position1, location.Position2), Position) <= AreaMarkerIndicatorRange * AreaMarkerIndicatorRange);
                }
                if (!nearMarker)
                    continue;
                player.QuestManager.ObjectiveUpdate(QuestObjectiveType.KillTargetGroup, targetGroupId, 1u);
                player.QuestManager.ObjectiveUpdate(QuestObjectiveType.KillTargetGroups, targetGroupId, 1u);
            }

            uint experience = KillExperience.Calculate(this, player);
            if (experience > 0u)
                player.XpManager.GrantXp(experience, ExpReason.KillCreature);

            // TODO: Reward Loot
            // TODO: Handle Achievements
        }

        /// <summary>
        /// Set target to supplied target guid.
        /// </summary>
        /// <remarks>
        /// A null target will clear the current target.
        /// </remarks>
        public void SetTarget(uint? target, uint threat = 0u)
        {
            SetTarget(target != null ? GetVisible<IWorldEntity>(target.Value) : null, threat);
        }

        /// <summary>
        /// Set target to supplied <see cref="IUnitEntity"/>.
        /// </summary>
        /// <remarks>
        /// A null target will clear the current target.
        /// </remarks>
        public virtual void SetTarget(IWorldEntity target, uint threat = 0u)
        {
            // notify current target they are no longer the target
            if (TargetGuid != null)
                GetVisible<IWorldEntity>(TargetGuid.Value)?.OnUntargeted(this);

            target?.OnTargeted(this);

            EnqueueToVisible(new ServerEntityTargetUnit
            {
                UnitId      = Guid,
                NewTargetId = target?.Guid ?? 0u,
                ThreatLevel = threat
            });

            TargetGuid = target?.Guid;
        }

        /// <summary>
        /// Invoked when a new <see cref="IHostileEntity"/> is added to the threat list.
        /// </summary>
        public virtual void OnThreatAddTarget(IHostileEntity hostile)
        {
            UpdateCombatState();
            scriptCollection?.Invoke<IUnitScript>(s => s.OnThreatAddTarget(hostile));
        }

        /// <summary>
        /// Invoked when an existing <see cref="IHostileEntity"/> is removed from the threat list.
        /// </summary>
        public virtual void OnThreatRemoveTarget(IHostileEntity hostile)
        {
            UpdateCombatState();
            scriptCollection?.Invoke<IUnitScript>(s => s.OnThreatRemoveTarget(hostile));
        }

        /// <summary>
        /// Invoked when an existing <see cref="IHostileEntity"/> is update on the threat list.
        /// </summary>
        public virtual void OnThreatChange(IHostileEntity hostile)
        {
            scriptCollection?.Invoke<IUnitScript>(s => s.OnThreatChange(hostile));
        }

        private void UpdateCombatState()
        {
            // ensure conditions for combat state change are met
            if (ThreatManager.IsThreatened == InCombat)
                return;

            bool previousCombatState = InCombat;
            InCombat = ThreatManager.IsThreatened;

            if (!previousCombatState && InCombat)
            {
                SayCombatLine(CombatLine.EnterCombat);
                scriptCollection?.Invoke<IUnitScript>(s => s.OnEnterCombat());
            }
            else if (previousCombatState && !InCombat)
                scriptCollection?.Invoke<IUnitScript>(s => s.OnLeaveCombat());

            Sheathed = !InCombat;
            SetStandState(InCombat ? StandState.Stand : StandState.State0);

            statUpdateManager.OnCombatStateUpdate(InCombat);
        }

        /// <summary>
        /// Invoked when <see cref="IWorldEntity"/> has a <see cref="Stat"/> updated.
        /// </summary>
        protected override void OnStatUpdate(IStatValue statValue, float previousValue)
        {
            statUpdateManager.OnStatUpdate(statValue, previousValue);
        }
    }
}
