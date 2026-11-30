using System.Numerics;
using NexusForever.Game.Static.Entity.Movement.Spline;

namespace NexusForever.Game.Abstract.Entity.Movement
{
    /// <summary>
    /// A table spline route an entity is walking or was walking, and the place on it, see <see cref="IMovementManager.SplineRoute"/>.
    /// </summary>
    public interface ISplineRoute
    {
        ushort SplineId { get; }
        SplineMode Mode { get; }
        float Speed { get; }

        /// <summary>
        /// Place on the route as a spline position (metres travelled plus node delays at speed, inside one cycle).
        /// </summary>
        float Position { get; }

        /// <summary>
        /// World position of that place.
        /// </summary>
        Vector3 Point { get; }

        /// <summary>
        /// True while the entity walks the route, false once the route was stopped before its end.
        /// </summary>
        bool IsActive { get; }
    }
}
