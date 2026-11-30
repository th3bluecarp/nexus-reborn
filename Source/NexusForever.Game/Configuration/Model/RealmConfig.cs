using NexusForever.Game.Static.RBAC;
using NexusForever.Shared.Configuration;

namespace NexusForever.Game.Configuration.Model
{
    [ConfigurationBind]
    public class RealmConfig
    {
        public MapConfig Map { get; set; }
        public KillXpConfig KillXp { get; set; } = new();
        public RespawnConfig Respawn { get; set; } = new();
        public PathMissionXpConfig PathMissionXp { get; set; } = new();

        /// <summary>
        /// JSON file of observed creature combat spells (see CreatureSpellCatalog for the format), optional.
        /// </summary>
        public string CreatureSpellsPath { get; set; }

        /// <summary>
        /// Health contributed by each point of a non-player creature's stamina. Set to 0 to use the old base-health-only formula
        /// (a client BaseHealth override is then the whole health again).
        /// </summary>
        public float CreatureStaminaHealthFactor { get; set; } = 14f;

        /// <summary>
        /// Apply a creature's own overrides (client Creature2OverrideProperties, world creature_info_property and creature_info_stat) to
        /// world database spawns too, not only to creatures created at runtime. Set to false for the old behaviour.
        /// </summary>
        public bool CreatureOverridesOnDatabaseSpawns { get; set; } = true;

        public ushort RealmId { get; set; }
        public string MessageOfTheDay { get; set; }
        public uint LengthOfInGameDay { get; set; }
        public bool CrossFactionChat { get; set; } = true;
        public uint MaxPlayers { get; set; } = 50u;
        public Role? DefaultRole { get; set; } = Role.Player;
    }
}
