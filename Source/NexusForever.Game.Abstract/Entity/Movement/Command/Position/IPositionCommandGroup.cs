using System.Numerics;
using NexusForever.Game.Static.Entity.Movement.Spline;

namespace NexusForever.Game.Abstract.Entity.Movement.Command.Position
{
    public interface IPositionCommandGroup : IEntityCommandGroup
    {
        /// <summary>
        /// Current position entity command.
        /// </summary>
        IPositionCommand Command { get; }

        /// <summary>
        /// The table spline being followed, or the one last stopped before its end, see <see cref="IMovementManager.SplineRoute"/>.
        /// </summary>
        ISplineRoute SplineRoute { get; }

        /// <summary>
        /// Initialise <see cref="IPositionCommandGroup"/ with default command.
        /// </summary>
        void Initialise(IMovementManager movementManager);

        /// <summary>
        /// Get the current <see cref="Vector3"/> position value.
        /// </summary>
        Vector3 GetPosition();

        /// <summary>
        /// Set the position to the supplied <see cref="Vector3"/> value.
        /// </summary>
        void SetPosition(Vector3 position, bool blend);

        /// <summary>
        /// Set the position to the interpolated <see cref="Vector3"/> between the supplied times and positions.
        /// </summary>
        void SetPositionKeys(List<uint> times, List<Vector3> positions, Action callback = null);

        /// <summary>
        /// Set the position based on the supplied nodes, <see cref="SplineType"/>, <see cref="SplineMode"/> and speed.
        /// </summary>
        void SetPositionPath(List<Vector3> nodes, SplineType type, SplineMode mode, float speed);

        /// <summary>
        /// Set the position based on the supplied spline, <see cref="SplineMode"/> and speed.
        /// </summary>
        /// <remarks>
        /// <paramref name="position"/> starts the spline part way along, see <see cref="ISplineRoute.Position"/>.
        /// </remarks>
        void SetPositionSpline(ushort splineId, SplineMode mode, float speed, float position = 0f);

        /// <summary>
        /// NYI
        /// </summary>
        void SetPositionMultiSpline();

        /// <summary>
        /// Set the position based on the supplied flight time, gravity and position.
        /// </summary>
        void SetPositionProjectile(uint flightTime, float gravity, Vector3 position);
    }
}
