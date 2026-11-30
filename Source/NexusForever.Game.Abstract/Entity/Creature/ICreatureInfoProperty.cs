using NexusForever.Game.Static.Entity;

namespace NexusForever.Game.Abstract.Entity.Creature
{
    public interface ICreatureInfoProperty
    {
        Property Property { get; }
        float Value { get; }

        /// <summary>
        /// True when the value comes from the client's Creature2OverrideProperties table, false when it is our own world creature_info_property row.
        /// </summary>
        bool IsClient { get; }

        void Initialise(Property property, float value, bool isClient = false);
    }
}
