using NexusForever.Game.Configuration.Model;
using NexusForever.Shared.Configuration;

namespace NexusForever.Game.Configuration
{
    /// <summary>
    /// The Realm switches for moving creatures, read once: reading the configuration binds the whole model, too slow for code that
    /// runs as creatures move. A change needs a restart.
    /// </summary>
    public static class PatrolConfig
    {
        private static readonly Lazy<(bool MovingCreatureAggro, bool PatrolResume)> switches = new(() =>
        {
            try
            {
                RealmConfig config = SharedConfiguration.Instance.Get<RealmConfig>();
                return (config?.MovingCreatureAggro ?? true, config?.PatrolResume ?? true);
            }
            catch (Exception)
            {
                // no configuration loaded (tools): the defaults
                return (true, true);
            }
        });

        /// <summary>
        /// Realm:MovingCreatureAggro, a moving creature checks its own range against the players in its vision.
        /// </summary>
        public static bool MovingCreatureAggro => switches.Value.MovingCreatureAggro;

        /// <summary>
        /// Realm:PatrolResume, a creature returns to its table spline route after a fight and continues it.
        /// </summary>
        public static bool PatrolResume => switches.Value.PatrolResume;
    }
}
