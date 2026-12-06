using System.Globalization;
using System.Numerics;
using NexusForever.Game.Static.Chat;
using NexusForever.Game.Static.Entity;
using NexusForever.Game.Static.Entity.Movement.Command.State;
using NexusForever.Game.Static.Group;
using NexusForever.Game.Static.Loot;
using NexusForever.Game.Static.Spell;
using NexusForever.Network.Message;

namespace NexusForever.Bot;

internal sealed partial class BotRunner
{
    private const float PartyFollowDistance = 4f;
    private const float PartyCatchUpDistance = 30f;
    private const float PartyLeashDistance = 40f;
    private static readonly TimeSpan PartyMovementInterval = TimeSpan.FromMilliseconds(125);
    private static readonly TimeSpan PartyPacketPollInterval = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan PartyTrailSkipDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan PartyRelocateDelay = TimeSpan.FromSeconds(5);
    private const float PartyHealThreshold = 0.70f;
    private readonly Dictionary<ulong, PartyGroupMember> partyMembers = [];
    private readonly Dictionary<ulong, PartyPosition> partyPositions = [];
    private readonly Dictionary<ulong, DateTimeOffset> partyPositionReceivedAt = [];
    private readonly Dictionary<ulong, PartyMemberStat> partyStats = [];
    private readonly Dictionary<uint, ulong> partyAttackedMember = [];
    private readonly Queue<uint> partyEngagements = [];
    private readonly HashSet<uint> partyQueuedEngagements = [];
    private readonly HashSet<uint> partyKnownSpellBases = [];
    private readonly HashSet<uint> partyRoleSpellBases = [];
    private readonly HashSet<ulong> partyExpectedGroupLeaves = [];
    private ulong partyGroupId;
    private PartyIdentity? partyLeaderIdentity;
    private bool partyLeaderDisconnected;
    private bool partyDismissed;
    private bool partyHolding;
    private bool partyCombatHolding;
    private Vector3? previousLeaderPosition;
    private Vector3? leaderDirection;
    private DateTimeOffset lastJoinRequest = DateTimeOffset.MinValue;
    private int partyDamageSlotCursor;
    private int partyHealSlotCursor;
    private int partyTauntSlotCursor;
    private readonly HashSet<ushort> partyRejectedHealSlots = [];
    private readonly Dictionary<ushort, DateTimeOffset> partyHealSlotRetryAt = [];
    private uint? partyLeaderTarget;
    private (ulong Target, uint Amount, uint SpellId)? partyLastHeal;
    private ulong partyExpectedHealTarget;
    private SpellCastStart? partyLastOwnSpellStart;
    private SpellCastResult? partyLastCastResult;
    private uint? partyActiveCastServerId;
    private uint partyActiveCastSpellId;
    private int partyConsecutiveHealFailures;
    private DateTimeOffset partyNextHealAttempt = DateTimeOffset.MinValue;
    private (uint Before, uint After, DateTimeOffset At)? partySelfHealthRise;
    private bool partyHealProofLogged;
    private ulong partyTankCharacterId;
    private bool partyTankCreatureDamageObserved;
    private bool partyTankReleased;
    private bool partyTankHealerReleased;
    private bool partyTankProofWindowActive;
    private int partyTankProofTankHits;
    private int partyTankProofOtherHits;
    private bool partyHealProofMode;
    private bool partyLeaderCreatureDamageObserved;
    private uint? partyEngagedTarget;
    private bool partyFollowingLogged;
    private DateTimeOffset? partyLeaderRelocateStarted;
    private sealed record LeaderTrailPoint(Vector3 Position, DateTimeOffset ReceivedAt);
    private sealed record TrailDestination(Vector3 Position, int PointIndex);
    private readonly List<LeaderTrailPoint> leaderTrail = [];
    private int partyTrailCursor = -1;
    private DateTimeOffset? partyUnableToProgressSince;
    private DateTimeOffset partyLastTrailSkip = DateTimeOffset.MinValue;
    private Vector3? partyAuthoritativeOwnPosition;
    private DateTimeOffset partyAuthoritativeOwnPositionAt;
    private bool partyMovementSentSinceAuthoritativePosition;
    private float observedLeaderSpeed;
    private uint? lastLeaderCommandTime;
    private Vector3? lastLeaderCommandPosition;
    private Vector3? observedLeaderRotation;
    private bool partyMovementActive;
    private Vector3 partyMovementRotation;
    private DateTimeOffset lastPartyMovementTick = DateTimeOffset.MinValue;
    private float lastPartyMovementSeconds = 0.125f;
    private DateTimeOffset nextPartyCombatMovement = DateTimeOffset.MinValue;
    private DateTimeOffset nextPartyTauntAttempt = DateTimeOffset.MinValue;
    private DateTimeOffset nextPartyMovementLog = DateTimeOffset.MinValue;
    private string partyState = "starting";
    private string partyTerminationReason = "run completed";
    private bool partyMovementProofStarted;
    private bool partyMovementProofStopped;
    private bool partyMovementProofActive;
    private DateTimeOffset partyMovementProofStartedAt;
    private DateTimeOffset partyMovementProofStoppedAt;
    private sealed record RelayedMovement(
        DateTimeOffset ReceivedAt,
        uint ServerTime,
        Vector3 Position,
        Vector3 Velocity,
        StateFlags State);
    private readonly Dictionary<ulong, List<RelayedMovement>> partyObservedMovement = [];

    private async Task<int> RunPartyModeAsync(IPartyModeOptions mode)
    {
        using var wholeRun = new CancellationTokenSource(TimeSpan.FromMinutes(options.MaxMinutes));
        wholeRunToken = wholeRun.Token;
        bool setupComplete = false;
        int exitCode = 2;
        string endReason = "run did not start";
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
                case PartyObserverOptions observer:
                    report.Title = "Party movement observer";
                    await RunPartyObserverAsync(observer, wholeRun.Token);
                    break;
                case ReviewProofOptions proof:
                    report.Title = "Party review focused proofs";
                    await RunReviewProofAsync(proof, wholeRun.Token);
                    break;
            }
            report.Result = "PASS";
            report.Failure = null;
            exitCode = 0;
            endReason = partyMode is CompanionOptions ? partyTerminationReason : "run completed";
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
            endReason = $"failure: {failure}";
        }
        finally
        {
            watchdogStop = true;
            using var cleanupBudget = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            try { await StopKeepAliveAsync(); }
            catch (Exception exception) { log.Info($"keep-alive stop failed: {exception.Message}"); }
            await LeavePartyAsync(cleanupBudget.Token);
            try { await TryCleanupAsync(cleanupBudget.Token); }
            catch (Exception exception) { log.Info($"cleanup failed: {exception.Message}"); }
            if (world is not null)
            {
                try { await world.DisposeAsync(); }
                catch (Exception exception) { log.Info($"world disconnect failed: {exception.Message}"); }
            }
            try { await report.WriteAsync(options.Report); }
            catch (Exception exception) { log.Info($"report write failed: {exception.Message}"); }
            log.Info($"END: {endReason}; exit-code={exitCode}");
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
        if (companion.TargetLevel is uint targetLevel && targetLevel > currentLevel)
        {
            log.Info($"pre-join level sync: own={currentLevel}, target={targetLevel}");
            if (!await RaiseLevelAsync(targetLevel, cancellationToken))
                throw new BotFailureException($"pre-join level sync to {targetLevel} was not confirmed; refusing to join at level {serverLevel?.ToString() ?? "unknown"}");
        }
        partyState = "joining";
        await JoinLeaderAsync(companion.Leader, setupDeadline, cancellationToken);
        partyState = "arriving";
        await SynchroniseWithLeaderAsync(companion.Leader, setupDeadline, cancellationToken);
        await ConfigurePartyActionSetAsync(companion.Role, cancellationToken);
        partyState = "following";
        log.Info($"READY: joined and arrived; leader {companion.Leader}, group {partyGroupId}, size {partyMembers.Count}, role {companion.Role.ToString().ToLowerInvariant()}");
        await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientChat,
            PacketCodec.ClientPartyChat($"party-role:{companion.Role.ToString().ToLowerInvariant()}", chatMessageId++), cancellationToken);
        await DrainWorldPacketsAsync(TimeSpan.FromMilliseconds(250), cancellationToken);

        DateTimeOffset nextFollow = DateTimeOffset.MinValue;
        DateTimeOffset nextHeartbeat = DateTimeOffset.MinValue;
        while (!partyDismissed && !partyLeaderDisconnected)
        {
            if (ControlDismissReason(companion.ControlFile) is string controlReason)
            {
                partyDismissed = true;
                partyTerminationReason = $"supervisor request ({controlReason})";
                break;
            }
            if (botDied)
            {
                partyState = "dead";
                log.Info("died");
                await RecoverPartyDeathAsync(cancellationToken);
                log.Info("returned");
                await SynchroniseWithLeaderAsync(companion.Leader, DateTimeOffset.UtcNow.AddSeconds(60), cancellationToken);
                partyState = "following";
            }

            CheckLeaderPresence();

            // The observer proof isolates follower transport. Ambient creatures near the fixed course must not
            // turn it into a combat/cast-cadence test and leave the companions stationary for half the run.
            uint? target = partyMovementProofActive || partyCombatHolding ? null : SelectPartyTarget(companion.Role);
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
                    nextFollow = DateTimeOffset.UtcNow + PartyMovementInterval;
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
                await TryReadWorldPacketAsync(PartyPacketPollInterval, cancellationToken);
            }
        }

        if (partyLeaderDisconnected)
            partyTerminationReason = "leader logged out";
        else if (partyTerminationReason == "run completed")
            partyTerminationReason = "removed from group or dismissed by leader";
        log.Info($"companion stopping: {partyTerminationReason}");
    }

    private async Task JoinLeaderAsync(string leaderName, DateTimeOffset deadline, CancellationToken cancellationToken)
    {
        while (!HasLeader(leaderName))
        {
            if (DateTimeOffset.UtcNow >= deadline)
                throw new BotFailureException($"join/arrival timeout after 240 seconds: leader {leaderName} never joined this group");
            if (partyGroupId != 0 && partyMembers.Values.All(member => member.Identity.CharacterId == characterId)
                && DateTimeOffset.UtcNow - lastJoinRequest >= TimeSpan.FromSeconds(10))
            {
                ulong soloGroupId = partyGroupId;
                partyExpectedGroupLeaves.Add(soloGroupId);
                await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientGroupLeave,
                    PacketCodec.ClientGroupLeave(soloGroupId), cancellationToken);
                partyGroupId = 0;
                partyMembers.Clear();
                partyPositions.Clear();
                partyPositionReceivedAt.Clear();
                partyStats.Clear();
                log.Info("join retry: left an unaccepted solo request group");
            }
            if (partyGroupId == 0 && DateTimeOffset.UtcNow - lastJoinRequest >= TimeSpan.FromSeconds(10))
            {
                await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientGroupRequestJoin,
                    PacketCodec.ClientGroupRequestJoin(leaderName), cancellationToken);
                lastJoinRequest = DateTimeOffset.UtcNow;
                log.Info($"join requested: {leaderName}");
            }
            await TryReadWorldPacketAsync(TimeSpan.FromSeconds(1), cancellationToken);
        }
        PartyGroupMember leader = partyMembers.Values
            .First(member => string.Equals(member.Name, leaderName, StringComparison.OrdinalIgnoreCase));
        partyLeaderIdentity = leader.Identity;
        partyLeaderDisconnected = ((GroupMemberInfoFlags)leader.Flags).HasFlag(GroupMemberInfoFlags.Disconnected);
        log.Info($"group formed: group {partyGroupId}, leader member {leaderName}, size {partyMembers.Count}");
    }

    private bool HasLeader(string name)
        => partyMembers.Values.Any(member => string.Equals(member.Name, name, StringComparison.OrdinalIgnoreCase));

    private string? PartyTargetLeaderName() => partyMode switch
    {
        CompanionOptions companion => companion.Leader,
        PartyObserverOptions observer => observer.Leader,
        _ => null
    };

    private void CheckLeaderPresence()
    {
        if (partyLeaderIdentity is not PartyIdentity leader || partyLeaderDisconnected
            || !partyMembers.ContainsKey(leader.CharacterId))
            return;

        if (entities.FindPlayer(leader.CharacterId)?.Position is not null)
        {
            partyLeaderRelocateStarted = null;
            return;
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (partyLeaderRelocateStarted is null)
        {
            partyLeaderRelocateStarted = now;
            log.Info("leader left entity view; re-locating from group position");
            return;
        }

        // Group positions are change-driven. A new one is positive location evidence; silence is not absence.
        if (partyPositionReceivedAt.GetValueOrDefault(leader.CharacterId) > partyLeaderRelocateStarted.Value)
        {
            partyLeaderRelocateStarted = now;
            return;
        }

        if (now - partyLeaderRelocateStarted.Value >= TimeSpan.FromSeconds(120))
            throw new BotFailureException("leader unavailable: still listed online in group, but no entity or fresh group position could locate them for 120 seconds");
    }

    private async Task SynchroniseWithLeaderAsync(string leaderName, DateTimeOffset deadline, CancellationToken cancellationToken)
    {
        PartyGroupMember leader = partyMembers.Values.First(member =>
            string.Equals(member.Name, leaderName, StringComparison.OrdinalIgnoreCase));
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

        for (int attempt = 1; attempt <= 3; attempt++)
        {
            PartyPosition location = partyPositions[leader.Identity.CharacterId];
            DateTimeOffset teleportStarted = DateTimeOffset.UtcNow;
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

            if (visibleLeader?.Position is Vector3 leaderPosition)
            {
                float distance = Vector3.Distance(lastPosition, leaderPosition);
                log.Info($"arrival confirmed: source=entity, world={currentWorldId}, own=({lastPosition.X:0.0},{lastPosition.Y:0.0},{lastPosition.Z:0.0}), leader=({leaderPosition.X:0.0},{leaderPosition.Y:0.0},{leaderPosition.Z:0.0}), distance={distance:0.0} m");
                uint freshLevel = visibleLeader.Level ?? leaderLevel;
                log.Info($"level sync after arrival: own={currentLevel}, leader={freshLevel}, source={(visibleLeader.Level is null ? "group fallback (entity level absent)" : "entity")}");
                if (freshLevel > currentLevel)
                    await RaiseLevelAsync(freshLevel, cancellationToken);
                else
                    log.Info($"level sync after arrival complete: own={currentLevel}, leader={freshLevel}");
                return;
            }
            log.Info($"arrival check {attempt}/3: leader entity not present after world entry; waiting for a fresh group position");
            if (attempt < 3)
            {
                DateTimeOffset freshDeadline = DateTimeOffset.UtcNow.AddSeconds(10) < deadline
                    ? DateTimeOffset.UtcNow.AddSeconds(10)
                    : deadline;
                while (partyPositionReceivedAt.GetValueOrDefault(leader.Identity.CharacterId) <= teleportStarted
                    && DateTimeOffset.UtcNow < freshDeadline)
                    await TryReadWorldPacketAsync(TimeSpan.FromSeconds(1), cancellationToken);
                if (partyPositionReceivedAt.GetValueOrDefault(leader.Identity.CharacterId) <= teleportStarted)
                    throw new BotFailureException($"join/arrival timeout: leader entity was absent after teleport {attempt}, and no fresh group position arrived for a retry");
            }
        }
        throw new BotFailureException("join/arrival timeout: three teleports completed, but the leader entity never appeared after world entry");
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
        if (visiblePosition is Vector3 visible)
            AddLeaderTrailPoint(visible);
        if (previousLeaderPosition is Vector3 previous)
        {
            Vector3 delta = position - previous;
            delta.Y = 0f;
            if (delta.LengthSquared() > 0.25f)
                leaderDirection = Vector3.Normalize(delta);
        }
        previousLeaderPosition = position;
        Vector3 direction = leaderDirection ?? Vector3.UnitZ;
        float distance = Vector3.Distance(lastPosition, position);
        bool differentWorld = currentWorldId != leaderWorld;
        if (differentWorld || forceCatchUp || distance > PartyCatchUpDistance)
        {
            PartyGroupMember member = partyMembers[leader.CharacterId];
            string reason = differentWorld ? "leader entered another world"
                : forceCatchUp ? "catch-up requested"
                : $"leader distance {distance:0.0} m exceeded {PartyCatchUpDistance:0} m";
            await RelocateNextToLeaderAsync(member, leaderWorld, position, reason, cancellationToken);
            partyFollowingLogged = true;
            return;
        }

        TrailDestination trailDestination = FindTrailDestination(position, direction);
        float destinationDistance = Vector3.Distance(lastPosition, trailDestination.Position);
        if (destinationDistance <= 0.15f)
        {
            await StopPartyMovementAsync(cancellationToken, observedLeaderRotation ?? RotationFor(direction));
            return;
        }

        float speed = FollowSpeed(distance, destinationDistance);
        int cursorBefore = partyTrailCursor;
        Vector3 next = AdvanceAlongLeaderTrail(lastPosition, trailDestination, MovementStep(speed));
        bool progressed = partyTrailCursor > cursorBefore
            || Vector3.Distance(next, trailDestination.Position) + 0.05f < destinationDistance;
        DateTimeOffset now = DateTimeOffset.UtcNow;
        // Outgoing points cannot prove progress: a refused/corrected move can predict progress on every
        // tick while the entity remains at the same server position. The server echoes accepted movement
        // to headless bots, and that authoritative entity command alone clears this timer.
        if (!progressed)
            partyUnableToProgressSince ??= now;
        if (partyMovementActive
            && partyMovementSentSinceAuthoritativePosition
            && now - partyAuthoritativeOwnPositionAt >= PartyTrailSkipDelay)
            partyUnableToProgressSince ??= partyAuthoritativeOwnPositionAt;

        if (partyUnableToProgressSince is DateTimeOffset unableSince
            && now - unableSince >= PartyRelocateDelay)
        {
            PartyGroupMember member = partyMembers[leader.CharacterId];
            await RelocateNextToLeaderAsync(member, leaderWorld, position,
                $"no progress toward trail for {(now - unableSince).TotalSeconds:0.0} s", cancellationToken);
            return;
        }
        if (partyUnableToProgressSince is DateTimeOffset stuckSince
            && now - stuckSince >= PartyTrailSkipDelay
            && now - partyLastTrailSkip >= PartyTrailSkipDelay)
            SkipAheadOnLeaderTrail(trailDestination, now - stuckSince);

        bool arrived = Vector3.DistanceSquared(next, trailDestination.Position) <= 0.0001f;
        await SendPartyMovementAsync(next, speed, distance, cancellationToken, stopAtDestination: arrived);
        if (!partyFollowingLogged)
        {
            log.Info("following");
            partyFollowingLogged = true;
        }
    }

    private void ObservePartyEntityCreate(TrackedEntity entity)
    {
        if (partyLeaderIdentity is PartyIdentity leader
            && entity.CharacterId == leader.CharacterId
            && entity.Position is Vector3 position)
        {
            observedLeaderRotation = entity.Rotation;
            AddLeaderTrailPoint(position);
        }
    }

    private void ObservePartyEntityCommands(DecodedEntityCommandPacket commands, TrackedEntity? entity)
    {
        if (partyMode is PartyObserverOptions
            && partyMovementProofStarted
            && !partyMovementProofStopped
            && entity?.CharacterId is ulong observedCharacterId
            && observedCharacterId != characterId
            && observedCharacterId != partyLeaderIdentity?.CharacterId
            && partyMembers.ContainsKey(observedCharacterId)
            && commands.Position is Vector3 observedPosition)
        {
            if (!partyObservedMovement.TryGetValue(observedCharacterId, out List<RelayedMovement>? samples))
            {
                samples = [];
                partyObservedMovement[observedCharacterId] = samples;
            }
            samples.Add(new RelayedMovement(
                DateTimeOffset.UtcNow,
                commands.Time,
                observedPosition,
                commands.Velocity ?? Vector3.Zero,
                commands.State ?? StateFlags.None));
            log.Debug(FormattableString.Invariant(
                $"PARTY OBSERVER update name={entity.Name ?? observedCharacterId.ToString(CultureInfo.InvariantCulture)} time={commands.Time} position=({observedPosition.X:R},{observedPosition.Y:R},{observedPosition.Z:R}) velocity=({(commands.Velocity ?? Vector3.Zero).X:R},{(commands.Velocity ?? Vector3.Zero).Y:R},{(commands.Velocity ?? Vector3.Zero).Z:R}) move=({(commands.Move ?? Vector3.Zero).X:R},{(commands.Move ?? Vector3.Zero).Y:R},{(commands.Move ?? Vector3.Zero).Z:R}) state={commands.State?.ToString() ?? "missing"} mode={commands.Mode?.ToString() ?? "missing"}"));
        }

        if (partyLeaderIdentity is not PartyIdentity leader || entity?.CharacterId != leader.CharacterId)
            return;
        if (commands.Rotation is Vector3 rotation)
            observedLeaderRotation = rotation;
        bool commandVelocityObserved = false;
        if (commands.Velocity is Vector3 velocity)
        {
            commandVelocityObserved = true;
            float speed = velocity.Length();
            if (float.IsFinite(speed) && speed <= 25f)
                observedLeaderSpeed = speed >= 0.5f ? speed : 0f;
        }
        if (commands.Position is Vector3 position)
        {
            if (!commandVelocityObserved
                && lastLeaderCommandTime is uint previousTime
                && lastLeaderCommandPosition is Vector3 previousPosition)
            {
                uint elapsedMs = unchecked(commands.Time - previousTime);
                if (elapsedMs is >= 20u and <= 5000u)
                {
                    float speed = Vector3.Distance(previousPosition, position) * 1000f / elapsedMs;
                    if (float.IsFinite(speed) && speed is >= 0.5f and <= 25f)
                        UpdateFallbackLeaderSpeed(speed);
                }
            }
            lastLeaderCommandTime = commands.Time;
            lastLeaderCommandPosition = position;
            AddLeaderTrailPoint(position);
        }
    }

    private void AddLeaderTrailPoint(Vector3 position)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (leaderTrail.Count > 0)
        {
            LeaderTrailPoint previous = leaderTrail[^1];
            float distance = Vector3.Distance(previous.Position, position);
            if (distance > PartyCatchUpDistance)
                ResetLeaderTrail();
            else
            {
                if (distance < 0.1f)
                    return;
            }
        }
        leaderTrail.Add(new LeaderTrailPoint(position, now));
        if (leaderTrail.Count > 512)
        {
            int remove = leaderTrail.Count - 512;
            leaderTrail.RemoveRange(0, remove);
            partyTrailCursor = Math.Max(-1, partyTrailCursor - remove);
        }
    }

    private void UpdateFallbackLeaderSpeed(float sample)
    {
        // If an older client omits velocity and position/time is the fallback, smoothing prevents the
        // server's alternating relay batches from becoming 6/10 m/s follower speed jerks.
        observedLeaderSpeed = observedLeaderSpeed <= 0f
            ? sample
            : observedLeaderSpeed + (sample - observedLeaderSpeed) * 0.25f;
    }

    private TrailDestination FindTrailDestination(Vector3 leaderPosition, Vector3 fallbackDirection)
    {
        if (leaderTrail.Count < 2)
        {
            Vector3 fallback = leaderPosition - fallbackDirection * PartyFollowDistance;
            fallback.Y = leaderPosition.Y;
            return new TrailDestination(fallback, -1);
        }

        float remaining = PartyFollowDistance;
        for (int i = leaderTrail.Count - 1; i > 0; i--)
        {
            Vector3 current = leaderTrail[i].Position;
            Vector3 previous = leaderTrail[i - 1].Position;
            float segment = Vector3.Distance(current, previous);
            if (segment >= remaining && segment > 0f)
                return new TrailDestination(Vector3.Lerp(current, previous, remaining / segment), i);
            remaining -= segment;
        }
        return new TrailDestination(leaderTrail[0].Position, 0);
    }

    private Vector3 AdvanceAlongLeaderTrail(Vector3 current, TrailDestination destination, float allowance)
    {
        if (leaderTrail.Count < 2 || destination.PointIndex < 0)
            return AdvanceStraight(current, destination.Position, allowance);

        // The cursor is monotonic. Picking the nearest point from the whole history on every tick makes an
        // out-and-back or crossing trail jump to its older branch and oscillate forever at the intersection.
        if (partyTrailCursor < 0)
            partyTrailCursor = Enumerable.Range(0, destination.PointIndex + 1)
                .MinBy(index => Vector3.DistanceSquared(current, leaderTrail[index].Position));
        partyTrailCursor = Math.Min(partyTrailCursor, destination.PointIndex);
        if (partyTrailCursor >= destination.PointIndex)
            return AdvanceStraight(current, destination.Position, allowance);

        Vector3 result = current;
        // The destination is part-way along segment [PointIndex - 1, PointIndex]. Walk only through the
        // complete points before that segment, then to the interpolated destination. The old <= bound first
        // overshot to PointIndex and then reversed by PartyFollowDistance on every tick.
        for (int i = partyTrailCursor + 1; i < destination.PointIndex && allowance > 0f; i++)
        {
            float before = allowance;
            result = ConsumeMovement(result, leaderTrail[i].Position, ref allowance);
            if (allowance > 0f || Vector3.DistanceSquared(result, leaderTrail[i].Position) <= 0.0001f)
                partyTrailCursor = i;
            if (allowance == before)
                break;
        }
        if (allowance > 0f)
            result = ConsumeMovement(result, destination.Position, ref allowance);
        return result;
    }

    private void SkipAheadOnLeaderTrail(TrailDestination destination, TimeSpan stuckFor)
    {
        int oldCursor = partyTrailCursor;
        int lastCompletePoint = destination.PointIndex - 1;
        if (lastCompletePoint > partyTrailCursor)
        {
            int first = Math.Max(0, partyTrailCursor + 1);
            int nearestForward = Enumerable.Range(first, lastCompletePoint - first + 1)
                .MinBy(index => Vector3.DistanceSquared(lastPosition, leaderTrail[index].Position));
            partyTrailCursor = Math.Max(first, nearestForward);
        }
        partyLastTrailSkip = DateTimeOffset.UtcNow;
        Vector3 nextPoint = partyTrailCursor + 1 < destination.PointIndex
            ? leaderTrail[partyTrailCursor + 1].Position
            : destination.Position;
        log.Info(FormattableString.Invariant(
            $"following: no progress for {stuckFor.TotalSeconds:0.0} s; skipped trail cursor {oldCursor}->{partyTrailCursor}, next=({nextPoint.X:0.00},{nextPoint.Y:0.00},{nextPoint.Z:0.00}), vertical-difference={MathF.Abs(nextPoint.Y - lastPosition.Y):0.00} m"));
    }

    private async Task RelocateNextToLeaderAsync(
        PartyGroupMember leader,
        ushort leaderWorld,
        Vector3 leaderPosition,
        string reason,
        CancellationToken cancellationToken)
    {
        Vector3 before = lastPosition;
        Vector3 side = leaderDirection is Vector3 travel
            ? Vector3.Normalize(new Vector3(-travel.Z, 0f, travel.X))
            : Vector3.UnitX;
        Vector3 destination = leaderPosition + side * PartyFollowDistance;
        destination.Y = leaderPosition.Y;
        log.Info(FormattableString.Invariant(
            $"following: relocating next to leader ({reason}); own=({before.X:0.00},{before.Y:0.00},{before.Z:0.00}), leader=({leaderPosition.X:0.00},{leaderPosition.Y:0.00},{leaderPosition.Z:0.00}), destination=({destination.X:0.00},{destination.Y:0.00},{destination.Z:0.00})"));
        await StopPartyMovementAsync(cancellationToken);
        string command = string.Create(CultureInfo.InvariantCulture,
            $"!tele coordinates {destination.X:R} {destination.Y:R} {destination.Z:R} {leaderWorld}");
        await SendTeleportAsync(command, includeWorld: true, cancellationToken);
        await WaitForPartyWorldEntryAsync(DateTimeOffset.UtcNow.AddSeconds(30), "follower relocation", cancellationToken);
        ResetLeaderTrail();
        AddLeaderTrailPoint(leaderPosition);
        float arrivedDistance = LeaderDistance() ?? Vector3.Distance(lastPosition, leaderPosition);
        log.Info($"following: relocation complete; leader-distance={arrivedDistance:0.0} m");
    }

    private void ResetLeaderTrail()
    {
        leaderTrail.Clear();
        partyTrailCursor = -1;
        partyUnableToProgressSince = null;
        partyLastTrailSkip = DateTimeOffset.MinValue;
        partyAuthoritativeOwnPosition = lastPosition;
        partyAuthoritativeOwnPositionAt = DateTimeOffset.UtcNow;
        partyMovementSentSinceAuthoritativePosition = false;
    }

    private void ObservePartyOwnAuthoritativePosition(Vector3 position)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (partyAuthoritativeOwnPosition is Vector3 previous
            && partyMovementActive
            && partyMovementSentSinceAuthoritativePosition)
        {
            // The trail cursor is monotonic, so accepted displacement is forward progress. Comparing
            // positions directly also remains valid while the trail destination changes around a turn.
            if (Vector3.Distance(position, previous) > 0.05f)
                partyUnableToProgressSince = null;
            else
                partyUnableToProgressSince ??= partyAuthoritativeOwnPositionAt;
        }

        partyAuthoritativeOwnPosition = position;
        partyAuthoritativeOwnPositionAt = now;
        partyMovementSentSinceAuthoritativePosition = false;
    }

    private static Vector3 AdvanceStraight(Vector3 current, Vector3 destination, float allowance)
    {
        float distance = Vector3.Distance(current, destination);
        return distance <= allowance || distance <= 0f
            ? destination
            : Vector3.Lerp(current, destination, allowance / distance);
    }

    private static Vector3 ConsumeMovement(Vector3 current, Vector3 destination, ref float allowance)
    {
        float distance = Vector3.Distance(current, destination);
        if (distance <= allowance)
        {
            allowance -= distance;
            return destination;
        }
        Vector3 result = Vector3.Lerp(current, destination, allowance / distance);
        allowance = 0f;
        return result;
    }

    private float FollowSpeed(float leaderDistance, float destinationDistance)
    {
        float speed = observedLeaderSpeed is >= 2f and <= 25f ? observedLeaderSpeed : 8f;
        if (leaderDistance > 15f)
            speed = MathF.Min(25f, MathF.Max(12f, speed * 1.5f));
        if (destinationDistance < 1f)
            speed = MathF.Min(speed, 3f);
        return speed;
    }

    private float MovementStep(float speed)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        float elapsedSeconds = lastPartyMovementTick == DateTimeOffset.MinValue
            ? (float)PartyMovementInterval.TotalSeconds
            : Math.Max((float)(now - lastPartyMovementTick).TotalSeconds, 0.025f);
        lastPartyMovementTick = now;
        lastPartyMovementSeconds = elapsedSeconds;
        return speed * Math.Min(elapsedSeconds, 0.25f);
    }

    private async Task SendPartyMovementAsync(
        Vector3 next,
        float speed,
        float leaderDistance,
        CancellationToken cancellationToken,
        bool stopAtDestination = false)
    {
        Vector3 delta = next - lastPosition;
        float length = delta.Length();
        if (length <= 0.001f)
            return;
        Vector3 direction = delta / length;
        float measuredSpeed = length / lastPartyMovementSeconds;
        // A real locomotion packet reports the commanded run speed, not the shorter chord through a curved
        // path segment. Never under-report the velocity observers use for interpolation; retain the measured
        // displacement speed when a delayed tick legitimately catches up faster than the requested pace.
        float reportedSpeed = stopAtDestination ? measuredSpeed : MathF.Max(speed, measuredSpeed);
        partyMovementRotation = RotationFor(direction);
        await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientEntityCommand,
            PacketCodec.ClientPlayerMovement(next, direction * reportedSpeed, direction, partyMovementRotation,
                StateFlags.Velocity | StateFlags.Move | StateFlags.Unknown100), cancellationToken);
        lastPosition = next;
        partyMovementActive = true;
        partyMovementSentSinceAuthoritativePosition = true;
        if (DateTimeOffset.UtcNow >= nextPartyMovementLog)
        {
            log.Debug(FormattableString.Invariant(
                $"party move: own=({next.X:0.00},{next.Y:0.00},{next.Z:0.00}) speed={reportedSpeed:0.0} measured-speed={measuredSpeed:0.0} heading={partyMovementRotation.X:0.000} trail={leaderTrail.Count} leader-distance={leaderDistance:0.0}"));
            nextPartyMovementLog = DateTimeOffset.UtcNow.AddSeconds(1);
        }
    }

    private async Task StopPartyMovementAsync(CancellationToken cancellationToken, Vector3? facing = null)
    {
        if (!partyMovementActive)
        {
            ResetPartyProgressWatchdog();
            return;
        }
        partyMovementRotation = facing ?? partyMovementRotation;
        await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientEntityCommand,
            PacketCodec.ClientPlayerMovement(lastPosition, Vector3.Zero, Vector3.Zero, partyMovementRotation, StateFlags.None), cancellationToken);
        partyMovementActive = false;
        lastPartyMovementTick = DateTimeOffset.MinValue;
        lastPartyMovementSeconds = (float)PartyMovementInterval.TotalSeconds;
        ResetPartyProgressWatchdog();
    }

    private void ResetPartyProgressWatchdog()
    {
        partyUnableToProgressSince = null;
        partyAuthoritativeOwnPosition = lastPosition;
        partyAuthoritativeOwnPositionAt = DateTimeOffset.UtcNow;
        partyMovementSentSinceAuthoritativePosition = false;
    }

    private static Vector3 RotationFor(Vector3 direction)
        => new(MathF.Atan2(-direction.X, -direction.Z), 0f, 0f);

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
            ? candidates.OrderBy(guid => TankTargetPriority(partyAttackedMember.GetValueOrDefault(guid)))
                .ThenBy(guid => WeaknessOfVictim(partyAttackedMember.GetValueOrDefault(guid)))
                .ThenBy(guid => entities.Get(guid)?.Health ?? uint.MaxValue)
                .First()
            : candidates.OrderBy(guid => entities.Get(guid)?.Health ?? uint.MaxValue).First();
        return selected;
    }

    private int TankTargetPriority(ulong attackedCharacterId)
        => attackedCharacterId == 0ul ? 2 : attackedCharacterId == characterId ? 1 : 0;

    private float WeaknessOfVictim(ulong characterId)
    {
        if (characterId == 0ul)
            return 1f;
        if (characterId == this.characterId && currentHealth is uint ownHealth && currentMaxHealth is uint ownMax && ownMax > 0u)
            return (float)ownHealth / ownMax;
        if (entities.FindPlayer(characterId) is { Health: uint visibleHealth, MaxHealth: uint visibleMax } && visibleMax > 0u)
            return (float)visibleHealth / visibleMax;
        return partyStats.TryGetValue(characterId, out PartyMemberStat? stat) && stat.MaxHealth > 0f
            ? stat.Health / stat.MaxHealth
            : 1f;
    }

    private bool WithinLeaderLeash(TrackedEntity entity)
    {
        if (entity.Position is not Vector3 position)
            return false;
        if (partyMode is LeaderStandinOptions)
            return Vector3.Distance(position, lastPosition) <= 100f;
        if (partyLeaderIdentity is not PartyIdentity leader)
            return false;
        Vector3? leaderPosition = entities.FindPlayer(leader.CharacterId)?.Position;
        if (leaderPosition is null && partyPositions.TryGetValue(leader.CharacterId, out PartyPosition? update))
            leaderPosition = update.Position;
        return leaderPosition is Vector3 visibleOrGroupPosition
            && Vector3.Distance(position, visibleOrGroupPosition) <= PartyLeashDistance;
    }

    private async Task PartyCombatTickAsync(CompanionRole role, uint targetGuid, CancellationToken cancellationToken)
    {
        if (role == CompanionRole.Healer
            && FindWeakestInjuredMember() is (ulong injuredCharacterId, uint unitGuid)
            && (partyHealProofMode || DateTimeOffset.UtcNow >= partyNextHealAttempt)
            && PartySlots(role, healing: true).Length > 0)
        {
            (ushort Slot, uint SpellBase)? healSlot = SelectPartySlot(role, healing: true, preferTaunt: false);
            if (healSlot is null)
                return;
            Vector3? injuredPosition = injuredCharacterId == characterId
                ? lastPosition
                : entities.Get(unitGuid)?.Position;
            float healRange = RequireGameData().HealthHealingRange(healSlot.Value.SpellBase);
            if (injuredPosition is Vector3 allyPosition && healRange > 0f
                && Vector3.Distance(lastPosition, allyPosition) > MathF.Max(2f, healRange - 1f))
            {
                await MoveWithinHealRangeAsync(allyPosition, healRange, cancellationToken);
                return;
            }
            Vector3? healFacing = injuredPosition is Vector3 facePosition
                && Vector3.DistanceSquared(facePosition, lastPosition) > 0.001f
                    ? RotationFor(Vector3.Normalize(facePosition - lastPosition))
                    : null;
            await StopPartyMovementAsync(cancellationToken, healFacing);
            if (injuredPosition is Vector3 healTargetPosition)
                await FacePartyTargetAsync(healTargetPosition, cancellationToken);
            if (!await PreparePartyCastForHealAsync(cancellationToken))
                return;
            await CastPartySlotAsync(role, unitGuid, injuredCharacterId, healing: true, cancellationToken,
                selectedSlot: healSlot);
            return;
        }
        if (partyHealProofMode)
        {
            await TryReadWorldPacketAsync(PartyPacketPollInterval, cancellationToken);
            return;
        }

        TrackedEntity? target = entities.Get(targetGuid);
        if (target?.Position is not Vector3 targetPosition || !WithinLeaderLeash(target))
            return;
        if (role == CompanionRole.Healer)
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            if (now < nextPartyCombatMovement)
            {
                TimeSpan untilMovement = nextPartyCombatMovement - now;
                await TryReadWorldPacketAsync(untilMovement < PartyPacketPollInterval ? untilMovement : PartyPacketPollInterval, cancellationToken);
                return;
            }
            await FollowLeaderAsync(cancellationToken);
            nextPartyCombatMovement = DateTimeOffset.UtcNow + PartyMovementInterval;
            // Keep emitting the follow run before a facing/cast command deliberately stops it.
            if (partyMovementActive)
            {
                await TryReadWorldPacketAsync(PartyPacketPollInterval, cancellationToken);
                return;
            }
        }
        else
        {
            float desired = role == CompanionRole.Tank ? 2f : 3f;
            Vector3 away = lastPosition - targetPosition;
            away.Y = 0f;
            if (away.LengthSquared() < 0.1f)
                away = Vector3.UnitX;
            Vector3 combatPosition = targetPosition + Vector3.Normalize(away) * desired;
            combatPosition.Y = targetPosition.Y;
            float distanceToPosition = Vector3.Distance(lastPosition, combatPosition);
            if (distanceToPosition > 0.3f)
            {
                DateTimeOffset now = DateTimeOffset.UtcNow;
                if (now < nextPartyCombatMovement)
                {
                    TimeSpan untilMovement = nextPartyCombatMovement - now;
                    await TryReadWorldPacketAsync(untilMovement < PartyPacketPollInterval ? untilMovement : PartyPacketPollInterval, cancellationToken);
                    return;
                }
                float speed = distanceToPosition > 15f ? 12f : 8f;
                if (distanceToPosition < 1f)
                    speed = 3f;
                Vector3 next = AdvanceStraight(lastPosition, combatPosition, MovementStep(speed));
                // Both endpoints are reported ground heights; interpolation prevents a melee approach from snapping vertically.
                bool arrived = Vector3.DistanceSquared(next, combatPosition) <= 0.0001f;
                await SendPartyMovementAsync(next, speed, LeaderDistance() ?? 0f, cancellationToken, stopAtDestination: arrived);
                nextPartyCombatMovement = DateTimeOffset.UtcNow + PartyMovementInterval;
                return;
            }
            else
                await StopPartyMovementAsync(cancellationToken, RotationFor(Vector3.Normalize(targetPosition - lastPosition)));
        }
        if (partyEngagedTarget != targetGuid)
        {
            partyEngagedTarget = targetGuid;
            partyFollowingLogged = false;
            log.Info($"engaged target {targetGuid} creature {target.CreatureId?.ToString() ?? "?"}");
        }
        await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientEntitySelect,
            PacketCodec.ClientEntitySelect(targetGuid), cancellationToken);
        await FacePartyTargetAsync(targetPosition, cancellationToken);
        bool preferTaunt = role == CompanionRole.Tank
            && partyAttackedMember.TryGetValue(targetGuid, out ulong attackedMember)
            && attackedMember != 0ul
            && attackedMember != characterId
            && DateTimeOffset.UtcNow >= nextPartyTauntAttempt;
        await CastPartySlotAsync(role, targetGuid, 0ul, healing: false, cancellationToken, preferTaunt);
        if (preferTaunt)
            nextPartyTauntAttempt = DateTimeOffset.UtcNow.AddSeconds(5);
    }

    private async Task MoveWithinHealRangeAsync(Vector3 targetPosition, float healRange, CancellationToken cancellationToken)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (now < nextPartyCombatMovement)
        {
            TimeSpan remaining = nextPartyCombatMovement - now;
            await TryReadWorldPacketAsync(remaining < PartyPacketPollInterval ? remaining : PartyPacketPollInterval, cancellationToken);
            return;
        }

        Vector3 away = lastPosition - targetPosition;
        if (away.LengthSquared() < 0.01f)
            away = Vector3.UnitX;
        float desiredDistance = MathF.Max(2f, healRange - 2f);
        Vector3 destination = targetPosition + Vector3.Normalize(away) * desiredDistance;
        float distance = Vector3.Distance(lastPosition, destination);
        float speed = distance > 15f ? 12f : distance < 1f ? 3f : 8f;
        Vector3 next = AdvanceStraight(lastPosition, destination, MovementStep(speed));
        bool arrived = Vector3.DistanceSquared(next, destination) <= 0.0001f;
        await SendPartyMovementAsync(next, speed, LeaderDistance() ?? 0f, cancellationToken, stopAtDestination: arrived);
        nextPartyCombatMovement = DateTimeOffset.UtcNow + PartyMovementInterval;
    }

    private async Task FacePartyTargetAsync(Vector3 targetPosition, CancellationToken cancellationToken)
    {
        Vector3 direction = targetPosition - lastPosition;
        if (direction.LengthSquared() < 0.001f)
            return;
        direction = Vector3.Normalize(direction);
        partyMovementRotation = RotationFor(direction);
        await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientEntityCommand,
            PacketCodec.ClientPlayerMovement(lastPosition, Vector3.Zero, Vector3.Zero, partyMovementRotation, StateFlags.None), cancellationToken);
        partyMovementActive = false;
        lastPartyMovementTick = DateTimeOffset.MinValue;
        lastPartyMovementSeconds = (float)PartyMovementInterval.TotalSeconds;
        ResetPartyProgressWatchdog();
    }

    private (ulong CharacterId, uint UnitGuid)? FindWeakestInjuredMember()
    {
        var candidates = new List<(ulong CharacterId, float Ratio)>();
        foreach (ulong memberId in partyMembers.Keys.Append(characterId).Distinct())
        {
            if (memberId == characterId && currentHealth is uint ownHealth && currentMaxHealth is uint ownMax && ownMax > 0u)
            {
                if (ownHealth > 0u)
                    candidates.Add((memberId, (float)ownHealth / ownMax));
                continue;
            }

            // Entity health updates are the freshest server view while a group member is visible. Group stat
            // packets remain the fallback for members outside the companion's interest set.
            TrackedEntity? player = entities.FindPlayer(memberId);
            if (player?.Health is uint visibleHealth && player.MaxHealth is uint visibleMax && visibleMax > 0u)
            {
                if (visibleHealth > 0u)
                    candidates.Add((memberId, (float)visibleHealth / visibleMax));
                continue;
            }
            if (partyStats.TryGetValue(memberId, out PartyMemberStat? stat) && stat.Health > 0f && stat.MaxHealth > 0f)
                candidates.Add((memberId, stat.Health / stat.MaxHealth));
        }

        ulong leaderId = partyLeaderIdentity?.CharacterId ?? characterId;
        foreach ((ulong memberId, float ratio) in candidates
            .Where(candidate => candidate.Ratio < PartyHealThreshold)
            .OrderBy(candidate => candidate.Ratio)
            .ThenBy(candidate => candidate.CharacterId == leaderId ? 0 : 1))
        {
            TrackedEntity? player = memberId == characterId ? null : entities.FindPlayer(memberId);
            if (memberId == characterId)
                return (memberId, playerGuid);
            if (player is not null)
                return (memberId, player.Guid);
        }
        return null;
    }

    private async Task CastPartySlotAsync(
        CompanionRole role,
        uint targetGuid,
        ulong healingCharacterId,
        bool healing,
        CancellationToken cancellationToken,
        bool preferTaunt = false,
        (ushort Slot, uint SpellBase)? selectedSlot = null)
    {
        selectedSlot ??= SelectPartySlot(role, healing, preferTaunt);
        if (selectedSlot is null)
            return;
        (ushort slot, uint spellBase) = selectedSlot.Value;
        partyLastHeal = null;
        partyExpectedHealTarget = healing ? healingCharacterId : 0ul;
        partyLastOwnSpellStart = null;
        partyLastCastResult = null;
        uint unique = spellCastId++;
        await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientCastSpell,
            PacketCodec.ClientCastSpell(unique, slot, targetGuid), cancellationToken);
        // A long blind drain stops the 8 Hz combat/follow loop and makes observers see the companion freeze.
        // Starts/refusals and instant heal results arrive promptly; cast-time heals remain tracked independently.
        await DrainWorldPacketsAsync(TimeSpan.FromMilliseconds(healing ? 500 : 250), cancellationToken);
        string purpose = healing ? "heal" : preferTaunt ? "taunt" : "damage";
        if (partyLastCastResult is SpellCastResult refusal)
            log.Info($"party cast attempt: purpose={purpose}, client={unique}, slot={slot}, base={spellBase}, target={targetGuid}, spell={refusal.Spell4Id}, result={refusal.Result}, focus={currentFocus?.ToString("0") ?? "not-sent"}, class-resource={currentResource1?.ToString("0") ?? "not-sent"}");
        else if (partyLastOwnSpellStart is SpellCastStart accepted)
            log.Info($"party cast attempt: purpose={purpose}, client={unique}, slot={slot}, base={spellBase}, target={targetGuid}, spell={accepted.Spell4Id}, server-cast={accepted.ServerUniqueId}, result=started");
        else
            log.Info($"party cast attempt: purpose={purpose}, client={unique}, slot={slot}, base={spellBase}, target={targetGuid}, result=no-start-or-refusal-observed");
        bool healedExpectedTarget = healing && partyLastHeal is { } observedHeal
            && (healingCharacterId == 0 || observedHeal.Target == healingCharacterId);
        if (healedExpectedTarget && partyLastHeal is { } heal)
        {
            string name = partyMembers.GetValueOrDefault(heal.Target)?.Name ?? report.CharacterName;
            log.Info($"healed {name} for {heal.Amount} with Spell4 {heal.SpellId}");
        }
        if (healing)
        {
            if (healedExpectedTarget)
            {
                partyConsecutiveHealFailures = 0;
                partyNextHealAttempt = DateTimeOffset.MinValue;
            }
            else
            {
                if (partyLastOwnSpellStart is SpellCastStart accepted
                    && RequireGameData().IsBlockingCast(accepted.Spell4Id))
                {
                    partyNextHealAttempt = DateTimeOffset.UtcNow.AddMilliseconds(250);
                    log.Info($"heal rotation: cast-time heal {accepted.Spell4Id} started; awaiting its result without failure backoff");
                    return;
                }
                if (partyLastCastResult is SpellCastResult { Result: CastResult.PrereqCasterCast })
                {
                    partyRejectedHealSlots.Add(slot);
                    log.Info($"heal rotation: disabled unusable slot {slot}, base {spellBase}, after PrereqCasterCast; trying another heal without global backoff");
                    partyNextHealAttempt = DateTimeOffset.MinValue;
                    return;
                }
                if (partyLastCastResult is SpellCastResult { Result: CastResult.SpellCooldown or CastResult.SpellGlobalCooldown } cooldown)
                {
                    uint cooldownMs = cooldown.Result == CastResult.SpellCooldown
                        ? Math.Max(500u, RequireGameData().GetSpellCooldownMs(cooldown.Spell4Id))
                        : 500u;
                    partyHealSlotRetryAt[slot] = DateTimeOffset.UtcNow.AddMilliseconds(cooldownMs);
                    log.Info($"heal rotation: slot {slot}, base {spellBase}, is {cooldown.Result}; trying another heal without global backoff (retry in {cooldownMs}ms)");
                    partyNextHealAttempt = DateTimeOffset.MinValue;
                    return;
                }
                partyConsecutiveHealFailures++;
                if (!partyHealProofMode)
                {
                    int backoffSeconds = Math.Min(5, partyConsecutiveHealFailures);
                    partyNextHealAttempt = DateTimeOffset.UtcNow.AddSeconds(backoffSeconds);
                    log.Info($"heal retry backoff: no effective heal observed; damage fallback for {backoffSeconds}s (consecutive failures {partyConsecutiveHealFailures})");
                }
            }
        }
    }

    private (ushort Slot, uint SpellBase)? SelectPartySlot(CompanionRole role, bool healing, bool preferTaunt)
    {
        ushort[] slots = PartySlots(role, healing, preferTaunt);
        if (healing)
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            foreach (ushort expired in partyHealSlotRetryAt.Where(pair => pair.Value <= now).Select(pair => pair.Key).ToArray())
                partyHealSlotRetryAt.Remove(expired);
            slots = slots.Where(slot => !partyRejectedHealSlots.Contains(slot) && !partyHealSlotRetryAt.ContainsKey(slot)).ToArray();
        }
        if (slots.Length == 0)
            return null;

        int cursor = healing ? partyHealSlotCursor++ : preferTaunt ? partyTauntSlotCursor++ : partyDamageSlotCursor++;
        ushort slot = slots[(int)((uint)cursor % (uint)slots.Length)];
        uint spellBase = inventory.Values.FirstOrDefault(item =>
            item.Location == InventoryLocation.Ability && item.BagIndex == slot)?.ItemId ?? 0u;
        return (slot, spellBase);
    }

    private async Task<bool> PreparePartyCastForHealAsync(CancellationToken cancellationToken)
    {
        if (partyActiveCastServerId is not uint serverUniqueId)
            return true;
        uint spellId = partyActiveCastSpellId;
        if (RequireGameData().IsHealingSpell(spellId))
        {
            log.Info($"heal sequencing: waiting for active heal server cast {serverUniqueId}, {RequireGameData().DescribeSpell(spellId)}");
            await DrainWorldPacketsAsync(TimeSpan.FromMilliseconds(500), cancellationToken);
            // Whether it finished or is still active, return to the combat loop so freshly reported health
            // selects (or declines) the next heal instead of blindly chaining another cast.
            return false;
        }
        log.Info($"heal preemption: cancelling active server cast {serverUniqueId}, {RequireGameData().DescribeSpell(spellId)}");
        await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientSpellStopCast,
            PacketCodec.ClientSpellStopCast(serverUniqueId), cancellationToken);
        await DrainWorldPacketsAsync(TimeSpan.FromMilliseconds(200), cancellationToken);
        if (partyActiveCastServerId == serverUniqueId)
        {
            log.Info($"heal preemption: no finish acknowledgement for server cast {serverUniqueId}; proceeding with urgent heal");
            partyActiveCastServerId = null;
            partyActiveCastSpellId = 0u;
        }
        return true;
    }

    private ushort[] PartySlots(CompanionRole role, bool healing, bool preferTaunt = false)
    {
        if (!activeActionSetKnown || !actionSetSpellSlots.TryGetValue(activeActionSet, out ActionSetSlot[]? slots))
            return healing ? [] : GetCombatSlots();
        BotGameData data = RequireGameData();
        IEnumerable<ActionSetSlot> selected;
        if (healing)
            selected = slots.Where(slot => partyRoleSpellBases.Contains(slot.ObjectId));
        else if (role == CompanionRole.Tank && preferTaunt)
            selected = slots.Where(slot => data.IsTauntSpellBase(slot.ObjectId))
                .Concat(slots.Where(slot => !data.IsHealingSpellBase(slot.ObjectId) && !data.IsTauntSpellBase(slot.ObjectId))
                    .OrderByDescending(slot => data.DamageThreatMultiplier(slot.ObjectId)));
        else if (role == CompanionRole.Tank)
            selected = slots.Where(slot => !data.IsHealingSpellBase(slot.ObjectId) && !data.IsTauntSpellBase(slot.ObjectId))
                .OrderByDescending(slot => data.DamageThreatMultiplier(slot.ObjectId));
        else
            selected = slots.Where(slot => !data.IsHealingSpellBase(slot.ObjectId) && !data.IsTauntSpellBase(slot.ObjectId));
        return selected
            .Select(slot => inventory.Values.FirstOrDefault(item =>
                item.Location == InventoryLocation.Ability && item.ItemId == slot.ObjectId))
            .Where(item => item is not null && item.BagIndex <= ushort.MaxValue)
            .Select(item => (ushort)item!.BagIndex)
            .Distinct()
            .ToArray();
    }

    private async Task ConfigurePartyActionSetAsync(CompanionRole role, CancellationToken cancellationToken)
    {
        await LearnPartyRoleAbilitiesAsync(role, cancellationToken);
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
        // Keep one of the eight action slots available for the normal damage fallback.
        uint[] heals = ordered.Where(partyRoleSpellBases.Contains).Take(7).ToArray();
        uint[] taunts = ordered.Where(data.IsTauntSpellBase).Take(2).ToArray();
        uint[] attacks = ordered.Where(id => !data.IsHealingSpellBase(id) && !data.IsTauntSpellBase(id))
            .OrderByDescending(data.DamageThreatMultiplier)
            .ToArray();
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
        string spells(IEnumerable<uint> bases) => string.Join(',', bases.SelectMany(data.Spell4IdsForBase).Distinct().Order().Select(data.DescribeSpell));
        if (role == CompanionRole.Healer)
            log.Info(heals.Length == 0
                ? "healer role: DAMAGE ONLY; this character has no learned health/shield heal in its action set"
                : $"healer role: lowest ally health/shield healing under 70% (leader wins ties); candidate spells [{spells(heals)}], successful casts are logged from ServerSpellGo");
        else if (role == CompanionRole.Tank)
        {
            string threatAttacks = string.Join(',', attacks
                .Where(id => data.DamageThreatMultiplier(id) > 1f)
                .Select(id => $"base {id} x{data.DamageThreatMultiplier(id):0.##}"));
            log.Info(taunts.Length == 0
                ? $"tank role: no learned mode-5 ThreatModification spell; prioritising table-defined damage threat multipliers [{threatAttacks}]"
                : $"tank role: mode-5 ThreatModification first; candidate Spell4 ids [{spellIds(taunts)}]; table-defined damage threat multipliers [{threatAttacks}]");
        }
        else
            log.Info("dps role: leader-engaged target first, then lowest-health engaged target");
    }

    private async Task LearnPartyRoleAbilitiesAsync(CompanionRole role, CancellationToken cancellationToken)
    {
        if (role == CompanionRole.Dps)
            return;
        Class characterClass = role == CompanionRole.Healer ? Class.Medic : Class.Engineer;
        bool healing = role == CompanionRole.Healer;
        IReadOnlyList<(uint Spell4Id, uint Spell4BaseId)> candidates = RequireGameData()
            .RoleAbilitiesAvailableAtLevel(characterClass, currentLevel, healing);
        partyRoleSpellBases.UnionWith(candidates.Select(candidate => candidate.Spell4BaseId));
        if (candidates.Count == 0)
        {
            log.Info($"{role.ToString().ToLowerInvariant()} role setup: SpellLevel/Spell4 tables contain no qualifying {(healing ? "Heal/HealShields" : "explicit-target mode-5 ThreatModification")} ability for {characterClass} at level {currentLevel}");
            return;
        }

        foreach ((uint spell4Id, uint spell4BaseId) in candidates.Where(candidate => !partyKnownSpellBases.Contains(candidate.Spell4BaseId)))
        {
            await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientAbilityBookActivateSpell,
                PacketCodec.ClientAbilityBookActivateSpell(spell4Id), cancellationToken);
            log.Info($"{role.ToString().ToLowerInvariant()} role setup: requested trainer activation Spell4 {spell4Id}, base {spell4BaseId}");
        }
        await DrainWorldPacketsAsync(TimeSpan.FromSeconds(1), cancellationToken);
        string learned = string.Join(',', candidates.Where(candidate => partyKnownSpellBases.Contains(candidate.Spell4BaseId)).Select(candidate => candidate.Spell4BaseId).Distinct());
        log.Info($"{role.ToString().ToLowerInvariant()} role setup: level {currentLevel} table candidates [{string.Join(',', candidates.Select(candidate => $"{RequireGameData().DescribeSpell(candidate.Spell4Id)}/base {candidate.Spell4BaseId}"))}], learned bases [{learned}]");
    }

    private async Task RecoverPartyDeathAsync(CancellationToken cancellationToken)
    {
        var recovery = new QuestRunReport { QuestId = 0 };
        await TryRecoverFromDeathAsync(recovery, cancellationToken);
        if (botDied)
            throw new BotFailureException("companion could not resurrect");
    }

    private async Task RunPartyObserverAsync(PartyObserverOptions observer, CancellationToken cancellationToken)
    {
        DateTimeOffset setupDeadline = DateTimeOffset.UtcNow.AddSeconds(240);
        partyState = "observer-joining";
        await JoinLeaderAsync(observer.Leader, setupDeadline, cancellationToken);
        partyState = "observer-arriving";
        await SynchroniseWithLeaderAsync(observer.Leader, setupDeadline, cancellationToken);
        partyState = "observer-waiting";
        log.Info($"PARTY OBSERVER READY: joined and arrived near {observer.Leader}; waiting for movement-proof-start");

        DateTimeOffset startDeadline = DateTimeOffset.UtcNow.AddSeconds(180);
        while (!partyMovementProofStarted)
        {
            if (DateTimeOffset.UtcNow >= startDeadline)
                throw new BotFailureException("movement observer did not receive movement-proof-start within 180 seconds");
            await TryReadWorldPacketAsync(TimeSpan.FromSeconds(1), cancellationToken);
        }

        partyState = "observing-movement";
        DateTimeOffset proofDeadline = DateTimeOffset.UtcNow.AddSeconds(observer.DurationSeconds + 20);
        while (!partyMovementProofStopped && DateTimeOffset.UtcNow < proofDeadline)
            await TryReadWorldPacketAsync(TimeSpan.FromSeconds(1), cancellationToken);
        if (!partyMovementProofStopped)
            throw new BotFailureException($"movement observer did not receive movement-proof-stop within {observer.DurationSeconds + 20} seconds");
        await DrainWorldPacketsAsync(TimeSpan.FromSeconds(2), cancellationToken);
        EvaluatePartyMovementProof(observer.DurationSeconds);
    }

    private void EvaluatePartyMovementProof(int durationSeconds)
    {
        if (partyLeaderIdentity is not PartyIdentity leader)
            throw new BotFailureException("movement observer lost the leader identity");
        Vector3? leaderPosition = entities.FindPlayer(leader.CharacterId)?.Position;
        var failures = new List<string>();
        int companions = 0;
        foreach (PartyGroupMember member in partyMembers.Values
            .Where(member => member.Identity.CharacterId != characterId && member.Identity.CharacterId != leader.CharacterId)
            .OrderBy(member => member.Name, StringComparer.OrdinalIgnoreCase))
        {
            companions++;
            if (!partyObservedMovement.TryGetValue(member.Identity.CharacterId, out List<RelayedMovement>? samples)
                || samples.Count < 2)
            {
                failures.Add($"{member.Name}: fewer than two relayed movement updates");
                log.Info($"PARTY MOVEMENT OBSERVER companion={member.Name} updates={samples?.Count ?? 0} pass=false reason=no relayed movement");
                continue;
            }

            double maxArrivalIntervalMs = 0d;
            double maxCommandIntervalMs = 0d;
            float maxStep = 0f;
            float maxRatio = 0f;
            double maxStallSeconds = 0d;
            DateTimeOffset lastPositionChange = samples[0].ReceivedAt;
            for (int i = 1; i < samples.Count; i++)
            {
                RelayedMovement previous = samples[i - 1];
                RelayedMovement current = samples[i];
                double arrivalIntervalSeconds = (current.ReceivedAt - previous.ReceivedAt).TotalSeconds;
                if (arrivalIntervalSeconds <= 0d)
                    continue;
                double commandIntervalSeconds = unchecked(current.ServerTime - previous.ServerTime) / 1000d;
                if (commandIntervalSeconds <= 0d || commandIntervalSeconds > 5d)
                    commandIntervalSeconds = arrivalIntervalSeconds;
                float step = Vector3.Distance(previous.Position, current.Position);
                float speed = current.Velocity.Length();
                bool moving = step >= 0.05f || speed >= 0.5f
                    || previous.State.HasFlag(StateFlags.Move)
                    || current.State.HasFlag(StateFlags.Move);
                if (step >= 0.05f)
                    lastPositionChange = current.ReceivedAt;
                if (!moving)
                    continue;
                maxArrivalIntervalMs = Math.Max(maxArrivalIntervalMs, arrivalIntervalSeconds * 1000d);
                maxCommandIntervalMs = Math.Max(maxCommandIntervalMs, commandIntervalSeconds * 1000d);
                maxStep = MathF.Max(maxStep, step);
                if (speed >= 0.5f)
                    maxRatio = MathF.Max(maxRatio, step / (speed * (float)arrivalIntervalSeconds));
                else if (step >= 0.05f)
                    maxRatio = float.PositiveInfinity;
                maxStallSeconds = Math.Max(maxStallSeconds, (current.ReceivedAt - lastPositionChange).TotalSeconds);
            }

            double initialGapSeconds = (samples[0].ReceivedAt - partyMovementProofStartedAt).TotalSeconds;
            double proofCoverageSeconds = (samples[^1].ReceivedAt - samples[0].ReceivedAt).TotalSeconds;
            double terminalGapSeconds = (partyMovementProofStoppedAt - samples[^1].ReceivedAt).TotalSeconds;
            if (samples[^1].Velocity.Length() >= 0.5f || samples[^1].State.HasFlag(StateFlags.Move))
                maxStallSeconds = Math.Max(maxStallSeconds, terminalGapSeconds);

            Vector3? companionPosition = entities.FindPlayer(member.Identity.CharacterId)?.Position;
            float endDistance = leaderPosition is Vector3 leaderValue && companionPosition is Vector3 companionValue
                ? Vector3.Distance(leaderValue, companionValue)
                : float.PositiveInfinity;
            bool pass = maxRatio <= 1.5f
                && maxArrivalIntervalMs <= 300d
                && maxCommandIntervalMs <= 300d
                && maxStallSeconds <= 2d
                && initialGapSeconds <= 2d
                && proofCoverageSeconds >= durationSeconds - 3d
                // The leader deliberately allows two seconds after its zero-velocity stop for followers to
                // settle before the stop marker. A last sample which is still moving is already charged to
                // maxStallSeconds above; an explicit stopped sample may occupy this bounded shutdown window.
                && terminalGapSeconds <= 3d
                && endDistance <= 8f;
            log.Info(FormattableString.Invariant(
                $"PARTY MOVEMENT OBSERVER companion={member.Name} updates={samples.Count} max-step={maxStep:0.000}m max-step-ratio={maxRatio:0.000} max-arrival-interval={maxArrivalIntervalMs:0.0}ms max-command-interval={maxCommandIntervalMs:0.0}ms max-stall={maxStallSeconds:0.000}s initial-gap={initialGapSeconds:0.000}s coverage={proofCoverageSeconds:0.000}s terminal-gap={terminalGapSeconds:0.000}s end-distance={endDistance:0.000}m pass={pass.ToString().ToLowerInvariant()}"));
            if (!pass)
                failures.Add($"{member.Name}: ratio {maxRatio:0.00}, arrival {maxArrivalIntervalMs:0} ms, command {maxCommandIntervalMs:0} ms, stall {maxStallSeconds:0.00} s, initial {initialGapSeconds:0.0} s, coverage {proofCoverageSeconds:0.0} s, terminal {terminalGapSeconds:0.0} s, end {endDistance:0.0} m");
        }

        if (companions < 2)
            failures.Add($"only {companions} companion(s) were in the observer's group");
        if (failures.Count > 0)
            throw new BotFailureException("PARTY MOVEMENT PROOF FAIL: " + string.Join("; ", failures));
        log.Info($"PARTY MOVEMENT PROOF PASS: companions={companions} duration={durationSeconds}s; every relayed step <=1.5x velocity*interval, moving interval <=300ms, stall <=2s, end distance <=8m");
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

        if (standin.MovementProof)
        {
            // The movement-stop marker releases the companions' movement-proof combat suppression. Establish the
            // tank/healer proof hold before the course so they cannot acquire and taunt a nearby creature in the
            // short interval between movement-stop and the injury-phase setup below.
            if (standin.RequireHeal && standin.RequireTank)
            {
                await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientChat,
                    PacketCodec.ClientPartyChat("tank-proof-all-hold", chatMessageId++), cancellationToken);
                await DrainWorldPacketsAsync(TimeSpan.FromSeconds(1), cancellationToken);
                log.Info("tank/heal proof pre-hold established before movement course");
            }
            await RunLeaderMovementProofCourseAsync(cancellationToken);
        }

        if (standin.RequireHeal)
        {
            partyLeaderCreatureDamageObserved = false;
            partySelfHealthRise = null;
            if (standin.RequireTank)
            {
                if (partyTankCharacterId == 0ul)
                    throw new BotFailureException("PARTY TANK PROOF FAIL: no tank role identity was announced");
                await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientChat,
                    PacketCodec.ClientPartyChat("tank-proof-all-hold", chatMessageId++), cancellationToken);
                log.Info("tank/heal proof setup: tank and healer combat held; creature must reduce leader health below 70%, then tank must establish and retain threat through the leader heal");
            }
            else
            {
                await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientChat,
                    PacketCodec.ClientPartyChat("prove-heal", chatMessageId++), cancellationToken);
                log.Info("heal proof injury phase: companions hold damage until a creature hurts the leader below 70% and the healer restores health");
            }
            await DrainWorldPacketsAsync(TimeSpan.FromSeconds(1), cancellationToken);
        }

        for (int kill = 1; kill <= standin.KillCount; kill++)
        {
            TrackedEntity? target = null;
            DateTimeOffset targetDeadline = DateTimeOffset.UtcNow.AddSeconds(60);
            while (target is null && DateTimeOffset.UtcNow < targetDeadline)
            {
                var creatureIds = new HashSet<uint> { standin.CreatureId };
                target = standin.RequireHeal && !partyHealProofLogged
                    ? entities.FindNearestVisibleNonPlayer(creatureIds, lastPosition, 100f,
                        positionFilter: position => Vector3.Distance(position, lastPosition) >= 15f)
                    : entities.FindNearestVisibleNonPlayer(creatureIds, lastPosition, 100f);
                if (target is null)
                    await TryReadWorldPacketAsync(TimeSpan.FromSeconds(1), cancellationToken);
            }
            if (target is null)
                throw new BotFailureException($"leader stand-in target wait expired after 60 seconds: creature {standin.CreatureId} not visible within 100 m");
            log.Info($"leader stand-in engaged {target.Guid} ({kill}/{standin.KillCount})");
            DateTimeOffset fightDeadline = DateTimeOffset.UtcNow.AddSeconds(180);
            bool proofProvoked = false;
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
                if (standin.RequireHeal && !partyHealProofLogged)
                {
                    if (!partyLeaderCreatureDamageObserved)
                    {
                        await PartyCombatTickAsync(CompanionRole.Dps, target.Guid, cancellationToken);
                        if (!proofProvoked)
                        {
                            proofProvoked = true;
                            log.Info($"heal proof injury phase: engaging creature {target.Guid} until its first server-reported hit, then withholding leader damage");
                        }
                    }
                    else if (currentHealth is not uint health || currentMaxHealth is not uint maxHealth
                        || maxHealth == 0u || (ulong)health * 100u >= (ulong)maxHealth * 70u)
                        await TryReadWorldPacketAsync(TimeSpan.FromMilliseconds(250), cancellationToken);
                    else if (standin.RequireTank && !partyTankReleased)
                    {
                        partyTankReleased = true;
                        await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientChat,
                            PacketCodec.ClientPartyChat("tank-proof-tank-release", chatMessageId++), cancellationToken);
                        log.Info($"tank/heal proof: leader injured at {health}/{maxHealth}; tank released to establish threat while healer remains held");
                        await TryReadWorldPacketAsync(TimeSpan.FromMilliseconds(250), cancellationToken);
                    }
                    else if (standin.RequireTank && !partyTankCreatureDamageObserved)
                        await TryReadWorldPacketAsync(TimeSpan.FromMilliseconds(250), cancellationToken);
                    else
                    {
                        if (standin.RequireTank && !partyTankHealerReleased)
                        {
                            partyTankHealerReleased = true;
                            await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientChat,
                                PacketCodec.ClientPartyChat("tank-proof-healer-release", chatMessageId++), cancellationToken);
                            log.Info($"tank/heal proof: tank now owns creature {target.Guid}; healer released while threat-target observation continues");
                        }
                        await TryReadWorldPacketAsync(TimeSpan.FromMilliseconds(250), cancellationToken);
                    }
                }
                else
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
        if (standin.RequireTank)
        {
            if (partyTankProofTankHits < 1 || partyTankProofOtherHits != 0)
                throw new BotFailureException($"PARTY TANK PROOF FAIL: from tank threat establishment through heal completion, creature hits tank={partyTankProofTankHits}, other-party={partyTankProofOtherHits}");
            log.Info($"PARTY TANK PROOF PASS: from tank threat establishment through healer ServerSpellGo, creature damage hits tank={partyTankProofTankHits}, other-party={partyTankProofOtherHits}; tank character={partyTankCharacterId}");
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

    private sealed record FocusedCastObservation(
        SpellCastStart Root,
        IReadOnlyList<SpellCastStart> Starts,
        IReadOnlyList<SpellGoResult> Results,
        IReadOnlyDictionary<uint, List<uint>> TargetIdsByServerId,
        IReadOnlySet<uint> FinishedServerIds);

    private async Task RunReviewProofAsync(ReviewProofOptions proof, CancellationToken cancellationToken)
    {
        if (currentLevel < 50u)
            await RaiseLevelAsync(50u, cancellationToken);
        string command = string.Create(CultureInfo.InvariantCulture,
            $"!tele coordinates {proof.Position.X:R} {proof.Position.Y:R} {proof.Position.Z:R} {proof.WorldId}");
        await SendTeleportAsync(command, includeWorld: true, cancellationToken);
        await WaitForPartyWorldEntryAsync(DateTimeOffset.UtcNow.AddSeconds(30), "focused review proof teleport", cancellationToken);
        float distance = Vector3.Distance(lastPosition, proof.Position);
        if (currentWorldId != proof.WorldId || distance > 10f)
            throw new BotFailureException($"focused review proof teleport completed in world {currentWorldId}, {distance:0.0} m from requested position");

        TrackedEntity? hostile = null;
        DateTimeOffset targetDeadline = DateTimeOffset.UtcNow.AddSeconds(30);
        while (hostile is null && DateTimeOffset.UtcNow < targetDeadline)
        {
            hostile = entities.FindNearestVisibleNonPlayer(new HashSet<uint> { proof.CreatureId }, lastPosition, 100f);
            if (hostile is null)
                await TryReadWorldPacketAsync(TimeSpan.FromSeconds(1), cancellationToken);
        }
        if (hostile is null)
            throw new BotFailureException($"focused review proof creature {proof.CreatureId} was not visible within 100 m");

        const uint selfSpellBase = 25595u; // Field Probes
        const uint selfSpell4 = 41398u;
        const uint healSpellBase = 19030u; // Mind Over Body
        const uint healSpell4 = 32820u;
        const uint proxyTargetSpellBase = 8479u; // [TEST] zzzOLD_WarriorBuilder_S
        const uint proxyTargetSpell4 = 16579u;
        const uint selfMechanicProxyChildSpell4 = 16583u;
        const uint hotSpell4 = 49802u;
        foreach (uint spellBase in new[] { selfSpellBase, healSpellBase, proxyTargetSpellBase })
        {
            if (partyKnownSpellBases.Contains(spellBase))
                continue;
            await SendCheatAsync($"!spell add {spellBase}", cancellationToken);
            await DrainWorldPacketsAsync(TimeSpan.FromSeconds(1), cancellationToken);
        }
        if (!partyKnownSpellBases.Contains(selfSpellBase)
            || !partyKnownSpellBases.Contains(healSpellBase)
            || !partyKnownSpellBases.Contains(proxyTargetSpellBase))
            throw new BotFailureException("focused review proof could not learn its target-safety spells");

        uint[] actionSet = [selfSpellBase, healSpellBase, proxyTargetSpellBase, 0u, 0u, 0u, 0u, 0u];
        await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientRequestActionSetChanges,
            PacketCodec.ClientPartyActionSet(activeActionSet, actionSet), cancellationToken);
        await DrainWorldPacketsAsync(TimeSpan.FromSeconds(1), cancellationToken);
        ushort selfBag = FindAbilityBag(selfSpellBase);
        ushort healBag = FindAbilityBag(healSpellBase);
        ushort proxyTargetBag = FindAbilityBag(proxyTargetSpellBase);

        log.Info($"TARGET SAFETY PROOF: hostile selected guid={hostile.Guid}, creature={proof.CreatureId}; casting self-only Field Probes and heal Mind Over Body with that hostile id");
        FocusedCastObservation self = await ObserveFocusedCastAsync(selfBag, selfSpell4, hostile.Guid, TimeSpan.FromSeconds(4), cancellationToken);
        SpellCastStart? selfProxy = self.Starts.FirstOrDefault(start => start.Spell4Id is 41404u or 55046u);
        bool selfPass = self.Root.PrimaryTargetId == playerGuid
            && selfProxy is { PrimaryTargetId: var selfProxyTarget } && selfProxyTarget == playerGuid
            && self.Starts.All(start => start.PrimaryTargetId != hostile.Guid)
            && self.Results.All(result => result.TargetId != hostile.Guid);
        if (!selfPass)
            throw new BotFailureException($"TARGET SAFETY PROOF FAIL self-only: rootTarget={self.Root.PrimaryTargetId}, proxyTarget={selfProxy?.PrimaryTargetId.ToString() ?? "none"}, hostile={hostile.Guid}");
        log.Info($"TARGET SAFETY SELF PASS: Field Probes root target={self.Root.PrimaryTargetId}, proxy Spell4 {selfProxy!.Spell4Id} target={selfProxy.PrimaryTargetId}, hostile={hostile.Guid}, hostile effects=0");

        uint hostileHealthBefore = hostile.Health ?? 0u;
        FocusedCastObservation heal = await ObserveFocusedCastAsync(healBag, healSpell4, hostile.Guid, TimeSpan.FromSeconds(3), cancellationToken);
        uint hostileHealthAfter = entities.Get(hostile.Guid)?.Health ?? hostileHealthBefore;
        int hostileHealResults = heal.Results.Count(result => result.TargetId == hostile.Guid
            && result.DamageType is DamageType.Heal or DamageType.HealShields);
        if (hostileHealResults != 0 || hostileHealthAfter > hostileHealthBefore)
            throw new BotFailureException($"TARGET SAFETY PROOF FAIL heal: hostile heal results={hostileHealResults}, health {hostileHealthBefore}->{hostileHealthAfter}");
        log.Info($"TARGET SAFETY HEAL PASS: Mind Over Body hostile target={hostile.Guid}, hostile heal effects={hostileHealResults}, hostile health={hostileHealthBefore}->{hostileHealthAfter}");

        if (hostile.Position is not Vector3 hostilePosition)
            throw new BotFailureException("TARGET SAFETY PROOF FAIL proxy: hostile has no visible position");
        if (Vector3.Distance(lastPosition, hostilePosition) > 6f)
        {
            Vector3 away = lastPosition - hostilePosition;
            away.Y = 0f;
            if (away.LengthSquared() < 0.01f)
                away = Vector3.UnitX;
            Vector3 nearby = hostilePosition + Vector3.Normalize(away) * 5f;
            nearby.Y = hostilePosition.Y;
            // TeleportCommand(Vector3) intentionally adds two metres on X/Z. Use the compensating helper so the
            // server position really is within this parent's strict 7.5 m range before testing proxy inheritance.
            await TeleportToWorldPositionAsync(nearby, proof.WorldId, cancellationToken);
            await DrainWorldPacketsAsync(TimeSpan.FromSeconds(1), cancellationToken);
        }
        FocusedCastObservation proxyObservation = await ObserveFocusedCastAsync(proxyTargetBag, proxyTargetSpell4,
            hostile.Guid, TimeSpan.FromSeconds(3), cancellationToken);
        SpellCastStart? selfMechanicChild = proxyObservation.Starts.FirstOrDefault(start => start.Spell4Id == selfMechanicProxyChildSpell4);
        List<uint>? childTargets = null;
        if (selfMechanicChild is not null)
            proxyObservation.TargetIdsByServerId.TryGetValue(selfMechanicChild.ServerUniqueId, out childTargets);
        IReadOnlyList<uint> proxyChildTargets = childTargets ?? [];
        if (selfMechanicChild?.PrimaryTargetId != hostile.Guid
            || proxyChildTargets.Count == 0
            || proxyChildTargets.Any(targetId => targetId != hostile.Guid))
            throw new BotFailureException($"TARGET SAFETY PROOF FAIL proxy: childTarget={selfMechanicChild?.PrimaryTargetId.ToString() ?? "none"}, hostile={hostile.Guid}, child ServerSpellGo targets=[{string.Join(",", proxyChildTargets)}]");
        log.Info($"TARGET SAFETY PROXY PASS: root Spell4 {proxyTargetSpell4} target={proxyObservation.Root.PrimaryTargetId}; Self-mechanic proxy child Spell4 {selfMechanicProxyChildSpell4} target={selfMechanicChild.PrimaryTargetId}, ServerSpellGo target={hostile.Guid}, caster={playerGuid}");

        // This real, instant spell owns a six-second periodic heal effect, but its deprecated action-bar row has a
        // gameplay prerequisite for Warrior Overdrive (Prerequisite 19750, active Spell4 42908). Establish that
        // table-defined stance, then use the server's exact-spell test command to isolate the lifetime under review
        // and recast while the first timeline is still ticking.
        await SendCheatAsync("!spell cast spell 42908", cancellationToken);
        await DrainWorldPacketsAsync(TimeSpan.FromSeconds(1), cancellationToken);
        FocusedCastObservation firstHot = await ObserveFocusedServerCastAsync(hotSpell4, TimeSpan.FromSeconds(2), cancellationToken);
        if (!firstHot.FinishedServerIds.Contains(firstHot.Root.ServerUniqueId))
            throw new BotFailureException($"HOT RECAST PROOF FAIL: first root {firstHot.Root.ServerUniqueId} remained active for the periodic duration");
        FocusedCastObservation secondHot = await ObserveFocusedServerCastAsync(hotSpell4, TimeSpan.FromSeconds(7), cancellationToken);
        if (!secondHot.FinishedServerIds.Contains(secondHot.Root.ServerUniqueId))
            throw new BotFailureException($"HOT RECAST PROOF FAIL: second root {secondHot.Root.ServerUniqueId} remained active for the periodic duration");
        int hotTicks = firstHot.Starts.Concat(secondHot.Starts).Count(start => start.Spell4Id == 49811u);
        if (hotTicks < 8)
            throw new BotFailureException($"HOT RECAST PROOF FAIL: only {hotTicks} periodic child starts observed across overlapping casts");
        log.Info($"HOT RECAST PROOF PASS: Defense Grid roots {firstHot.Root.ServerUniqueId}/{secondHot.Root.ServerUniqueId} both finished before their 6s timelines; overlapping child starts={hotTicks}; no exception");

        await ProvePeriodicProxyAsync(35605u, 35794u, 32, TimeSpan.FromSeconds(12), "Water Twister parent ChannelMaxTime=8000ms, proxy duration=0, tick=250ms", cancellationToken);
        await ProvePeriodicProxyAsync(42439u, 42436u, 4, TimeSpan.FromSeconds(4), "Blight Grasp proxy duration=1000ms, tick=250ms", cancellationToken);
    }

    private ushort FindAbilityBag(uint spellBase)
    {
        InventoryItemInfo? item = inventory.Values.FirstOrDefault(candidate =>
            candidate.Location == InventoryLocation.Ability && candidate.ItemId == spellBase);
        if (item is null || item.BagIndex > ushort.MaxValue)
            throw new BotFailureException($"focused review proof has no ability-bag item for spell base {spellBase}");
        return (ushort)item.BagIndex;
    }

    private async Task<FocusedCastObservation> ObserveFocusedCastAsync(
        ushort bagIndex,
        uint spell4Id,
        uint hostileGuid,
        TimeSpan observeFor,
        CancellationToken cancellationToken)
    {
        await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientEntitySelect,
            PacketCodec.ClientEntitySelect(hostileGuid), cancellationToken);
        await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientCastSpell,
            PacketCodec.ClientCastSpell(spellCastId++, bagIndex, hostileGuid), cancellationToken);

        SpellCastStart? root = null;
        var starts = new List<SpellCastStart>();
        var trackedServerIds = new HashSet<uint>();
        var results = new List<SpellGoResult>();
        var targetIdsByServerId = new Dictionary<uint, List<uint>>();
        var finishedServerIds = new HashSet<uint>();
        DateTimeOffset deadline = DateTimeOffset.UtcNow + observeFor;
        while (DateTimeOffset.UtcNow < deadline)
        {
            ProtocolPacket? packet = await TryReadWorldPacketAsync(deadline - DateTimeOffset.UtcNow, cancellationToken);
            if (packet is null)
                break;
            if (packet.Opcode == GameMessageOpcode.ServerSpellStart)
            {
                SpellCastStart start = PacketCodec.ParseSpellStart(packet.Body);
                if (start.CasterId == playerGuid && (start.Spell4Id == spell4Id || start.RootSpell4Id == spell4Id))
                {
                    starts.Add(start);
                    trackedServerIds.Add(start.ServerUniqueId);
                    if (start.Spell4Id == spell4Id)
                        root ??= start;
                }
            }
            else if (packet.Opcode == GameMessageOpcode.ServerSpellGo)
            {
                SpellGoInfo go = PacketCodec.ParseSpellGo(packet.Body);
                if (trackedServerIds.Contains(go.ServerUniqueId))
                {
                    results.AddRange(go.Results);
                    if (!targetIdsByServerId.TryGetValue(go.ServerUniqueId, out List<uint>? serverTargets))
                        targetIdsByServerId.Add(go.ServerUniqueId, serverTargets = []);
                    serverTargets.AddRange(go.TargetIds);
                }
            }
            else if (packet.Opcode == GameMessageOpcode.ServerSpellFinish)
            {
                uint serverUniqueId = PacketCodec.ParseSpellFinish(packet.Body);
                if (trackedServerIds.Contains(serverUniqueId))
                    finishedServerIds.Add(serverUniqueId);
            }
        }
        if (root is null)
            throw new BotFailureException($"focused review proof Spell4 {spell4Id} did not start");
        return new FocusedCastObservation(root, starts, results, targetIdsByServerId, finishedServerIds);
    }

    private async Task<FocusedCastObservation> ObserveFocusedServerCastAsync(
        uint spell4Id,
        TimeSpan observeFor,
        CancellationToken cancellationToken)
    {
        await SendCheatAsync($"!spell cast spell {spell4Id}", cancellationToken);

        SpellCastStart? root = null;
        var starts = new List<SpellCastStart>();
        var trackedServerIds = new HashSet<uint>();
        var results = new List<SpellGoResult>();
        var targetIdsByServerId = new Dictionary<uint, List<uint>>();
        var finishedServerIds = new HashSet<uint>();
        DateTimeOffset deadline = DateTimeOffset.UtcNow + observeFor;
        while (DateTimeOffset.UtcNow < deadline)
        {
            ProtocolPacket? packet = await TryReadWorldPacketAsync(deadline - DateTimeOffset.UtcNow, cancellationToken);
            if (packet is null)
                break;
            if (packet.Opcode == GameMessageOpcode.ServerSpellStart)
            {
                SpellCastStart start = PacketCodec.ParseSpellStart(packet.Body);
                if (start.CasterId == playerGuid && (start.Spell4Id == spell4Id || start.RootSpell4Id == spell4Id))
                {
                    starts.Add(start);
                    trackedServerIds.Add(start.ServerUniqueId);
                    if (start.Spell4Id == spell4Id)
                        root ??= start;
                }
            }
            else if (packet.Opcode == GameMessageOpcode.ServerSpellGo)
            {
                SpellGoInfo go = PacketCodec.ParseSpellGo(packet.Body);
                if (trackedServerIds.Contains(go.ServerUniqueId))
                {
                    results.AddRange(go.Results);
                    if (!targetIdsByServerId.TryGetValue(go.ServerUniqueId, out List<uint>? serverTargets))
                        targetIdsByServerId.Add(go.ServerUniqueId, serverTargets = []);
                    serverTargets.AddRange(go.TargetIds);
                }
            }
            else if (packet.Opcode == GameMessageOpcode.ServerSpellFinish)
            {
                uint serverUniqueId = PacketCodec.ParseSpellFinish(packet.Body);
                if (trackedServerIds.Contains(serverUniqueId))
                    finishedServerIds.Add(serverUniqueId);
            }
        }
        if (root is null)
            throw new BotFailureException($"focused review proof server cast Spell4 {spell4Id} did not start");
        return new FocusedCastObservation(root, starts, results, targetIdsByServerId, finishedServerIds);
    }

    private async Task ProvePeriodicProxyAsync(
        uint parentSpell4Id,
        uint childSpell4Id,
        int expectedTicks,
        TimeSpan timeout,
        string description,
        CancellationToken cancellationToken)
    {
        await SendCheatAsync($"!spell cast spell {parentSpell4Id}", cancellationToken);
        uint? parentServerId = null;
        int ticks = 0;
        bool parentFinished = false;
        DateTimeOffset deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            TimeSpan remaining = deadline - DateTimeOffset.UtcNow;
            if (remaining <= TimeSpan.Zero)
                break;
            ProtocolPacket? packet = await TryReadWorldPacketAsync(remaining, cancellationToken);
            if (packet is null)
                break;
            if (packet.Opcode == GameMessageOpcode.ServerSpellStart)
            {
                SpellCastStart start = PacketCodec.ParseSpellStart(packet.Body);
                if (start.CasterId != playerGuid)
                    continue;
                if (start.Spell4Id == parentSpell4Id)
                    parentServerId ??= start.ServerUniqueId;
                if (start.Spell4Id == childSpell4Id && start.RootSpell4Id == parentSpell4Id)
                    ticks++;
            }
            else if (packet.Opcode == GameMessageOpcode.ServerSpellFinish
                && parentServerId == PacketCodec.ParseSpellFinish(packet.Body))
            {
                parentFinished = true;
            }
        }
        if (!parentFinished || ticks != expectedTicks)
            throw new BotFailureException($"PERIODIC PROXY PROOF FAIL: parent {parentSpell4Id}, child {childSpell4Id}, ticks {ticks}/{expectedTicks}, parentFinished={parentFinished}");
        log.Info($"PERIODIC PROXY PROOF PASS: {description}; child Spell4 {childSpell4Id} starts={ticks}/{expectedTicks}; parent Spell4 {parentSpell4Id} finished=true");
    }

    private async Task RunLeaderMovementProofCourseAsync(CancellationToken cancellationToken)
    {
        const double durationSeconds = 60d;
        const float radius = 18f;
        float angularSpeed = 2f * MathF.PI / 15f; // four closed loops in sixty seconds
        Vector3 origin = lastPosition;
        await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientChat,
            PacketCodec.ClientPartyChat("movement-proof-start", chatMessageId++), cancellationToken);
        await DrainWorldPacketsAsync(TimeSpan.FromSeconds(1), cancellationToken);
        log.Info(FormattableString.Invariant(
            $"movement proof course started: duration=60s origin=({origin.X:0.00},{origin.Y:0.00},{origin.Z:0.00}) radius={radius:0}m; includes rolling height and a jump/drop"));

        DateTimeOffset started = DateTimeOffset.UtcNow;
        DateTimeOffset nextTick = started;
        Vector3 previous = lastPosition;
        Vector3 rotation = Vector3.Zero;
        while ((DateTimeOffset.UtcNow - started).TotalSeconds < durationSeconds)
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            if (now < nextTick)
            {
                await DrainWorldPacketsAsync(nextTick - now, cancellationToken);
                continue;
            }
            double elapsed = Math.Min(durationSeconds, (now - started).TotalSeconds);
            float t = (float)elapsed;
            float angle = angularSpeed * t;
            float jumpOffset = t switch
            {
                >= 22f and < 23f => 3f * (t - 22f),
                >= 23f and < 23.5f => 3f,
                >= 23.5f and < 24f => 3f - 10f * (t - 23.5f),
                >= 24f and < 25f => -2f + 2f * (t - 24f),
                _ => 0f
            };
            var position = new Vector3(
                origin.X + radius * MathF.Sin(angle),
                origin.Y + 1.5f * MathF.Sin(angle * 0.5f) + jumpOffset,
                origin.Z + radius * (1f - MathF.Cos(angle)));
            Vector3 delta = position - previous;
            float seconds = Math.Max((float)(now - (nextTick - PartyMovementInterval)).TotalSeconds, 0.025f);
            Vector3 direction = delta.LengthSquared() > 0.0001f ? Vector3.Normalize(delta) : Vector3.UnitZ;
            float speed = delta.Length() / seconds;
            rotation = RotationFor(direction);
            StateFlags state = StateFlags.Velocity | StateFlags.Move | StateFlags.Unknown100;
            if (t is >= 22f and < 23.5f)
                state |= StateFlags.Jump;
            else if (t is >= 23.5f and < 25f)
                state |= StateFlags.Fall;
            await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientEntityCommand,
                PacketCodec.ClientPlayerMovement(position, direction * speed, direction, rotation, state), cancellationToken);
            lastPosition = position;
            previous = position;
            nextTick += PartyMovementInterval;
            if (nextTick < DateTimeOffset.UtcNow - PartyMovementInterval)
                nextTick = DateTimeOffset.UtcNow + PartyMovementInterval;
        }

        await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientEntityCommand,
            PacketCodec.ClientPlayerMovement(lastPosition, Vector3.Zero, Vector3.Zero, rotation, StateFlags.None), cancellationToken);
        await DrainWorldPacketsAsync(TimeSpan.FromSeconds(2), cancellationToken);
        await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientChat,
            PacketCodec.ClientPartyChat("movement-proof-stop", chatMessageId++), cancellationToken);
        log.Info("movement proof course stopped cleanly after 60 seconds");
        await DrainWorldPacketsAsync(TimeSpan.FromSeconds(1), cancellationToken);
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

    private string? ControlDismissReason(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;
        try
        {
            if (!File.Exists(path))
                return null;
            string command = File.ReadAllText(path).Trim();
            if (command.Equals("dismiss", StringComparison.OrdinalIgnoreCase))
                return "unspecified legacy dismiss";
            const string prefix = "dismiss:";
            return command.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                ? command[prefix.Length..].Trim() is { Length: > 0 } reason ? reason : "unspecified dismiss"
                : null;
        }
        catch (IOException exception)
        {
            log.Info($"control file read failed: {exception.Message}");
            return null;
        }
    }

    private async Task LeavePartyAsync(CancellationToken cancellationToken)
    {
        if (partyGroupId == 0 || world is null || !world.Connected)
            return;
        ulong leavingGroupId = partyGroupId;
        try
        {
            await world.SendEncryptedAsync(GameMessageOpcode.ClientGroupLeave,
                PacketCodec.ClientGroupLeave(leavingGroupId), cancellationToken);

            DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(4);
            while (partyGroupId == leavingGroupId)
            {
                TimeSpan remaining = deadline - DateTimeOffset.UtcNow;
                if (remaining <= TimeSpan.Zero
                    || await TryReadWorldPacketAsync(remaining, cancellationToken) is null)
                {
                    log.Info($"group leave {leavingGroupId} was not confirmed before cleanup");
                    return;
                }
            }
            log.Info($"group leave {leavingGroupId} confirmed before cleanup");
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
                case GameMessageOpcode.ServerSpellStart:
                {
                    SpellCastStart start = PacketCodec.ParseSpellStart(packet.Body);
                    if (start.CasterId == playerGuid
                        && start.ParentSpell4Id == 0u
                        && (start.RootSpell4Id == 0u || start.RootSpell4Id == start.Spell4Id))
                    {
                        partyLastOwnSpellStart = start;
                        // Only a cast-time, channel or threshold spell is an active action that a heal must wait
                        // for or preempt. Instant roots, periodic HoTs, buffs and auras must not freeze movement or
                        // be cancelled merely because their ServerSpellFinish arrives later.
                        if (RequireGameData().IsBlockingCast(start.Spell4Id))
                        {
                            partyActiveCastServerId = start.ServerUniqueId;
                            partyActiveCastSpellId = start.Spell4Id;
                        }
                    }
                    break;
                }
                case GameMessageOpcode.ServerSpellCastResult:
                    partyLastCastResult = PacketCodec.ParseSpellCastResult(packet.Body);
                    break;
                case GameMessageOpcode.ServerSpellFinish:
                {
                    uint serverUniqueId = PacketCodec.ParseSpellFinish(packet.Body);
                    if (partyActiveCastServerId == serverUniqueId)
                    {
                        partyActiveCastServerId = null;
                        partyActiveCastSpellId = 0u;
                    }
                    break;
                }
                case GameMessageOpcode.ServerGroupInviteReceived
                    when partyMode is CompanionOptions or PartyObserverOptions:
                {
                    string leaderName = PartyTargetLeaderName()!;
                    PartyInvite invite = PacketCodec.ParseGroupInvite(packet.Body);
                    if (invite.MemberNames.Any(name => string.Equals(name, leaderName, StringComparison.OrdinalIgnoreCase)))
                    {
                        await RequireWorld().SendEncryptedAsync(GameMessageOpcode.ClientGroupInviteResponse,
                            PacketCodec.ClientGroupInviteResponse(invite.GroupId, true), cancellationToken);
                        log.Info($"accepted group invite from {leaderName}");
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
                case GameMessageOpcode.ServerGroupRequestJoinResponse
                    when partyMode is CompanionOptions or PartyObserverOptions:
                {
                    // The first companion creates the group while inviting a solo leader. It is therefore the
                    // protocol leader until the human promotes someone; accept the other requested companions.
                    if (HasLeader(PartyTargetLeaderName()!))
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
                    {
                        partyMembers[member.Identity.CharacterId] = member;
                        if (member.Identity.CharacterId == partyLeaderIdentity?.CharacterId)
                            partyLeaderDisconnected = ((GroupMemberInfoFlags)member.Flags).HasFlag(GroupMemberInfoFlags.Disconnected);
                    }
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
                        partyPositionReceivedAt[position.Identity.CharacterId] = DateTimeOffset.UtcNow;
                    }
                    break;
                case GameMessageOpcode.ServerGroupMemberStatUpdate:
                {
                    PartyMemberStat stat = PacketCodec.ParseGroupMemberStat(packet.Body);
                    partyStats[stat.Identity.CharacterId] = stat;
                    break;
                }
                case GameMessageOpcode.ServerGroupMemberFlagsChanged:
                {
                    PartyMemberFlags flags = PacketCodec.ParseGroupMemberFlags(packet.Body);
                    if (partyLeaderIdentity?.CharacterId == flags.Identity.CharacterId)
                    {
                        partyLeaderDisconnected = ((GroupMemberInfoFlags)flags.Flags).HasFlag(GroupMemberInfoFlags.Disconnected);
                        if (partyLeaderDisconnected)
                            partyTerminationReason = "leader group status changed to disconnected";
                    }
                    break;
                }
                case GameMessageOpcode.ServerGroupRemove:
                {
                    PartyIdentity removed = PacketCodec.ParseGroupRemovedIdentity(packet.Body);
                    partyMembers.Remove(removed.CharacterId);
                    if (partyLeaderIdentity?.CharacterId == removed.CharacterId)
                    {
                        partyDismissed = true;
                        partyTerminationReason = "leader was removed from the group";
                    }
                    break;
                }
                case GameMessageOpcode.ServerGroupLeave:
                {
                    PartyGroupLeave leave = PacketCodec.ParseGroupLeave(packet.Body);
                    if (leave.GroupId != partyGroupId && partyExpectedGroupLeaves.Remove(leave.GroupId))
                    {
                        log.Info($"join retry: expected solo group {leave.GroupId} leave confirmed ({leave.Reason})");
                        break;
                    }
                    if (leave.GroupId == partyGroupId)
                    {
                        partyDismissed = true;
                        partyTerminationReason = $"server reported active group leave ({leave.Reason})";
                        partyGroupId = 0;
                        partyMembers.Clear();
                        partyPositions.Clear();
                        partyPositionReceivedAt.Clear();
                    }
                    break;
                }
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
                                partyTerminationReason = "leader sent party-chat dismiss";
                                break;
                            case "prove-heal":
                                partyHealProofMode = true;
                                partyHolding = true;
                                log.Info("heal proof injury phase: withholding damage until a group heal lands");
                                break;
                            case "tank-proof-all-hold" when chatCompanion.Role is CompanionRole.Tank or CompanionRole.Healer:
                                partyCombatHolding = true;
                                partyHolding = false;
                                log.Info($"tank/heal proof: {chatCompanion.Role.ToString().ToLowerInvariant()} holding combat but continuing to follow until explicitly released");
                                break;
                            case "tank-proof-tank-release" when chatCompanion.Role == CompanionRole.Tank:
                                partyCombatHolding = false;
                                partyHolding = false;
                                log.Info("tank/heal proof: tank released to establish creature threat; healer remains held");
                                break;
                            case "tank-proof-healer-release" when chatCompanion.Role == CompanionRole.Healer:
                                partyCombatHolding = false;
                                partyHealProofMode = true;
                                log.Info("tank/heal proof: tank established threat; healer released to heal while withholding damage");
                                break;
                            case "movement-proof-start":
                                partyMovementProofActive = true;
                                partyEngagements.Clear();
                                partyQueuedEngagements.Clear();
                                partyEngagedTarget = null;
                                log.Info("movement proof: ignoring combat until movement-proof-stop");
                                break;
                            case "movement-proof-stop":
                                partyMovementProofActive = false;
                                log.Info("movement proof: combat handling resumed");
                                break;
                        }
                    }
                    break;
                }
                case GameMessageOpcode.ServerChat when partyMode is LeaderStandinOptions:
                {
                    PartyChat chat = PacketCodec.ParseServerChat(packet.Body);
                    if (chat.Channel == ChatChannelType.Party
                        && chat.Text.Trim().Equals("party-role:tank", StringComparison.OrdinalIgnoreCase))
                    {
                        partyTankCharacterId = chat.From.CharacterId;
                        if (partyTankCharacterId == 0ul)
                            partyTankCharacterId = partyMembers.Values.FirstOrDefault(member =>
                                string.Equals(member.Name, chat.FromName, StringComparison.OrdinalIgnoreCase))?.Identity.CharacterId
                                ?? entities.FindPlayer(chat.FromName)?.CharacterId
                                ?? 0ul;
                        log.Info($"tank proof identity: {chat.FromName}, character {partyTankCharacterId}");
                    }
                    break;
                }
                case GameMessageOpcode.ServerChat when partyMode is PartyObserverOptions movementObserver:
                {
                    PartyChat chat = PacketCodec.ParseServerChat(packet.Body);
                    if (chat.Channel == ChatChannelType.Party
                        && string.Equals(chat.FromName, movementObserver.Leader, StringComparison.OrdinalIgnoreCase))
                    {
                        switch (chat.Text.Trim().ToLowerInvariant())
                        {
                            case "movement-proof-start":
                                partyObservedMovement.Clear();
                                partyMovementProofStarted = true;
                                partyMovementProofStopped = false;
                                partyMovementProofStartedAt = DateTimeOffset.UtcNow;
                                log.Info("PARTY OBSERVER START: recording every relayed companion movement update");
                                break;
                            case "movement-proof-stop":
                                partyMovementProofStopped = true;
                                partyMovementProofStoppedAt = DateTimeOffset.UtcNow;
                                log.Info("PARTY OBSERVER STOP: movement-proof-stop received");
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
            if (partyMode is LeaderStandinOptions
                && targetCharacter == characterId
                && (result.DamageType is DamageType.Physical or DamageType.Tech or DamageType.Magic)
                && result.RawDamage > 0u
                && entities.Get(cast.CasterId) is { Type: EntityType.NonPlayer or EntityType.AiTurret })
                partyLeaderCreatureDamageObserved = true;
            if (cast.CasterId == playerGuid
                && (result.DamageType is DamageType.Heal or DamageType.HealShields)
                && targetInGroup && result.Amount > 0u)
            {
                // Group heals can report several targets. Preserve the requested ally once observed instead of
                // letting a later splash result overwrite it and falsely trigger the damage-fallback backoff.
                if (partyLastHeal is null || targetCharacter == partyExpectedHealTarget)
                    partyLastHeal = (targetCharacter, result.Amount, cast.Spell4Id);
            }
            if (!partyHealProofLogged
                && partyMode is LeaderStandinOptions
                && targetCharacter == characterId
                && casterInGroup
                && cast.CasterId != playerGuid
                && result.DamageType == DamageType.Heal
                && result.Amount > 0u
                && partyLeaderCreatureDamageObserved
                && partySelfHealthRise is { } rise
                && DateTimeOffset.UtcNow - rise.At < TimeSpan.FromSeconds(2))
            {
                log.Info($"PARTY HEAL PROOF PASS: ServerPlayerHealthUpdate {rise.Before}->{rise.After}/{currentMaxHealth?.ToString() ?? "?"}; ServerSpellGo healer {casterCharacter}, Spell4 {cast.Spell4Id}, amount {result.Amount}");
                partyHealProofLogged = true;
                partyTankProofWindowActive = false;
            }
            if (partyHealProofMode && casterInGroup
                && targetCharacter == partyLeaderIdentity?.CharacterId
                && (result.DamageType is DamageType.Heal or DamageType.HealShields)
                && result.Amount > 0u)
            {
                partyHealProofMode = false;
                partyHolding = false;
                log.Info($"heal proof injury phase complete: observed group ServerSpellGo Spell4 {cast.Spell4Id}, amount {result.Amount}");
            }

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
            {
                QueuePartyEngagement(cast.CasterId, targetCharacter);
                if (partyMode is LeaderStandinOptions { RequireTank: true }
                    && partyLeaderCreatureDamageObserved
                    && !partyHealProofLogged)
                {
                    if (targetCharacter == partyTankCharacterId && !partyTankCreatureDamageObserved)
                    {
                        partyTankCreatureDamageObserved = true;
                        partyTankProofWindowActive = true;
                        log.Info($"tank/heal proof: creature {cast.CasterId} damage moved to tank {partyTankCharacterId}; observation window opened");
                    }
                    if (partyTankProofWindowActive)
                    {
                        if (targetCharacter == partyTankCharacterId)
                            partyTankProofTankHits++;
                        else
                            partyTankProofOtherHits++;
                    }
                }
            }
        }
    }

    private void ObservePartySelfHealthUpdate(uint before, uint after)
    {
        if (partyMode is LeaderStandinOptions && after > before && playerInCombat)
            partySelfHealthRise = (before, after, DateTimeOffset.UtcNow);
    }

    private void QueuePartyEngagement(uint guid, ulong victim)
    {
        if (victim != 0ul)
            partyAttackedMember[guid] = victim;
        if (partyQueuedEngagements.Add(guid))
            partyEngagements.Enqueue(guid);
    }
}
