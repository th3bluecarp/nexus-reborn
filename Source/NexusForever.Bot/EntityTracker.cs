using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using NexusForever.Game.Abstract.Entity.Movement.Spline;
using NexusForever.Game.Static.Entity;
using NexusForever.Game.Static.Entity.Movement.Command;
using NexusForever.Game.Static.Entity.Movement.Command.Mode;
using NexusForever.Game.Static.Entity.Movement.Command.State;
using NexusForever.Game.Static.Entity.Movement.Spline;
using NexusForever.Network;
using NexusForever.Network.World.Entity;
using NexusForever.Network.World.Entity.Command;

namespace NexusForever.Bot;

internal sealed record TrackedEntity(
    uint Guid,
    EntityType Type,
    uint? CreatureId,
    Vector3? Position,
    EntityCreateFlag CreateFlags,
    byte? QuestChecklistIdx,
    uint? Level,
    uint? Health,
    uint? MaxHealth,
    float? Focus,
    float? Resource1,
    ulong? CharacterId = null,
    string? Name = null,
    ulong? GroupId = null,
    Vector3? Rotation = null);

internal sealed record TrackedPlayerModel(ulong CharacterId, string Name, ulong GroupId);

internal sealed record EntityPropertiesUpdate(uint UnitId, uint? MaxHealth);
internal sealed record DecodedEntityCommandPacket(
    uint Guid,
    uint Time,
    bool TimeReset,
    bool ServerControlled,
    Vector3? Position,
    Vector3? Velocity,
    Vector3? Move,
    Vector3? Rotation,
    StateFlags? State,
    ModeType? Mode,
    IReadOnlyList<string> Commands);

internal sealed class EntityTracker
{
    private sealed record TrackedPositionPath(
        IReadOnlyList<Vector3> Positions,
        float Speed,
        SplineMode Mode,
        float InitialDistance,
        long ReceivedTimestamp);

    private static readonly IReadOnlyDictionary<EntityCommand, Type> CommandTypes = typeof(SetPositionCommand).Assembly
        .GetTypes()
        .Select(type => (Type: type, Attribute: type.GetCustomAttribute<EntityCommandAttribute>()))
        .Where(pair => pair.Attribute is not null && typeof(IEntityCommandModel).IsAssignableFrom(pair.Type))
        .ToDictionary(pair => pair.Attribute!.Command, pair => pair.Type);

    /// <summary>
    /// A table spline route run on with the server's own spline object (see <see cref="ServerSplines"/>): the object is moved on
    /// by the time since the last look, as the server moves its own on every tick.
    /// </summary>
    private sealed class TrackedSpline(ISpline spline, long timestamp)
    {
        private long timestamp = timestamp;

        public SplineMode Mode => spline.Mode.Mode;

        public Vector3 Position()
        {
            lock (spline)
            {
                long now = Stopwatch.GetTimestamp();
                spline.Update(Stopwatch.GetElapsedTime(timestamp, now).TotalSeconds);
                timestamp = now;
                return spline.GetPosition();
            }
        }
    }

    private readonly Dictionary<uint, TrackedEntity> entities = [];
    private readonly Dictionary<uint, TrackedPositionPath> positionPaths = [];
    private readonly Dictionary<uint, TrackedSpline> splineRoutes = [];
    // bumped on every entity create, kept across Remove/Clear: a respawn that reuses a guid gets a new serial (see FinishedTargets)
    private readonly Dictionary<uint, long> createSerials = [];
    private long lastCreateSerial;

    /// <summary>The serial of the latest create packet seen for <paramref name="guid"/>, 0 when none was seen.</summary>
    public long CreateSerial(uint guid) => createSerials.GetValueOrDefault(guid);

    public void Clear()
    {
        entities.Clear();
        positionPaths.Clear();
        splineRoutes.Clear();
    }

    public void Remove(uint guid)
    {
        entities.Remove(guid);
        positionPaths.Remove(guid);
        splineRoutes.Remove(guid);
    }

    /// <summary>
    /// Entity types the bot may fight or talk to: creatures and AI turrets (the arkship Sim-Turrets 73494 are AiTurret, not NonPlayer).
    /// </summary>
    private static bool IsCombatUnit(EntityType type) => type is EntityType.NonPlayer or EntityType.AiTurret;

    public TrackedEntity? Get(uint guid)
    {
        TrackedEntity? entity = entities.GetValueOrDefault(guid);
        if (entity is null)
            return null;
        if (splineRoutes.TryGetValue(guid, out TrackedSpline? route))
            return entity with { Position = route.Position() };
        if (!positionPaths.TryGetValue(guid, out TrackedPositionPath? path))
            return entity;
        return entity with { Position = CalculatePathPosition(path) };
    }

    public TrackedEntity? FindPlayer(ulong characterId)
    {
        TrackedEntity? entity = entities.Values.FirstOrDefault(entity => entity.CharacterId == characterId);
        return entity is null ? null : Get(entity.Guid);
    }

    public TrackedEntity? FindPlayer(string name)
    {
        TrackedEntity? entity = entities.Values.FirstOrDefault(entity => string.Equals(entity.Name, name, StringComparison.OrdinalIgnoreCase));
        return entity is null ? null : Get(entity.Guid);
    }

    /// <summary>
    /// Stops running a repeating route (a cyclic or back-and-forth path or spline) on by the local clock for
    /// <paramref name="guid"/>: <see cref="Get"/> then returns the last position the server itself sent (entity create or movement
    /// command) until its next movement command. A fallback only: a spline route is run with the server's own spline math since
    /// batch 15 (before that the local run was about 2.6 % fast on a curved patrol: zone 13 guid 692 was followed around its
    /// route for 350 s and never hit), but nothing re-syncs the route while the creature stays in vision, so a fight that still
    /// lands nothing after one reposition to the tracked place gives the route up. False when no such route is tracked.
    /// </summary>
    public bool StopRouteExtrapolation(uint guid)
    {
        if (splineRoutes.TryGetValue(guid, out TrackedSpline? route))
        {
            if (!IsRepeating(route.Mode))
                return false;
            splineRoutes.Remove(guid);
            return true;
        }

        if (!positionPaths.TryGetValue(guid, out TrackedPositionPath? path) || !IsRepeating(path.Mode))
            return false;
        positionPaths.Remove(guid);
        return true;
    }

    private static bool IsRepeating(SplineMode mode)
        => mode is SplineMode.Cyclic or SplineMode.CyclicReverse or SplineMode.BackAndForth or SplineMode.BackAndForthReverse;

    public void MarkDead(uint guid)
    {
        if (entities.TryGetValue(guid, out TrackedEntity? entity))
            entities[guid] = entity with { Health = 0u };
    }

    public void UpdateHealth(uint guid, uint health)
    {
        if (entities.TryGetValue(guid, out TrackedEntity? entity))
            entities[guid] = entity with { Health = health };
    }

    public void UpdateMaxHealth(uint guid, uint maxHealth)
    {
        if (entities.TryGetValue(guid, out TrackedEntity? entity))
            entities[guid] = entity with { MaxHealth = maxHealth };
    }

    public TrackedEntity? FindCreature(
        uint creatureId,
        Spawn? expected = null,
        IReadOnlySet<uint>? excludedGuids = null)
    {
        IEnumerable<TrackedEntity> matches = entities.Values.Where(entity => entity.CreatureId == creatureId
            && (excludedGuids is null || !excludedGuids.Contains(entity.Guid)));
        if (expected is null)
            return matches.FirstOrDefault();

        return matches
            .Where(entity => entity.Position is Vector3 position
                && expected.DistanceSquared(position.X, position.Y, position.Z) <= 32d * 32d)
            .OrderBy(entity => expected.DistanceSquared(
                entity.Position!.Value.X,
                entity.Position.Value.Y,
                entity.Position.Value.Z))
            .FirstOrDefault();
    }

    public TrackedEntity? FindNearestVisibleNonPlayer(
        IReadOnlySet<uint> creatureIds,
        Vector3 origin,
        float radius,
        IReadOnlySet<uint>? excludedGuids = null,
        Func<Vector3, bool>? positionFilter = null)
    {
        double radiusSquared = radius * radius;
        return entities.Values
            .Select(entity => Get(entity.Guid) ?? entity)
            .Where(entity => IsCombatUnit(entity.Type)
                && entity.CreatureId is uint creatureId
                && creatureIds.Contains(creatureId)
                && (excludedGuids is null || !excludedGuids.Contains(entity.Guid))
                && entity.Health is null or > 0u
                && entity.Position is Vector3 position
                && Vector3.DistanceSquared(origin, position) <= radiusSquared
                && (positionFilter is null || positionFilter(position)))
            .OrderBy(entity => Vector3.DistanceSquared(origin, entity.Position!.Value))
            .ThenBy(entity => entity.Guid)
            .FirstOrDefault();
    }

    /// <summary>Nearest visible entity of the creature ids of any entity type (a quest ability target such as Helix, a Simple unit).</summary>
    public TrackedEntity? FindNearestVisible(
        IReadOnlySet<uint> creatureIds,
        Vector3 origin,
        float radius,
        IReadOnlySet<uint>? excludedGuids = null)
    {
        double radiusSquared = radius * radius;
        return entities.Values
            .Select(entity => Get(entity.Guid) ?? entity)
            .Where(entity => entity.CreatureId is uint creatureId
                && creatureIds.Contains(creatureId)
                && (excludedGuids is null || !excludedGuids.Contains(entity.Guid))
                && entity.Health is null or > 0u
                && entity.Position is Vector3 position
                && Vector3.DistanceSquared(origin, position) <= radiusSquared)
            .OrderBy(entity => Vector3.DistanceSquared(origin, entity.Position!.Value))
            .ThenBy(entity => entity.Guid)
            .FirstOrDefault();
    }

    public IReadOnlySet<uint> GetVisibleNonPlayerGuids()
        => entities.Values
            .Where(entity => IsCombatUnit(entity.Type))
            .Select(entity => entity.Guid)
            .ToHashSet();

    public TrackedEntity? FindNearestVisibleNonPlayer(
        Vector3 origin,
        float radius,
        IReadOnlySet<uint> excludedGuids,
        Func<uint, bool> creatureFilter)
    {
        float radiusSquared = radius * radius;
        return entities.Values
            .Select(entity => Get(entity.Guid) ?? entity)
            .Where(entity => IsCombatUnit(entity.Type)
                && entity.CreatureId is uint creatureId
                && creatureFilter(creatureId)
                && !excludedGuids.Contains(entity.Guid)
                && entity.Health is null or > 0u
                && entity.Position is Vector3 position
                && Vector3.DistanceSquared(origin, position) <= radiusSquared)
            .OrderBy(entity => Vector3.DistanceSquared(origin, entity.Position!.Value))
            .ThenBy(entity => entity.Guid)
            .FirstOrDefault();
    }

    /// <summary>Nearest visible combat unit whose entity guid belongs to the supplied set.</summary>
    public TrackedEntity? FindNearestVisibleNonPlayerByGuid(
        IReadOnlySet<uint> includedGuids,
        Vector3 origin,
        float radius)
    {
        float radiusSquared = radius * radius;
        return includedGuids
            .Select(guid => Get(guid))
            .Where(entity => entity is not null
                && IsCombatUnit(entity.Type)
                && entity.Health is null or > 0u
                && entity.Position is Vector3 position
                && Vector3.DistanceSquared(origin, position) <= radiusSquared)
            .OrderBy(entity => Vector3.DistanceSquared(origin, entity!.Position!.Value))
            .ThenBy(entity => entity!.Guid)
            .FirstOrDefault();
    }

    /// <summary>
    /// The next holdout target among the supplied wave guids: of the living ones within <paramref name="clusterRadius"/> of the
    /// origin (the ones on the bot) the one with the least health, then the nearest; with none that close, the nearest within
    /// <paramref name="radius"/>.
    /// </summary>
    public TrackedEntity? FindHoldoutTarget(
        IReadOnlySet<uint> includedGuids,
        Vector3 origin,
        float radius,
        float clusterRadius)
    {
        float radiusSquared = radius * radius;
        float clusterSquared = clusterRadius * clusterRadius;
        (TrackedEntity Entity, float DistanceSquared)[] alive = includedGuids
            .Select(guid => Get(guid))
            .Where(entity => entity is not null
                && IsCombatUnit(entity.Type)
                && entity.Health is null or > 0u
                && entity.Position is not null)
            .Select(entity => (Entity: entity!, DistanceSquared: Vector3.DistanceSquared(origin, entity!.Position!.Value)))
            .Where(item => item.DistanceSquared <= radiusSquared)
            .ToArray();
        TrackedEntity? weakest = alive
            .Where(item => item.DistanceSquared <= clusterSquared)
            .OrderBy(item => item.Entity.Health ?? item.Entity.MaxHealth ?? uint.MaxValue)
            .ThenBy(item => item.DistanceSquared)
            .ThenBy(item => item.Entity.Guid)
            .Select(item => item.Entity)
            .FirstOrDefault();
        return weakest ?? alive
            .OrderBy(item => item.DistanceSquared)
            .ThenBy(item => item.Entity.Guid)
            .Select(item => item.Entity)
            .FirstOrDefault();
    }

    public IReadOnlyList<(uint CreatureId, float Distance)> GetNearbyCreatureIds(
        Vector3 origin,
        float radius,
        int limit)
    {
        double radiusSquared = radius * radius;
        return entities.Values
            .Where(entity => entity.CreatureId.HasValue
                && entity.Position is Vector3 position
                && Vector3.DistanceSquared(origin, position) <= radiusSquared)
            .GroupBy(entity => entity.CreatureId!.Value)
            .Select(group => (
                CreatureId: group.Key,
                Distance: group.Min(entity => Vector3.Distance(origin, entity.Position!.Value))))
            .OrderBy(item => item.Distance)
            .ThenBy(item => item.CreatureId)
            .Take(limit)
            .ToArray();
    }

    public int? CountOtherNonPlayers(Spawn targetSpawn, float radius)
    {
        TrackedEntity? target = FindCreature(targetSpawn.CreatureId, targetSpawn);
        if (target?.Position is null)
            return null;

        double radiusSquared = radius * radius;
        return entities.Values.Count(entity => entity.Guid != target.Guid
            && IsCombatUnit(entity.Type)
            && entity.Position is Vector3 position
            && entity.Health is > 0u
            && targetSpawn.DistanceSquared(position.X, position.Y, position.Z) <= radiusSquared);
    }

    public TrackedEntity ParseCreate(byte[] body)
    {
        using var stream = new MemoryStream(body, writable: false);
        using var reader = new GamePacketReader(stream);

        uint guid = reader.ReadUInt();
        EntityType type = reader.ReadEnum<EntityType>(6);
        (uint? creatureId, byte? questChecklistIdx, TrackedPlayerModel? player) = ReadEntityModel(reader, type);
        EntityCreateFlag createFlags = reader.ReadEnum<EntityCreateFlag>(8);
        byte statCount = reader.ReadByte(5);
        uint? level = null;
        uint? health = null;
        float? focus = null;
        float? resource1 = null;
        for (int i = 0; i < statCount; i++)
        {
            (Stat stat, uint? integerValue, float? floatValue) = ReadStat(reader);
            if (stat == Stat.Level)
                level = integerValue;
            else if (stat == Stat.Health)
                health = integerValue;
            else if (stat == Stat.Focus)
                focus = floatValue;
            else if (stat == Stat.Resource1)
                resource1 = floatValue;
        }

        _ = reader.ReadUInt();
        byte commandCount = reader.ReadByte(5);
        Vector3? position = null;
        Vector3? rotation = null;
        for (int i = 0; i < commandCount; i++)
        {
            EntityCommand command = reader.ReadEnum<EntityCommand>(5);
            if (!CommandTypes.TryGetValue(command, out Type? modelType)
                || Activator.CreateInstance(modelType) is not IEntityCommandModel model)
                throw new InvalidDataException($"Unknown entity command {(int)command}.");

            model.Read(reader);
            if (model is SetRotationCommand setRotation)
                rotation = setRotation.Rotation;
            position = TrackPositionCommand(guid, model) ?? position;
        }

        uint? maxHealth = null;
        byte propertyCount = reader.ReadByte();
        for (int i = 0; i < propertyCount; i++)
        {
            Property property = reader.ReadEnum<Property>(8);
            _ = reader.ReadSingle();
            float value = reader.ReadSingle();
            if (property == Property.BaseHealth)
                maxHealth = ToUnsignedProperty(value);
        }

        var entity = new TrackedEntity(
            guid,
            type,
            creatureId,
            position,
            createFlags,
            questChecklistIdx,
            level,
            health,
            maxHealth,
            focus,
            resource1,
            player?.CharacterId,
            player?.Name,
            player?.GroupId,
            rotation);
        entities[guid] = entity;
        createSerials[guid] = ++lastCreateSerial;
        return entity;
    }

    public EntityPropertiesUpdate ParsePropertiesUpdate(byte[] body)
    {
        using var stream = new MemoryStream(body, writable: false);
        using var reader = new GamePacketReader(stream);

        uint guid = reader.ReadUInt();
        uint? maxHealth = null;
        byte propertyCount = reader.ReadByte();
        for (int i = 0; i < propertyCount; i++)
        {
            Property property = reader.ReadEnum<Property>(8);
            _ = reader.ReadSingle();
            float propertyValue = reader.ReadSingle();
            if (property == Property.BaseHealth)
                maxHealth = ToUnsignedProperty(propertyValue);
        }

        if (maxHealth is uint maxHealthValue)
            UpdateMaxHealth(guid, maxHealthValue);
        return new EntityPropertiesUpdate(guid, maxHealth);
    }

    public DecodedEntityCommandPacket ParseCommands(byte[] body)
    {
        using var stream = new MemoryStream(body, writable: false);
        using var reader = new GamePacketReader(stream);

        uint guid = reader.ReadUInt();
        uint time = reader.ReadUInt();
        bool timeReset = reader.ReadBit();
        bool serverControlled = reader.ReadBit();

        byte commandCount = reader.ReadByte(5);
        Vector3? position = null;
        Vector3? velocity = null;
        Vector3? move = null;
        Vector3? rotation = null;
        StateFlags? state = null;
        ModeType? mode = null;
        var decoded = new List<string>(commandCount);
        for (int i = 0; i < commandCount; i++)
        {
            EntityCommand command = reader.ReadEnum<EntityCommand>(5);
            if (!CommandTypes.TryGetValue(command, out Type? modelType)
                || Activator.CreateInstance(modelType) is not IEntityCommandModel model)
                throw new InvalidDataException($"Unknown entity command {(int)command}.");

            model.Read(reader);
            decoded.Add($"{command}({DescribeCommand(model)})");
            if (model is SetRotationCommand setRotation)
                rotation = setRotation.Rotation;
            else if (model is SetVelocityCommand setVelocity)
                velocity = setVelocity.Velocity;
            else if (model is SetMoveCommand setMove)
                move = setMove.Move;
            else if (model is SetStateCommand setState)
                state = setState.State;
            else if (model is SetModeCommand setMode)
                mode = setMode.Mode;
            position = TrackPositionCommand(guid, model) ?? position;
        }

        if (position is Vector3 value && entities.TryGetValue(guid, out TrackedEntity? entity))
            entities[guid] = entity with { Position = value, Rotation = rotation ?? entity.Rotation };
        else if (rotation is Vector3 rotationValue && entities.TryGetValue(guid, out entity))
            entities[guid] = entity with { Rotation = rotationValue };

        return new DecodedEntityCommandPacket(guid, time, timeReset, serverControlled,
            position, velocity, move, rotation, state, mode, decoded);
    }

    private static string DescribeCommand(IEntityCommandModel model)
        => string.Join(", ", model.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(property => property.CanRead && property.GetIndexParameters().Length == 0)
            .Select(property => $"{property.Name}={DescribeValue(property.GetValue(model))}"));

    private static string DescribeValue(object? value)
    {
        return value switch
        {
            null => "null",
            float number => number.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
            double number => number.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
            Vector3 vector => FormattableString.Invariant($"({vector.X:R},{vector.Y:R},{vector.Z:R})"),
            string text => text,
            System.Collections.IEnumerable sequence => $"[{string.Join(",", sequence.Cast<object?>().Select(DescribeValue))}]",
            _ => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? ""
        };
    }

    /// <summary>
    /// Takes a position command of an entity create or movement packet: the tracked route of <paramref name="guid"/> becomes the
    /// one the command gives (none for a plain position). Returns where the entity is now, null when the command is no position
    /// command or the place is unknown.
    /// </summary>
    private Vector3? TrackPositionCommand(uint guid, IEntityCommandModel model)
    {
        switch (model)
        {
            case SetPositionCommand setPosition:
                positionPaths.Remove(guid);
                splineRoutes.Remove(guid);
                return setPosition.Position;
            case SetPositionPathCommand setPositionPath:
                TrackPositionPath(guid, setPositionPath);
                return positionPaths.TryGetValue(guid, out TrackedPositionPath? path) ? CalculatePathPosition(path) : null;
            case SetPositionSplineCommand setPositionSpline:
                TrackPositionSpline(guid, setPositionSpline);
                return splineRoutes.TryGetValue(guid, out TrackedSpline? route) ? route.Position() : null;
            default:
                return null;
        }
    }

    /// <summary>
    /// Spline2 routes by spline id, set once game data is loaded. Patrolling creatures (the Celestion Zeta Warbot 32583,
    /// spline 9771) arrive with a SetPositionSpline command and no position; without the route the bot never saw where they were
    /// and teleported 48 times to an empty spawn point.
    /// </summary>
    public Func<uint, SplineRouteData?>? SplineRoutes { get; set; }

    /// <summary>Takes the tracker's debug lines (one per spline route taken up), set with <see cref="SplineRoutes"/>.</summary>
    public Action<string>? DebugLog { get; set; }

    private void TrackPositionSpline(uint guid, SetPositionSplineCommand command)
    {
        positionPaths.Remove(guid);
        splineRoutes.Remove(guid);
        if (!(command.Speed > 0f) || SplineRoutes?.Invoke(command.SplineId) is not SplineRouteData data)
        {
            DebugLog?.Invoke(FormattableString.Invariant(
                $"spline route unknown: guid={guid} splineId={command.SplineId} speed={command.Speed} mode={command.Mode} position={command.Position}"));
            return;
        }

        ISpline spline;
        try
        {
            spline = ServerSplines.Create(data, command.Mode, command.Speed);
        }
        catch (Exception exception) when (exception is ArgumentOutOfRangeException or NotImplementedException)
        {
            // a route the server's spline classes refuse (under four nodes, an unknown type or mode): the place stays unknown
            DebugLog?.Invoke(FormattableString.Invariant(
                $"spline route refused: guid={guid} splineId={command.SplineId} speed={command.Speed} mode={command.Mode} position={command.Position} nodes={data.Nodes.Count}: {exception.GetType().Name}"));
            return;
        }

        // the Position field is the server spline's Offset: the share of one period (travel time plus node delays) that is done,
        // above 1 on the way back of a back-and-forth route (and on any later lap of a server older than batch 15, which did not
        // wrap). Running the fresh spline on by that share of the period puts it where the server's is.
        float period = spline.Period / command.Speed;
        if (float.IsFinite(command.Position) && command.Position > 0f)
            spline.Update((double)command.Position * period);
        splineRoutes[guid] = new TrackedSpline(spline, Stopwatch.GetTimestamp());

        // period: the time between two passes of the same place the same way is one period for a cyclic route, two for a
        // back-and-forth one; the raw position must rise by 1 per period
        DebugLog?.Invoke(FormattableString.Invariant(
            $"spline route: guid={guid} splineId={command.SplineId} speed={command.Speed} mode={command.Mode} position={command.Position} nodes={data.Nodes.Count} type={data.Type} length={spline.Type.Length:0.00} m delays={spline.Type.DelayLength:0.00} s period={period:0.000} s"));
    }

    private void TrackPositionPath(uint guid, SetPositionPathCommand command)
    {
        splineRoutes.Remove(guid);
        if (command.Positions.Count < 2 || command.Speed <= 0f)
        {
            positionPaths.Remove(guid);
            return;
        }

        positionPaths[guid] = new TrackedPositionPath(
            command.Positions.ToArray(),
            command.Speed,
            command.Mode,
            command.Offset / 1000f,
            Stopwatch.GetTimestamp());
    }

    private static Vector3 CalculatePathPosition(TrackedPositionPath path)
    {
        float totalDistance = 0f;
        for (int i = 1; i < path.Positions.Count; i++)
            totalDistance += Vector3.Distance(path.Positions[i - 1], path.Positions[i]);
        if (totalDistance <= float.Epsilon)
            return path.Positions[^1];

        float elapsedSeconds = (float)Stopwatch.GetElapsedTime(path.ReceivedTimestamp).TotalSeconds;
        float distance = path.InitialDistance + elapsedSeconds * path.Speed;
        distance = path.Mode switch
        {
            SplineMode.OneShot => Math.Clamp(distance, 0f, totalDistance),
            SplineMode.OneShotReverse => totalDistance - Math.Clamp(distance, 0f, totalDistance),
            SplineMode.Cyclic => PositiveModulo(distance, totalDistance),
            SplineMode.CyclicReverse => totalDistance - PositiveModulo(distance, totalDistance),
            SplineMode.BackAndForth => BackAndForthDistance(distance, totalDistance),
            SplineMode.BackAndForthReverse => totalDistance - BackAndForthDistance(distance, totalDistance),
            _ => Math.Clamp(distance, 0f, totalDistance)
        };

        for (int i = 1; i < path.Positions.Count; i++)
        {
            Vector3 start = path.Positions[i - 1];
            Vector3 end = path.Positions[i];
            float segmentDistance = Vector3.Distance(start, end);
            if (segmentDistance <= float.Epsilon)
                continue;
            if (distance <= segmentDistance)
                return Vector3.Lerp(start, end, distance / segmentDistance);
            distance -= segmentDistance;
        }

        return path.Positions[^1];
    }

    private static float BackAndForthDistance(float distance, float totalDistance)
    {
        float cycleDistance = PositiveModulo(distance, totalDistance * 2f);
        return cycleDistance <= totalDistance ? cycleDistance : totalDistance * 2f - cycleDistance;
    }

    private static float PositiveModulo(float value, float modulus)
    {
        float result = value % modulus;
        return result < 0f ? result + modulus : result;
    }

    private static uint? ToUnsignedProperty(float value)
        => float.IsFinite(value) && value >= 0f && value <= uint.MaxValue
            ? (uint)value
            : null;

    private static (Stat Stat, uint? IntegerValue, float? FloatValue) ReadStat(GamePacketReader reader)
    {
        Stat stat = reader.ReadEnum<Stat>(5);
        StatType type = reader.ReadEnum<StatType>(2);
        switch (type)
        {
            case StatType.Integer:
                return (stat, reader.ReadUInt(), null);
            case StatType.Float:
                return (stat, null, reader.ReadSingle());
            case StatType.Data:
                _ = reader.ReadUInt();
                _ = reader.ReadUInt();
                return (stat, null, null);
            default:
                throw new InvalidDataException($"Unknown stat type {(int)type}.");
        }
    }

    /// <summary>
    /// Reads the model written by each of the 37 EntityType values. Keeping every model byte-aligned
    /// is required even for the eight models without a CreatureId because CreateFlags, stats and
    /// movement commands follow immediately after it in ServerEntityCreate.
    /// </summary>
    private static (uint? CreatureId, byte? QuestChecklistIdx, TrackedPlayerModel? Player) ReadEntityModel(
        GamePacketReader reader,
        EntityType type)
    {
        uint? creatureId = null;
        byte? questChecklistIdx = null;
        TrackedPlayerModel? player = null;

        switch (type)
        {
            case EntityType.NonPlayer:
            case EntityType.CollectableUnit:
            case EntityType.Simple:
            case EntityType.Platform:
            case EntityType.AiTurret:
            case EntityType.SimpleCollidable:
                creatureId = reader.ReadUInt(18);
                questChecklistIdx = reader.ReadByte();
                break;

            case EntityType.Chest:
            case EntityType.Destructible:
            case EntityType.Door:
            case EntityType.HarvestUnit:
            case EntityType.CorpseUnit:
            case EntityType.MailBox:
            case EntityType.Residence:
            case EntityType.BindPoint:
            case EntityType.Hidden:
            case EntityType.DestructibleDoor:
            case EntityType.HousingMannequin:
                creatureId = reader.ReadUInt(18);
                break;

            case EntityType.Vehicle:
                creatureId = reader.ReadUInt(18);
                _ = reader.ReadUShort(14);
                ReadPassengers(reader);
                break;
            case EntityType.Mount:
                creatureId = reader.ReadUInt(18);
                _ = reader.ReadUShort(14);
                _ = reader.ReadUInt();
                ReadPassengers(reader);
                break;
            case EntityType.Taxi:
                creatureId = reader.ReadUInt(18);
                _ = reader.ReadUShort(14);
                _ = reader.ReadUInt();
                ReadPassengers(reader);
                break;
            case EntityType.InstancePortal:
                creatureId = reader.ReadUInt(18);
                _ = reader.ReadUInt();
                break;
            case EntityType.Plug:
                _ = reader.ReadUShort(14);
                _ = reader.ReadUShort(15);
                _ = reader.ReadByte(6);
                break;
            case EntityType.StructuredPlug:
                creatureId = reader.ReadUInt(18);
                _ = reader.ReadByte(2);
                _ = reader.ReadUShort(14);
                break;
            case EntityType.PinataLoot:
                creatureId = reader.ReadUInt(18);
                _ = reader.ReadUInt();
                _ = reader.ReadUInt();
                _ = reader.ReadByte(4);
                break;
            case EntityType.Player:
                player = ReadPlayerModel(reader);
                break;
            case EntityType.Trigger:
                ReadTriggerModel(reader);
                break;
            case EntityType.Ghost:
                ReadGhostModel(reader);
                break;
            case EntityType.Pet:
                creatureId = reader.ReadUInt(18);
                _ = reader.ReadUInt();
                _ = reader.ReadUShort(15);
                _ = reader.ReadWideString();
                break;
            case EntityType.EsperPet:
                creatureId = reader.ReadUInt(18);
                _ = reader.ReadUInt();
                _ = reader.ReadUShort(15);
                break;
            case EntityType.WorldUnit:
            case EntityType.Camera:
                _ = reader.ReadBit();
                break;
            case EntityType.ScannerUnit:
                creatureId = reader.ReadUInt(18);
                _ = reader.ReadUInt();
                _ = reader.ReadWideString();
                break;
            case EntityType.Trap:
                creatureId = reader.ReadUInt(18);
                _ = reader.ReadUInt();
                break;
            case EntityType.Pickup:
                creatureId = reader.ReadUInt(18);
                _ = reader.ReadUInt();
                _ = reader.ReadUInt();
                break;
            case EntityType.HousingHarvestPlug:
            case EntityType.HousingPlant:
                _ = reader.ReadUShort(15);
                _ = reader.ReadUShort(14);
                break;
            case EntityType.Lockbox:
                creatureId = reader.ReadUInt(18);
                ushort structureCount = reader.ReadUShort(16);
                for (int i = 0; i < structureCount; i++)
                    _ = reader.ReadUInt();
                break;
            default:
                throw new InvalidDataException($"Unknown entity type {(int)type}.");
        }

        return (creatureId, questChecklistIdx, player);
    }

    private static void ReadPassengers(GamePacketReader reader)
    {
        byte passengerCount = reader.ReadByte(3);
        for (int i = 0; i < passengerCount; i++)
        {
            _ = reader.ReadByte(2);
            _ = reader.ReadByte(3);
            _ = reader.ReadUInt();
        }
    }

    private static void ReadTriggerModel(GamePacketReader reader)
    {
        _ = reader.ReadWideString();
        byte boundCount = reader.ReadByte();
        for (int i = 0; i < boundCount; i++)
        {
            _ = reader.ReadByte(2);
            for (int coordinate = 0; coordinate < 6; coordinate++)
                _ = reader.ReadSingle();
            _ = reader.ReadSingle();
        }
    }

    private static void ReadGhostModel(GamePacketReader reader)
    {
        _ = reader.ReadULong();
        _ = reader.ReadUShort(14);
        _ = reader.ReadWideString();
        _ = reader.ReadByte(5);
        _ = reader.ReadByte(5);
        _ = reader.ReadByte(2);
        _ = reader.ReadULong();
        _ = reader.ReadWideString();
        _ = reader.ReadByte(4);

        byte guildCount = reader.ReadByte(5);
        for (int i = 0; i < guildCount; i++)
            _ = reader.ReadULong();

        byte boneCount = reader.ReadByte(6);
        for (int i = 0; i < boneCount; i++)
            _ = reader.ReadSingle();

        _ = reader.ReadUShort(14);
    }

    private static TrackedPlayerModel ReadPlayerModel(GamePacketReader reader)
    {
        ulong characterId = reader.ReadULong();
        _ = reader.ReadUShort(14);
        string name = reader.ReadWideString();
        _ = reader.ReadByte(5);
        _ = reader.ReadByte(5);
        _ = reader.ReadByte(2);
        ulong groupId = reader.ReadULong();

        byte petCount = reader.ReadByte();
        for (int i = 0; i < petCount; i++)
            _ = reader.ReadUInt();

        _ = reader.ReadWideString();
        _ = reader.ReadByte(4);

        byte guildCount = reader.ReadByte(5);
        for (int i = 0; i < guildCount; i++)
            _ = reader.ReadULong();

        byte boneCount = reader.ReadByte(6);
        for (int i = 0; i < boneCount; i++)
            _ = reader.ReadSingle();

        _ = reader.ReadByte(3);
        _ = reader.ReadByte();
        _ = reader.ReadUShort(14);
        return new TrackedPlayerModel(characterId, name, groupId);
    }
}
