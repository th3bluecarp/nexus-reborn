using NexusForever.Game.Abstract.Entity.Movement.Spline;
using NexusForever.Game.Entity.Movement.Spline.Mode;
using NexusForever.Game.Entity.Movement.Spline.Template;
using NexusForever.Game.Entity.Movement.Spline.Type;
using NexusForever.Game.Static.Entity.Movement.Spline;
using NexusForever.GameTable.Model;
using ServerSpline = NexusForever.Game.Entity.Movement.Spline.Spline;

namespace NexusForever.Bot;

/// <summary>A Spline2 route as the tables give it: the type and the Spline2Node rows in order.</summary>
internal sealed record SplineRouteData(ushort SplineId, SplineType Type, IReadOnlyList<Spline2NodeEntry> Nodes);

/// <summary>
/// Builds the server's own spline object for a route (NexusForever.Bot.Spline compiles the server's spline source files): the
/// first and last node are control points, a CatmullRom route has its curve length, the pace follows the table frame times, the
/// creature waits at nodes with a delay and a repeating route wraps as on the server. Nothing of that math is copied here.
/// </summary>
internal static class ServerSplines
{
    /// <summary>The server's factories ask a service provider for the type and mode classes, all of them have an empty constructor.</summary>
    private sealed class Activators : IServiceProvider
    {
        public object? GetService(Type serviceType) => Activator.CreateInstance(serviceType);
    }

    private static readonly Activators Services = new();

    /// <summary>
    /// The route's spline at its start. Throws ArgumentOutOfRangeException for a route the server would refuse as well (under four
    /// nodes, no speed) and NotImplementedException for a type or mode the server does not have.
    /// </summary>
    public static ISpline Create(SplineRouteData route, SplineMode mode, float speed)
    {
        var template = new SplineTemplateTbl(null);
        template.Initialise(route.SplineId, route.Type, route.Nodes);

        var spline = new ServerSpline(new SplineTypeFactory(Services), new SplineModeFactory(Services));
        spline.Initialise(template, mode, speed);
        return spline;
    }
}
