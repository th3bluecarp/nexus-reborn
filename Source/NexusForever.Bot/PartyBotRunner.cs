using System.Globalization;
using System.Numerics;
using NexusForever.Game.Static.Chat;
using NexusForever.Game.Static.Entity;
using NexusForever.Game.Static.Group;
using NexusForever.Game.Static.Loot;
using NexusForever.Game.Static.Spell;
using NexusForever.Network.Message;

namespace NexusForever.Bot;

internal sealed partial class BotRunner
{
    private const float PartyFollowDistance = 5f;
    private const float PartyStopDistance = 3f;
    private const float PartyCatchUpDistance = 80f;
    private const float PartyLeashDistance = 40f;
    private readonly Dictionary<ulong, PartyGroupMember> partyMembers = [];
    private readonly Dictionary<ulong, PartyPosition> partyPositions = [];
    private readonly Dictionary<ulong, PartyMemberStat> partyStats = [];
    private readonly Dictionary<uint, ulong> partyAttackedMember = [];
    private readonly Queue<uint> partyEngagements = [];
    private readonly HashSet<uint> partyQueuedEngagements = [];
    private readonly HashSet<uint> partyKnownSpellBases = [];
    private ulong partyGroupId;
    private PartyIdentity? partyLeaderIdentity;
    private bool partyLeaderDisconnected;
    private bool partyDismissed;
    private bool partyHolding;
    private Vector3? previousLeaderPosition;
    private Vector3? leaderDirection;
    private DateTimeOffset lastJoinRequest = DateTimeOffset.MinValue;
    private int partySlotCursor;
    private uint? partyLeaderTarget;
    private (ulong Target, uint Amount, uint SpellId)? partyLastHeal;
    private uint? partyEngagedTarget;
    private bool partyFollowingLogged;
    private DateTimeOffset partyLeaderLastSeen = DateTimeOffset.UtcNow;
    private string partyState = "starting";

    private async Task<int> RunPartyModeAsync(IPartyModeOptions mode)
    {
        using var wholeRun = new CancellationTokenSource(TimeSpan.FromMinutes(options.MaxMinutes));
        wholeRunToken = wholeRun.Token;
        bool setupComplete = false;
        int exitCode = 2;
        try
        {
            await TimedStep.RunAsync(report, "load party data", DefaultStepTimeout, wholeRun.Token, LoadPartyDataAsync);
            if (options.Sts is not null && options.Password is not null)
                await TimedStep.RunAsync(report, "prepare party account", DefaultStepTimeout, wholeRun.Token,
                    async token =>
                    {
                        uint accountId = await BotDatabase.PrepAsync(new PrepOptions(options.Database, options.Email, options.Password), token);
                        return $"party account {accountId} prepared";
                    });
            if (options.Sts is not null)
                await LoginToStsAsync(wholeRun.Token);
            await TimedStep.RunAsync(report, "authenticate", DefaultStepTimeout, wholeRun.Token, AuthenticateAsync);
            await TimedStep.RunAsync(report, "connect world", DefaultStepTimeout, wholeRun.Token, ConnectWorldAsync);
            await TimedStep.RunAsync(report, "create character", DefaultStepTimeout, wholeRun.Token, CreateCharacterAsync);
            await TimedStep.RunAsync(report, "enter world", DefaultStepTimeout, wholeRun.Token, EnterWorldAsync);
            setupComplete = true;
            StartKeepAlive(wholeRun.Token);
            StartWatchdog();

            switch (mode)
            {
                case CompanionOptions companion:
                    report.Title = $"Companion {companion.Role} for {companion.Leader}";
                    await RunCompanionAsync(companion, wholeRun.Token);
                    break;
                case LeaderStandinOptions standin:
                    report.Title = "Party leader stand-in";
                    await RunLeaderStandinAsync(standin, wholeRun.Token);
                    break;
            }
            report.Result = "PASS";
            report.Failure = null;
            exitCode = 0;
        }
        catch (Exception exception)
        {
            string failure = exception is OperationCanceledException && wholeRun.IsCancellationRequested
                ? $"party run timeout after {options.MaxMinutes} minutes"
                : exception.Message;
            report.Result = "FAIL";
            report.Failure = failure;
            log.Info($"FAIL: {failure}");
            exitCode = setupComplete ? 1 : 2;
        }
        finally
        {
            watchdogStop = true;
            await StopKeepAliveAsync();
            await LeavePartyAsync(CancellationToken.None);
            await TryCleanupAsync(wholeRun.Token);
            if (world is not null)
                await world.DisposeAsync();
            await report.WriteAsync(options.Report);
        }
        return exitCode;
    }

    private async Task<string> LoadPartyDataAsync(CancellationToken cancellationToken)
    {
        gameData = await Task.Run(() => new BotGameData(options.Tables, allowMissingCommunicatorMessages: true), cancellationToken);
        entities.SplineRoutes = gameData.GetSplineRoute;
        entities.DebugLog = log.Debug;
        return "game tables loaded; quests and world database were not touched";
    }

    private async Task RunCompanionAsync(CompanionOptions companion, CancellationToken cancellationToken)
    {
        DateTimeOffset setupDeadline = DateTimeOffset.UtcNow.AddSeconds(240);
        partyState = "joining";
        await JoinLeaderAsync(companion, setupDeadline, cancellationToken);
        partyState = "arriving";
        await SynchroniseWithLeaderAsync(companion, setupDeadline, cancellationToken);
        await ConfigurePartyActionSetAsync(companion.Role, cancellationToken);
        partyState = "following";
        partyLeaderLastSeen = DateTimeOffset.UtcNow;
        log.Info($"READY: joined and arrived; leader {companion.Leader}, group {partyGroupId}, size {partyMembers.Count}, role {companion.Role.ToString().ToLowerInvariant()}");

        DateTimeOffset nextFollow = DateTimeOffset.MinValue;
        DateTimeOffset nextHeartbeat = DateTimeOffset.MinValue;
        while (!partyDismissed && !partyLeaderDisconnected)
        {
            if (ControlDismissed(companion.ControlFile))
            {
                partyDismissed = true;
                break;
            }
            if (botDied)
            {
                partyState = "dead";
                log.Info("died");
                await RecoverPartyDeathAsync(cancellationToken);
                log.Info("returned");
                await SynchroniseWithLeaderAsync(companion, DateTimeOffset.UtcNow.AddSeconds(60), cancellationToken);
                partyState = "following";
            }

            if (DateTimeOffset.UtcNow - partyLeaderLastSeen >= TimeSpan.FromSeconds(30))
                throw new BotFailureException("leader disappeared: no group position/stat update for 30 seconds");

            uint? target = SelectPartyTarget(companion.Role);
            if (target is uint targetGuid)
            {
                partyState = "engaged";
                await PartyCombatTickAsync(companion.Role, targetGuid, cancellationToken);
            }
            else
            {
                partyState = partyHolding ? "idle-stay" : "following";
                if (!partyHolding && DateTimeOffset.UtcNow >= nextFollow)
                {
                    await FollowLeaderAsync(cancellationToken);
                    nextFollow = DateTimeOffset.UtcNow.AddMilliseconds(500);
                }
                if (partyEngagedTarget is not null)
                {
                    partyEngagedTarget = null;
                    log.Info("resting");
                }
                if (DateTimeOffset.UtcNow >= nextHeartbeat)
                {
                    log.Info($"heartbeat: state={partyState}, distance={FormatLeaderDistance()}, group-size={partyMembers.Count}, health={currentHealth?.ToString() ?? "?"}/{currentMaxHealth?.ToString() ?? "?"}");
                    nextHeartbeat = DateTimeOffset.UtcNow.AddSeconds(15);
                }
                await TryReadWorldPacketAsync(TimeSpan.FromMilliseconds(500), cancellationToken);
            }
        }

        log.Info(partyLeaderDisconnected ? "dismissed: leader logged out" : "dismissed");
    }

    private async Task JoinLeaderAsync(CompanionOptions companion, DateTimeOffset deadline, CancellationToken cancellationToken)
    {
        while (!HasLeader(companion.Leader))
        {
            if (DateTimeOffset.UtcNow >= deadline)
                throw new BotFailureException($"join/arrival timeout after 240 seconds: leader {companion.Leader} never joined this group");
            if (partyGroupId != 0 && partyMembers.Values.All(member => member.Identity.CharacterId == characterId)
                && DateTimeOffset.UtcNow - lastJoinRequest >= TimeSpan.FromSeconds(10))
            {
                await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientGroupLeave,
                    PacketCodec.ClientGroupLeave(partyGroupId), cancellationToken);
                partyGroupId = 0;
                partyMembers.Clear();
                partyPositions.Clear();
                partyStats.Clear();
                log.Info("join retry: left an unaccepted solo request group");
            }
            if (partyGroupId == 0 && DateTimeOffset.UtcNow - lastJoinRequest >= TimeSpan.FromSeconds(10))
            {
                await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientGroupRequestJoin,
                    PacketCodec.ClientGroupRequestJoin(companion.Leader), cancellationToken);
                lastJoinRequest = DateTimeOffset.UtcNow;
                log.Info($"join requested: {companion.Leader}");
            }
            await TryReadWorldPacketAsync(TimeSpan.FromSeconds(1), cancellationToken);
        }
        partyLeaderIdentity = partyMembers.Values
            .First(member => string.Equals(member.Name, companion.Leader, StringComparison.OrdinalIgnoreCase)).Identity;
        log.Info($"group formed: group {partyGroupId}, leader member {companion.Leader}, size {partyMembers.Count}");
    }

    private bool HasLeader(string name)
        => partyMembers.Values.Any(member => string.Equals(member.Name, name, StringComparison.OrdinalIgnoreCase));

    private async Task SynchroniseWithLeaderAsync(CompanionOptions companion, DateTimeOffset deadline, CancellationToken cancellationToken)
    {
        PartyGroupMember leader = partyMembers.Values.First(member =>
            string.Equals(member.Name, companion.Leader, StringComparison.OrdinalIgnoreCase));
        DateTimeOffset statDeadline = DateTimeOffset.UtcNow.AddSeconds(5) < deadline
            ? DateTimeOffset.UtcNow.AddSeconds(5)
            : deadline;
        while (!partyStats.ContainsKey(leader.Identity.CharacterId) && DateTimeOffset.UtcNow < statDeadline)
            await TryReadWorldPacketAsync(TimeSpan.FromSeconds(1), cancellationToken);
        uint leaderLevel = Math.Max(leader.Level, partyStats.GetValueOrDefault(leader.Identity.CharacterId)?.Level ?? 0u);
        log.Info($"level sync: own={currentLevel}, leader={leaderLevel} (member={leader.Level}, stat={partyStats.GetValueOrDefault(leader.Identity.CharacterId)?.Level.ToString() ?? "not-received"})");
        if (leaderLevel > currentLevel)
            await RaiseLevelAsync(leaderLevel, cancellationToken);
        else
            log.Info($"level sync complete: own={currentLevel}, leader={leaderLevel}");

        while (!partyPositions.ContainsKey(leader.Identity.CharacterId) && DateTimeOffset.UtcNow < deadline)
            await TryReadWorldPacketAsync(TimeSpan.FromSeconds(1), cancellationToken);
        if (!partyPositions.ContainsKey(leader.Identity.CharacterId))
            throw new BotFailureException("join/arrival timeout: no leader group-position packet arrived");

        for (int attempt = 1; attempt <= 2; attempt++)
        {
            PartyPosition location = partyPositions[leader.Identity.CharacterId];
            log.Info($"leader location: source=group-position, world={location.WorldId}, zone={location.WorldZoneId}, position=({location.Position.X:0.0},{location.Position.Y:0.0},{location.Position.Z:0.0})");
            await TeleportToLeaderAndWaitAsync(leader, deadline, cancellationToken);
            DateTimeOffset visibleDeadline = DateTimeOffset.UtcNow.AddSeconds(10) < deadline
                ? DateTimeOffset.UtcNow.AddSeconds(10)
                : deadline;
            TrackedEntity? visibleLeader = entities.FindPlayer(leader.Identity.CharacterId);
            while (visibleLeader?.Position is null && DateTimeOffset.UtcNow < visibleDeadline)
            {
                await TryReadWorldPacketAsync(TimeSpan.FromSeconds(1), cancellationToken);
                visibleLeader = entities.FindPlayer(leader.Identity.CharacterId);
            }

            float distance = visibleLeader?.Position is Vector3 visiblePosition
                ? Vector3.Distance(lastPosition, visiblePosition)
                : float.PositiveInfinity;
            if (visibleLeader?.Position is Vector3 leaderPosition && distance <= 10f)
            {
                log.Info($"arrival confirmed: source=entity, world={currentWorldId}, own=({lastPosition.X:0.0},{lastPosition.Y:0.0},{lastPosition.Z:0.0}), leader=({leaderPosition.X:0.0},{leaderPosition.Y:0.0},{leaderPosition.Z:0.0}), distance={distance:0.0} m");
                uint freshLevel = visibleLeader.Level ?? leaderLevel;
                log.Info($"level sync after arrival: own={currentLevel}, leader={freshLevel}, source={(visibleLeader.Level is null ? "group fallback (entity level absent)" : "entity")}");
                if (freshLevel > currentLevel)
                    await RaiseLevelAsync(freshLevel, cancellationToken);
                else
                    log.Info($"level sync after arrival complete: own={currentLevel}, leader={freshLevel}");
                return;
            }
            log.Info($"arrival check {attempt}/2 failed: source=entity, world={currentWorldId}, distance={(float.IsPositiveInfinity(distance) ? "not-present" : $"{distance:0.0}m")}");
        }
        throw new BotFailureException("join/arrival timeout: teleport completed but the leader was not within 10 m in the companion entity list");
    }

    private async Task TeleportToLeaderAndWaitAsync(PartyGroupMember leader, DateTimeOffset deadline, CancellationToken cancellationToken)
    {
        PartyPosition update = partyPositions[leader.Identity.CharacterId];
        Vector3 destination = update.Position + new Vector3(0.5f, 0f, -5f);
        string command = string.Create(CultureInfo.InvariantCulture,
            $"!tele coordinates {destination.X:R} {destination.Y:R} {destination.Z:R} {update.WorldId}");
        log.Info($"arrival teleport requested: level={currentLevel}, world={update.WorldId}, destination=({destination.X:0.0},{destination.Y:0.0},{destination.Z:0.0})");
        await SendTeleportAsync(command, includeWorld: true, cancellationToken);
        await WaitForPartyWorldEntryAsync(deadline, "arrival", cancellationToken);
    }

    private async Task WaitForPartyWorldEntryAsync(DateTimeOffset deadline, string stage, CancellationToken cancellationToken)
    {
        bool changeSeen = false;
        while (DateTimeOffset.UtcNow < deadline)
        {
            ProtocolPacket? packet = await TryReadWorldPacketAsync(
                TimeSpan.FromSeconds(Math.Min(1d, Math.Max(0.05d, (deadline - DateTimeOffset.UtcNow).TotalSeconds))),
                cancellationToken);
            if (packet?.Opcode == GameMessageOpcode.ServerChangeWorld)
                changeSeen = true;
            if (changeSeen && packet?.Opcode == GameMessageOpcode.ServerPlayerEnteredWorld && !worldLoadPending)
            {
                log.Info($"{stage} world entry complete: world={currentWorldId}, own=({lastPosition.X:0.0},{lastPosition.Y:0.0},{lastPosition.Z:0.0})");
                return;
            }
        }
        throw new BotFailureException($"{stage} timeout: world entry did not complete after teleport");
    }

    private async Task FollowLeaderAsync(CancellationToken cancellationToken, bool forceCatchUp = false)
    {
        if (partyLeaderIdentity is not PartyIdentity leader)
            return;
        partyPositions.TryGetValue(leader.CharacterId, out PartyPosition? update);
        Vector3? visiblePosition = entities.FindPlayer(leader.CharacterId)?.Position;
        if (visiblePosition is null && update is null)
            return;
        ushort leaderWorld = update?.WorldId ?? currentWorldId;
        Vector3 position = visiblePosition ?? update!.Position;
        if (previousLeaderPosition is Vector3 previous)
        {
            Vector3 delta = position - previous;
            delta.Y = 0f;
            if (delta.LengthSquared() > 0.25f)
                leaderDirection = Vector3.Normalize(delta);
        }
        previousLeaderPosition = position;
        Vector3 direction = leaderDirection ?? Vector3.UnitZ;
        Vector3 side = new(-direction.Z, 0f, direction.X);
        Vector3 destination = position - direction * PartyFollowDistance + side * 1.5f;
        float distance = Vector3.Distance(lastPosition, position);
        bool differentWorld = currentWorldId != leaderWorld;
        if (differentWorld || forceCatchUp || distance > PartyCatchUpDistance)
        {
            PartyGroupMember member = partyMembers[leader.CharacterId];
            await TeleportToLeaderAndWaitAsync(member, DateTimeOffset.UtcNow.AddSeconds(30), cancellationToken);
            float arrivedDistance = LeaderDistance() ?? float.PositiveInfinity;
            if (arrivedDistance > 10f)
                throw new BotFailureException($"catch-up teleport completed {arrivedDistance:0.0} m from leader, expected at most 10 m");
            log.Info($"following: catch-up teleport complete ({distance:0} m before, {arrivedDistance:0.0} m after{(differentWorld ? ", another world" : "")})");
            partyFollowingLogged = true;
            return;
        }
        if (distance <= PartyStopDistance)
            return;

        await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientEntityCommand,
            PacketCodec.ClientEntityCommand(destination, Vector3.Zero), cancellationToken);
        lastPosition = destination;
        if (!partyFollowingLogged)
        {
            log.Info("following");
            partyFollowingLogged = true;
        }
    }

    private float? LeaderDistance()
    {
        if (partyLeaderIdentity is not PartyIdentity leader)
            return null;
        Vector3? position = entities.FindPlayer(leader.CharacterId)?.Position;
        if (position is null && partyPositions.TryGetValue(leader.CharacterId, out PartyPosition? update))
            position = update.Position;
        return position is Vector3 value ? Vector3.Distance(lastPosition, value) : null;
    }

    private string FormatLeaderDistance()
        => LeaderDistance() is float distance ? $"{distance:0.0}m" : "unknown";

    private uint? SelectPartyTarget(CompanionRole role)
    {
        while (partyEngagements.TryPeek(out uint guid))
        {
            TrackedEntity? candidate = entities.Get(guid);
            if (candidate is not null && candidate.Health is not 0u && WithinLeaderLeash(candidate))
                break;
            partyEngagements.Dequeue();
            partyQueuedEngagements.Remove(guid);
            partyAttackedMember.Remove(guid);
        }
        if (partyEngagements.Count == 0)
            return null;

        IEnumerable<uint> candidates = partyEngagements.Where(guid =>
            entities.Get(guid) is { Health: not 0u } entity && WithinLeaderLeash(entity));
        if (role is CompanionRole.Dps or CompanionRole.Healer
            && partyLeaderTarget is uint leaderTarget
            && candidates.Contains(leaderTarget))
            return leaderTarget;
        uint selected = role == CompanionRole.Tank
            ? candidates.OrderBy(guid => WeaknessOfVictim(partyAttackedMember.GetValueOrDefault(guid))).ThenBy(guid => entities.Get(guid)?.Health ?? uint.MaxValue).First()
            : candidates.OrderBy(guid => entities.Get(guid)?.Health ?? uint.MaxValue).First();
        return selected;
    }

    private float WeaknessOfVictim(ulong characterId)
        => characterId != 0 && partyStats.TryGetValue(characterId, out PartyMemberStat? stat) && stat.MaxHealth > 0f
            ? stat.Health / stat.MaxHealth
            : 1f;

    private bool WithinLeaderLeash(TrackedEntity entity)
    {
        if (entity.Position is not Vector3 position)
            return false;
        if (partyMode is LeaderStandinOptions)
            return Vector3.Distance(position, lastPosition) <= 100f;
        return partyLeaderIdentity is PartyIdentity leader
            && partyPositions.TryGetValue(leader.CharacterId, out PartyPosition? leaderPosition)
            && Vector3.Distance(position, leaderPosition.Position) <= PartyLeashDistance;
    }

    private async Task PartyCombatTickAsync(CompanionRole role, uint targetGuid, CancellationToken cancellationToken)
    {
        if (role == CompanionRole.Healer
            && FindWeakestInjuredMember() is (ulong characterId, uint unitGuid)
            && PartySlots(role, healing: true).Length > 0)
        {
            await CastPartySlotAsync(role, unitGuid, characterId, healing: true, cancellationToken);
            return;
        }

        TrackedEntity? target = entities.Get(targetGuid);
        if (target?.Position is not Vector3 targetPosition || !WithinLeaderLeash(target))
            return;
        float desired = role == CompanionRole.Healer ? 20f : role == CompanionRole.Tank ? 2f : 3f;
        Vector3 away = lastPosition - targetPosition;
        away.Y = 0f;
        if (away.LengthSquared() < 0.1f)
            away = Vector3.UnitX;
        Vector3 combatPosition = targetPosition + Vector3.Normalize(away) * desired;
        if (Vector3.Distance(lastPosition, combatPosition) > 2f)
        {
            await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientEntityCommand,
                PacketCodec.ClientEntityCommand(combatPosition, Vector3.Zero), cancellationToken);
            lastPosition = combatPosition;
        }
        if (partyEngagedTarget != targetGuid)
        {
            partyEngagedTarget = targetGuid;
            partyFollowingLogged = false;
            log.Info($"engaged target {targetGuid} creature {target.CreatureId?.ToString() ?? "?"}");
        }
        await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientEntitySelect,
            PacketCodec.ClientEntitySelect(targetGuid), cancellationToken);
        await FaceCombatTargetAsync(targetGuid, false, cancellationToken);
        await CastPartySlotAsync(role, targetGuid, 0ul, healing: false, cancellationToken);
    }

    private (ulong CharacterId, uint UnitGuid)? FindWeakestInjuredMember()
    {
        foreach (PartyMemberStat stat in partyStats.Values
            .Where(stat => stat.MaxHealth > 0f && stat.Health / stat.MaxHealth < 0.8f)
            .OrderBy(stat => stat.Health / stat.MaxHealth))
        {
            TrackedEntity? player = entities.FindPlayer(stat.Identity.CharacterId);
            if (player is not null)
                return (stat.Identity.CharacterId, player.Guid);
        }
        if (currentHealth is uint health && currentMaxHealth is uint max && max > 0u && health < max * 0.8f)
            return (characterId, playerGuid);
        return null;
    }

    private async Task CastPartySlotAsync(CompanionRole role, uint targetGuid, ulong healingCharacterId, bool healing, CancellationToken cancellationToken)
    {
        ushort[] slots = PartySlots(role, healing);
        if (slots.Length == 0)
            return;
        ushort slot = slots[partySlotCursor++ % slots.Length];
        partyLastHeal = null;
        uint unique = spellCastId++;
        await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientCastSpell,
            PacketCodec.ClientCastSpell(unique, slot, targetGuid), cancellationToken);
        await DrainWorldPacketsAsync(TimeSpan.FromMilliseconds(900), cancellationToken);
        if (healing && partyLastHeal is { } heal && (healingCharacterId == 0 || heal.Target == healingCharacterId))
        {
            string name = partyMembers.GetValueOrDefault(heal.Target)?.Name ?? report.CharacterName;
            log.Info($"healed {name} for {heal.Amount} with Spell4 {heal.SpellId}");
        }
    }

    private ushort[] PartySlots(CompanionRole role, bool healing)
    {
        if (!activeActionSetKnown || !actionSetSpellSlots.TryGetValue(activeActionSet, out ActionSetSlot[]? slots))
            return healing ? [] : GetCombatSlots();
        BotGameData data = RequireGameData();
        IEnumerable<ActionSetSlot> selected = healing
            ? slots.Where(slot => data.IsHealingSpellBase(slot.ObjectId))
            : slots.Where(slot => !data.IsHealingSpellBase(slot.ObjectId)
                && (role == CompanionRole.Tank || !data.IsTauntSpellBase(slot.ObjectId)));
        if (!healing && role == CompanionRole.Tank)
            selected = selected.OrderByDescending(slot => data.IsTauntSpellBase(slot.ObjectId));
        return selected.Select(slot => slot.BagIndex).Distinct().ToArray();
    }

    private async Task ConfigurePartyActionSetAsync(CompanionRole role, CancellationToken cancellationToken)
    {
        if (partyKnownSpellBases.Count == 0)
        {
            log.Info($"{role.ToString().ToLowerInvariant()} role: no ability-book data arrived; using the existing action set");
            return;
        }

        BotGameData data = RequireGameData();
        uint[] current = actionSetSpellSlots.GetValueOrDefault(activeActionSet, [])
            .Select(slot => slot.ObjectId)
            .ToArray();
        uint[] ordered = current.Concat(partyKnownSpellBases.Order())
            .Distinct()
            .ToArray();
        uint[] heals = ordered.Where(data.IsHealingSpellBase).Take(3).ToArray();
        uint[] taunts = ordered.Where(data.IsTauntSpellBase).Take(2).ToArray();
        uint[] attacks = ordered.Where(id => !data.IsHealingSpellBase(id) && !data.IsTauntSpellBase(id)).ToArray();
        uint[] wanted = role switch
        {
            CompanionRole.Healer => heals.Concat(attacks).Take(8).ToArray(),
            CompanionRole.Tank => taunts.Concat(attacks).Take(8).ToArray(),
            _ => attacks.Take(8).ToArray()
        };
        if (wanted.Length > 0)
        {
            uint[] eightSlots = wanted.Concat(Enumerable.Repeat(0u, 8)).Take(8).ToArray();
            await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientRequestActionSetChanges,
                PacketCodec.ClientPartyActionSet(activeActionSet, eightSlots), cancellationToken);
            await DrainWorldPacketsAsync(TimeSpan.FromSeconds(1), cancellationToken);
        }

        string spellIds(IEnumerable<uint> bases) => string.Join(',', bases.SelectMany(data.Spell4IdsForBase).Distinct().Order());
        if (role == CompanionRole.Healer)
            log.Info(heals.Length == 0
                ? "healer role: DAMAGE ONLY; this character has no learned health/shield heal in its action set"
                : $"healer role: ally health/shield healing under 80%; candidate Spell4 ids [{spellIds(heals)}], successful casts are logged from ServerSpellGo");
        else if (role == CompanionRole.Tank)
            log.Info(taunts.Length == 0
                ? "tank role: no learned mode-5 ThreatModification spell; using ordinary attacks only"
                : $"tank role: mode-5 ThreatModification first; candidate Spell4 ids [{spellIds(taunts)}]");
        else
            log.Info("dps role: leader-engaged target first, then lowest-health engaged target");
    }

    private async Task RecoverPartyDeathAsync(CancellationToken cancellationToken)
    {
        var recovery = new QuestRunReport { QuestId = 0 };
        await TryRecoverFromDeathAsync(recovery, cancellationToken);
        if (botDied)
            throw new BotFailureException("companion could not resurrect");
    }

    private async Task RunLeaderStandinAsync(LeaderStandinOptions standin, CancellationToken cancellationToken)
    {
        if (currentLevel < standin.Level)
            await RaiseLevelAsync(standin.Level, cancellationToken);
        string command = string.Create(CultureInfo.InvariantCulture,
            $"!tele coordinates {standin.Position.X:R} {standin.Position.Y:R} {standin.Position.Z:R} {standin.WorldId}");
        log.Info($"leader stand-in teleport requested: world={standin.WorldId}, destination=({standin.Position.X:0.0},{standin.Position.Y:0.0},{standin.Position.Z:0.0})");
        await SendTeleportAsync(command, includeWorld: true, cancellationToken);
        await WaitForPartyWorldEntryAsync(DateTimeOffset.UtcNow.AddSeconds(30), "leader stand-in teleport", cancellationToken);
        float standinDistance = Vector3.Distance(lastPosition, standin.Position);
        if (currentWorldId != standin.WorldId || standinDistance > 10f)
            throw new BotFailureException($"leader stand-in teleport completed in world {currentWorldId}, {standinDistance:0.0} m from requested position");
        log.Info($"leader stand-in position confirmed: world={currentWorldId}, distance={standinDistance:0.0} m");
        if (standin.SummonCommand)
        {
            await SendCheatAsync("!party summon", cancellationToken);
            log.Info("summon command sent");
            await ObserveSummonAnswersAsync(cancellationToken);
        }
        log.Info($"leader stand-in waiting for {standin.CompanionCount} companion(s)");
        DateTimeOffset readyDeadline = DateTimeOffset.UtcNow.AddSeconds(180);
        DateTimeOffset nextWaitLog = DateTimeOffset.MinValue;
        while (true)
        {
            (bool leaderMember, int nearby, string detail) = CountReadyCompanions();
            if (leaderMember && nearby >= standin.CompanionCount)
            {
                log.Info($"leader stand-in READY: group {partyGroupId}, nearby companions {nearby}/{standin.CompanionCount}, members {partyMembers.Count}; {detail}");
                break;
            }
            if (DateTimeOffset.UtcNow >= readyDeadline)
                throw new BotFailureException($"leader stand-in wait expired after 180 seconds: group has leader={leaderMember}, nearby companions={nearby}/{standin.CompanionCount}, members={partyMembers.Count}; {detail}");
            if (DateTimeOffset.UtcNow >= nextWaitLog)
            {
                log.Info($"leader stand-in waiting: group has leader={leaderMember}, nearby companions={nearby}/{standin.CompanionCount}, members={partyMembers.Count}; {detail}");
                nextWaitLog = DateTimeOffset.UtcNow.AddSeconds(15);
            }
            await TryReadWorldPacketAsync(TimeSpan.FromSeconds(1), cancellationToken);
        }

        for (int kill = 1; kill <= standin.KillCount; kill++)
        {
            TrackedEntity? target = null;
            DateTimeOffset targetDeadline = DateTimeOffset.UtcNow.AddSeconds(60);
            while (target is null && DateTimeOffset.UtcNow < targetDeadline)
            {
                target = entities.FindNearestVisibleNonPlayer(new HashSet<uint> { standin.CreatureId }, lastPosition, 100f);
                if (target is null)
                    await TryReadWorldPacketAsync(TimeSpan.FromSeconds(1), cancellationToken);
            }
            if (target is null)
                throw new BotFailureException($"leader stand-in target wait expired after 60 seconds: creature {standin.CreatureId} not visible within 100 m");
            log.Info($"leader stand-in engaged {target.Guid} ({kill}/{standin.KillCount})");
            DateTimeOffset fightDeadline = DateTimeOffset.UtcNow.AddSeconds(180);
            while (entities.Get(target.Guid) is { Health: not 0u })
            {
                if (DateTimeOffset.UtcNow >= fightDeadline)
                    throw new BotFailureException($"leader stand-in fight {kill}/{standin.KillCount} exceeded 180 seconds on target {target.Guid}");
                if (botDied)
                {
                    log.Info($"leader stand-in died during fight {kill}/{standin.KillCount}; resurrecting");
                    await RecoverPartyDeathAsync(cancellationToken);
                    log.Info($"leader stand-in resurrected during fight {kill}/{standin.KillCount}; carrying on");
                }
                await PartyCombatTickAsync(CompanionRole.Dps, target.Guid, cancellationToken);
            }

            if (kill < standin.KillCount)
            {
                Vector3 start = lastPosition;
                for (int step = 1; step <= 12; step++)
                {
                    Vector3 next = start + Vector3.UnitX * (5f * step);
                    await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientEntityCommand,
                        PacketCodec.ClientEntityCommand(next, Vector3.Zero), cancellationToken);
                    lastPosition = next;
                    await DrainWorldPacketsAsync(TimeSpan.FromMilliseconds(250), cancellationToken);
                }
            }
        }
        if (standin.SummonCommand)
        {
            await SendCheatAsync("!party dismiss", cancellationToken);
            log.Info("dismiss command sent");
            await WaitForDismissAsync(cancellationToken);
        }
        else
        {
            await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientChat,
                PacketCodec.ClientPartyChat("dismiss", chatMessageId++), cancellationToken);
            await DrainWorldPacketsAsync(TimeSpan.FromSeconds(2), cancellationToken);
            log.Info("dismissed");
        }
    }

    private async Task ObserveSummonAnswersAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(15);
        while (DateTimeOffset.UtcNow < deadline)
        {
            ProtocolPacket? packet = await TryReadWorldPacketAsync(deadline - DateTimeOffset.UtcNow, cancellationToken);
            if (packet is null)
                return;
            if (packet.Opcode != GameMessageOpcode.ServerChat)
                continue;

            string answer = PacketCodec.ParseServerChatText(packet.Body);
            if (answer.Contains("switched off", StringComparison.OrdinalIgnoreCase)
                || answer.Contains("does not name an existing dll", StringComparison.OrdinalIgnoreCase))
                throw new BotFailureException($"server answer: \"{answer}\"");
        }
    }

    private async Task WaitForDismissAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(20);
        bool answerReceived = false;
        while (DateTimeOffset.UtcNow < deadline)
        {
            bool shrunkToLeader = partyDismissed || partyMembers.Count <= 1;
            if (answerReceived && shrunkToLeader)
                break;

            ProtocolPacket? packet = await TryReadWorldPacketAsync(deadline - DateTimeOffset.UtcNow, cancellationToken);
            if (packet is null)
                break;
            if (packet.Opcode == GameMessageOpcode.ServerChat)
                answerReceived = true;
        }

        int groupSize = partyDismissed ? 1 : Math.Max(1, partyMembers.Count);
        log.Info($"group after dismiss: size {groupSize}");
    }

    private (bool LeaderMember, int Nearby, string Detail) CountReadyCompanions()
    {
        bool leaderMember = partyGroupId != 0 && partyMembers.ContainsKey(characterId);
        var details = new List<string>();
        int nearby = 0;
        foreach (PartyGroupMember member in partyMembers.Values.Where(member => member.Identity.CharacterId != characterId))
        {
            Vector3? position = entities.FindPlayer(member.Identity.CharacterId)?.Position;
            ushort? worldId = position is not null ? currentWorldId : null;
            if (position is null && partyPositions.TryGetValue(member.Identity.CharacterId, out PartyPosition? update))
            {
                position = update.Position;
                worldId = update.WorldId;
            }
            float? distance = position is Vector3 value && worldId == currentWorldId
                ? Vector3.Distance(lastPosition, value)
                : null;
            if (distance <= 30f)
                nearby++;
            details.Add($"{member.Name}={(distance is float metres ? $"{metres:0.0}m" : "not-present")}");
        }
        return (leaderMember, nearby, details.Count == 0 ? "no companions in group" : string.Join(", ", details));
    }

    private bool ControlDismissed(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;
        try
        {
            return File.Exists(path) && File.ReadAllText(path).Trim().Equals("dismiss", StringComparison.OrdinalIgnoreCase);
        }
        catch (IOException exception)
        {
            log.Info($"control file read failed: {exception.Message}");
            return false;
        }
    }

    private async Task LeavePartyAsync(CancellationToken cancellationToken)
    {
        if (partyGroupId == 0 || world is null || !world.Connected)
            return;
        try
        {
            await world.SendEncryptedAsync(GameMessageOpcode.ClientGroupLeave,
                PacketCodec.ClientGroupLeave(partyGroupId), cancellationToken);
        }
        catch (Exception exception)
        {
            log.Info($"group leave failed: {exception.Message}");
        }
    }

    private async Task HandlePartyPacketAsync(ProtocolPacket packet, CancellationToken cancellationToken)
    {
        if (partyMode is null)
            return;
        try
        {
            switch (packet.Opcode)
            {
                case GameMessageOpcode.ServerAbilityBook:
                    foreach (PartyKnownSpell spell in PacketCodec.ParseAbilityBook(packet.Body))
                        partyKnownSpellBases.Add(spell.Spell4BaseId);
                    break;
                case GameMessageOpcode.ServerSpellUpdate:
                {
                    PartyKnownSpell spell = PacketCodec.ParseSpellUpdate(packet.Body);
                    if (spell.Active)
                        partyKnownSpellBases.Add(spell.Spell4BaseId);
                    else
                        partyKnownSpellBases.Remove(spell.Spell4BaseId);
                    break;
                }
                case GameMessageOpcode.ServerGroupInviteReceived when partyMode is CompanionOptions companion:
                {
                    PartyInvite invite = PacketCodec.ParseGroupInvite(packet.Body);
                    if (invite.MemberNames.Any(name => string.Equals(name, companion.Leader, StringComparison.OrdinalIgnoreCase)))
                    {
                        await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientGroupInviteResponse,
                            PacketCodec.ClientGroupInviteResponse(invite.GroupId, true), cancellationToken);
                        log.Info($"accepted group invite from {companion.Leader}");
                    }
                    break;
                }
                case GameMessageOpcode.ServerGroupInviteReceived when partyMode is LeaderStandinOptions:
                {
                    PartyInvite invite = PacketCodec.ParseGroupInvite(packet.Body);
                    string? botName = null;
                    foreach (string name in invite.MemberNames)
                    {
                        if (await IsPartyBotAccountAsync(name, cancellationToken))
                        {
                            botName = name;
                            break;
                        }
                    }
                    bool accept = botName is not null;
                    await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientGroupInviteResponse,
                        PacketCodec.ClientGroupInviteResponse(invite.GroupId, accept), cancellationToken);
                    log.Info(accept
                        ? $"accepted party-bot group invite from {botName} for group {invite.GroupId}"
                        : $"declined non-party-bot group invite for group {invite.GroupId}");
                    break;
                }
                case GameMessageOpcode.ServerGroupRequestJoinResponse when partyMode is LeaderStandinOptions:
                {
                    (ulong groupId, PartyGroupMember requester) = PacketCodec.ParseGroupJoinRequest(packet.Body);
                    bool accept = await IsPartyBotAccountAsync(requester.Name, cancellationToken);
                    await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientGroupRequestJoinResponse,
                        PacketCodec.ClientGroupRequestJoinResponse(groupId, requester.Name, accept), cancellationToken);
                    log.Info(accept
                        ? $"accepted party-bot join request from {requester.Name} for group {groupId}"
                        : $"declined non-party-bot join request from {requester.Name} for group {groupId}");
                    break;
                }
                case GameMessageOpcode.ServerGroupRequestJoinResponse when partyMode is CompanionOptions groupCompanion:
                {
                    // The first companion creates the group while inviting a solo leader. It is therefore the
                    // protocol leader until the human promotes someone; accept the other requested companions.
                    if (HasLeader(groupCompanion.Leader))
                    {
                        (ulong groupId, PartyGroupMember requester) = PacketCodec.ParseGroupJoinRequest(packet.Body);
                        bool accept = await IsPartyBotAccountAsync(requester.Name, cancellationToken);
                        await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientGroupRequestJoinResponse,
                            PacketCodec.ClientGroupRequestJoinResponse(groupId, requester.Name, accept), cancellationToken);
                        log.Info(accept
                            ? $"accepted companion join request from {requester.Name} for group {groupId}"
                            : $"declined non-party-bot join request from {requester.Name} for group {groupId}");
                    }
                    break;
                }
                case GameMessageOpcode.ServerGroupJoin:
                {
                    PartyGroupJoin joined = PacketCodec.ParseGroupJoin(packet.Body);
                    partyGroupId = joined.GroupId;
                    partyLeaderIdentity = joined.Leader;
                    foreach (PartyGroupMember member in joined.Members)
                        partyMembers[member.Identity.CharacterId] = member;
                    log.Info($"group joined: group {joined.GroupId}, protocol leader {joined.Leader.CharacterId}, size {joined.Members.Count}, members [{string.Join(", ", joined.Members.Select(member => member.Name))}]");
                    break;
                }
                case GameMessageOpcode.ServerGroupMemberAdd:
                {
                    PartyGroupMember member = PacketCodec.ParseGroupMemberAdd(packet.Body);
                    partyMembers[member.Identity.CharacterId] = member;
                    log.Info($"group member added: {member.Name} ({member.Identity.CharacterId}), size {partyMembers.Count}");
                    break;
                }
                case GameMessageOpcode.ServerGroupPositionUpdate:
                    foreach (PartyPosition position in PacketCodec.ParseGroupPositions(packet.Body))
                    {
                        partyPositions[position.Identity.CharacterId] = position;
                        if (partyLeaderIdentity?.CharacterId == position.Identity.CharacterId)
                            partyLeaderLastSeen = DateTimeOffset.UtcNow;
                    }
                    break;
                case GameMessageOpcode.ServerGroupMemberStatUpdate:
                {
                    PartyMemberStat stat = PacketCodec.ParseGroupMemberStat(packet.Body);
                    partyStats[stat.Identity.CharacterId] = stat;
                    if (partyLeaderIdentity?.CharacterId == stat.Identity.CharacterId)
                        partyLeaderLastSeen = DateTimeOffset.UtcNow;
                    break;
                }
                case GameMessageOpcode.ServerGroupMemberFlagsChanged:
                {
                    PartyMemberFlags flags = PacketCodec.ParseGroupMemberFlags(packet.Body);
                    if (partyLeaderIdentity?.CharacterId == flags.Identity.CharacterId
                        && ((GroupMemberInfoFlags)flags.Flags).HasFlag(GroupMemberInfoFlags.Disconnected))
                        partyLeaderDisconnected = true;
                    break;
                }
                case GameMessageOpcode.ServerGroupRemove:
                {
                    PartyIdentity removed = PacketCodec.ParseGroupRemovedIdentity(packet.Body);
                    partyMembers.Remove(removed.CharacterId);
                    if (partyLeaderIdentity?.CharacterId == removed.CharacterId)
                        partyDismissed = true;
                    break;
                }
                case GameMessageOpcode.ServerGroupLeave:
                    partyDismissed = true;
                    break;
                case GameMessageOpcode.ServerChat when partyMode is CompanionOptions chatCompanion:
                {
                    PartyChat chat = PacketCodec.ParseServerChat(packet.Body);
                    if (chat.Channel == ChatChannelType.Party
                        && string.Equals(chat.FromName, chatCompanion.Leader, StringComparison.OrdinalIgnoreCase))
                    {
                        switch (chat.Text.Trim().ToLowerInvariant())
                        {
                            case "stay":
                                partyHolding = true;
                                log.Info("following stopped: stay");
                                break;
                            case "follow":
                                partyHolding = false;
                                log.Info("following resumed");
                                break;
                            case "dismiss":
                                partyDismissed = true;
                                break;
                        }
                    }
                    break;
                }
                case GameMessageOpcode.ServerSpellGo:
                    ObservePartySpellGo(packet.Body);
                    break;
                case GameMessageOpcode.ServerLootNotify:
                {
                    LootNotification loot = PacketCodec.ParseLootNotify(packet.Body);
                    foreach (LootItemInfo item in loot.Items.Where(item => item.RequiresRoll && !item.Delivered))
                    {
                        await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientLootRollAction,
                            PacketCodec.ClientLootRollPass(loot.OwnerUnitId, item.LootUnitId), cancellationToken);
                        log.Info($"loot roll passed: owner {loot.OwnerUnitId}, loot {item.LootUnitId}");
                    }
                    break;
                }
            }
        }
        catch (Exception exception)
        {
            log.Info($"party packet {packet.Opcode} could not be read: {exception.Message}");
        }
    }

    private async Task<bool> IsPartyBotAccountAsync(string characterName, CancellationToken cancellationToken)
    {
        using var check = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        check.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            bool partyBot = await BotDatabase.IsPartyBotCharacterAsync(options.Database, characterName, check.Token);
            log.Info($"join identity check: character {characterName}, party-bot-account={partyBot}");
            return partyBot;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            log.Info($"join identity check expired after 5 seconds: character {characterName}");
            return false;
        }
    }

    private void ObservePartySpellGo(byte[] body)
    {
        SpellGoInfo go = PacketCodec.ParseSpellGo(body);
        if (!spellCastsByServerId.TryGetValue(go.ServerUniqueId, out (uint CasterId, uint Spell4Id) cast))
            return;

        ulong casterCharacter = entities.Get(cast.CasterId)?.CharacterId ?? 0ul;
        bool casterInGroup = casterCharacter == characterId || partyMembers.ContainsKey(casterCharacter);
        foreach (SpellGoResult result in go.Results)
        {
            ulong targetCharacter = entities.Get(result.TargetId)?.CharacterId ?? 0ul;
            bool targetInGroup = targetCharacter == characterId || partyMembers.ContainsKey(targetCharacter);
            if (cast.CasterId == playerGuid
                && (result.DamageType is DamageType.Heal or DamageType.HealShields)
                && targetInGroup && result.Amount > 0u)
                partyLastHeal = (targetCharacter, result.Amount, cast.Spell4Id);

            if (result.DamageType is not (DamageType.Physical or DamageType.Tech or DamageType.Magic))
                continue;
            if (result.RawDamage == 0u)
                continue;
            if (casterInGroup && entities.Get(result.TargetId) is { Type: EntityType.NonPlayer or EntityType.AiTurret })
            {
                QueuePartyEngagement(result.TargetId, 0ul);
                if (partyLeaderIdentity?.CharacterId == casterCharacter)
                    partyLeaderTarget = result.TargetId;
            }
            else if (targetInGroup && entities.Get(cast.CasterId) is { Type: EntityType.NonPlayer or EntityType.AiTurret })
                QueuePartyEngagement(cast.CasterId, targetCharacter);
        }
    }

    private void QueuePartyEngagement(uint guid, ulong victim)
    {
        if (victim != 0ul)
            partyAttackedMember[guid] = victim;
        if (partyQueuedEngagements.Add(guid))
            partyEngagements.Enqueue(guid);
    }
}
