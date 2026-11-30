using System.Numerics;
using NexusForever.Game.Abstract.Entity.Movement;
using NexusForever.Game.Static.Entity.Movement.Spline;

namespace NexusForever.Game.Entity.Movement
{
    public record SplineRoute(ushort SplineId, SplineMode Mode, float Speed, float Position, Vector3 Point, bool IsActive) : ISplineRoute;
}
