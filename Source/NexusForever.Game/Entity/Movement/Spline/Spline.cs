using System.Collections.Concurrent;
using System.Numerics;
using NexusForever.Game.Abstract.Entity.Movement.Spline;
using NexusForever.Game.Abstract.Entity.Movement.Spline.Mode;
using NexusForever.Game.Abstract.Entity.Movement.Spline.Template;
using NexusForever.Game.Abstract.Entity.Movement.Spline.Type;
using NexusForever.Game.Static.Entity.Movement.Spline;
using NLog;

namespace NexusForever.Game.Entity.Movement.Spline
{
    public class Spline : ISpline
    {
        private static readonly Logger log = LogManager.GetCurrentClassLogger();

        // spline ids (0 for a path built from points) already warned about a position that was not finite
        private static readonly ConcurrentDictionary<ushort, bool> nonFiniteWarned = new();

        /// <summary>
        /// Returns if the spline has been finalised.
        /// </summary>
        public bool IsFinialised { get; private set; }

        public List<ISplinePoint> Points { get; } = new();
        public ISplineType Type { get; private set; }
        public ISplineMode Mode { get; private set; }
        public float Speed { get; private set; }
        public SplineDirection Direction { get; private set; }

        /// <summary>
        /// Position on the spline.
        /// </summary>
        /// <remarks>
        /// Metres travelled plus the node delays counted at <see cref="Speed"/>. A one shot spline runs from 0 to <see cref="Period"/>.
        /// A repeating spline is wrapped in <see cref="Update"/>: below one <see cref="Period"/> for the cyclic modes, below two for
        /// the back and forth modes (the second half is the way back), so the float keeps its precision however long it runs.
        /// </remarks>
        public float Position { get; private set; }

        /// <summary>
        /// Offset on the spline.
        /// </summary>
        /// <remarks>
        /// <see cref="Position"/> as a fraction of <see cref="Period"/>: 0 to 1, up to 2 for the back and forth modes.
        /// </remarks>
        public float Offset
        {
            get
            {
                float period = Period;
                // nothing to travel and nowhere to wait: such a spline is at its end as soon as it has started
                if (!(period > 0f))
                    return Position > 0f ? 1f : 0f;

                return Position / period;
            }
        }

        /// <summary>
        /// One pass over the spline in <see cref="Position"/> units: its length plus the node delays counted at <see cref="Speed"/>.
        /// </summary>
        public float Period => Type.Length + (Type.DelayLength * Speed);

        public float Unknown30 { get; private set; }

        private Vector3? formation;

        private ushort splineId;
        private Vector3 lastValidPosition;

        #region Dependency Injection

        private readonly ISplineTypeFactory splineTypeFactory;
        private readonly ISplineModeFactory splineModeFactory;

        public Spline(
            ISplineTypeFactory splineTypeFactory,
            ISplineModeFactory splineModeFactory)
        {
            this.splineTypeFactory = splineTypeFactory;
            this.splineModeFactory = splineModeFactory;
        }

        #endregion

        /// <summary>
        /// Initialise the spline with the supplied <see cref="ISplineTemplate"/>, <see cref="SplineMode"/> and speed.
        /// </summary>
        /// <remarks>
        /// <paramref name="position"/> starts the spline part way along, it is a <see cref="Position"/> value of the same spline.
        /// </remarks>
        public void Initialise(ISplineTemplate template, SplineMode mode, float speed, float position = 0f)
        {
            if (speed < float.Epsilon)
                throw new ArgumentOutOfRangeException();

            Speed    = speed;
            splineId = (template as ISplineTemplateTbl)?.SplineId ?? 0;

            for (int i = 0; i < template.Points.Count; i++)
            {
                Points.Add(new SplinePoint
                {
                    Index         = i,
                    TemplatePoint = template.Points[i]
                });
            }

            Type = splineTypeFactory.Create(template.Type);
            Type.Initialise(Points);

            Mode = splineModeFactory.Create(mode);

            CalculateFrameTimes();
            CalculateOffsets();

            lastValidPosition = Points
                .Skip(1)
                .Select(p => p.TemplatePoint.Position)
                .FirstOrDefault(IsFinite);

            if (position > 0f && float.IsFinite(position))
            {
                Position = WrapPosition(position);

                ISplineModeInterpolatedOffset result = Mode.GetInterpolatedOffset(Offset);
                IsFinialised = result.Finalised;
                Direction    = result.Direction;
            }
        }

        private static bool IsFinite(Vector3 vector)
        {
            return float.IsFinite(vector.X) && float.IsFinite(vector.Y) && float.IsFinite(vector.Z);
        }

        /// <summary>
        /// Keep the position of a repeating spline inside one cycle, a one shot spline is left alone.
        /// </summary>
        /// <remarks>
        /// The modes take the offset modulo 1 (cyclic) or 2 (back and forth), so the wrapped value gives them the same point and
        /// direction as the value that grew without limit did.
        /// </remarks>
        private float WrapPosition(float position)
        {
            float cycle = Mode.Mode switch
            {
                SplineMode.Cyclic or SplineMode.CyclicReverse             => Period,
                SplineMode.BackAndForth or SplineMode.BackAndForthReverse => Period * 2f,
                _                                                         => 0f
            };

            if (cycle > 0f && position >= cycle)
                return position % cycle;

            return position;
        }

        /// <summary>
        /// Calculate frame times for each point without delay.
        /// </summary>
        private void CalculateFrameTimes()
        {
            float totalDelay = 0f;
            for (int i = 1; i < Points.Count - 1; i++)
            {
                ISplinePoint point = Points[i];
                point.FrameTime = (point.TemplatePoint.FrameTime ?? point.Lengths[0].Distance) - totalDelay;
                totalDelay += point.TemplatePoint.Delay ?? 0f;
            }

            // The frame times are only used as shares of the last one. A table spline whose last frame time less the delays is
            // not above zero (no frame times in the table, or delays as long as the whole time span) has no shares to give: the
            // division in CalculateOffsets made every offset, and so the position, NaN. Such a spline is paced evenly by length,
            // as a spline without frame times (a path built from points) is.
            float timeSpan = Points[^2].FrameTime;
            if (!(timeSpan > MinimumTimeSpan) || !float.IsFinite(timeSpan))
            {
                for (int i = 1; i < Points.Count - 1; i++)
                    Points[i].FrameTime = Points[i].Lengths[0].Distance;
            }
        }

        private const float MinimumTimeSpan = 0.0001f;

        /// <summary>
        /// Calculate the offsets for each point based on speed.
        /// </summary>
        /// <remarks>
        /// This is based on client code, blame Rawaho if these calculations are wrong :)
        /// </remarks>
        private void CalculateOffsets()
        {
            float v12 = Type.Length / Speed;
            float v12WithDelay = v12 + Type.DelayLength;
            // a spline without length has a last frame time of 0 after the fallback in CalculateFrameTimes, and one without
            // length and delays takes no time at all: both divisions are by zero then, every node is at the start instead
            float v14 = Points[^2].FrameTime > 0f ? v12 / Points[^2].FrameTime : 0f;
            float v15 = v12WithDelay > 0f ? 1f / v12WithDelay : 0f;
            float totalDelay = 0f;

            for (int i = 1; i < Points.Count - 2; i++)
            {
                ISplinePoint point = Points[i];

                point.Offsets.Add(Math.Clamp(((point.FrameTime * v14) + totalDelay) * v15, 0.0f, 1.0f));

                float delay = point.TemplatePoint.Delay ?? 0.0f;
                totalDelay += delay;

                // if this segment has more than one length, calculate the offsets for the rest of the lengths
                if (point.Lengths.Count > 1)
                {
                    ISplinePoint point2 = Points[i + 1];

                    float v23 = (delay * v15) + point.Offsets[0];
                    float v25 = ((point2.FrameTime * v14) + totalDelay) * v15;
                    float v28 = point2.Lengths[0].Distance - point.Lengths[0].Distance;
                    float v29 = v28 <= 0.0000099999997f ? 0.0f : (v25 - v23) / v28;

                    for (int j = 1; j < point.Lengths.Count; j++)
                    {
                        float v31 = point.Lengths[j].Distance;
                        point.Offsets.Add(Math.Clamp(((v31 - point.Lengths[0].Distance) * v29) + v23, 0.0f, 1.0f));
                    }
                }
            }

            Points[^2].Offsets.Add(1.0f);

            // not really sure what this is... but it's used in the calculation of t
            Unknown30 = v15;
        }

        /// <summary>
        /// Invoked each world tick with the delta since the previous tick occurred.
        /// </summary>
        public void Update(double lastTick)
        {
            if (IsFinialised)
                return;

            float delta = (float)(lastTick * Speed);
            Position = WrapPosition(Position + delta);

            ISplineModeInterpolatedOffset result = Mode.GetInterpolatedOffset(Offset);
            IsFinialised = result.Finalised;
            Direction    = result.Direction;
        }

        /// <summary>
        /// Calculate the two points the current offset is between.
        /// </summary>
        private void CalculatePoints(float offset, out ISplinePoint point, out int index, out ISplinePoint point2, out int index2)
        {
            point  = Points[1];
            point2 = Points[^2];
            index  = index2 = 0;

            for (int i = 1; i < Points.Count - 2; i++)
            {
                ISplinePoint item = Points[i];
                for (int j = 0; j < item.Offsets.Count; j++)
                {
                    if (item.Offsets[j] <= offset)
                    {
                        point = item;
                        index = j;
                    }
                    else
                    {
                        point2 = item;
                        index2 = j;
                        return;
                    }
                }
            }
        }

        /// <summary>
        /// Calculate the current t value between two points.
        /// </summary>
        /// <remarks>
        /// This is based on client code, blame Rawaho if these calculations are wrong :)
        /// </remarks>
        private float CalculateT(float offset, ISplinePoint point, int index, ISplinePoint point2, int index2)
        {
            float tLength = point.Index == point2.Index ? point2.Lengths[index2].T : 1.0f;
            tLength -= point.Lengths[index].T;

            float v25 = 0f;
            if (point2 == Points[^2] && index2 == point2.Offsets.Count - 1)
                v25 = point2.Lengths[index2].Delay * Unknown30;

            float v26 = (point.Lengths[index].Delay * Unknown30) + point.Offsets[index];
            // two offsets that are the same (a segment that takes no time) made this 0 * infinity = NaN at exactly that offset
            float span = point2.Offsets[index2] - v25 - v26;
            float v54 = span != 0f ? (offset - v26) * (1.0f / span) : (offset > v26 ? 1.0f : 0.0f);

            return (tLength * Math.Clamp(v54, 0.0f, 1.0f)) + point.Lengths[index].T;
        }

        /// <summary>
        /// Get current position on the spline.
        /// </summary>
        public Vector3 GetPosition()
        {
            ISplineModeInterpolatedOffset result = Mode.GetInterpolatedOffset(Offset);
            CalculatePoints(result.Offset, out ISplinePoint point, out int index, out ISplinePoint point2, out int index2);

            float t = CalculateT(result.Offset, point, index, point2, index2);
            Vector3 position = Type.GetInterpolatedPosition(point, Points[point.Index + 1], t);
            if (formation != null)
                position = GetFormationPosition(position);

            // no NaN or infinite position leaves the spline: the map drops such a move, so the creature stood still on the server
            // while clients kept walking it along the route they were sent
            if (!IsFinite(position))
            {
                if (nonFiniteWarned.TryAdd(splineId, true))
                    log.Warn($"Spline {(splineId != 0 ? splineId.ToString() : "(path)")} ({Type.Type}, {Mode.Mode}, speed {Speed}, {Points.Count} points, length {Type.Length}, delays {Type.DelayLength}) gave the position {position} at offset {Offset}; the last valid position {lastValidPosition} is used instead. Logged once per spline id.");

                return lastValidPosition;
            }

            lastValidPosition = position;
            return position;
        }

        private Vector3 GetFormationPosition(Vector3 position)
        {
            // TODO
            return position;
        }

        /// <summary>
        /// Get current rotation on the spline.
        /// </summary>
        public Vector3 GetRotation()
        {
            ISplineModeInterpolatedOffset result = Mode.GetInterpolatedOffset(Offset);
            CalculatePoints(result.Offset, out ISplinePoint point, out int index, out ISplinePoint point2, out int index2);

            float t = CalculateT(result.Offset, point, index, point2, index2);
            Vector3 rotation = Type.GetInterpolatedRotation(point, Points[point.Index + 1], t);

            if (rotation.LengthSquared() < 0.0001f)
                return Vector3.Zero; // two identical spline points: Normalize would give NaN
            Vector3 vector = Vector3.Normalize(rotation);
            if (Direction == SplineDirection.Backward)
                vector = -vector;

            float yaw = (float)Math.Atan2(-vector.X, -vector.Z);
            if (!float.IsFinite(yaw))
                return Vector3.Zero;

            return new Vector3(yaw, 0.0f, 0.0f);
        }
    }
}
