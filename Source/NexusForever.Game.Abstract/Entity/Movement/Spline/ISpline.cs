using System.Numerics;
using NexusForever.Game.Abstract.Entity.Movement.Spline.Mode;
using NexusForever.Game.Abstract.Entity.Movement.Spline.Template;
using NexusForever.Game.Abstract.Entity.Movement.Spline.Type;
using NexusForever.Game.Static.Entity.Movement.Spline;
using NexusForever.Shared;

namespace NexusForever.Game.Abstract.Entity.Movement.Spline
{
    public interface ISpline : IUpdate
    {
        /// <summary>
        /// Returns if the spline has been finalised.
        /// </summary>
        bool IsFinialised { get; }

        List<ISplinePoint> Points { get; }
        ISplineType Type { get; }
        ISplineMode Mode { get; }
        float Speed { get; }
        SplineDirection Direction { get; }

        /// <summary>
        /// Position on the spline.
        /// </summary>
        /// <remarks>
        /// Metres travelled plus the node delays counted at <see cref="Speed"/>. A repeating spline is kept inside one cycle:
        /// below one <see cref="Period"/> for the cyclic modes, below two for the back and forth modes.
        /// </remarks>
        float Position { get; }

        /// <summary>
        /// Offset on the spline.
        /// </summary>
        /// <remarks>
        /// <see cref="Position"/> as a fraction of <see cref="Period"/>: 0 to 1, up to 2 for the back and forth modes.
        /// </remarks>
        float Offset { get; }

        /// <summary>
        /// One pass over the spline in <see cref="Position"/> units: its length plus the node delays counted at <see cref="Speed"/>.
        /// </summary>
        float Period { get; }

        /// <summary>
        /// Initialise the spline with the supplied <see cref="ISplineTemplate"/>, <see cref="SplineMode"/> and speed.
        /// </summary>
        /// <remarks>
        /// <paramref name="position"/> starts the spline part way along, it is a <see cref="Position"/> value of the same spline.
        /// </remarks>
        void Initialise(ISplineTemplate template, SplineMode mode, float speed, float position = 0f);

        /// <summary>
        /// Get current position on the spline.
        /// </summary>
        Vector3 GetPosition();

        /// <summary>
        /// Get current rotation on the spline.
        /// </summary>
        Vector3 GetRotation();
    }
}
