using System.Globalization;
using System.Numerics;
using NexusForever.Game.Static;
using NexusForever.Game.Static.Chat;
using NexusForever.Game.Static.Entity;
using NexusForever.Game.Static.Entity.Movement.Command;
using NexusForever.Game.Static.Entity.Movement.Command.Mode;
using NexusForever.Game.Static.Entity.Movement.Command.State;
using NexusForever.Game.Static.Group;
using NexusForever.Game.Static.Loot;
using NexusForever.Game.Static.PlayerPath;
using NexusForever.Game.Static.PublicEvent;
using NexusForever.Game.Static.Quest;
using NexusForever.Game.Static.Spell;
using NexusForever.GameTable.Model;
using NexusForever.Network;
using NexusForever.Network.World.Message.Static;
using NexusForever.Network.World.Entity.Command;

namespace NexusForever.Bot;

internal sealed record RealmInfo(uint AccountId, byte[] SessionKey, ushort Port, string RealmName);
internal sealed record CharacterCreateResult(ulong CharacterId, uint WorldId, byte Result);
internal sealed record QuestStateUpdate(ushort QuestId, QuestState State, uint QuestObjectiveId);
internal sealed record QuestObjectiveUpdate(ushort QuestId, uint Index, uint Completed);
internal sealed record SpellCastStart(
    uint ServerUniqueId,
    uint CasterId,
    uint PrimaryTargetId,
    uint? ClientUniqueId,
    uint Spell4Id = 0u,
    uint RootSpell4Id = 0u,
    uint ParentSpell4Id = 0u);
/// <summary>One damage or heal result in a ServerSpellGo: what one spell effect did to one target.</summary>
internal sealed record SpellGoResult(
    uint TargetId,
    uint Spell4EffectId,
    uint EffectUniqueId,
    uint RawDamage,
    uint Absorbed,
    uint ShieldAbsorbed,
    uint Amount,
    uint Overkill,
    bool Killed,
    CombatResult Result,
    DamageType DamageType);
internal sealed record SpellGoInfo(
    uint ServerUniqueId,
    IReadOnlyList<uint> TargetIds,
    IReadOnlyList<SpellGoResult> Results);
internal sealed record EntityStatFloat(uint UnitId, Stat Stat, float Value);
internal sealed record SpellCastResult(uint ClientUniqueId, uint Spell4Id, CastResult Result);
internal sealed record ActionSetSlot(ushort BagIndex, ShortcutType ShortcutType, uint ObjectId);
internal sealed record ActionSetInfo(byte SpecIndex, bool Unlocked, IReadOnlyList<ActionSetSlot> Slots);
internal sealed record QuestInitInfo(
    IReadOnlySet<ushort> CompletedQuestIds,
    IReadOnlyDictionary<ushort, QuestState> InactiveQuestStates);
internal sealed record ResurrectionShow(
    uint GhostId,
    uint RezCost,
    uint TimeUntilRezMs,
    bool Dead,
    ResurrectionType Flags,
    bool HasCasterRezRequest,
    uint TimeUntilWakeHereMs,
    uint TimeUntilForceRezMs);
internal sealed record EntityStatInteger(uint UnitId, Stat Stat, uint Value);
internal sealed record UnitCombatState(uint UnitId, bool InCombat);
internal sealed record InventoryItemInfo(
    ulong Guid,
    uint ItemId,
    InventoryLocation Location,
    uint BagIndex,
    uint StackCount);
internal sealed record PlayerCreateInfo(byte ActiveSpec, IReadOnlyList<InventoryItemInfo> Inventory);
internal sealed record LootItemInfo(
    uint LootUnitId,
    LootItemType Type,
    uint StaticId,
    uint Amount,
    bool CanLoot,
    bool RequiresRoll,
    bool Delivered);
internal sealed record PartyIdentity(ushort RealmId, ulong CharacterId);
internal sealed record PartyGroupMember(PartyIdentity Identity, string Name, byte Level, ushort WorldZoneId, uint GroupIndex, uint Flags);
internal sealed record PartyGroupJoin(ulong GroupId, PartyIdentity Leader, IReadOnlyList<PartyGroupMember> Members);
internal sealed record PartyPosition(PartyIdentity Identity, Vector3 Position, ushort WorldId, uint WorldZoneId, uint Flags);
internal sealed record PartyMemberStat(PartyIdentity Identity, byte Level, float Health, float MaxHealth);
internal sealed record PartyChat(ChatChannelType Channel, PartyIdentity From, string FromName, string Text);
internal sealed record PartyInvite(ulong GroupId, IReadOnlyList<string> MemberNames);
internal sealed record PartyMemberFlags(PartyIdentity Identity, uint Flags);
internal sealed record PartyGroupLeave(ulong GroupId, RemoveReason Reason);
internal sealed record PartyKnownSpell(uint Spell4BaseId, byte Tier, byte SpecIndex, bool Active = true);
internal sealed record LootNotification(uint OwnerUnitId, IReadOnlyList<LootItemInfo> Items);
internal sealed record LootGrant(uint OwnerUnitId, uint LooterUnitId, LootItemInfo Item);
internal sealed record PathInitialiseInfo(
    NexusForever.Game.Static.PlayerPath.Path ActivePath,
    IReadOnlyList<uint> Progress,
    PathUnlockedMask UnlockedMask);
internal sealed record PathMissionStatus(
    ushort MissionId,
    bool Completed,
    uint Progress,
    uint StateFlags,
    PathMissionState? State,
    uint GiverUnitId);
internal sealed record PathEpisodeProgress(ushort EpisodeId, IReadOnlyList<PathMissionStatus> Missions);
/// <summary>
/// A Settler improvement tier exactly as the server reports it: zero-based, or -1 when the group is inactive.
/// </summary>
internal sealed record SettlerImprovementStatus(ushort HubId, ushort GroupId, int Tier);
internal sealed record ScientistExperimentationInvoke(uint UnitId, IReadOnlyList<uint> CurrentPattern);
internal sealed record PathSoldierHoldoutWave(ushort EventId, uint WaveIndex, bool IsBoss);
internal sealed record PathSoldierHoldoutStatus(
    ushort EventId,
    uint UnitCount,
    bool IsBoss,
    PlayerPathSoldierEventMode Mode,
    int DelayTime,
    int WaveIndex,
    int StartTimeOffset);
internal sealed record PublicEventObjectiveInfo(
    uint ObjectiveId,
    PublicEventStatus Status,
    uint ObjectiveData,
    uint DynamicMax,
    float DisplayCount);
internal sealed record PublicEventStartInfo(uint EventId, PublicEventTeam Team, IReadOnlyList<PublicEventObjectiveInfo> Objectives);
internal sealed record PublicEventEndInfo(uint EventId, PublicEventRemoveReason Reason, uint ElapsedTimeMs);

internal static class PacketCodec
{
    public static PublicEventStartInfo ParsePublicEventStart(byte[] body) => Read(body, reader =>
    {
        uint eventId = reader.ReadUInt(14);
        PublicEventTeam team = reader.ReadEnum<PublicEventTeam>(14);
        _ = reader.ReadUInt();
        _ = reader.ReadBit();
        uint count = reader.ReadUInt();
        var objectives = new List<PublicEventObjectiveInfo>(checked((int)count));
        for (uint i = 0; i < count; i++)
            objectives.Add(ReadPublicEventObjective(reader));
        return new PublicEventStartInfo(eventId, team, objectives);
    });

    public static PublicEventObjectiveInfo ParsePublicEventObjectiveUpdate(byte[] body)
        => Read(body, ReadPublicEventObjective);

    public static PublicEventObjectiveInfo ParsePublicEventObjectiveStatusUpdate(byte[] body) => Read(body, reader =>
    {
        uint objectiveId = reader.ReadUInt(15);
        (PublicEventStatus status, uint objectiveData, uint dynamicMax, float displayCount) = ReadPublicEventObjectiveStatus(reader);
        return new PublicEventObjectiveInfo(objectiveId, status, objectiveData, dynamicMax, displayCount);
    });

    public static PublicEventEndInfo ParsePublicEventEnd(byte[] body) => Read(body, reader =>
        new PublicEventEndInfo(reader.ReadUInt(14), reader.ReadEnum<PublicEventRemoveReason>(32), reader.ReadUInt()));

    public static byte[] ClientHelloAuth(string email, Guid token) => Write(writer =>
    {
        writer.Write(16042u);
        writer.Write(0x1588ul);
        writer.WriteStringFixed(email);
        writer.WriteBytes(Guid.NewGuid().ToByteArray());
        writer.WriteBytes(token.ToByteArray());
        writer.Write(0u);
        writer.Write(Language.English, 32);
        writer.Write(0u);
        writer.Write(0u);

        writer.WriteStringWide("GenuineIntel");
        writer.WriteStringWide("Headless CPU");
        writer.WriteStringWide("NexusForever.Bot");
        writer.Write(6u);
        writer.Write(6u);
        writer.Write(0u);
        writer.Write(3000u);
        writer.Write(4u);
        writer.Write(8192u);
        writer.WriteStringWide("Headless Adapter");
        writer.Write(0u);
        writer.Write(0u);
        writer.Write(0u);
        writer.Write(0u);
        writer.Write(512u);
        writer.Write(0x10009u);
        writer.Write(10u << 16);
        writer.Write(0u);
        writer.Write(1u);
        writer.Write(9u);
    });

    public static byte[] ClientHelloRealm(uint accountId, byte[] sessionKey, string email) => Write(writer =>
    {
        writer.Write(accountId);
        writer.WriteBytes(sessionKey, 16);
        writer.Write(0ul);
        writer.WriteStringWide(email);
        writer.Write(3u);
    });

    public static byte[] ClientCharacterCreate(CharacterCreationEntry creation, string name, BotPath path) => Write(writer =>
    {
        writer.Write(creation.Id);
        writer.WriteStringWide(name);
        writer.Write((byte)path, 3);
        writer.Write(0u);
        writer.Write(0u);
    });

    public static byte[] ClientCharacterSelect(ulong characterId) => Write(writer => writer.Write(characterId));
    public static byte[] ClientEnteredWorld(ushort worldZoneId = 0) => Write(writer => writer.Write(worldZoneId, 15));
    public static byte[] ClientCharacterDelete(ulong characterId) => Write(writer => writer.Write(characterId));
    public static byte[] ClientLogoutRequest(bool initiated = true) => Write(writer => writer.Write(initiated));
    public static byte[] ClientLogoutConfirm() => [];

    public static byte[] ClientChat(string command, ushort messageId) => Write(writer =>
    {
        writer.Write(ChatChannelType.Command, 14);
        writer.Write(0ul);
        writer.WriteStringWide(command);
        writer.Write((byte)0, 5);
        writer.Write(messageId);
    });

    public static byte[] ClientPartyChat(string text, ushort messageId) => Write(writer =>
    {
        writer.Write(ChatChannelType.Party, 14);
        writer.Write(0ul);
        writer.WriteStringWide(text);
        writer.Write((byte)0, 5);
        writer.Write(messageId);
    });

    public static byte[] ClientGroupRequestJoin(string name) => Write(writer =>
    {
        writer.WriteStringWide(name);
        writer.WriteStringWide("");
    });

    public static byte[] ClientGroupInviteResponse(ulong groupId, bool accept) => Write(writer =>
    {
        writer.Write(groupId);
        writer.Write(accept);
        writer.Write(0u);
    });

    public static byte[] ClientGroupLeave(ulong groupId) => Write(writer =>
    {
        writer.Write(groupId);
        writer.Write(false);
    });

    public static byte[] ClientGroupRequestJoinResponse(ulong groupId, string inviteeName, bool accept) => Write(writer =>
    {
        writer.Write(groupId);
        writer.Write(accept);
        writer.WriteStringWide(inviteeName);
    });

    public static byte[] ClientLootRollPass(uint ownerUnitId, uint lootUnitId) => Write(writer =>
    {
        writer.Write(ownerUnitId);
        writer.Write(lootUnitId);
        writer.Write(LootRollAction.Pass, 2);
    });

    public static byte[] ClientPartyActionSet(byte specIndex, IReadOnlyList<uint> spell4BaseIds) => Write(writer =>
    {
        writer.Write((byte)spell4BaseIds.Count, 4);
        foreach (uint spell4BaseId in spell4BaseIds)
            writer.Write(spell4BaseId);
        writer.Write(specIndex, 3);
        writer.Write((byte)0, 5); // no tier changes
        writer.Write((byte)0, 7); // no AMP changes
    });

    public static byte[] ClientAbilityBookActivateSpell(uint spell4Id) => Write(writer =>
    {
        writer.Write(spell4Id, 18);
        writer.Write(true);
    });

    public static byte[] ClientEntityInteract(uint guid, InteractionType type) => Write(writer =>
    {
        writer.Write(guid);
        writer.Write(type, 7);
    });

    public static byte[] ClientQuestAccept(ushort questId) => Write(writer =>
    {
        writer.Write((ushort)300, 9);
        writer.Write(0u);
        writer.Write(questId, 15);
    });

    public static byte[] ClientQuestAccept(ushort questId, InventoryLocation location, uint bagIndex) => Write(writer =>
    {
        writer.Write(location, 9);
        writer.Write(bagIndex);
        writer.Write(questId, 15);
    });

    public static byte[] ClientQuestComplete(ushort questId, bool communicator = false) => Write(writer =>
    {
        writer.Write(questId, 15);
        writer.Write((ushort)0, 15);
        writer.Write(communicator); // IsCommunicatorMsg: turn in over the communicator (quests without a receiver creature)
    });

    public static byte[] ClientQuestAbandon(ushort questId) => Write(writer => writer.Write(questId, 15));

    public static byte[] ClientResurrectAccept(uint unitId, ResurrectionType type) => Write(writer =>
    {
        writer.Write(unitId);
        writer.Write(type, 32);
    });

    public static byte[] ClientActivateUnit(uint guid) => Write(writer => writer.Write(guid));
    public static byte[] ClientEntitySelect(uint guid) => Write(writer => writer.Write(guid));

    // ClientPathScientistRequestScanbot.Read: uint profile followed by the one-bit GameCommand flag.
    public static byte[] ClientPathScientistRequestScanbot(uint profile = 0u, bool isGameCommand = false) => Write(writer =>
    {
        writer.Write(profile);
        writer.Write(isGameCommand);
    });

    // Both scientist path-action packets have zero-byte payloads.
    public static byte[] ClientPathScientistScan() => [];
    public static byte[] ClientPathScientistDismissScanbot() => [];

    // ClientPathMissionAttemptScientistExperimentation.Read reads exactly four uint pattern ids.
    public static byte[] ClientPathMissionAttemptScientistExperimentation(IReadOnlyList<uint> choices)
    {
        if (choices.Count != 4)
            throw new ArgumentException("A scientist experimentation attempt requires exactly four choices.", nameof(choices));
        return Write(writer =>
        {
            foreach (uint choice in choices)
                writer.Write(choice);
        });
    }

    // ClientPathSettlerImprovementBuildTier.Read: 14-bit group id, then zero-based uint tier.
    public static byte[] ClientPathSettlerImprovementBuildTier(uint improvementGroupId, uint tier) => Write(writer =>
    {
        writer.Write(improvementGroupId, 14);
        writer.Write(tier);
    });
    public static byte[] ClientItemMove(InventoryLocation fromLocation, uint fromBagIndex, InventoryLocation toLocation, uint toBagIndex) => Write(writer =>
    {
        writer.Write(fromLocation, 9);
        writer.Write(fromBagIndex);
        writer.Write(toLocation, 9);
        writer.Write(toBagIndex);
    });

    public static byte[] ClientItemDelete(InventoryLocation location, uint bagIndex) => Write(writer =>
    {
        writer.Write(location, 9);
        writer.Write(bagIndex);
    });
    public static byte[] ClientLootItem(uint ownerUnitId, uint lootUnitId) => Write(writer =>
    {
        writer.Write(ownerUnitId);
        writer.Write(lootUnitId);
        writer.Write(false); // ClientLootItem.Request: false collects the item.
    });

    public static byte[] ClientEntityCommand(Vector3 position, Vector3 rotation) => Write(writer =>
    {
        writer.Write(unchecked((uint)Environment.TickCount64));
        writer.Write(2u);

        writer.Write(EntityCommand.SetPosition, 5);
        new SetPositionCommand
        {
            Position = position,
            Blend = false
        }.Write(writer);

        writer.Write(EntityCommand.SetRotation, 5);
        new SetRotationCommand
        {
            Rotation = rotation,
            Blend = false
        }.Write(writer);
    });

    /// <summary>
    /// Player-style on-foot movement. The order mirrors MovementManager's relay groups: position, velocity, move,
    /// rotation, state and mode. Sending the zero values with StateFlags.None is the explicit end-of-run packet.
    /// </summary>
    public static byte[] ClientPlayerMovement(
        Vector3 position,
        Vector3 velocity,
        Vector3 move,
        Vector3 rotation,
        StateFlags state) => Write(writer =>
    {
        writer.Write(unchecked((uint)Environment.TickCount64));
        writer.Write(6u);

        writer.Write(EntityCommand.SetPosition, 5);
        new SetPositionCommand { Position = position, Blend = false }.Write(writer);
        writer.Write(EntityCommand.SetVelocity, 5);
        new SetVelocityCommand { Velocity = velocity, Blend = false }.Write(writer);
        writer.Write(EntityCommand.SetMove, 5);
        new SetMoveCommand { Move = move, Blend = false }.Write(writer);
        writer.Write(EntityCommand.SetRotation, 5);
        new SetRotationCommand { Rotation = rotation, Blend = false }.Write(writer);
        writer.Write(EntityCommand.SetState, 5);
        new SetStateCommand { State = state }.Write(writer);
        writer.Write(EntityCommand.SetMode, 5);
        new SetModeCommand { Mode = ModeType.Walk }.Write(writer);
    });

    public static byte[] ClientActivateUnitCast(uint uniqueId, uint guid) => Write(writer =>
    {
        writer.Write(uniqueId);
        writer.Write(guid);
    });

    public static byte[] ClientSpellClientSideInteraction(uint serverUniqueId) => Write(writer =>
    {
        writer.Write(serverUniqueId);
        writer.Write((byte)1, 3);
        writer.Write(0u);
    });

    /// <summary>ClientCastObjectiveAbility (0x009D): the quest tracker's ability button, a spell a SpellSuccess objective names.</summary>
    public static byte[] ClientCastObjectiveAbility(uint uniqueId, uint spell4Id, uint targetGuid, Vector3 position) => Write(writer =>
    {
        writer.Write(uniqueId);
        writer.Write(spell4Id, 18);
        writer.Write(targetGuid);
        writer.Write(position.X);
        writer.Write(position.Y);
        writer.Write(position.Z);
    });

    public static byte[] ClientCastSpell(uint uniqueId, ushort bagIndex, uint targetGuid) => Write(writer =>
    {
        writer.Write(uniqueId);
        writer.Write(bagIndex);
        writer.Write(targetGuid);
        writer.Write(true);
    });

    public static byte[] ClientSpellStopCast(uint serverUniqueId) => Write(writer =>
    {
        writer.Write(serverUniqueId);
        writer.Write(CastResult.SpellCancelled, 9u);
        writer.Write(true);
    });

    public static uint ParseAuthDenied(byte[] body) => Read(body, reader => reader.ReadUInt());

    public static RealmInfo ParseRealmInfo(byte[] body) => Read(body, reader =>
    {
        _ = reader.ReadUInt();
        ushort port = reader.ReadUShort();
        byte[] sessionKey = reader.ReadBytes(16);
        uint accountId = reader.ReadUInt();
        string realmName = reader.ReadWideString();
        _ = reader.ReadUInt();
        _ = reader.ReadByte(2);
        _ = reader.ReadUInt(21);
        return new RealmInfo(accountId, sessionKey, port, realmName);
    });

    public static CharacterCreateResult ParseCharacterCreate(byte[] body) => Read(body, reader =>
        new CharacterCreateResult(reader.ReadULong(), reader.ReadUInt(), reader.ReadByte(3)));

    public static (ushort WorldId, Vector3 Position) ParseChangeWorld(byte[] body) => Read(body, reader =>
        (reader.ReadUShort(15), reader.ReadVector3()));

    public static uint ParseMovementControl(byte[] body) => Read(body, reader =>
    {
        _ = reader.ReadUInt();
        _ = reader.ReadBit();
        return reader.ReadUInt();
    });

    public static uint ParsePlayerChanged(byte[] body) => Read(body, reader => reader.ReadUInt());

    public static PlayerCreateInfo ParsePlayerCreate(byte[] body) => Read(body, reader =>
    {
        uint inventoryCount = reader.ReadUInt();
        var inventory = new List<InventoryItemInfo>(checked((int)inventoryCount));
        for (uint i = 0; i < inventoryCount; i++)
            inventory.Add(ReadInventoryItem(reader));
        for (int i = 0; i < 16; i++)
            _ = reader.ReadULong();
        _ = reader.ReadUInt();
        _ = reader.ReadUInt();
        _ = reader.ReadUInt();
        _ = reader.ReadUInt();
        _ = reader.ReadUInt();
        return new PlayerCreateInfo(reader.ReadByte(3), inventory);
    });

    public static ActionSetInfo ParseActionSet(byte[] body) => Read(body, reader =>
    {
        byte specIndex = reader.ReadByte(3);
        bool unlocked = reader.ReadByte(2) != 0;
        _ = reader.ReadByte(6);
        byte count = reader.ReadByte(6);
        var slots = new List<ActionSetSlot>(count);
        for (int i = 0; i < count; i++)
        {
            ShortcutType shortcutType = reader.ReadEnum<ShortcutType>(4);
            _ = reader.ReadEnum<InventoryLocation>(9);
            uint bagIndex = reader.ReadUInt();
            uint objectId = reader.ReadUInt();
            if (bagIndex <= ushort.MaxValue)
                slots.Add(new ActionSetSlot((ushort)bagIndex, shortcutType, objectId));
        }
        return new ActionSetInfo(specIndex, unlocked, slots);
    });

    public static uint ParseEntityDestroy(byte[] body) => Read(body, reader => reader.ReadUInt());

    public static QuestStateUpdate ParseQuestState(byte[] body) => Read(body, reader =>
        new QuestStateUpdate(reader.ReadUShort(15), reader.ReadEnum<QuestState>(32), reader.ReadUInt()));

    public static QuestObjectiveUpdate ParseQuestObjective(byte[] body) => Read(body, reader =>
        new QuestObjectiveUpdate(reader.ReadUShort(15), reader.ReadUInt(), reader.ReadUInt()));

    public static GenericError ParseGenericError(byte[] body) => Read(body, reader => reader.ReadEnum<GenericError>(8));

    // ServerItemError.Write: ulong item guid, then the GenericError (ItemInventoryFull when a gathered item has no bag slot)
    public static GenericError ParseItemError(byte[] body) => Read(body, reader =>
    {
        _ = reader.ReadULong();
        return reader.ReadEnum<GenericError>(8);
    });

    public static SpellCastStart ParseSpellStart(byte[] body) => Read(body, reader =>
    {
        uint serverUniqueId = reader.ReadUInt();
        uint spell4Id = reader.ReadUInt(18);
        uint rootSpell4Id = reader.ReadUInt(18);
        uint parentSpell4Id = reader.ReadUInt(18);
        uint casterId = reader.ReadUInt();
        _ = reader.ReadUShort();
        uint primaryTargetId = reader.ReadUInt();
        return new SpellCastStart(serverUniqueId, casterId, primaryTargetId, null, spell4Id, rootSpell4Id, parentSpell4Id);
    });

    /// <summary>
    /// The target ids plus damage and heal results of a ServerSpellGo (ServerSpellGo.Write, TargetInfo, EffectInfo,
    /// SpellEffectResult). Target ids cover non-damage effects too; damage results include the raw amount, what absorbs and
    /// the shield took and what reached health. A multi-phase spell sends earlier results again with every phase; the caller
    /// tells them apart by EffectUniqueId.
    /// </summary>
    public static SpellGoInfo ParseSpellGo(byte[] body) => Read(body, reader =>
    {
        uint serverUniqueId = reader.ReadUInt();
        _ = reader.ReadBit();
        _ = reader.ReadVector3();
        var targetIds = new List<uint>();
        var results = new List<SpellGoResult>();
        byte targets = reader.ReadByte();
        for (int target = 0; target < targets; target++)
        {
            uint unitId = reader.ReadUInt();
            targetIds.Add(unitId);
            _ = reader.ReadByte();
            _ = reader.ReadByte();
            _ = reader.ReadUShort();
            _ = reader.ReadByte(4);
            byte effects = reader.ReadByte();
            for (int effect = 0; effect < effects; effect++)
            {
                uint effectId = reader.ReadUInt(19);
                uint effectUniqueId = reader.ReadUInt();
                _ = reader.ReadUInt();
                _ = reader.ReadInt();
                if (reader.ReadByte(2) != 1)
                {
                    _ = reader.ReadBit();
                    continue;
                }
                uint raw = reader.ReadUInt();
                _ = reader.ReadUInt();
                uint absorbed = reader.ReadUInt();
                uint shield = reader.ReadUInt();
                uint amount = reader.ReadUInt();
                uint overkill = reader.ReadUInt();
                _ = reader.ReadUInt();
                bool killed = reader.ReadBit();
                CombatResult result = reader.ReadEnum<CombatResult>(4);
                DamageType damageType = reader.ReadEnum<DamageType>(3);
                byte additional = reader.ReadByte();
                for (int extra = 0; extra < additional; extra++)
                {
                    for (int field = 0; field < 7; field++)
                        _ = reader.ReadUInt();
                    _ = reader.ReadByte(3);
                }
                results.Add(new SpellGoResult(unitId, effectId, effectUniqueId, raw, absorbed, shield, amount, overkill, killed, result, damageType));
            }
        }
        return new SpellGoInfo(serverUniqueId, targetIds, results);
    });

    public static SpellCastStart ParseSpellConfirmCast(byte[] body) => Read(body, reader =>
    {
        uint clientUniqueId = reader.ReadUInt();
        uint serverUniqueId = reader.ReadUInt();
        uint casterId = reader.ReadUInt();
        return new SpellCastStart(serverUniqueId, casterId, 0u, clientUniqueId);
    });

    public static SpellCastResult ParseSpellCastResult(byte[] body) => Read(body, reader =>
        new SpellCastResult(reader.ReadUInt(), reader.ReadUInt(18), reader.ReadEnum<CastResult>(9)));

    public static uint ParseSpellFinish(byte[] body) => Read(body, reader => reader.ReadUInt());

    // ServerSpellGo.Write starts with the ServerUniqueId of the cast that ran.
    public static uint ParseSpellGoId(byte[] body) => Read(body, reader => reader.ReadUInt());

    public static (uint UnitId, bool Dead) ParseEntityDeathState(byte[] body) => Read(body, reader =>
        (reader.ReadUInt(), reader.ReadBit()));

    public static ResurrectionShow ParseResurrectionShow(byte[] body) => Read(body, reader =>
    {
        uint ghostId = reader.ReadUInt();
        uint rezCost = reader.ReadUInt();
        uint timeUntilRezMs = reader.ReadUInt();
        bool dead = reader.ReadBit();
        ResurrectionType flags = reader.ReadEnum<ResurrectionType>(8);
        bool hasCasterRezRequest = reader.ReadBit();
        uint timeUntilWakeHereMs = reader.ReadUInt();
        uint timeUntilForceRezMs = reader.ReadUInt();
        return new ResurrectionShow(
            ghostId,
            rezCost,
            timeUntilRezMs,
            dead,
            flags,
            hasCasterRezRequest,
            timeUntilWakeHereMs,
            timeUntilForceRezMs);
    });

    public static (uint UnitId, uint Health) ParseEntityHealthUpdate(byte[] body) => Read(body, reader =>
        (reader.ReadUInt(), reader.ReadUInt()));

    public static UnitCombatState ParseUnitCombatState(byte[] body) => Read(body, reader =>
        new UnitCombatState(reader.ReadUInt(), reader.ReadBit()));

    public static EntityStatInteger ParseEntityStatInteger(byte[] body) => Read(body, reader =>
        new EntityStatInteger(reader.ReadUInt(), reader.ReadEnum<Stat>(5), reader.ReadUInt()));

    public static EntityStatFloat ParseEntityStatFloat(byte[] body) => Read(body, reader =>
        new EntityStatFloat(reader.ReadUInt(), reader.ReadEnum<Stat>(5), reader.ReadSingle()));

    public static LootNotification ParseLootNotify(byte[] body) => Read(body, reader =>
    {
        uint ownerUnitId = reader.ReadUInt();
        _ = reader.ReadUInt(); // ParentUnitId
        _ = reader.ReadBit(); // Explosion
        uint count = reader.ReadUInt();
        var items = new List<LootItemInfo>(checked((int)count));
        for (uint i = 0; i < count; i++)
            items.Add(ReadLootItem(reader));
        return new LootNotification(ownerUnitId, items);
    });

    public static LootGrant ParseLootGrant(byte[] body) => Read(body, reader =>
        new LootGrant(reader.ReadUInt(), reader.ReadUInt(), ReadLootItem(reader)));

    public static uint ParseLootRemove(byte[] body) => Read(body, reader => reader.ReadUInt());

    public static InventoryItemInfo ParseItemAdd(byte[] body) => Read(body, ReadInventoryItem);

    public static (ulong Guid, uint StackCount) ParseItemStackCountUpdate(byte[] body) => Read(body, reader =>
    {
        ulong guid = reader.ReadULong();
        uint stackCount = reader.ReadUInt();
        _ = reader.ReadByte(6); // ItemUpdateReason
        return (guid, stackCount);
    });

    /// <summary>ServerItemMove / ServerItemSwap: the guid of the item now at the destination (ItemDragDrop.Guid; the packed drag-drop location follows).</summary>
    public static ulong ParseItemMovedGuid(byte[] body) => Read(body, reader => reader.ReadULong());

    /// <summary>ServerItemSwap: To (the dragged item: Guid, DragDrop) then From (the item it displaced).</summary>
    public static (ulong Moved, ulong SwappedOut) ParseItemSwapGuids(byte[] body) => Read(body, reader =>
    {
        ulong moved = reader.ReadULong();
        _ = reader.ReadULong();
        ulong swappedOut = reader.ReadULong();
        return (moved, swappedOut);
    });

    public static ulong ParseItemDelete(byte[] body) => Read(body, reader =>
    {
        ulong guid = reader.ReadULong();
        _ = reader.ReadByte(6); // ItemUpdateReason
        return guid;
    });

    public static QuestInitInfo ParseQuestInit(byte[] body) => Read(body, reader =>
    {
        var completed = new HashSet<ushort>();
        var inactive = new Dictionary<ushort, QuestState>();

        uint completedCount = reader.ReadUInt();
        for (uint i = 0; i < completedCount; i++)
        {
            completed.Add(reader.ReadUShort(15));
            _ = reader.ReadBit();
        }

        uint inactiveCount = reader.ReadUInt();
        for (uint i = 0; i < inactiveCount; i++)
        {
            ushort questId = reader.ReadUShort(15);
            inactive[questId] = reader.ReadEnum<QuestState>(4);
        }

        uint activeCount = reader.ReadUInt();
        for (uint i = 0; i < activeCount; i++)
        {
            _ = reader.ReadUShort(15);
            _ = reader.ReadByte(4);
            _ = reader.ReadUInt();
            _ = reader.ReadUInt();
            uint objectiveCount = reader.ReadUInt();
            for (uint objective = 0; objective < objectiveCount; objective++)
                _ = reader.ReadUInt();
            _ = reader.ReadUInt();
            for (uint objective = 0; objective < objectiveCount; objective++)
                _ = reader.ReadUInt();
        }

        _ = reader.ReadULong();
        return new QuestInitInfo(completed, inactive);
    });

    public static PathInitialiseInfo ParsePathInitialise(byte[] body) => Read(body, reader =>
    {
        NexusForever.Game.Static.PlayerPath.Path activePath = reader.ReadEnum<NexusForever.Game.Static.PlayerPath.Path>(3);
        uint[] progress = Enumerable.Range(0, 4).Select(_ => reader.ReadUInt()).ToArray();
        PathUnlockedMask mask = reader.ReadEnum<PathUnlockedMask>(4);
        _ = reader.ReadSingle();
        return new PathInitialiseInfo(activePath, progress, mask);
    });

    public static ushort ParsePathCurrentEpisode(byte[] body) => Read(body, reader =>
    {
        _ = reader.ReadUShort(15);
        return reader.ReadUShort(14);
    });

    public static PathEpisodeProgress ParsePathEpisodeProgress(byte[] body) => Read(body, reader =>
    {
        ushort episodeId = reader.ReadUShort(14);
        ushort count = reader.ReadUShort(16);
        var missions = new List<PathMissionStatus>(count);
        for (int i = 0; i < count; i++)
            missions.Add(ReadPathMission(reader, includeState: false));
        return new PathEpisodeProgress(episodeId, missions);
    });

    public static IReadOnlyList<PathMissionStatus> ParsePathMissionActivate(byte[] body) => Read(body, reader =>
    {
        uint count = reader.ReadUInt();
        var missions = new List<PathMissionStatus>(checked((int)count));
        for (uint i = 0; i < count; i++)
            missions.Add(ReadPathMission(reader, includeState: true));
        return missions;
    });

    public static PathMissionStatus ParsePathMissionUpdate(byte[] body)
        => Read(body, reader => ReadPathMission(reader, includeState: false));

    public static ushort ParsePathMissionAdvanced(byte[] body)
        => Read(body, reader => reader.ReadUShort(14));

    public static SettlerImprovementStatus ParsePathSettlerBuildStatus(byte[] body) => Read(body, reader =>
    {
        ushort hubId = reader.ReadUShort(14);
        return ReadSettlerImprovementStatus(reader, hubId);
    });

    public static IReadOnlyList<SettlerImprovementStatus> ParsePathSettlerBuildStatusList(byte[] body) => Read(body, reader =>
    {
        ushort hubId = reader.ReadUShort(14);
        int count = reader.ReadInt();
        if (count is < 0 or > 16384)
            throw new InvalidDataException($"Invalid Settler improvement status count {count}.");

        var statuses = new List<SettlerImprovementStatus>(count);
        for (int i = 0; i < count; i++)
            statuses.Add(ReadSettlerImprovementStatus(reader, hubId));
        return statuses;
    });

    // ServerPathScientistExperimentationInvoke.Write: uint UnitId followed by CurrentPattern[4].
    public static ScientistExperimentationInvoke ParsePathScientistExperimentationInvoke(byte[] body)
        => Read(body, reader => new ScientistExperimentationInvoke(
            reader.ReadUInt(),
            Enumerable.Range(0, 4).Select(_ => reader.ReadUInt()).ToArray()));

    public static PathSoldierHoldoutWave ParsePathSoldierHoldoutNextWave(byte[] body) => Read(body, reader =>
        new PathSoldierHoldoutWave(reader.ReadUShort(14), reader.ReadUInt(), reader.ReadBit()));

    public static PathSoldierHoldoutStatus ParsePathSoldierHoldoutStatus(byte[] body) => Read(body, reader =>
    {
        ushort eventId = reader.ReadUShort(14);
        uint unitCount = reader.ReadUInt();
        for (uint i = 0; i < unitCount; i++)
        {
            _ = reader.ReadUInt();
            _ = reader.ReadEnum<TowerDefenseUnitType>(32);
        }
        _ = reader.ReadUInt();
        bool isBoss = reader.ReadBit();
        PlayerPathSoldierEventMode mode = reader.ReadEnum<PlayerPathSoldierEventMode>(32);
        int delayTime = reader.ReadInt();
        int waveIndex = reader.ReadInt();
        _ = reader.ReadSingle();
        _ = reader.ReadSingle();
        int startTimeOffset = reader.ReadInt();
        return new PathSoldierHoldoutStatus(
            eventId,
            unitCount,
            isBoss,
            mode,
            delayTime,
            waveIndex,
            startTimeOffset);
    });

    public static ushort ParsePathSoldierHoldoutDeath(byte[] body)
        => Read(body, reader => reader.ReadUShort(14));

    public static (ushort EventId, PlayerPathSoldierResult Result) ParsePathSoldierHoldoutEnd(byte[] body)
        => Read(body, reader => (reader.ReadUShort(14), reader.ReadEnum<PlayerPathSoldierResult>(32)));

    public static byte ParseCharacterDeleteResult(byte[] body) => Read(body, reader => reader.ReadByte(6));
    public static CharacterSelectResult ParseCharacterSelectFail(byte[] body)
        => Read(body, reader => reader.ReadEnum<CharacterSelectResult>(3));

    public static (uint Position, uint WaitSeconds, bool IsGuest) ParseQueueStatus(byte[] body) => Read(body, reader =>
        (reader.ReadUInt(), reader.ReadUInt(), reader.ReadBit()));

    public static PartyGroupJoin ParseGroupJoin(byte[] body) => Read(body, reader =>
    {
        _ = ReadPartyIdentity(reader); // packet recipient
        ulong groupId = reader.ReadULong();
        _ = reader.ReadUInt(); // GroupFlags
        int memberCount = reader.ReadInt();
        _ = reader.ReadUInt(); // max group size
        _ = reader.ReadByte(3); // loot rule
        _ = reader.ReadByte(3);
        _ = reader.ReadByte(4);
        _ = reader.ReadByte(2);
        var members = new List<PartyGroupMember>(memberCount);
        for (int i = 0; i < memberCount; i++)
            members.Add(ReadPartyGroupMember(reader));
        PartyIdentity leader = ReadPartyIdentity(reader);
        _ = reader.ReadUShort(14); // realm id repeated by the protocol
        int markerCount = reader.ReadInt();
        for (int i = 0; i < markerCount; i++)
        {
            _ = reader.ReadUInt();
            _ = reader.ReadUInt();
        }
        return new PartyGroupJoin(groupId, leader, members);
    });

    public static IReadOnlyList<PartyKnownSpell> ParseAbilityBook(byte[] body) => Read(body, reader =>
    {
        uint count = reader.ReadUInt();
        var spells = new List<PartyKnownSpell>(checked((int)count));
        for (uint i = 0; i < count; i++)
            spells.Add(new PartyKnownSpell(reader.ReadUInt(18), reader.ReadByte(4), reader.ReadByte(3)));
        return spells;
    });

    public static PartyKnownSpell ParseSpellUpdate(byte[] body) => Read(body, reader =>
        new PartyKnownSpell(reader.ReadUInt(18), reader.ReadByte(4), reader.ReadByte(3), reader.ReadBit()));

    public static PartyInvite ParseGroupInvite(byte[] body) => Read(body, reader =>
    {
        ulong groupId = reader.ReadULong();
        _ = reader.ReadUInt();
        _ = reader.ReadUInt();
        int count = reader.ReadInt();
        var names = new List<string>(count);
        for (int i = 0; i < count; i++)
            names.Add(ReadPartyGroupCharacter(reader).Name);
        return new PartyInvite(groupId, names);
    });

    public static PartyMemberFlags ParseGroupMemberFlags(byte[] body) => Read(body, reader =>
    {
        _ = reader.ReadULong();
        _ = reader.ReadUInt();
        PartyIdentity identity = ReadPartyIdentity(reader);
        uint flags = reader.ReadUInt();
        return new PartyMemberFlags(identity, flags);
    });

    public static PartyIdentity ParseGroupRemovedIdentity(byte[] body) => Read(body, reader =>
    {
        _ = reader.ReadULong();
        _ = reader.ReadUInt();
        return ReadPartyIdentity(reader);
    });

    public static PartyGroupLeave ParseGroupLeave(byte[] body) => Read(body, reader =>
        new PartyGroupLeave(reader.ReadULong(), reader.ReadEnum<RemoveReason>(4)));

    public static PartyGroupMember ParseGroupMemberAdd(byte[] body) => Read(body, reader =>
    {
        _ = reader.ReadULong();
        _ = reader.ReadUInt();
        return ReadPartyGroupMember(reader);
    });

    public static (ulong GroupId, PartyGroupMember Member) ParseGroupJoinRequest(byte[] body) => Read(body, reader =>
        (reader.ReadULong(), ReadPartyGroupMember(reader)));

    public static IReadOnlyList<PartyPosition> ParseGroupPositions(byte[] body) => Read(body, reader =>
    {
        _ = reader.ReadULong();
        ushort worldId = reader.ReadUShort(15);
        uint count = reader.ReadUInt();
        PartyIdentity[] identities = Enumerable.Range(0, checked((int)count)).Select(_ => ReadPartyIdentity(reader)).ToArray();
        Vector3[] positions = Enumerable.Range(0, checked((int)count)).Select(_ => reader.ReadVector3()).ToArray();
        uint[] zones = Enumerable.Range(0, checked((int)count)).Select(_ => reader.ReadUInt()).ToArray();
        uint[] flags = Enumerable.Range(0, checked((int)count)).Select(_ => reader.ReadUInt()).ToArray();
        return identities.Select((identity, i) => new PartyPosition(identity, positions[i], worldId, zones[i], flags[i])).ToArray();
    });

    public static PartyMemberStat ParseGroupMemberStat(byte[] body) => Read(body, reader =>
    {
        _ = reader.ReadULong();
        PartyIdentity identity = ReadPartyIdentity(reader);
        byte level = reader.ReadByte(7);
        _ = reader.ReadByte(7);
        _ = reader.ReadUInt(17);
        _ = reader.ReadUShort();
        for (int i = 0; i < 5; i++)
        {
            _ = reader.ReadUShort();
            _ = reader.ReadByte();
        }
        float health = reader.ReadPackedFloat();
        float maxHealth = reader.ReadPackedFloat();
        return new PartyMemberStat(identity, level, health, maxHealth);
    });

    public static PartyChat ParseServerChat(byte[] body) => Read(body, reader =>
    {
        ChatChannelType channel = reader.ReadEnum<ChatChannelType>(14);
        _ = reader.ReadULong();
        _ = reader.ReadBit();
        _ = reader.ReadBit();
        _ = reader.ReadBit();
        PartyIdentity from = ReadPartyIdentity(reader);
        string fromName = reader.ReadWideString();
        _ = reader.ReadWideString();
        _ = reader.ReadByte(3);
        string text = reader.ReadWideString();
        return new PartyChat(channel, from, fromName, text);
    });

    public static string ParseServerChatText(byte[] body) => ParseServerChat(body).Text;

    public static string TeleportCommand(Spawn spawn, bool includeWorld)
    {
        string coordinates = string.Create(CultureInfo.InvariantCulture, $"!tele coordinates {spawn.X + 2f:R} {spawn.Y:R} {spawn.Z + 2f:R}");
        return includeWorld ? $"{coordinates} {spawn.WorldId}" : coordinates;
    }

    public static string TeleportCommand(Vector3 position)
        => string.Create(CultureInfo.InvariantCulture, $"!tele coordinates {position.X + 2f:R} {position.Y:R} {position.Z + 2f:R}");

    public static string TeleportCommand(WorldLocation2Entry location, bool includeWorld, float offsetX = 0f)
    {
        string coordinates = string.Create(CultureInfo.InvariantCulture, $"!tele coordinates {location.Position0 + offsetX:R} {location.Position1:R} {location.Position2:R}");
        return includeWorld ? $"{coordinates} {location.WorldId}" : coordinates;
    }

    private static byte[] Write(Action<GamePacketWriter> action)
    {
        using var stream = new MemoryStream();
        using var writer = new GamePacketWriter(stream);
        action(writer);
        writer.FlushBits();
        return stream.ToArray();
    }

    private static T Read<T>(byte[] body, Func<GamePacketReader, T> action)
    {
        using var stream = new MemoryStream(body, writable: false);
        using var reader = new GamePacketReader(stream);
        return action(reader);
    }

    private static PublicEventObjectiveInfo ReadPublicEventObjective(GamePacketReader reader)
    {
        uint objectiveId = reader.ReadUInt(15);
        (PublicEventStatus status, uint objectiveData, uint dynamicMax, float displayCount) = ReadPublicEventObjectiveStatus(reader);
        _ = reader.ReadBit();
        _ = reader.ReadUInt();
        _ = reader.ReadUInt();
        uint locations = reader.ReadUInt();
        for (uint i = 0; i < locations; i++)
            _ = reader.ReadUInt();
        uint regions = reader.ReadUInt();
        for (uint i = 0; i < regions; i++)
        {
            _ = reader.ReadUShort(15);
            _ = reader.ReadUInt(17);
        }
        return new PublicEventObjectiveInfo(objectiveId, status, objectiveData, dynamicMax, displayCount);
    }

    private static (PublicEventStatus Status, uint ObjectiveData, uint DynamicMax, float DisplayCount) ReadPublicEventObjectiveStatus(GamePacketReader reader)
    {
        PublicEventStatus status = reader.ReadEnum<PublicEventStatus>(32);
        uint objectiveData = reader.ReadUInt();
        uint dynamicMax = reader.ReadUInt();
        float displayCount = reader.ReadSingle();
        _ = reader.ReadUInt();
        PublicEventObjectiveDataType dataType = reader.ReadEnum<PublicEventObjectiveDataType>(3);
        switch (dataType)
        {
            case PublicEventObjectiveDataType.Empty:
                _ = reader.ReadByte();
                break;
            case PublicEventObjectiveDataType.CapturePointDefend:
            case PublicEventObjectiveDataType.CapturePoint:
                _ = reader.ReadUInt();
                break;
            case PublicEventObjectiveDataType.VirtualItemDepot:
                uint itemCount = reader.ReadUInt();
                for (uint i = 0; i < itemCount; i++)
                {
                    _ = reader.ReadUInt(14);
                    _ = reader.ReadUInt();
                }
                break;
            default:
                throw new InvalidDataException($"Unsupported public event objective data type {dataType}.");
        }
        return (status, objectiveData, dynamicMax, displayCount);
    }

    private static PathMissionStatus ReadPathMission(GamePacketReader reader, bool includeState)
    {
        ushort missionId = reader.ReadUShort(15);
        bool completed = reader.ReadBit();
        uint progress = reader.ReadUInt();
        uint stateFlags = reader.ReadUInt();
        PathMissionState? state = includeState ? reader.ReadEnum<PathMissionState>(3) : null;
        uint giverUnitId = includeState ? reader.ReadUInt() : 0u;
        return new PathMissionStatus(missionId, completed, progress, stateFlags, state, giverUnitId);
    }

    private static SettlerImprovementStatus ReadSettlerImprovementStatus(GamePacketReader reader, ushort hubId)
    {
        ushort groupId = reader.ReadUShort(14);
        int tier = reader.ReadInt();
        _ = reader.ReadUInt(); // remaining time in milliseconds
        _ = reader.ReadUInt(); // bundle count
        return new SettlerImprovementStatus(hubId, groupId, tier);
    }

    private static InventoryItemInfo ReadInventoryItem(GamePacketReader reader)
    {
        ulong guid = reader.ReadULong();
        _ = reader.ReadULong();
        uint itemId = reader.ReadUInt(18);
        InventoryLocation location = reader.ReadEnum<InventoryLocation>(9);
        uint bagIndex = reader.ReadUInt();
        uint stackCount = reader.ReadUInt();
        _ = reader.ReadUInt();
        _ = reader.ReadULong();
        _ = reader.ReadUInt();
        _ = reader.ReadULong();
        _ = reader.ReadSingle();
        _ = reader.ReadUInt();
        _ = reader.ReadByte();
        _ = reader.ReadUInt();
        _ = reader.ReadUInt();
        _ = reader.ReadUInt();
        for (int i = 0; i < 2; i++)
        {
            _ = reader.ReadByte(3);
            _ = reader.ReadUInt();
            _ = reader.ReadUInt();
        }
        _ = reader.ReadUInt(18);
        byte microchipCount = reader.ReadByte(3);
        for (int i = 0; i < microchipCount; i++)
            _ = reader.ReadUInt();
        byte glyphCount = reader.ReadByte(4);
        for (int i = 0; i < glyphCount; i++)
            _ = reader.ReadUInt();
        byte unknownCount = reader.ReadByte(6);
        for (int i = 0; i < unknownCount; i++)
        {
            _ = reader.ReadUShort(14);
            _ = reader.ReadULong();
        }
        _ = reader.ReadUInt();
        _ = reader.ReadByte(6);
        return new InventoryItemInfo(guid, itemId, location, bagIndex, stackCount);
    }

    private static LootItemInfo ReadLootItem(GamePacketReader reader)
    {
        uint lootUnitId = reader.ReadUInt();
        LootItemType type = reader.ReadEnum<LootItemType>(32);
        uint staticId = reader.ReadUInt();
        uint amount = reader.ReadUInt();
        bool canLoot = reader.ReadBit();
        bool requiresRoll = reader.ReadBit();
        _ = reader.ReadBit(); // OnlyMasterLootable
        bool delivered = reader.ReadBit();
        _ = reader.ReadUInt(); // RollTime
        _ = reader.ReadULong(); // RandomCircuitData
        _ = reader.ReadUInt(); // RandomGlyphData
        _ = reader.ReadUInt(); // ItemQuality2Id
        uint masterCount = reader.ReadUInt();
        for (uint i = 0; i < masterCount; i++)
        {
            _ = reader.ReadUShort(14); // Identity.RealmId
            _ = reader.ReadULong(); // Identity.Id
        }
        return new LootItemInfo(lootUnitId, type, staticId, amount, canLoot, requiresRoll, delivered);
    }

    private static PartyIdentity ReadPartyIdentity(GamePacketReader reader)
        => new(reader.ReadUShort(14), reader.ReadULong());

    private static PartyGroupMember ReadPartyGroupMember(GamePacketReader reader)
    {
        PartyIdentity identity = ReadPartyIdentity(reader);
        uint flags = reader.ReadUInt(); // GroupMemberInfoFlags
        (string Name, byte Level, ushort WorldZoneId) character = ReadPartyGroupCharacter(reader);
        uint groupIndex = reader.ReadUInt();
        return new PartyGroupMember(identity, character.Name, character.Level, character.WorldZoneId, groupIndex, flags);
    }

    private static (string Name, byte Level, ushort WorldZoneId) ReadPartyGroupCharacter(GamePacketReader reader)
    {
        string name = reader.ReadWideString();
        _ = reader.ReadUShort(14); // faction
        _ = reader.ReadUShort(14); // race
        _ = reader.ReadUShort(14); // class
        _ = reader.ReadByte(2); // sex
        byte level = reader.ReadByte(7);
        _ = reader.ReadByte(7); // effective level
        _ = reader.ReadByte(3); // path
        _ = reader.ReadUInt(17);
        _ = reader.ReadUShort();
        for (int i = 0; i < 5; i++)
        {
            _ = reader.ReadUShort();
            _ = reader.ReadByte();
        }
        _ = ReadPartyIdentity(reader); // mentoring target (zero identity when absent)
        _ = reader.ReadUInt();
        for (int i = 0; i < 12; i++)
            _ = reader.ReadUShort();
        _ = reader.ReadUShort(14); // realm
        ushort worldZoneId = reader.ReadUShort(15);
        _ = reader.ReadUInt(); // map
        _ = reader.ReadUInt(); // phase
        _ = reader.ReadBit();
        _ = reader.ReadUInt();
        _ = reader.ReadUInt();
        int unknownCount = reader.ReadInt();
        for (int i = 0; i < unknownCount; i++)
        {
            _ = reader.ReadUShort(15);
            _ = reader.ReadUShort();
        }
        return (name, level, worldZoneId);
    }
}
