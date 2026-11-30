using NexusForever.Game.Static.Entity.Movement.Spline;
using NexusForever.GameTable.Model;

namespace NexusForever.Game.Abstract.Entity.Movement.Spline.Template
{
    public interface ISplineTemplateTbl : ISplineTemplate
    {
        /// <summary>
        /// Id of the Spline2 entry the template was initialised with.
        /// </summary>
        ushort SplineId { get; }

        /// <summary>
        /// Initialise spline template with spline id.
        /// </summary>
        void Initialise(ushort splineId);

        /// <summary>
        /// Initialise spline template with the spline id, <see cref="SplineType"/> and Spline2Node rows of a Spline2 entry.
        /// </summary>
        /// <remarks>
        /// For callers that hold the table rows themselves and have no game table manager (the test bot).
        /// </remarks>
        void Initialise(ushort splineId, SplineType type, IEnumerable<Spline2NodeEntry> nodes);
    }
}
