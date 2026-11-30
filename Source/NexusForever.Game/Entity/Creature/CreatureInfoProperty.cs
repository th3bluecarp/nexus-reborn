using NexusForever.Game.Abstract.Entity.Creature;
using NexusForever.Game.Static.Entity;

namespace NexusForever.Game.Entity.Creature
{
    public class CreatureInfoProperty : ICreatureInfoProperty
    {
        public Property Property { get; private set; }
        public float Value { get; private set; }

        /// <summary>
        /// True when the value comes from the client's Creature2OverrideProperties table, false when it is our own world creature_info_property row.
        /// </summary>
        public bool IsClient { get; private set; }

        public void Initialise(Property property, float value, bool isClient = false)
        {
            Property = property;
            Value    = value;
            IsClient = isClient;
        }
    }
}
