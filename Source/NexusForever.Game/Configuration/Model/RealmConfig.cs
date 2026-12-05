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

        /// <summary>
        /// The client Creature2OverrideProperties MoveSpeedMultiplier also reaches world database spawns (924 creatures, 98 of
        /// them 0 = cannot move: they stay in place, turn and fight where they stand). Set to false to hold that one property
        /// back on database spawns as batch 14 did. Read once at start.
        /// </summary>
        public bool CreatureMoveSpeedOverrideOnDatabaseSpawns { get; set; } = true;

        /// <summary>
        /// A moving creature checks its own range (proximity aggro) against the players in its vision, a few times a second, so a
        /// patrol pulls a player who stands still. Set to false for the old behaviour (only the entity that moves is checked).
        /// Read once at start.
        /// </summary>
        public bool MovingCreatureAggro { get; set; } = true;

        /// <summary>
        /// A creature that left its table spline route (a patrol) for a fight walks back to the point where it left the route and
        /// continues it from there. Set to false for the old behaviour (it walks to its spawn point and stays). Read once at start.
        /// </summary>
        public bool PatrolResume { get; set; } = true;

        /// <summary>
        /// Enables the data-driven stage and creature runner for scriptless open-world public events.
        /// Events without rows in the world tables are unchanged.
        /// </summary>
        public bool OpenWorldEventRunner { get; set; } = true;

        public ushort RealmId { get; set; }
        public string MessageOfTheDay { get; set; }
        public uint LengthOfInGameDay { get; set; }
        public bool CrossFactionChat { get; set; } = true;
        public uint MaxPlayers { get; set; } = 50u;
        public Role? DefaultRole { get; set; } = Role.Player;
    }
}
