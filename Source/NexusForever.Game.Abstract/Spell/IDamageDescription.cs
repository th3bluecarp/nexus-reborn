using NexusForever.Game.Static.Spell;
using NexusForever.Network.Message;
using NexusForever.Network.World.Message.Model.Shared;

namespace NexusForever.Game.Abstract.Spell
{
    public interface IDamageDescription : INetworkBuildable<NexusForever.Network.World.Message.Model.Spell.SpellEffectResult>
    {
        uint RawDamage { get; set; }
        uint RawScaledDamage { get; set; }
        uint AbsorbedAmount { get; set; }
        uint ShieldAbsorbAmount { get; set; }
        uint AdjustedDamage { get; set; }
        uint OverkillAmount { get; set; }
        uint GlanceAmount { get; set; }
        bool KilledTarget { get; set; }
        CombatResult CombatResult { get; set; }
        DamageType DamageType { get; set; }
        float ThreatMultiplier { get; set; }
    }
}
