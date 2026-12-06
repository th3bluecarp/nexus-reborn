using NexusForever.Game.Abstract.Entity;
using NexusForever.Game.Abstract.Spell;
using NexusForever.Game.Abstract.Spell.Effect.Data;
using NexusForever.Game.Abstract.Spell.Event;
using NexusForever.Game.Abstract.Spell.Target;
using NexusForever.Game.Prerequisite;
using NexusForever.Game.Spell.Event;
using NexusForever.Game.Static.Spell;

namespace NexusForever.Game.Spell
{
    public class Proxy : IProxy
    {
        public IUnitEntity Target { get; }
        public ISpellEffectProxyData Data { get; }
        public ISpell ParentSpell { get; }
        public bool CanCast { get; private set; } = false;

        private ISpellParameters proxyParameters;
        private readonly ISpellTargetEffectInfo effectInfo;
        private static readonly NLog.Logger log = NLog.LogManager.GetCurrentClassLogger();
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<uint, byte> missingProxySpellIds = new();
        private static readonly MissingSet missingProxySpellsLogged = new();

        private sealed class MissingSet
        {
            public bool Add(uint id) => missingProxySpellIds.TryAdd(id, 0);
        }

        public Proxy(IUnitEntity target, ISpellEffectProxyData data, ISpell parentSpell, ISpellParameters parameters,
            ISpellTargetEffectInfo effectInfo)
        {
            Target = target;
            Data = data;
            ParentSpell = parentSpell;
            this.effectInfo = effectInfo;

            proxyParameters = new SpellParameters
            {
                ParentSpellInfo = parameters.SpellInfo,
                RootSpellInfo = parameters.RootSpellInfo,
                PrimaryTargetId = Target.Guid,
                UserInitiatedSpellCast = parameters.UserInitiatedSpellCast,
                IsProxy = true
            };
        }

        public void Evaluate()
        {
            if (Target is not IPlayer)
                CanCast = true;

            if (Data.PrerequisiteId == 0)
                CanCast = true;

            if (CanCast)
                return;

            if (PrerequisiteManager.Instance.Meets(Target as IPlayer, Data.PrerequisiteId))
                CanCast = true;
        }

        public void Cast(IUnitEntity caster, ISpellEventManager events)
        {
            double tickTime = Data.Entry.TickTime;
            uint duration = 0u;
            bool ownsPeriodicTimeline = tickTime > 0d && ParentSpell.CastMethod != CastMethod.Aura;
            if (ownsPeriodicTimeline)
            {
                // A channeled spell executes its effect tree at the initial delay and on every channel pulse. The
                // Proxy row describes one periodic timeline for this cast/target, not a fresh full timeline per
                // pulse; duplicating it keeps the parent alive and multiplies the intended tick count.
                if (!ParentSpell.TryRegisterPeriodicProxy(Data.Entry.Id, Target.Guid))
                    return;
                duration = PeriodicDuration();
            }

            if (!CanCast)
            {
                ScheduleCancelOnlyFinish(events, duration, tickTime);
                return;
            }

            // a proxy naming a spell that is not in our Spell4 table (a Shoveljaw Boulderback's aura in Algoroc) threw out of
            // the creature's update every tick; it is skipped instead
            uint castId = ParentSpell.CastMethod == CastMethod.Aura && Data.Entry.TickTime > 0 || Data.Entry.TickTime > 0
                ? Data.PeriodicSpellId
                : Data.SpellId;
            if (NexusForever.GameTable.GameTableManager.Instance.Spell4.GetEntry(castId) == null)
            {
                if (missingProxySpellsLogged.Add(castId))
                    log.Warn($"Proxy of spell {ParentSpell.Spell4Id} names spell {castId}, which is not in the Spell4 table; skipped.");
                ScheduleCancelOnlyFinish(events, duration, tickTime);
                return;
            }

            if (ParentSpell.CastMethod == CastMethod.Aura && Data.Entry.TickTime > 0)
            {
                caster.CastSpell(Data.PeriodicSpellId, proxyParameters);
                return;
            }

            if (Data.Entry.TickTime > 0)
            {
                // DurationTime is the proxy effect's own lifetime. Some rows leave it at zero and put the
                // lifetime on their parent Spell4 instead (for example Water Twister: ChannelMaxTime 8000,
                // 250 ms proxy tick). Bound those ticks by the parent. A row with neither lifetime keeps the
                // historical one delayed execution instead of pinning the parent spell alive forever.
                int executions = duration > 0u ? (int)(duration / tickTime) : 1;
                for (int i = 1; i <= executions; i++)
                {
                    events.EnqueueEvent(new SpellEvent(tickTime * i / 1000d, () =>
                    {
                        caster.CastSpell(Data.PeriodicSpellId, proxyParameters);
                    }));
                }

                ScheduleCancelOnlyFinish(events, duration, tickTime);
            }
            else
                caster.CastSpell(Data.SpellId, proxyParameters);
        }

        private uint PeriodicDuration()
        {
            uint duration = Data.Entry.DurationTime;
            if (duration != 0u)
                return duration;

            uint spellDuration = ParentSpell.Parameters.SpellInfo.Entry.SpellDuration;
            if (spellDuration < uint.MaxValue)
                duration = spellDuration;
            uint channelDuration = ParentSpell.Parameters.SpellInfo.Entry.ChannelMaxTime;
            if (channelDuration < uint.MaxValue)
                duration = Math.Max(duration, channelDuration);
            return duration;
        }

        private void ScheduleCancelOnlyFinish(ISpellEventManager events, uint duration, double tickTime)
        {
            if (tickTime <= 0d || ParentSpell.CastMethod == CastMethod.Aura
                || !Data.Entry.Flags.HasFlag(SpellEffectFlags.CancelOnly))
                return;

            // Finish only this effect after its last scheduled tick. Finishing the whole parent here would cancel
            // sibling proxies and delayed effects whose timelines are longer. This cleanup is also scheduled when
            // a prerequisite rejects the child or its Spell4 row is missing.
            double finishAfter = duration > 0u ? duration : tickTime;
            events.EnqueueEvent(new SpellEvent(finishAfter / 1000d, effectInfo.Finish));
        }
    }
}
