using System.Numerics;
using System.Text.RegularExpressions;
using NexusForever.Game.Static;
using NexusForever.Game.Static.Entity;
using NexusForever.Game.Static.Prerequisite;
using NexusForever.Game.Static.Quest;
using NexusForever.Game.Static.Reputation;
using NexusForever.Game.Static.PublicEvent;
using NexusForever.Game.Static.Spell;
using NexusForever.GameTable;
using NexusForever.GameTable.Model;

namespace NexusForever.Bot;

internal sealed record QuestObjectiveDefinition(
    int Index,
    QuestObjectiveType Type,
    uint Data,
    uint SourceData,
    uint Count,
    uint WorldLocationId,
    uint RewardTargetGroupId,
    uint EquipItemId,
    string Text,
    uint Flags = 0u);

internal sealed record QuestDefinition(
    ushort Id,
    string Title,
    Quest2Entry Entry,
    IReadOnlyList<QuestObjectiveDefinition> Objectives,
    IReadOnlyList<uint> GiverCreatureIds,
    IReadOnlyList<uint> ReceiverCreatureIds);

internal sealed record PublicEventDefinition(
    uint Id,
    string Name,
    PublicEventEntry Entry,
    WorldLocation2Entry Location,
    IReadOnlyList<PublicEventObjectiveEntry> Objectives);

internal sealed record PrerequisiteBranchChoice(
    ushort QuestId,
    ushort BranchQuestId,
    string BranchTitle,
    bool HasGiverSpawn,
    bool HasCommunicatorOffer);

internal sealed record CommunicatorOffer(
    uint Id,
    uint WorldId,
    uint WorldZoneId,
    uint MinLevel,
    uint MaxLevel,
    IReadOnlyList<(ushort QuestId, QuestState State)> QuestConditions,
    uint FactionId,
    uint ClassId,
    uint PrerequisiteId);

internal sealed record CreatureActivationData(
    IReadOnlyList<uint> ActivationSpellIds,
    uint UnitVisualTypeId,
    uint ActivationFlags,
    uint ActivateSpellTextId,
    string ActivateSpellText);

internal enum BotPath : uint
{
    Soldier = 0,
    Settler = 1,
    Scientist = 2,
    Explorer = 3
}

// PathMission.tbl stores this client enum as an integer. The server currently implements the
// named values below; the unused numeric slots are kept so an unfamiliar row is reported instead
// of accidentally being treated as another mission kind.
internal enum PathMissionType : uint
{
    Holdout = 0,
    Unknown1 = 1,
    Scan = 2,
    StakingClaim = 3,
    Assassination = 4,
    Demolition = 5,
    Rescue = 6,
    SWAT = 7,
    Unknown8 = 8,
    Unknown9 = 9,
    Unknown10 = 10,
    Unknown11 = 11,
    Surveillance = 12,
    ScavengerHunt = 13,
    Checklist = 14,
    Vista = 15,
    Cartography = 16,
    Exploration = 17,
    Tracking = 18,
    Expansion = 19,
    FieldStudy = 20,
    Infrastructure = 21,
    Experimentation = 22,
    SpecimenSurvey = 23,
    DatacubeDiscovery = 24,
    Mayor = 25,
    Sheriff = 26,
    Scout = 27
}

internal sealed record PathMissionDefinition(
    ushort Id,
    string Name,
    BotPath Path,
    PathMissionType Type,
    uint RawType,
    PathEpisodeEntry Episode,
    PathMissionEntry Entry,
    IReadOnlyList<WorldLocation2Entry> Locations,
    IReadOnlyList<uint> ObjectiveCreatureIds,
    uint Count,
    IReadOnlyList<uint> HoldoutConsoleCreatureIds,
    IReadOnlyList<IReadOnlyList<uint>> ScanCreatureGroups,
    uint ScansPerGroup,
    SettlerHubDefinition? SettlerHub,
    IReadOnlyList<CartographyPoint> CartographyPoints,
    IReadOnlyList<ushort> QuestIds,
    IReadOnlyList<ScavengerClueDefinition> ScavengerClues,
    SettlerInfrastructureDefinition? Infrastructure,
    IReadOnlyList<uint> ExperimentationConsoleCreatureIds,
    PathSoldierEventEntry? HoldoutEvent,
    bool GadgetTargets = false)
{
    public string TypeName => Enum.IsDefined(Type) ? Type.ToString() : $"Unknown{RawType}";
}

internal sealed record PrerequisiteContext(Class Class, BotPath Path, uint Level, Func<ushort, QuestState> QuestStateOf);
internal sealed record CartographyPoint(uint HexGroupId, ushort WorldId, float X, float Y, float Z);
internal sealed record ScavengerClueDefinition(
    uint Id,
    IReadOnlyList<uint> CreatureIds,
    WorldLocation2Entry? Location,
    float ActiveRadius);
internal sealed record SettlerInfrastructureDefinition(
    uint Id,
    uint DepotCreatureId,
    IReadOnlyList<uint> ResourceCreatureIds,
    uint MaxStackCount,
    uint MissionCount,
    uint ResourceSpellId);
internal sealed record SettlerResourceDefinition(uint ItemId, string Name, IReadOnlyList<uint> CreatureIds);
internal sealed record SettlerBuildDefinition(
    uint GroupId,
    uint DepotCreatureId,
    WorldLocation2Entry DisplayLocation,
    uint Tier,
    uint Contribution,
    IReadOnlyDictionary<uint, uint> Costs);
internal sealed record SettlerHubDefinition(
    uint HubId,
    uint MissionCount,
    IReadOnlyList<SettlerResourceDefinition> Resources,
    IReadOnlyList<SettlerBuildDefinition> Builds);

internal sealed class BotGameData
{
    private readonly GameTable<Quest2Entry> quests;
    private readonly Lazy<Dictionary<uint, int>> questRewardItemRows;
    private readonly GameTable<PrerequisiteEntry> prerequisites;
    private readonly GameTable<WorldZoneEntry> worldZones;
    private readonly Dictionary<uint, HashSet<uint>> zoneFamilies = [];
    /// <summary>The class every bot character is created with (see GetBotCharacterCreation).</summary>
    public const Class BotClass = Class.Warrior;
    private readonly GameTable<QuestObjectiveEntry> objectives;
    private readonly GameTable<Creature2Entry> creatures;
    private readonly GameTable<Spell4Entry> spells;
    private readonly GameTable<Spell4EffectsEntry> spellEffects;
    private readonly GameTable<SpellLevelEntry> spellLevels;
    private readonly Lazy<ILookup<uint, Spell4Entry>> spellsByBase;
    private readonly Lazy<ILookup<uint, Spell4EffectsEntry>> effectsBySpell;
    private readonly GameTable<Creature2DifficultyEntry> creatureDifficulties;
    private readonly GameTable<Item2Entry> items;
    private readonly GameTable<CharacterCreationEntry> characterCreations;
    private readonly GameTable<WorldLocation2Entry> worldLocations;
    private readonly GameTable<TargetGroupEntry> targetGroups;
    private readonly GameTable<PublicEventEntry> publicEvents;
    private readonly GameTable<PublicEventObjectiveEntry> publicEventObjectives;
    private readonly GameTable<PathMissionEntry> pathMissions;
    private readonly GameTable<PathEpisodeEntry> pathEpisodes;
    private readonly GameTable<PathSoldierEventEntry> pathSoldierEvents;
    private readonly GameTable<PathSoldierAssassinateEntry> pathSoldierAssassinations;
    private readonly GameTable<PathSoldierSWATEntry> pathSoldierSwats;
    private readonly GameTable<PathSoldierActivateEntry> pathSoldierActivations;
    private readonly GameTable<PathExplorerActivateEntry> pathExplorerActivations;
    private readonly GameTable<PathExplorerScavengerHuntEntry> pathExplorerScavengerHunts;
    private readonly GameTable<PathExplorerScavengerClueEntry> pathExplorerScavengerClues;
    private readonly Lazy<ILookup<uint, Spline2NodeEntry>> splineNodes;
    private readonly Lazy<GameTable<Spline2Entry>?> splines;
    private readonly GameTable<PathExplorerNodeEntry> pathExplorerNodes;
    private readonly GameTable<PathSettlerHubEntry> pathSettlerHubs;
    private readonly GameTable<PathSettlerImprovementGroupEntry> pathSettlerImprovementGroups;
    private readonly GameTable<PathSettlerImprovementEntry> pathSettlerImprovements;
    private readonly GameTable<PathSettlerMayorEntry> pathSettlerMayors;
    private readonly GameTable<PathSettlerSheriffEntry> pathSettlerSheriffs;
    private readonly GameTable<PathSettlerInfrastructureEntry> pathSettlerInfrastructure;
    private readonly GameTable<PathScientistExperimentationEntry> pathScientistExperimentations;
    private readonly GameTable<PathScientistSpecimenSurveyEntry> pathScientistSpecimenSurveys;
    private readonly GameTable<MapZoneEntry> mapZones;
    private readonly GameTable<MapZoneHexGroupEntry> mapZoneHexGroups;
    private readonly GameTable<MapZoneHexGroupEntryEntry> mapZoneHexGroupEntries;
    private readonly GameTable<CommunicatorMessagesEntry>? communicatorMessages;
    private readonly TextTable english;
    private readonly Dictionary<ushort, PrerequisiteBranchChoice> prerequisiteBranchChoices = [];
    private readonly List<string> orderEdgeRefusals = [];
    private readonly Lazy<Dictionary<uint, uint[]>> infrastructureCreaturesByActivateSpell;

    private const uint GenericActivateSpell = 1817u;

    public BotGameData(string tablePath, bool allowMissingCommunicatorMessages = false)
    {
        if (!Directory.Exists(tablePath))
            throw new DirectoryNotFoundException($"Game table directory not found: {tablePath}");

        quests = Load<Quest2Entry>(tablePath, "Quest2.tbl");
        // read on the first full-bag turn in only; a table folder without the file costs the count, not the run
        questRewardItemRows = new Lazy<Dictionary<uint, int>>(() =>
        {
            string rewardPath = Path.Combine(tablePath, "Quest2Reward.tbl");
            if (!File.Exists(rewardPath))
                return [];
            return new GameTable<Quest2RewardEntry>(rewardPath).Entries
                .Where(reward => reward is not null && reward.Quest2RewardTypeId == 1u && reward.Flags == 0u)
                .GroupBy(reward => reward.Quest2Id)
                .ToDictionary(group => group.Key, group => group.Count());
        });
        questActivationItems = new Lazy<Dictionary<uint, uint>>(() =>
        {
            var map = new Dictionary<uint, uint>();
            foreach (Item2Entry item in items.Entries.OfType<Item2Entry>().Where(item => item.Quest2IdActivation != 0u).OrderBy(item => item.Id))
                map.TryAdd(item.Quest2IdActivation, item.Id);
            return map;
        });
        prerequisites = Load<PrerequisiteEntry>(tablePath, "Prerequisite.tbl");
        worldZones = Load<WorldZoneEntry>(tablePath, "WorldZone.tbl");
        objectives = Load<QuestObjectiveEntry>(tablePath, "QuestObjective.tbl");
        creatures = Load<Creature2Entry>(tablePath, "Creature2.tbl");
        infrastructureCreaturesByActivateSpell = new Lazy<Dictionary<uint, uint[]>>(() =>
            creatures.Entries
                .SelectMany(creature => creature.Spell4IdActivate
                    .Where(spellId => spellId != 0u && spellId != GenericActivateSpell)
                    .Distinct()
                    .Select(spellId => (SpellId: spellId, CreatureId: creature.Id)))
                .GroupBy(pair => pair.SpellId)
                .ToDictionary(
                    group => group.Key,
                    group => group.Select(pair => pair.CreatureId).Distinct().Order().ToArray()));
        spells = Load<Spell4Entry>(tablePath, "Spell4.tbl");
        spellEffects = Load<Spell4EffectsEntry>(tablePath, "Spell4Effects.tbl");
        spellLevels = Load<SpellLevelEntry>(tablePath, "SpellLevel.tbl");
        spellsByBase = new Lazy<ILookup<uint, Spell4Entry>>(() => spells.Entries
            .Where(entry => entry is not null)
            .ToLookup(entry => entry.Spell4BaseIdBaseSpell));
        effectsBySpell = new Lazy<ILookup<uint, Spell4EffectsEntry>>(() => spellEffects.Entries
            .Where(entry => entry is not null)
            .ToLookup(entry => entry.SpellId));
        creatureDifficulties = Load<Creature2DifficultyEntry>(tablePath, "Creature2Difficulty.tbl");
        items = Load<Item2Entry>(tablePath, "Item2.tbl");
        characterCreations = Load<CharacterCreationEntry>(tablePath, "CharacterCreation.tbl");
        worldLocations = Load<WorldLocation2Entry>(tablePath, "WorldLocation2.tbl");
        targetGroups = Load<TargetGroupEntry>(tablePath, "TargetGroup.tbl");
        publicEvents = Load<PublicEventEntry>(tablePath, "PublicEvent.tbl");
        publicEventObjectives = Load<PublicEventObjectiveEntry>(tablePath, "PublicEventObjective.tbl");
        pathMissions = Load<PathMissionEntry>(tablePath, "PathMission.tbl");
        pathEpisodes = Load<PathEpisodeEntry>(tablePath, "PathEpisode.tbl");
        pathSoldierEvents = Load<PathSoldierEventEntry>(tablePath, "PathSoldierEvent.tbl");
        pathSoldierAssassinations = Load<PathSoldierAssassinateEntry>(tablePath, "PathSoldierAssassinate.tbl");
        pathSoldierSwats = Load<PathSoldierSWATEntry>(tablePath, "PathSoldierSWAT.tbl");
        pathSoldierActivations = Load<PathSoldierActivateEntry>(tablePath, "PathSoldierActivate.tbl");
        pathExplorerActivations = Load<PathExplorerActivateEntry>(tablePath, "PathExplorerActivate.tbl");
        pathExplorerScavengerHunts = Load<PathExplorerScavengerHuntEntry>(tablePath, "PathExplorerScavengerHunt.tbl");
        pathExplorerScavengerClues = Load<PathExplorerScavengerClueEntry>(tablePath, "PathExplorerScavengerClue.tbl");
        splineNodes = new Lazy<ILookup<uint, Spline2NodeEntry>>(() => Load<Spline2NodeEntry>(tablePath, "Spline2Node.tbl").Entries
            .Where(node => node != null)
            .OrderBy(node => node.Ordinal)
            .ToLookup(node => node.SplineId));
        HasSplineTable = File.Exists(Path.Combine(tablePath, "Spline2.tbl"));
        splines = new Lazy<GameTable<Spline2Entry>?>(() => HasSplineTable ? Load<Spline2Entry>(tablePath, "Spline2.tbl") : null);
        pathExplorerNodes = Load<PathExplorerNodeEntry>(tablePath, "PathExplorerNode.tbl");
        pathSettlerHubs = Load<PathSettlerHubEntry>(tablePath, "PathSettlerHub.tbl");
        pathSettlerImprovementGroups = Load<PathSettlerImprovementGroupEntry>(tablePath, "PathSettlerImprovementGroup.tbl");
        pathSettlerImprovements = Load<PathSettlerImprovementEntry>(tablePath, "PathSettlerImprovement.tbl");
        pathSettlerMayors = Load<PathSettlerMayorEntry>(tablePath, "PathSettlerMayor.tbl");
        pathSettlerSheriffs = Load<PathSettlerSheriffEntry>(tablePath, "PathSettlerSheriff.tbl");
        pathSettlerInfrastructure = Load<PathSettlerInfrastructureEntry>(tablePath, "PathSettlerInfrastructure.tbl");
        pathScientistExperimentations = Load<PathScientistExperimentationEntry>(tablePath, "PathScientistExperimentation.tbl");
        pathScientistSpecimenSurveys = Load<PathScientistSpecimenSurveyEntry>(tablePath, "PathScientistSpecimenSurvey.tbl");
        mapZones = Load<MapZoneEntry>(tablePath, "MapZone.tbl");
        mapZoneHexGroups = Load<MapZoneHexGroupEntry>(tablePath, "MapZoneHexGroup.tbl");
        mapZoneHexGroupEntries = Load<MapZoneHexGroupEntryEntry>(tablePath, "MapZoneHexGroupEntry.tbl");
        string communicatorPath = Path.Combine(tablePath, "CommunicatorMessages.tbl");
        if (File.Exists(communicatorPath))
            communicatorMessages = new GameTable<CommunicatorMessagesEntry>(communicatorPath);
        else if (!allowMissingCommunicatorMessages)
            throw new FileNotFoundException($"Required game table was not found: {communicatorPath}", communicatorPath);
        english = new TextTable(RequiredPath(tablePath, "en-US.bin"));
    }

    public QuestDefinition GetQuest(ushort id)
    {
        Quest2Entry entry = quests.GetEntry(id)
            ?? throw new BotFailureException($"Quest2 entry {id} was not found.");

        var questObjectives = new List<QuestObjectiveDefinition>();
        int index = 0;
        foreach (uint objectiveId in entry.Objectives.Where(value => value != 0))
        {
            QuestObjectiveEntry objective = objectives.GetEntry(objectiveId)
                ?? throw new BotFailureException($"QuestObjective entry {objectiveId} was not found.");
            QuestObjectiveType type = (QuestObjectiveType)objective.Type;
            string text = english.GetEntry(objective.LocalizedTextIdFull) ?? "";
            uint data = objective.Data;
            if (data == 0u && type is QuestObjectiveType.ActivateEntity or QuestObjectiveType.SucceedCSI or QuestObjectiveType.KillCreature)
                data = CreatureFromText(text);
            uint locationId = new[]
            {
                objective.WorldLocationsIdIndicator00,
                objective.WorldLocationsIdIndicator01,
                objective.WorldLocationsIdIndicator02,
                objective.WorldLocationsIdIndicator03
            }.FirstOrDefault(value => value != 0);
            questObjectives.Add(new QuestObjectiveDefinition(
                index++,
                type,
                data,
                objective.Data,
                objective.Count,
                locationId,
                objective.TargetGroupIdRewardPane,
                type == QuestObjectiveType.ActivateEntity && objective.Data == 0u ? EquipItemFromText(text) : 0u,
                text,
                objective.Flags));
        }

        uint[] givers = creatures.Entries
            .Where(creature => creature.QuestIdGiven.Contains(id))
            .Select(creature => creature.Id)
            .Distinct()
            .ToArray();
        uint[] receivers = creatures.Entries
            .Where(creature => creature.QuestIdReceive.Contains(id))
            .Select(creature => creature.Id)
            .Distinct()
            .ToArray();
        // an auto-complete quest nobody gives is offered by the object that receives it (GlobalQuestManager does the same)
        if (givers.Length == 0 && (entry.Flags & 1u) != 0u && entry.PrerequisiteItem == 0u)
            givers = receivers;
        // givers the server adds for quests whose offering script is lost (GlobalQuestManager.LostQuestGivers)
        if (givers.Length == 0 && LostQuestGivers.TryGetValue(id, out uint[]? lostGivers))
            givers = lostGivers;

        string title = english.GetEntry(entry.LocalizedTextIdTitle) ?? $"Quest {id}";
        return new QuestDefinition(id, title, entry, questObjectives, givers, receivers);
    }

    private static readonly Dictionary<ushort, uint[]> LostQuestGivers = new()
    {
        [9033] = [31603u] // A Captain in Need: Naida Zavlonov
    };

    /// <summary>
    /// The item whose use starts the quest (Item2.Quest2IdActivation; A Heart of Stone starts from a dropped gronyx heart),
    /// or 0. Quest2.PrerequisiteItem covers the quests that ask for the item in hand instead.
    /// </summary>
    /// <summary>
    /// False when Spline2.tbl (the type of each route, linear or CatmullRom) is not in the tables folder: no spline route can be
    /// built then and <see cref="GetSplineRoute"/> returns null for every id.
    /// </summary>
    public bool HasSplineTable { get; }

    /// <summary>
    /// A Spline2 route (patrols sent as SetPositionSpline): its type and its Spline2Node rows in order, control points, frame times
    /// and delays included, as the server's spline classes take them. Null when the spline id is unknown.
    /// </summary>
    public SplineRouteData? GetSplineRoute(uint splineId)
    {
        if (splineId > ushort.MaxValue || splines.Value?.GetEntry(splineId) is not Spline2Entry entry)
            return null;

        Spline2NodeEntry[] nodes = splineNodes.Value[splineId].ToArray();
        return nodes.Length == 0 ? null : new SplineRouteData((ushort)splineId, entry.SplineType, nodes);
    }

    /// <summary>
    /// The free bag slots the server wants before it completes the quest: one per item reward row that is not a choice
    /// (QuestManager.QuestComplete counts Quest2Reward rows of type Item with Flags 0; the bot picks no choice reward).
    /// </summary>
    public int QuestRewardItemRows(ushort questId)
        => questRewardItemRows.Value.GetValueOrDefault(questId);

    public uint GetQuestActivationItem(ushort questId)
        => questActivationItems.Value.GetValueOrDefault(questId);

    private readonly Lazy<Dictionary<uint, uint>> questActivationItems;

    public uint GetItemActivationQuest(uint itemId)
    {
        Item2Entry entry = items.GetEntry(itemId)
            ?? throw new BotFailureException($"Item2 entry {itemId} was not found.");
        return entry.Quest2IdActivation;
    }

    public IReadOnlyList<PathMissionDefinition> GetPathMissions(
        uint zoneId,
        BotPath? requiredPath = null,
        BotFaction? faction = null)
    {
        IReadOnlySet<uint> zoneFamily = ZoneFamily(zoneId);
        PathEpisodeEntry[] episodes = pathEpisodes.Entries
            .Where(entry => zoneFamily.Contains(entry.WorldZoneId)
                && (!requiredPath.HasValue || entry.PathTypeEnum == (uint)requiredPath.Value))
            .OrderBy(entry => entry.Id)
            .ToArray();
        var result = new List<PathMissionDefinition>();
        foreach (PathEpisodeEntry episode in episodes)
        {
            foreach (PathMissionEntry entry in pathMissions.Entries
                .Where(entry => entry.PathEpisodeId == episode.Id
                    && entry.PathTypeEnum == episode.PathTypeEnum
                    && (!faction.HasValue || MatchesPathFaction(entry, faction.Value)))
                .OrderBy(entry => entry.Id))
            {
                result.Add(CreatePathMission(entry, episode));
            }
        }
        return result;
    }

    private PathMissionDefinition CreatePathMission(PathMissionEntry entry, PathEpisodeEntry episode)
    {
        var type = (PathMissionType)entry.PathMissionTypeEnum;
        uint creatureId = 0u;
        uint targetGroupId = 0u;
        uint count = 1u;
        // SWAT missions whose retail gadget (VirtualItemIdDisplay) was used on the targets: the server counts a use of the
        // target as the gadget, and some targets (Fire in the Hole's canimid burrows) cannot be attacked at all
        bool gadgetTargets = false;
        IReadOnlyList<IReadOnlyList<uint>> scanGroups = [];
        uint scansPerGroup = 0u;
        SettlerHubDefinition? settlerHub = null;
        IReadOnlyList<CartographyPoint> cartographyPoints = [];
        IReadOnlyList<ushort> questIds = [];
        IReadOnlyList<ScavengerClueDefinition> scavengerClues = [];
        SettlerInfrastructureDefinition? infrastructure = null;
        IReadOnlyList<uint> experimentationConsoles = [];
        PathSoldierEventEntry? holdoutEvent = null;
        IReadOnlyList<uint> additionalObjectiveCreatures = [];
        if (entry.PathTypeEnum == (uint)BotPath.Soldier)
        {
            switch (type)
            {
                case PathMissionType.Holdout:
                    holdoutEvent = pathSoldierEvents.GetEntry(entry.ObjectId);
                    break;
                case PathMissionType.Assassination:
                {
                    PathSoldierAssassinateEntry? objective = pathSoldierAssassinations.GetEntry(entry.ObjectId);
                    if (objective is not null)
                    {
                        creatureId = objective.Creature2Id;
                        targetGroupId = objective.TargetGroupId;
                        count = Math.Max(objective.Count, 1u);
                    }
                    break;
                }
                case PathMissionType.SWAT:
                {
                    PathSoldierSWATEntry? objective = pathSoldierSwats.GetEntry(entry.ObjectId);
                    if (objective is not null)
                    {
                        creatureId = objective.Creature2Id;
                        targetGroupId = objective.TargetGroupId;
                        count = Math.Max(objective.Count, 1u);
                        // 47 of 55 SWAT entries name a gadget; only the ones whose targets are objects (Creature2 archetype 29: the
                        // burrows, not the Deadstar camps or the yeti of Caving In) are used instead of killed
                        IReadOnlyList<uint> swatTargets = objective.TargetGroupId != 0u ? ResolveTargetGroup(objective.TargetGroupId) : [objective.Creature2Id];
                        gadgetTargets = objective.VirtualItemIdDisplay != 0u && swatTargets.Count > 0
                            && swatTargets.All(id => creatures.GetEntry(id)?.Creature2ArcheTypeId == 29u);
                    }
                    break;
                }
                case PathMissionType.Demolition:
                case PathMissionType.Rescue:
                {
                    PathSoldierActivateEntry? objective = pathSoldierActivations.GetEntry(entry.ObjectId);
                    if (objective is not null)
                    {
                        creatureId = objective.Creature2Id;
                        targetGroupId = objective.TargetGroupId;
                        count = Math.Max(objective.Count, 1u);
                    }
                    break;
                }
            }
        }

        // checklists (type 14) are scans of N different units of the listed kinds on the server (PathMissionManager.Scientist ScanRules)
        if (entry.PathTypeEnum == (uint)BotPath.Scientist && type is PathMissionType.Scan or PathMissionType.Checklist or PathMissionType.FieldStudy)
        {
            (scanGroups, scansPerGroup) = ResolveScientistScanRule(entry.Id);
            count = Math.Min((uint)scanGroups.Count * scansPerGroup, 32u);
        }

        if (entry.PathTypeEnum == (uint)BotPath.Explorer && type == PathMissionType.Exploration)
        {
            PathExplorerActivateEntry? objective = pathExplorerActivations.GetEntry(entry.ObjectId);
            if (objective is not null)
            {
                creatureId = objective.Creature2Id;
                targetGroupId = objective.TargetGroupId;
                count = Math.Max(objective.Count, 1u);
            }
        }

        if (entry.PathTypeEnum == (uint)BotPath.Explorer && type == PathMissionType.ScavengerHunt)
        {
            scavengerClues = ResolveScavengerClues(entry.ObjectId);
            count = (uint)scavengerClues.Count;
            additionalObjectiveCreatures = scavengerClues.SelectMany(clue => clue.CreatureIds).Distinct().ToArray();
        }

        if (entry.PathTypeEnum == (uint)BotPath.Settler && type == PathMissionType.Expansion)
        {
            settlerHub = ResolveSettlerHub(entry.ObjectId);
            if (settlerHub is not null)
                count = Math.Max(settlerHub.MissionCount, 1u);
        }

        if (entry.PathTypeEnum == (uint)BotPath.Settler && type == PathMissionType.Sheriff)
        {
            PathSettlerSheriffEntry? sheriff = pathSettlerSheriffs.GetEntry(entry.ObjectId);
            if (sheriff is not null)
            {
                questIds = new[]
                    {
                        sheriff.Quest2IdSheriff00, sheriff.Quest2IdSheriff01,
                        sheriff.Quest2IdSheriff02, sheriff.Quest2IdSheriff03,
                        sheriff.Quest2IdSheriff04, sheriff.Quest2IdSheriff05,
                        sheriff.Quest2IdSheriff06, sheriff.Quest2IdSheriff07
                    }
                    .Where(id => id != 0u)
                    .Select(id => checked((ushort)id))
                    .ToArray();
                count = (uint)questIds.Count;
            }
        }

        if (entry.PathTypeEnum == (uint)BotPath.Settler && type == PathMissionType.Infrastructure)
        {
            infrastructure = ResolveSettlerInfrastructure(entry.ObjectId);
            if (infrastructure is not null)
            {
                count = Math.Max(infrastructure.MissionCount, 1u);
                additionalObjectiveCreatures = infrastructure.ResourceCreatureIds
                    .Append(infrastructure.DepotCreatureId)
                    .Distinct()
                    .ToArray();
            }
        }

        if (entry.PathTypeEnum == (uint)BotPath.Scientist && type == PathMissionType.Experimentation
            && pathScientistExperimentations.GetEntry(entry.ObjectId) is not null)
        {
            experimentationConsoles = creatures.Entries
                .Where(creature => creature.PathScientistExperimentationId == entry.ObjectId)
                .Select(creature => creature.Id)
                .Distinct()
                .Order()
                .ToArray();
            additionalObjectiveCreatures = experimentationConsoles;
        }

        if (entry.PathTypeEnum == (uint)BotPath.Scientist && type == PathMissionType.DatacubeDiscovery)
        {
            additionalObjectiveCreatures = ResolveDatacubeRule(entry.Id);
            count = (uint)additionalObjectiveCreatures.Count;
        }

        if (entry.PathTypeEnum == (uint)BotPath.Explorer && type == PathMissionType.Cartography)
        {
            count = 95u; // PathMissionManager.CartographyCompletePercent
            cartographyPoints = ResolveCartographyPoints(episode);
        }

        uint[] objectiveCreatures = (creatureId == 0u ? [] : new[] { creatureId })
            .Concat(ResolveTargetGroup(targetGroupId))
            .Distinct()
            .ToArray();
        WorldLocation2Entry[] locations = new[]
            {
                entry.WorldLocation2Id00,
                entry.WorldLocation2Id01,
                entry.WorldLocation2Id02,
                entry.WorldLocation2Id03
            }
            .Where(id => id != 0u)
            .Select(id => worldLocations.GetEntry(id))
            .Where(location => location is not null)
            .Cast<WorldLocation2Entry>()
            // the datacube missions of Algoroc, Celestion, Deradune and Ellevar (3103, 3104, 3105, 2167) carry a location in world 49
            // (InGamePreview), which has no map; a location outside the episode's world is not somewhere to go
            .Where(location => episode.WorldId == 0u || location.WorldId == episode.WorldId)
            .ToArray();
        if (entry.PathTypeEnum == (uint)BotPath.Settler && type == PathMissionType.Mayor
            && pathSettlerMayors.GetEntry(entry.ObjectId) is PathSettlerMayorEntry mayor)
        {
            locations = new[]
                {
                    mayor.WorldLocation2Id00, mayor.WorldLocation2Id01,
                    mayor.WorldLocation2Id02, mayor.WorldLocation2Id03,
                    mayor.WorldLocation2Id04, mayor.WorldLocation2Id05,
                    mayor.WorldLocation2Id06, mayor.WorldLocation2Id07
                }
                .Where(id => id != 0u)
                .Select(id => worldLocations.GetEntry(id))
                .Where(location => location is not null)
                .Cast<WorldLocation2Entry>()
                .ToArray();
        }
        if (entry.PathTypeEnum == (uint)BotPath.Scientist && type == PathMissionType.SpecimenSurvey
            && pathScientistSpecimenSurveys.GetEntry(entry.ObjectId) is PathScientistSpecimenSurveyEntry survey)
        {
            locations = new[]
                {
                    survey.WorldLocation2Id00, survey.WorldLocation2Id01,
                    survey.WorldLocation2Id02, survey.WorldLocation2Id03,
                    survey.WorldLocation2Id04, survey.WorldLocation2Id05,
                    survey.WorldLocation2Id06, survey.WorldLocation2Id07,
                    survey.WorldLocation2Id08, survey.WorldLocation2Id09
                }
                .Where(id => id != 0u)
                .Select(id => worldLocations.GetEntry(id))
                .Where(location => location is not null)
                .Cast<WorldLocation2Entry>()
                .ToArray();
        }
        if (locations.Length == 0
            && entry.PathTypeEnum == (uint)BotPath.Explorer
            && type is PathMissionType.StakingClaim or PathMissionType.Surveillance or PathMissionType.Vista)
        {
            locations = pathExplorerNodes.Entries
                .Where(node => node.PathExplorerAreaId == entry.ObjectId && node.WorldLocation2Id != 0u)
                .Select(node => worldLocations.GetEntry(node.WorldLocation2Id))
                .Where(location => location is not null)
                .Cast<WorldLocation2Entry>()
                .Take(32)
                .ToArray();
        }
        if (type is PathMissionType.Mayor or PathMissionType.Scout or PathMissionType.SpecimenSurvey)
            count = (uint)locations.Length;
        uint[] holdoutConsoles = creatures.Entries
            .Where(creature => creature.PathMissionIdSoldier == entry.Id)
            .Select(creature => creature.Id)
            .Distinct()
            .ToArray();
        return new PathMissionDefinition(
            checked((ushort)entry.Id),
            english.GetEntry(entry.LocalizedTextIdName) ?? $"Mission {entry.Id}",
            (BotPath)entry.PathTypeEnum,
            type,
            entry.PathMissionTypeEnum,
            episode,
            entry,
            locations,
            objectiveCreatures
                .Concat(scanGroups.SelectMany(group => group))
                .Concat(settlerHub?.Resources.SelectMany(resource => resource.CreatureIds) ?? [])
                .Concat(settlerHub?.Builds.Select(build => build.DepotCreatureId) ?? [])
                .Concat(additionalObjectiveCreatures)
                .Distinct()
                .ToArray(),
            count,
            holdoutConsoles,
            scanGroups,
            scansPerGroup,
            settlerHub,
            cartographyPoints,
            questIds,
            scavengerClues,
            infrastructure,
            experimentationConsoles,
            holdoutEvent,
            gadgetTargets);
    }

    private IReadOnlyList<ScavengerClueDefinition> ResolveScavengerClues(uint huntId)
    {
        PathExplorerScavengerHuntEntry? hunt = pathExplorerScavengerHunts.GetEntry(huntId);
        if (hunt is null)
            return [];

        uint[] clueIds =
        [
            hunt.PathExplorerScavengerClueId00, hunt.PathExplorerScavengerClueId01,
            hunt.PathExplorerScavengerClueId02, hunt.PathExplorerScavengerClueId03,
            hunt.PathExplorerScavengerClueId04, hunt.PathExplorerScavengerClueId05,
            hunt.PathExplorerScavengerClueId06
        ];
        return clueIds
            .Where(id => id != 0u)
            .Select(id => pathExplorerScavengerClues.GetEntry(id))
            .Where(clue => clue is not null)
            .Cast<PathExplorerScavengerClueEntry>()
            .Select(clue => new ScavengerClueDefinition(
                clue.Id,
                (clue.Creature2Id == 0u ? [] : new[] { clue.Creature2Id })
                    .Concat(ResolveTargetGroup(clue.TargetGroupId))
                    .Distinct()
                    .ToArray(),
                clue.WorldLocation2IdMiniMap == 0u ? null : worldLocations.GetEntry(clue.WorldLocation2IdMiniMap),
                clue.ActiveRadius))
            .ToArray();
    }

    private SettlerInfrastructureDefinition? ResolveSettlerInfrastructure(uint infrastructureId)
    {
        PathSettlerInfrastructureEntry? infrastructure = pathSettlerInfrastructure.GetEntry(infrastructureId);
        if (infrastructure is null)
            return null;

        uint[] resourceCreatures =
        [
            infrastructure.Creature2IdResource00,
            infrastructure.Creature2IdResource01,
            infrastructure.Creature2IdResource02
        ];
        resourceCreatures = resourceCreatures.Where(id => id != 0u).Distinct().ToArray();
        // same order as PathMissionManager.ResolveResourceCreatures: fields, the shared project list, exact text name, resource spell, singular text name
        if (resourceCreatures.Length == 0
            && NexusForever.Game.Static.PlayerPath.SettlerProjectRules.ResourceCreatures.TryGetValue(infrastructure.Id, out uint[]? listed))
            resourceCreatures = listed;
        string? resourceName = null;
        if (resourceCreatures.Length == 0)
        {
            string objective = english.GetEntry(infrastructure.LocalizedTextIdObjective) ?? "";
            Match match = Regex.Match(objective, @"^Collect (.+?) (?:for|from|to)\b", RegexOptions.IgnoreCase);
            if (match.Success)
            {
                resourceName = NormalizeName(match.Groups[1].Value);
                resourceCreatures = creatures.Entries
                    .Where(creature =>
                    {
                        string name = CreatureName(creature);
                        return string.Equals(name, resourceName, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(name + "s", resourceName, StringComparison.OrdinalIgnoreCase);
                    })
                    .Select(creature => creature.Id)
                    .Distinct()
                    .Order()
                    .ToArray();
            }
        }
        if (resourceCreatures.Length == 0)
        {
            uint[] resourceSpells =
            [
                infrastructure.Spell4IdResource00,
                infrastructure.Spell4IdResource01,
                infrastructure.Spell4IdResource02
            ];
            resourceCreatures = resourceSpells
                .Where(spellId => spellId != 0u && spellId != GenericActivateSpell)
                .Distinct()
                .SelectMany(spellId => infrastructureCreaturesByActivateSpell.Value.GetValueOrDefault(spellId) ?? [])
                .Distinct()
                .Order()
                .ToArray();
        }
        if (resourceCreatures.Length == 0 && resourceName is not null)
        {
            string singularResourceName = SingularizeWords(resourceName);
            resourceCreatures = creatures.Entries
                .Where(creature => string.Equals(
                    SingularizeWords(CreatureName(creature)),
                    singularResourceName,
                    StringComparison.OrdinalIgnoreCase))
                .Select(creature => creature.Id)
                .Distinct()
                .Order()
                .ToArray();
        }

        // Mirror PathMissionManager.Infrastructure.cs: the server currently caps carried resources
        // from the first two MaxStackCountResource fields and always allows at least one.
        uint maxStackCount = Math.Max(
            Math.Max(infrastructure.MaxStackCountResource00, infrastructure.MaxStackCountResource01),
            1u);
        return new SettlerInfrastructureDefinition(
            infrastructure.Id,
            infrastructure.Creature2IdDepot,
            resourceCreatures,
            maxStackCount,
            Math.Max(infrastructure.MissionCount, 1u),
            // PathMissionManager.GatherInfrastructureResource casts this spell on the player for each resource picked up
            infrastructure.Spell4IdResource00);
    }

    // The world server and the bot read one table (NexusForever.Game.Static ScientistMissionRules): a private copy here
    // covered three zones and failed every scan mission of the others in a second (Galeras, runs 2026-11-11 and 2026-11-24).
    private static IReadOnlyList<uint> ResolveDatacubeRule(uint missionId)
        => NexusForever.Game.Static.PlayerPath.ScientistMissionRules.Datacubes.TryGetValue(missionId, out uint[]? datacubes) ? datacubes : [];

    private (IReadOnlyList<IReadOnlyList<uint>> Groups, uint ScansPerGroup) ResolveScientistScanRule(uint missionId)
    {
        if (!NexusForever.Game.Static.PlayerPath.ScientistMissionRules.Scan.TryGetValue(missionId, out NexusForever.Game.Static.PlayerPath.ScientistScanRule? rule))
            return ([], 0u);

        IReadOnlyList<IReadOnlyList<uint>> groups = rule.Groups
            .Select(names => (IReadOnlyList<uint>)creatures.Entries
                .Where(creature => names.Contains(CreatureName(creature), StringComparer.OrdinalIgnoreCase))
                .Select(creature => creature.Id)
                .Distinct()
                .Order()
                .ToArray())
            .ToArray();
        return (groups, rule.ScansPerGroup);
    }

    private SettlerHubDefinition? ResolveSettlerHub(uint hubId)
    {
        PathSettlerHubEntry? hub = pathSettlerHubs.GetEntry(hubId);
        if (hub is null)
            return null;

        uint[] itemIds = [hub.Item2IdResource00, hub.Item2IdResource01, hub.Item2IdResource02];
        var resources = new List<SettlerResourceDefinition>();
        foreach (uint itemId in itemIds.Where(id => id != 0u))
        {
            Item2Entry? item = items.GetEntry(itemId);
            string name = item is null ? $"item {itemId}" : NormalizeName(english.GetEntry(item.LocalizedTextIdName) ?? $"item {itemId}");
            uint[] resourceCreatures = creatures.Entries
                .Where(creature => string.Equals(CreatureName(creature), name, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(CreatureName(creature) + "s", name, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(CreatureName(creature), name + "s", StringComparison.OrdinalIgnoreCase))
                .Select(creature => creature.Id)
                .Distinct()
                .Order()
                .ToArray();
            resources.Add(new SettlerResourceDefinition(itemId, name, resourceCreatures));
        }

        var builds = new List<SettlerBuildDefinition>();
        foreach (PathSettlerImprovementGroupEntry group in pathSettlerImprovementGroups.Entries
            .Where(candidate => candidate.PathSettlerHubId == hub.Id)
            .OrderBy(candidate => candidate.Id))
        {
            WorldLocation2Entry? display = worldLocations.GetEntry(group.WorldLocation2IdDisplayPoint);
            if (display is null || group.Creature2IdDepot == 0u)
                continue;

            uint[] tiers = [
                group.PathSettlerImprovementIdTier00,
                group.PathSettlerImprovementIdTier01,
                group.PathSettlerImprovementIdTier02,
                group.PathSettlerImprovementIdTier03
            ];
            for (uint tier = 0u; tier < tiers.Length && tiers[tier] != 0u; tier++)
            {
                PathSettlerImprovementEntry? improvement = pathSettlerImprovements.GetEntry(tiers[tier]);
                if (improvement is null)
                    continue;

                uint[] counts = [improvement.CountResource00, improvement.CountResource01, improvement.CountResource02];
                var costs = new Dictionary<uint, uint>();
                for (int i = 0; i < itemIds.Length; i++)
                    if (itemIds[i] != 0u && counts[i] != 0u)
                        costs[itemIds[i]] = counts[i];

                builds.Add(new SettlerBuildDefinition(
                    group.Id,
                    group.Creature2IdDepot,
                    display,
                    tier,
                    Math.Max(group.ContributionValue + tier * group.PerTierBonusContributionValue, 1u),
                    costs));
            }
        }

        return new SettlerHubDefinition(hub.Id, hub.MissionCount, resources, builds);
    }

    private IReadOnlyList<CartographyPoint> ResolveCartographyPoints(PathEpisodeEntry episode)
    {
        MapZoneEntry? mapZone = mapZones.Entries.FirstOrDefault(zone => zone.WorldZoneId == episode.WorldZoneId);
        if (mapZone is null)
            return [];

        const float zoneMapBoundary = 64f * 512f; // MapDefines.WorldGridOrigin * MapDefines.GridSize
        var points = new List<CartographyPoint>();
        foreach (MapZoneHexGroupEntry group in mapZoneHexGroups.Entries
            .Where(candidate => candidate.MapZoneId == mapZone.Id)
            .OrderBy(candidate => candidate.Id))
        {
            MapZoneHexGroupEntryEntry? hex = mapZoneHexGroupEntries.Entries
                .Where(candidate => candidate.MapZoneHexGroupId == group.Id)
                .OrderBy(candidate => candidate.Id)
                .FirstOrDefault();
            if (hex is null)
                continue;

            float x = 48f * hex.HexX - 16f - zoneMapBoundary;
            float z = 27.712812f * (2f * hex.HexY - 1f) - zoneMapBoundary;
            WorldLocation2Entry? heightAnchor = worldLocations.Entries
                .Where(location => location.WorldId == episode.WorldId)
                .OrderBy(location =>
                {
                    double dx = location.Position0 - x;
                    double dz = location.Position2 - z;
                    return dx * dx + dz * dz;
                })
                .FirstOrDefault();
            float y = heightAnchor?.Position1 ?? 0f;
            points.Add(new CartographyPoint(group.Id, checked((ushort)episode.WorldId), x, y, z));
        }
        return points;
    }

    private string CreatureName(Creature2Entry creature)
        => NormalizeName(english.GetEntry(creature.LocalizedTextIdName) ?? "");

    private static string NormalizeName(string name)
        => Regex.Replace(name, @"\{p:[^}]*\}", "");

    private static string SingularizeWords(string value)
    {
        return Regex.Replace(value, @"\b[\p{L}]{4,}\b", match =>
        {
            string word = match.Value;
            if (word.EndsWith("es", StringComparison.OrdinalIgnoreCase))
                return word[..^2];
            if (word.EndsWith("s", StringComparison.OrdinalIgnoreCase))
                return word[..^1];
            return word;
        });
    }

    /// <summary>
    /// The zone and every zone below it (WorldZone.ParentZoneId).
    /// </summary>
    public WorldLocation2Entry? TryGetWorldLocation(uint id) => worldLocations.GetEntry(id);

    /// <summary>
    /// The WorldLocation2 rows of a zone and the zones below it in a world: where the server counts a player as standing in
    /// the zone (within 60 m of one of them) when the map file says nothing about it.
    /// </summary>
    public IReadOnlyList<WorldLocation2Entry> ZoneLocations(uint zoneId, ushort worldId)
    {
        IReadOnlySet<uint> family = ZoneFamily(zoneId);
        return worldLocations.Entries
            .Where(entry => entry.WorldId == worldId && family.Contains(entry.WorldZoneId))
            .OrderBy(entry => entry.Id)
            .ToList();
    }

    public IReadOnlySet<uint> ZoneFamily(uint zoneId)
    {
        if (zoneFamilies.TryGetValue(zoneId, out HashSet<uint>? cached))
            return cached;
        var family = new HashSet<uint> { zoneId };
        var frontier = new Queue<uint>();
        frontier.Enqueue(zoneId);
        while (frontier.TryDequeue(out uint parent))
            foreach (WorldZoneEntry child in worldZones.Entries.Where(zone => zone.ParentZoneId == parent && zone.Id != parent))
                if (family.Add(child.Id))
                    frontier.Enqueue(child.Id);
        zoneFamilies[zoneId] = family;
        return family;
    }

    public IReadOnlyList<PublicEventDefinition> GetOpenWorldPublicEvents(uint zoneId, uint playerLevel)
    {
        IReadOnlySet<uint> family = ZoneFamily(zoneId);
        return publicEvents.Entries
            .Where(entry => entry.PublicEventTypeEnum == PublicEventType.WorldEvent
                && entry.PublicEventIdParent == 0u
                && family.Contains(entry.WorldZoneId)
                && entry.MinPlayerLevel <= playerLevel
                && entry.WorldLocation2Id != 0u)
            .Select(entry => (Entry: entry, Location: worldLocations.GetEntry(entry.WorldLocation2Id)))
            .Where(value => value.Location is not null)
            .Select(value => new PublicEventDefinition(
                value.Entry.Id,
                english.GetEntry(value.Entry.LocalizedTextIdName) ?? $"Public event {value.Entry.Id}",
                value.Entry,
                value.Location!,
                publicEventObjectives.Entries
                    .Where(objective => objective.PublicEventId == value.Entry.Id)
                    .OrderBy(objective => objective.DisplayOrder)
                    .ThenBy(objective => objective.Id)
                    .ToArray()))
            .OrderBy(value => value.Id)
            .ToArray();
    }

    /// <summary>
    /// Why this character never receives the quest, or null: tradeskill work orders (Quest2 type 5), quests gated on a
    /// tradeskill tier and class quests for other classes. A player sees none of these on a Warrior without tradeskills.
    /// </summary>
    public string? QuestSkipReason(Quest2Entry entry)
    {
        if (entry.Type == 5u)
            return "tradeskill work order (Quest2 type 5)";
        if (entry.GroupSize >= 2u)
            return $"group quest for {entry.GroupSize}+ players ({english.GetEntry(entry.LocalizedTextIdTitle) ?? $"quest {entry.Id}"}); the bot plays alone";
        if (TradeskillPrerequisiteTier(entry) is uint tier)
            return $"tradeskill quest (prerequisite {entry.PrerequisiteId} needs TradeskillTier {tier})";
        return null;
    }

    /// <summary>
    /// Why this character fails the quest's Prerequisite entry at accept, or null. Only the checks a player could not change
    /// by playing on are judged: class, path, a level window, a quest that must be untouched, a tradeskill tier. A quest that
    /// must be completed is left to the run order, a zone the player must stand in is entered before the accept.
    /// </summary>
    public string? PrerequisiteBlockReason(Quest2Entry entry, PrerequisiteContext context)
    {
        return PrerequisiteBlockReason(entry.PrerequisiteId, context);
    }

    private string? PrerequisiteBlockReason(uint prerequisiteId, PrerequisiteContext context)
    {
        if (prerequisiteId == 0u)
            return null;
        var reasons = new List<string>();
        bool Evaluate(uint prerequisiteId, int depth)
        {
            PrerequisiteEntry? prerequisite = prerequisites.GetEntry(prerequisiteId);
            if (prerequisite is null || depth > 4)
                return true;
            bool any = false, all = true, evaluated = false;
            for (int i = 0; i < prerequisite.PrerequisiteTypeId.Length; i++)
            {
                PrerequisiteComparison comparison = prerequisite.PrerequisiteComparisonId[i];
                uint value = prerequisite.Value[i];
                uint objectId = prerequisite.ObjectId[i];
                bool met = true;
                switch (prerequisite.PrerequisiteTypeId[i])
                {
                    case PrerequisiteType.None:
                        continue;
                    case PrerequisiteType.Level:
                        // The server treats Level rows carrying an ObjectId as a different, unknown check that is met.
                        met = objectId != 0u || Compare(context.Level, comparison, value);
                        if (!met)
                            reasons.Add($"level must be {Describe(comparison, value)}, character is {context.Level}");
                        break;
                    case PrerequisiteType.Class:
                        met = Compare((uint)context.Class, comparison, value);
                        if (!met)
                            reasons.Add($"class must be {Describe(comparison, value)} ({(Class)value}), character is {context.Class}");
                        break;
                    case PrerequisiteType.Path:
                        met = Compare((uint)context.Path, comparison, value);
                        if (!met)
                            reasons.Add($"path must be {Describe(comparison, value)} ({(NexusForever.Game.Static.PlayerPath.Path)(byte)value}), character is {context.Path}");
                        break;
                    // Achieved (2) or Completed (3): a quest that must be done is ordered before this one, or reported as
                    // blocking (Rummage for Clues wants Slushed Away achieved or completed, an OR of the two states)
                    case PrerequisiteType.QuestState when comparison == PrerequisiteComparison.Equal && value is 2u or 3u:
                        met = true;
                        break;
                    case PrerequisiteType.QuestState when objectId != 0u && objectId <= ushort.MaxValue:
                        QuestState state = context.QuestStateOf((ushort)objectId);
                        met = Compare((uint)state, comparison, value);
                        if (!met)
                            reasons.Add($"quest {objectId} state must be {Describe(comparison, value)}, is {state}");
                        break;
                    case PrerequisiteType.TradeSkillProfession:
                        met = Compare(0u, comparison, value);
                        if (!met)
                            reasons.Add($"tradeskill tier {objectId} required");
                        break;
                    case PrerequisiteType.UnderSpell:
                        // The zone run starts without encounter auras and has no way to seek one out. Quests offered only
                        // while a spell is active are therefore unavailable, just like tradeskill and public-event quests.
                        met = (value != 0u || objectId != 0u) && comparison == PrerequisiteComparison.NotEqual;
                        if (!met)
                            reasons.Add($"active spell {value} required (prerequisite type 15); the bot has no source for it");
                        break;
                    case PrerequisiteType.OtherPrerequisite:
                        met = Evaluate(objectId, depth + 1);
                        break;
                    case PrerequisiteType.PublicEvent117:
                        // offered only while a public event runs (Algoroc's Loftite Pike); the bot cannot start events
                        met = false;
                        reasons.Add($"public event {objectId} must be running (prerequisite type 117)");
                        break;
                }
                evaluated = true;
                any |= met;
                all &= met;
            }
            if (!evaluated)
                return true;
            return prerequisite.Flags == EvaluationMode.EvaluateOR ? any : all;
        }
        return Evaluate(prerequisiteId, 0)
            ? null
            : $"prerequisite {prerequisiteId}: {string.Join(" / ", reasons.Distinct())}";
    }

    private static bool Compare(uint actual, PrerequisiteComparison comparison, uint value) => comparison switch
    {
        PrerequisiteComparison.Equal              => actual == value,
        PrerequisiteComparison.NotEqual           => actual != value,
        PrerequisiteComparison.GreaterThanOrEqual => actual >= value,
        PrerequisiteComparison.GreaterThan        => actual > value,
        PrerequisiteComparison.LessThanOrEqual    => actual <= value,
        PrerequisiteComparison.LessThan           => actual < value,
        _                                         => true
    };

    private static string Describe(PrerequisiteComparison comparison, uint value) => comparison switch
    {
        PrerequisiteComparison.Equal              => $"= {value}",
        PrerequisiteComparison.NotEqual           => $"!= {value}",
        PrerequisiteComparison.GreaterThanOrEqual => $">= {value}",
        PrerequisiteComparison.GreaterThan        => $"> {value}",
        PrerequisiteComparison.LessThanOrEqual    => $"<= {value}",
        PrerequisiteComparison.LessThan           => $"< {value}",
        _                                         => $"{comparison} {value}"
    };

    /// <summary>
    /// The zone the player must stand in to accept the quest (an InSubZone prerequisite, as the communicator offers on zone entry), or null.
    /// </summary>
    public uint? RequiredSubZone(Quest2Entry entry)
    {
        uint? found = null;
        void Collect(uint prerequisiteId, int depth)
        {
            PrerequisiteEntry? prerequisite = prerequisites.GetEntry(prerequisiteId);
            if (prerequisite is null || depth > 4 || found is not null)
                return;
            for (int i = 0; i < prerequisite.PrerequisiteTypeId.Length; i++)
            {
                if (prerequisite.PrerequisiteTypeId[i] == PrerequisiteType.InSubZone
                    && prerequisite.PrerequisiteComparisonId[i] == PrerequisiteComparison.Equal && prerequisite.Value[i] != 0u)
                    found ??= prerequisite.Value[i];
                else if (prerequisite.PrerequisiteTypeId[i] == PrerequisiteType.OtherPrerequisite)
                    Collect(prerequisite.ObjectId[i], depth + 1);
            }
        }
        if (entry.PrerequisiteId != 0u)
            Collect(entry.PrerequisiteId, 0);
        return found;
    }

    /// <summary>
    /// A WorldLocation2 inside the zone (or any zone below it) in the world, nearest to the point when one is given.
    /// </summary>
    public WorldLocation2Entry? LocationInZone(uint zoneId, ushort worldId, Vector3? near)
    {
        IReadOnlySet<uint> family = ZoneFamily(zoneId);
        IEnumerable<WorldLocation2Entry> candidates = worldLocations.Entries
            .Where(location => location.WorldId == worldId && family.Contains(location.WorldZoneId));
        return near is Vector3 point
            ? candidates.OrderBy(location => Vector3.DistanceSquared(point, new Vector3(location.Position0, location.Position1, location.Position2))).FirstOrDefault()
            : candidates.OrderBy(location => location.Id).FirstOrDefault();
    }

    /// <summary>
    /// Centre of the map bounds for a zone (or one of its child zones), with height borrowed from the nearest known location
    /// in the same world. This is a last-resort destination for EnterZone objectives with no indicator or zone location.
    /// </summary>
    public WorldLocation2Entry? ZoneMapCentre(uint zoneId, ushort worldId)
    {
        IReadOnlySet<uint> family = ZoneFamily(zoneId);
        MapZoneEntry? mapZone = mapZones.Entries
            .Where(entry => family.Contains(entry.WorldZoneId)
                && entry.HexLimX >= entry.HexMinX && entry.HexLimY >= entry.HexMinY)
            .OrderBy(entry => entry.WorldZoneId == zoneId ? 0 : 1)
            .ThenBy(entry => entry.Id)
            .FirstOrDefault();
        if (mapZone is null)
            return null;

        const float zoneMapBoundary = 64f * 512f; // MapDefines.WorldGridOrigin * MapDefines.GridSize
        float hexX = (mapZone.HexMinX + mapZone.HexLimX) / 2f;
        float hexY = (mapZone.HexMinY + mapZone.HexLimY) / 2f;
        float x = 48f * hexX - 16f - zoneMapBoundary;
        float z = 27.712812f * (2f * hexY - 1f) - zoneMapBoundary;
        WorldLocation2Entry? heightAnchor = worldLocations.Entries
            .Where(location => location.WorldId == worldId)
            .OrderBy(location =>
            {
                double dx = location.Position0 - x;
                double dz = location.Position2 - z;
                return dx * dx + dz * dz;
            })
            .FirstOrDefault();
        if (heightAnchor is null)
            return null;

        return new WorldLocation2Entry
        {
            Id = 0u,
            Position0 = x,
            Position1 = heightAnchor.Position1,
            Position2 = z,
            WorldId = worldId,
            WorldZoneId = zoneId
        };
    }

    private bool PrerequisiteAllowsClass(uint prerequisiteId, int depth)
    {
        PrerequisiteEntry? prerequisite = prerequisites.GetEntry(prerequisiteId);
        if (prerequisite is null || depth > 4)
            return true;
        bool any = false, all = true, evaluated = false;
        for (int i = 0; i < prerequisite.PrerequisiteTypeId.Length; i++)
        {
            bool met;
            switch (prerequisite.PrerequisiteTypeId[i])
            {
                case PrerequisiteType.Class:
                    met = prerequisite.PrerequisiteComparisonId[i] switch
                    {
                        PrerequisiteComparison.Equal    => prerequisite.Value[i] == (uint)BotClass,
                        PrerequisiteComparison.NotEqual => prerequisite.Value[i] != (uint)BotClass,
                        _                               => true
                    };
                    break;
                case PrerequisiteType.OtherPrerequisite:
                    met = PrerequisiteAllowsClass(prerequisite.ObjectId[i], depth + 1);
                    break;
                case PrerequisiteType.None:
                    continue;
                default:
                    met = true;
                    break;
            }
            evaluated = true;
            any |= met;
            all &= met;
        }
        if (!evaluated)
            return true;
        return prerequisite.Flags == EvaluationMode.EvaluateOR ? any : all;
    }

    /// <summary>
    /// A quest the Prerequisite table requires completed (QuestState 3) and the character has not completed, or null.
    /// </summary>
    public ushort? MissingQuestStatePrerequisite(Quest2Entry entry, Func<ushort, bool> isCompleted)
    {
        if (entry.PrerequisiteId == 0u)
            return null;
        ushort? missing = null;
        bool Evaluate(uint prerequisiteId, int depth)
        {
            PrerequisiteEntry? prerequisite = prerequisites.GetEntry(prerequisiteId);
            if (prerequisite is null || depth > 4)
                return true;
            bool any = false, all = true, evaluated = false;
            for (int i = 0; i < prerequisite.PrerequisiteTypeId.Length; i++)
            {
                bool met = true;
                switch (prerequisite.PrerequisiteTypeId[i])
                {
                    // an objective of quest ObjectId complete (Composing a Toxoid and Flush the Ambush follow Predators and Prey): that
                    // quest done satisfies it, and a quest the bot failed blocks this one like a missing state prerequisite
                    case PrerequisiteType.QuestObjective when prerequisite.ObjectId[i] != 0u && prerequisite.ObjectId[i] <= ushort.MaxValue:
                        met = isCompleted((ushort)prerequisite.ObjectId[i]);
                        if (!met)
                            missing ??= (ushort)prerequisite.ObjectId[i];
                        break;
                    // Achieved (2) counts as done: the bot turns a quest in right after it is achieved, and a quest it failed is neither
                    case PrerequisiteType.QuestState when prerequisite.PrerequisiteComparisonId[i] == PrerequisiteComparison.Equal
                        && prerequisite.Value[i] is 2u or 3u && prerequisite.ObjectId[i] != 0u && prerequisite.ObjectId[i] <= ushort.MaxValue:
                        met = isCompleted((ushort)prerequisite.ObjectId[i]);
                        if (!met)
                            missing ??= (ushort)prerequisite.ObjectId[i];
                        break;
                    case PrerequisiteType.OtherPrerequisite:
                        met = Evaluate(prerequisite.ObjectId[i], depth + 1);
                        break;
                    case PrerequisiteType.None:
                        continue;
                }
                evaluated = true;
                any |= met;
                all &= met;
            }
            if (!evaluated)
                return true;
            return prerequisite.Flags == EvaluationMode.EvaluateOR ? any : all;
        }
        return Evaluate(entry.PrerequisiteId, 0) ? null : missing;
    }

    /// <summary>
    /// Quest ids a quest's Prerequisite table entry requires completed (AND trees only; an OR tree is a branch choice the
    /// run leaves to the server).
    /// </summary>
    /// <summary>
    /// Quests a giver creature's visibility prerequisite needs done: AND terms "quest completed" or "quest state not none", and
    /// for an OR prerequisite the first such term (any branch shows the giver).
    /// </summary>
    public IReadOnlyList<ushort> GiverVisibilityPrerequisiteQuests(uint creatureId)
    {
        Creature2Entry? creature = creatures.GetEntry(creatureId);
        if (creature is null || creature.PrerequisiteIdVisibility == 0u)
            return [];
        PrerequisiteEntry? prerequisite = prerequisites.GetEntry(creature.PrerequisiteIdVisibility);
        if (prerequisite is null)
            return [];
        bool any = prerequisite.Flags == EvaluationMode.EvaluateOR;
        var result = new List<ushort>();
        for (int i = 0; i < prerequisite.PrerequisiteTypeId.Length; i++)
        {
            if (prerequisite.PrerequisiteTypeId[i] != PrerequisiteType.QuestState
                || prerequisite.ObjectId[i] == 0u || prerequisite.ObjectId[i] > ushort.MaxValue)
                continue;
            bool doneSatisfies = prerequisite.PrerequisiteComparisonId[i] == PrerequisiteComparison.Equal && prerequisite.Value[i] == 3u
                || prerequisite.PrerequisiteComparisonId[i] == PrerequisiteComparison.NotEqual && prerequisite.Value[i] == 0u
                || prerequisite.PrerequisiteComparisonId[i] == PrerequisiteComparison.GreaterThanOrEqual && prerequisite.Value[i] <= 3u;
            if (!doneSatisfies)
                continue;
            result.Add((ushort)prerequisite.ObjectId[i]);
            if (any)
                break;
        }
        return result;
    }

    /// <summary>
    /// Quests whose progress (accepting, or for "not Achieved/Completed" terms finishing it, as the run always does) definitely
    /// makes a creature's visibility prerequisite false.
    /// An AND tree is broken by any such term; an OR tree is broken only when every branch requires the same quest to
    /// remain untouched. Other checks are deliberately left unknown rather than guessed.
    /// </summary>
    public IReadOnlyList<ushort> GiverVisibilityEndingQuests(uint creatureId)
    {
        Creature2Entry? creature = creatures.GetEntry(creatureId);
        if (creature is null || creature.PrerequisiteIdVisibility == 0u)
            return [];

        HashSet<ushort> DefiniteBlockers(uint prerequisiteId, HashSet<uint> visited, int depth)
        {
            PrerequisiteEntry? prerequisite = prerequisites.GetEntry(prerequisiteId);
            if (prerequisite is null || depth > 4 || !visited.Add(prerequisiteId))
                return [];

            var branches = new List<HashSet<ushort>>();
            for (int i = 0; i < prerequisite.PrerequisiteTypeId.Length; i++)
            {
                HashSet<ushort> branch;
                switch (prerequisite.PrerequisiteTypeId[i])
                {
                    // Mentioned reads as Unknown on the server; accepting the quest is the first state change that
                    // makes an "Equal Unknown" visibility term false.
                    case PrerequisiteType.QuestState
                        when prerequisite.PrerequisiteComparisonId[i] == PrerequisiteComparison.Equal
                            && prerequisite.Value[i] == (uint)QuestState.Unknown
                            && prerequisite.ObjectId[i] != 0u
                            && prerequisite.ObjectId[i] <= ushort.MaxValue:
                        branch = [checked((ushort)prerequisite.ObjectId[i])];
                        break;
                    // "QuestState NotEqual Achieved/Completed": the giver leaves once that quest is finished. Alchemist
                    // Polovic (32804, prerequisite 14187 -> 14186) stays only while Horizon (6959) is neither Achieved nor
                    // Completed, and he alone offers Spilling Lifeblood (6964).
                    case PrerequisiteType.QuestState
                        when prerequisite.PrerequisiteComparisonId[i] == PrerequisiteComparison.NotEqual
                            && (prerequisite.Value[i] == (uint)QuestState.Achieved
                                || prerequisite.Value[i] == (uint)QuestState.Completed)
                            && prerequisite.ObjectId[i] != 0u
                            && prerequisite.ObjectId[i] <= ushort.MaxValue:
                        branch = [checked((ushort)prerequisite.ObjectId[i])];
                        break;
                    case PrerequisiteType.OtherPrerequisite
                        when prerequisite.PrerequisiteComparisonId[i] == PrerequisiteComparison.Equal:
                        branch = DefiniteBlockers(prerequisite.ObjectId[i], new HashSet<uint>(visited), depth + 1);
                        break;
                    case PrerequisiteType.None:
                        continue;
                    default:
                        branch = [];
                        break;
                }
                branches.Add(branch);
            }

            if (branches.Count == 0)
                return [];
            if (prerequisite.Flags == EvaluationMode.EvaluateAND)
                return branches.SelectMany(branch => branch).ToHashSet();

            HashSet<ushort> intersection = new(branches[0]);
            foreach (HashSet<ushort> branch in branches.Skip(1))
                intersection.IntersectWith(branch);
            return intersection;
        }

        return DefiniteBlockers(creature.PrerequisiteIdVisibility, [], 0).Order().ToArray();
    }

    public IReadOnlyList<ushort> QuestStatePrerequisiteQuests(Quest2Entry entry)
    {
        var result = new List<ushort>();
        void Collect(uint prerequisiteId, int depth)
        {
            PrerequisiteEntry? prerequisite = prerequisites.GetEntry(prerequisiteId);
            if (prerequisite is null || depth > 4 || prerequisite.Flags == EvaluationMode.EvaluateOR)
                return;
            for (int i = 0; i < prerequisite.PrerequisiteTypeId.Length; i++)
            {
                if (prerequisite.PrerequisiteTypeId[i] == PrerequisiteType.QuestState
                    && prerequisite.PrerequisiteComparisonId[i] == PrerequisiteComparison.Equal
                    && prerequisite.Value[i] == 3u && prerequisite.ObjectId[i] != 0u && prerequisite.ObjectId[i] <= ushort.MaxValue)
                    result.Add((ushort)prerequisite.ObjectId[i]);
                else if (prerequisite.PrerequisiteTypeId[i] == PrerequisiteType.QuestObjective
                    && prerequisite.ObjectId[i] != 0u && prerequisite.ObjectId[i] <= ushort.MaxValue)
                    result.Add((ushort)prerequisite.ObjectId[i]);
                else if (prerequisite.PrerequisiteTypeId[i] == PrerequisiteType.OtherPrerequisite)
                    Collect(prerequisite.ObjectId[i], depth + 1);
            }
        }
        if (entry.PrerequisiteId != 0u)
            Collect(entry.PrerequisiteId, 0);
        return result;
    }

    /// <summary>
    /// The TradeskillTier a quest requires through a TradeSkillProfession prerequisite (Algoroc's tradeskill quest lines),
    /// or null. A character without that tradeskill never receives the quest, so the bot skips it like a player would.
    /// </summary>
    public uint? TradeskillPrerequisiteTier(Quest2Entry entry)
    {
        if (entry.PrerequisiteId == 0u)
            return null;
        PrerequisiteEntry? prerequisite = prerequisites.GetEntry(entry.PrerequisiteId);
        if (prerequisite is null)
            return null;
        for (int i = 0; i < prerequisite.PrerequisiteTypeId.Length; i++)
        {
            if (prerequisite.PrerequisiteTypeId[i] != PrerequisiteType.TradeSkillProfession)
                continue;
            // reached is 1 or 0: "GreaterThan 0", "GreaterThanOrEqual 1" and "Equal 1" all require the tier
            bool requiresTier = prerequisite.PrerequisiteComparisonId[i] switch
            {
                PrerequisiteComparison.GreaterThan => prerequisite.Value[i] == 0u,
                PrerequisiteComparison.GreaterThanOrEqual => prerequisite.Value[i] >= 1u,
                PrerequisiteComparison.Equal => prerequisite.Value[i] == 1u,
                PrerequisiteComparison.NotEqual => prerequisite.Value[i] == 0u,
                _ => false
            };
            if (requiresTier)
                return prerequisite.ObjectId[i];
        }
        return null;
    }

    /// <summary>The highest MaxLevel among the creatures (0 for none), the level their fight is scaled to.</summary>
    public uint MaxCreatureLevel(IEnumerable<uint> creatureIds)
        => creatureIds.Select(id => creatures.GetEntry(id)?.MaxLevel ?? 0u).DefaultIfEmpty(0u).Max();

    /// <summary>The creature's Creature2Difficulty id (2 minion, 3 standard, 4 and 5 elite ranks); 0 when unknown.</summary>
    public uint CreatureDifficultyId(uint creatureId) => creatures.GetEntry(creatureId)?.Creature2DifficultyId ?? 0u;

    /// <summary>A creature the bot fights: hostile to the bot and not a usable object (faction 219 or an activation spell).</summary>
    public bool IsAttackableCreature(uint creatureId)
    {
        Creature2Entry? creature = creatures.GetEntry(creatureId);
        return creature is not null
            && IsHoldoutHostile(creatureId)
            && (uint)creature.FactionId != 219u
            && (creature.Spell4IdActivate == null || creature.Spell4IdActivate.All(id => id == 0u))
            && creature.Creature2DifficultyId != 0u;
    }

    public bool IsHoldoutHostile(uint creatureId)
    {
        Creature2Entry? creature = creatures.GetEntry(creatureId);
        return creature is not null
            && (uint)creature.FactionId != 1086u
            && creature.PathMissionIdSoldier == 0u;
    }

    public string GetPathEpisodeName(PathEpisodeEntry episode)
        => english.GetEntry(episode.LocalizedTextIdName) ?? $"Episode {episode.Id}";

    public IReadOnlyList<uint> GetPrerequisiteBranchGiverCreatureIds(RunOptions options)
    {
        IEnumerable<QuestDefinition> roots = options.OnlyQuestIds.Count > 0
            ? options.OnlyQuestIds.Select(GetQuest)
            : options.ZoneId is uint zoneId
            ? quests.Entries
                .Where(entry => ZoneFamily(zoneId).Contains(entry.WorldZoneId) && MatchesFaction(entry, options.Faction))
                .Select(entry => GetQuest(checked((ushort)entry.Id)))
            : options.QuestIds.Select(GetQuest);

        var result = new HashSet<uint>();
        var visited = new HashSet<ushort>();
        void Visit(QuestDefinition definition)
        {
            if (!visited.Add(definition.Id))
                return;
            QuestDefinition[] candidates = definition.Entry.PrerequisiteQuests
                .Where(id => id != 0u)
                .Select(id => GetQuest(checked((ushort)id)))
                .ToArray();
            if ((definition.Entry.PrerequisiteFlags & 1u) != 0u)
                result.UnionWith(candidates.SelectMany(candidate => candidate.GiverCreatureIds));
            foreach (QuestDefinition candidate in candidates)
                Visit(candidate);
        }

        foreach (QuestDefinition root in roots)
            Visit(root);
        return result.Order().ToArray();
    }

    public IReadOnlyList<QuestDefinition> GetRunPlan(RunOptions options, IReadOnlySet<uint> spawnedGiverCreatureIds)
    {
        prerequisiteBranchChoices.Clear();
        orderEdgeRefusals.Clear();
        if (options.ZoneId is null)
        {
            if (options.QuestIds.Count == 1 && options.Chain)
                return GetQuestClosure(options.QuestIds[0], includePrerequisites: true, options.Faction, options.Path, spawnedGiverCreatureIds);

            Dictionary<ushort, QuestDefinition> requested = options.QuestIds
                .Select(GetQuest)
                .ToDictionary(definition => definition.Id);
            var requestedGraph = new QuestOrderGraph(requested, orderEdgeRefusals);
            requestedGraph.AddOrderEdges(requested.Values
                .SelectMany(definition => SelectPrerequisites(definition, options.Faction, options.Path, spawnedGiverCreatureIds)
                    .Where(prerequisite => requested.ContainsKey(prerequisite.Quest.Id))
                    .Select(prerequisite => (definition.Id, prerequisite.Quest.Id, prerequisite.Rule))));
            AddGiverVisibilityOrderConstraints(requestedGraph);
            return requestedGraph.TopologicalOrder();
        }

        // a zone's quests sit in its sub zones (Algoroc 13 has 5 child zones and 25 grandchildren; only 57 of its quests name 13)
        IReadOnlySet<uint> zoneFamily = ZoneFamily(options.ZoneId.Value);
        QuestDefinition[] roots;
        if (options.OnlyQuestIds.Count > 0)
        {
            roots = options.OnlyQuestIds.Select(GetQuest).ToArray();
            QuestDefinition? outsideZone = roots.FirstOrDefault(definition =>
                !zoneFamily.Contains(definition.Entry.WorldZoneId) || !MatchesFaction(definition.Entry, options.Faction));
            if (outsideZone is not null)
                throw new BotFailureException($"Quest {outsideZone.Id} is not a {options.Faction} quest in zone {options.ZoneId}.");
        }
        else
        {
            roots = quests.Entries
                .Where(entry => zoneFamily.Contains(entry.WorldZoneId) && MatchesFaction(entry, options.Faction))
                .Select(entry => GetQuest(checked((ushort)entry.Id)))
                .ToArray();
        }
        if (roots.Length == 0)
            throw new BotFailureException($"No {options.Faction} quests were found in zone {options.ZoneId}.");

        var definitions = new Dictionary<ushort, QuestDefinition>();
        var edges = new List<(ushort Quest, ushort Dependency, QuestOrderRule Rule)>();

        void Gather(QuestDefinition definition)
        {
            if (!definitions.TryAdd(definition.Id, definition))
                return;
            var selected = SelectPrerequisites(definition, options.Faction, options.Path, spawnedGiverCreatureIds).ToArray();
            edges.AddRange(selected.Select(item => (definition.Id, item.Quest.Id, item.Rule)));
            foreach ((QuestDefinition prerequisite, _) in selected)
                Gather(prerequisite);
        }

        foreach (QuestDefinition root in roots)
            Gather(root);

        var graph = new QuestOrderGraph(definitions, orderEdgeRefusals);
        graph.AddOrderEdges(edges);
        AddGiverVisibilityOrderConstraints(graph);
        return graph.TopologicalOrder();
    }

    public IReadOnlyList<QuestDefinition> GetQuestClosure(
        ushort requestedId,
        bool includePrerequisites,
        BotFaction faction,
        BotPath path,
        IReadOnlySet<uint> spawnedGiverCreatureIds)
    {
        var definitions = new Dictionary<ushort, QuestDefinition>();
        var edges = new List<(ushort Quest, ushort Dependency, QuestOrderRule Rule)>();
        void Gather(ushort id)
        {
            if (definitions.ContainsKey(id))
                return;

            QuestDefinition definition = GetQuest(id);
            definitions.Add(id, definition);
            if (!includePrerequisites)
                return;
            var selected = SelectPrerequisites(definition, faction, path, spawnedGiverCreatureIds).ToArray();
            edges.AddRange(selected.Select(item => (id, item.Quest.Id, item.Rule)));
            foreach ((QuestDefinition prerequisite, _) in selected)
                Gather(prerequisite.Id);
        }

        Gather(requestedId);
        var graph = new QuestOrderGraph(definitions, orderEdgeRefusals);
        graph.AddOrderEdges(edges);
        AddGiverVisibilityOrderConstraints(graph);
        return graph.TopologicalOrder();
    }

    /// <summary>
    /// Ordering edges the last plan refused because each would have closed a cycle, with the rule that proposed it and the
    /// existing path it would have closed. The run logs them; a refused edge is a table-data conflict, not a bot failure.
    /// </summary>
    public IReadOnlyList<string> OrderEdgeRefusals => orderEdgeRefusals;

    public IReadOnlyList<uint> ResolveTargetGroup(uint id)
    {
        var result = new List<uint>();
        ResolveTargetGroup(id, new HashSet<uint>(), result);
        return result.Distinct().ToArray();
    }

    public bool IsCreature(uint id) => id != 0u && creatures.GetEntry(id) is not null;

    /// <summary>
    /// Group content: the creature's difficulty row has a GroupValue (5, 20 or 40 players); the bot plays alone.
    /// </summary>
    public uint GroupSizeOfCreature(uint creatureId)
    {
        Creature2Entry? creature = creatures.GetEntry(creatureId);
        Creature2DifficultyEntry? difficulty = creature is null ? null : creatureDifficulties.GetEntry(creature.Creature2DifficultyId);
        return difficulty?.GroupValue ?? 0u;
    }

    /// <summary>
    /// The WorldLocation2 ids an objective text links (<text Link="Location:N">), in text order.
    /// </summary>
    public IReadOnlyList<uint> GetLocationIdsFromText(string text)
        => Regex.Matches(text, @"Location:([0-9]{1,9})", RegexOptions.IgnoreCase)
            .Select(match => uint.Parse(match.Groups[1].Value))
            .Distinct()
            .ToArray();

    public IReadOnlyList<uint> GetCreatureIdsFromText(string text)
        => Regex.Matches(text, @"creature=([0-9]{1,9})", RegexOptions.IgnoreCase)
            .Select(match => uint.Parse(match.Groups[1].Value))
            .Distinct()
            .ToArray();

    public uint GetObjectiveTargetGroup(QuestObjectiveDefinition objective)
    {
        if ((objective.Type is QuestObjectiveType.VirtualCollect or QuestObjectiveType.Unknown28)
            && objective.RewardTargetGroupId != 0u
            && ResolveTargetGroup(objective.RewardTargetGroupId).Count > 0)
            return objective.RewardTargetGroupId;
        if (ResolveTargetGroup(objective.Data).Count > 0)
            return objective.Data;
        if (objective.RewardTargetGroupId != 0u && ResolveTargetGroup(objective.RewardTargetGroupId).Count > 0)
            return objective.RewardTargetGroupId;
        return objective.Data;
    }

    private void ResolveTargetGroup(uint id, HashSet<uint> visited, List<uint> result)
    {
        if (!visited.Add(id))
            return;

        TargetGroupEntry? entry = targetGroups.GetEntry(id);
        if (entry is null)
            return;

        switch ((TargetGroupType)entry.Type)
        {
            case TargetGroupType.CreatureIdGroup:
                result.AddRange(entry.DataEntries.Where(value => value != 0));
                break;
            case TargetGroupType.OtherTargetGroup:
            case TargetGroupType.OtherTargetGroupCreatures:
                foreach (uint childId in entry.DataEntries.Where(value => value != 0))
                    ResolveTargetGroup(childId, visited, result);
                break;
            // a faction group names every creature of its factions (Unconventional Technology: constructs and augmented beings
            // = the Eldan, canimid and augmented factions), a race group every creature of its Creature2 races
            case TargetGroupType.FactionIdGroup:
            case TargetGroupType.CreatureRaceIdGroup:
            {
                var values = entry.DataEntries.Where(value => value != 0u).ToHashSet();
                bool byFaction = (TargetGroupType)entry.Type == TargetGroupType.FactionIdGroup;
                result.AddRange(creatures.Entries
                    .Where(creature => values.Contains(byFaction ? (uint)creature.FactionId : creature.UnitRaceId))
                    .Select(creature => creature.Id));
                break;
            }
            // type 9 names marker entities (Icemaw Cavern's "Cave Entrance" objects for "Kill Yeti in Icemaw Cavern"): an area,
            // not the creatures to kill; neither the server nor the bot resolves it yet (SERVER GAP)
        }
    }

    public bool IsAreaMarkerTargetGroup(uint id)
        => targetGroups.GetEntry(id) is TargetGroupEntry entry && (TargetGroupType)entry.Type == TargetGroupType.Unknown9;

    /// <summary>The marker creature ids a type 9 target group names (entries that are creatures; nested groups are followed).</summary>
    public IReadOnlyList<uint> AreaMarkerCreatureIds(uint id)
    {
        var result = new List<uint>();
        void Collect(uint groupId, int depth)
        {
            TargetGroupEntry? entry = targetGroups.GetEntry(groupId);
            if (entry is null || depth > 3)
                return;
            foreach (uint value in entry.DataEntries.Where(value => value != 0u))
            {
                if (creatures.GetEntry(value) is not null)
                    result.Add(value);
                else if (targetGroups.GetEntry(value) is not null)
                    Collect(value, depth + 1);
            }
        }
        Collect(id, 0);
        return result.Distinct().ToArray();
    }

    public CharacterCreationEntry GetBotCharacterCreation(BotCharacterStart start, BotFaction faction, Class characterClass = BotClass)
    {
        Faction requiredFaction = faction == BotFaction.Exile ? Faction.Exile : Faction.Dominion;
        CharacterCreationEntry[] candidates = characterCreations.Entries
            .Where(entry => entry.Enabled
                && entry.FactionId == requiredFaction
                && entry.ClassId == (uint)characterClass
                && entry.Sex == Sex.Male)
            .ToArray();

        // "Novice" start: entry 467, level 1, world 3460 (arkship). Nexus start: entry 339, level 3, straight into Northern Wilds.
        CharacterCreationStart required = start == BotCharacterStart.Nexus ? CharacterCreationStart.Nexus : CharacterCreationStart.PreTutorial;
        return candidates.FirstOrDefault(entry => entry.CharacterCreationStartEnum == required)
            ?? throw new BotFailureException($"No enabled {requiredFaction} male {characterClass} {required} CharacterCreation entry was found.");
    }

    public WorldLocation2Entry GetWorldLocation(uint id)
    {
        if (id == 0)
            throw new BotFailureException("Objective has no WorldLocation2 indicator.");
        return worldLocations.GetEntry(id)
            ?? throw new BotFailureException($"WorldLocation2 entry {id} was not found.");
    }

    public IReadOnlyList<CommunicatorOffer> GetCommunicatorOffers(ushort questId)
    {
        if (communicatorMessages is null)
            return [];

        return communicatorMessages.Entries
            .Where(entry => entry.QuestIdDelivered == questId)
            // A message conditioned on the delivered quest already being Achieved/Completed is its turn-in call, not an
            // offer. Self-Unknown remains a real zone-entry offer (A Hidden Threat).
            .Where(entry => !entry.Quests.Select((id, index) => (Id: id, Index: index))
                .Any(item => item.Id == questId && (QuestState)entry.States[item.Index] != QuestState.Unknown))
            .Select(entry => new CommunicatorOffer(
                entry.Id,
                entry.WorldId,
                entry.WorldZoneId,
                entry.MinLevel,
                entry.MaxLevel,
                entry.Quests.Select((id, index) => (Id: id, Index: index))
                    .Where(item => item.Id != 0u)
                    .Select(item => (checked((ushort)item.Id), (QuestState)entry.States[item.Index]))
                    .ToArray(),
                entry.FactionId,
                entry.ClassId,
                entry.PrerequisiteId))
            .OrderBy(entry => entry.Id)
            .ToArray();
    }

    public IReadOnlyList<ushort> GetCommunicatorPrerequisiteQuests(QuestDefinition definition, BotFaction faction, BotPath path)
        => CommunicatorPrerequisiteQuests(definition, faction, path);

    /// <summary>
    /// Quest-state conditions every usable communicator offer requires Achieved or Completed. Completing these quests first
    /// makes the server send the offer; conditions that differ between alternative messages are not mandatory.
    /// </summary>
    private IReadOnlyList<ushort> CommunicatorPrerequisiteQuests(
        QuestDefinition definition,
        BotFaction faction,
        BotPath path)
    {
        Faction requiredFaction = faction == BotFaction.Exile ? Faction.Exile : Faction.Dominion;
        uint plannedLevel = definition.Entry.ConLevel + 1u;
        CommunicatorOffer[] offers = GetCommunicatorOffers(definition.Id)
            .Where(offer => (offer.FactionId == 0u || offer.FactionId == (uint)requiredFaction)
                && (offer.ClassId == 0u || offer.ClassId == (uint)BotClass)
                && (offer.MinLevel == 0u || plannedLevel >= offer.MinLevel)
                && (offer.MaxLevel == 0u || plannedLevel <= offer.MaxLevel)
                && CommunicatorPrerequisiteCanApply(offer.PrerequisiteId, requiredFaction, path, plannedLevel))
            .ToArray();
        if (offers.Length == 0)
            return [];

        HashSet<ushort>? requiredByEveryOffer = null;
        foreach (CommunicatorOffer offer in offers)
        {
            HashSet<ushort> required = offer.QuestConditions
                .Where(condition => condition.QuestId != definition.Id
                    && condition.State is QuestState.Achieved or QuestState.Completed)
                .Select(condition => condition.QuestId)
                .Concat(CommunicatorPrerequisiteQuestIds(offer.PrerequisiteId))
                .ToHashSet();
            if (requiredByEveryOffer is null)
                requiredByEveryOffer = required;
            else
                requiredByEveryOffer.IntersectWith(required);
        }

        return requiredByEveryOffer?.Order().ToArray() ?? [];
    }

    /// <summary>
    /// Whether a communicator prerequisite's immutable character checks can apply to this run. Quest-state/objective and
    /// other dynamic checks remain feasible here; mandatory quest dependencies are extracted separately below.
    /// </summary>
    private bool CommunicatorPrerequisiteCanApply(uint prerequisiteId, Faction faction, BotPath path, uint level)
    {
        bool? Evaluate(uint id, int depth)
        {
            PrerequisiteEntry? prerequisite = prerequisites.GetEntry(id);
            if (prerequisite is null || depth > 4)
                return null;
            var results = new List<bool?>();
            for (int i = 0; i < prerequisite.PrerequisiteTypeId.Length; i++)
            {
                PrerequisiteComparison comparison = prerequisite.PrerequisiteComparisonId[i];
                uint value = prerequisite.Value[i];
                bool? met = prerequisite.PrerequisiteTypeId[i] switch
                {
                    PrerequisiteType.None                 => null,
                    PrerequisiteType.Level                => Compare(level, comparison, value),
                    PrerequisiteType.Class                => Compare((uint)BotClass, comparison, value),
                    PrerequisiteType.Faction              => Compare((uint)faction, comparison, value),
                    PrerequisiteType.Path                 => Compare((uint)path, comparison, value),
                    PrerequisiteType.TradeSkillProfession => Compare(0u, comparison, value),
                    PrerequisiteType.UnderSpell           => (value != 0u || prerequisite.ObjectId[i] != 0u)
                        && comparison == PrerequisiteComparison.NotEqual,
                    PrerequisiteType.PublicEvent117       => false,
                    PrerequisiteType.OtherPrerequisite    => comparison switch
                    {
                        PrerequisiteComparison.Equal    => Evaluate(prerequisite.ObjectId[i], depth + 1),
                        PrerequisiteComparison.NotEqual => Evaluate(prerequisite.ObjectId[i], depth + 1) is bool child ? !child : null,
                        _                               => null
                    },
                    _                                      => null
                };
                if (prerequisite.PrerequisiteTypeId[i] == PrerequisiteType.None)
                    continue;
                results.Add(met);
            }
            if (results.Count == 0)
                return null;
            if (prerequisite.Flags == EvaluationMode.EvaluateOR)
                return results.Any(result => result == true) ? true
                    : results.All(result => result == false) ? false : null;
            return results.Any(result => result == false) ? false
                : results.All(result => result == true) ? true : null;
        }

        // Dynamic/unknown checks may become true during play and do not make the message statically unusable.
        return prerequisiteId == 0u || Evaluate(prerequisiteId, 0) != false;
    }

    /// <summary>
    /// Mandatory quest progress inside a communicator message's prerequisite. OR trees are alternative branches and do not
    /// impose one dependency; AND trees order states that a completed prerequisite quest will satisfy.
    /// </summary>
    private IReadOnlyList<ushort> CommunicatorPrerequisiteQuestIds(uint prerequisiteId)
    {
        HashSet<ushort> Collect(uint id, int depth)
        {
            PrerequisiteEntry? prerequisite = prerequisites.GetEntry(id);
            if (prerequisite is null || depth > 4)
                return [];
            var branches = new List<HashSet<ushort>>();
            for (int i = 0; i < prerequisite.PrerequisiteTypeId.Length; i++)
            {
                uint objectId = prerequisite.ObjectId[i];
                HashSet<ushort> branch = [];
                if (prerequisite.PrerequisiteTypeId[i] == PrerequisiteType.OtherPrerequisite
                    && prerequisite.PrerequisiteComparisonId[i] == PrerequisiteComparison.Equal)
                {
                    if (objectId != 0u)
                        branch = Collect(objectId, depth + 1);
                }
                else if (objectId != 0u && objectId <= ushort.MaxValue
                    && prerequisite.PrerequisiteTypeId[i] == PrerequisiteType.QuestState
                    && (prerequisite.PrerequisiteComparisonId[i] == PrerequisiteComparison.Equal
                            && prerequisite.Value[i] is (uint)QuestState.Achieved or (uint)QuestState.Completed
                        || prerequisite.PrerequisiteComparisonId[i] == PrerequisiteComparison.NotEqual
                            && prerequisite.Value[i] == (uint)QuestState.Unknown))
                    branch.Add((ushort)objectId);
                else if (objectId != 0u && objectId <= ushort.MaxValue
                    && prerequisite.PrerequisiteTypeId[i] == PrerequisiteType.QuestObjective)
                    branch.Add((ushort)objectId);

                if (prerequisite.PrerequisiteTypeId[i] != PrerequisiteType.None)
                    branches.Add(branch);
            }

            if (branches.Count == 0)
                return [];
            if (prerequisite.Flags == EvaluationMode.EvaluateAND)
                return branches.SelectMany(branch => branch).ToHashSet();

            HashSet<ushort> common = new(branches[0]);
            foreach (HashSet<ushort> branch in branches.Skip(1))
                common.IntersectWith(branch);
            return common;
        }

        return prerequisiteId == 0u ? [] : Collect(prerequisiteId, 0).Order().ToArray();
    }

    public CreatureActivationData GetCreatureActivationData(uint creatureId)
    {
        Creature2Entry entry = creatures.GetEntry(creatureId)
            ?? throw new BotFailureException($"Creature2 entry {creatureId} was not found.");
        return new CreatureActivationData(
            entry.Spell4IdActivate.Where(id => id != 0u).ToArray(),
            entry.UnitVisualTypeId,
            entry.ActivationFlags,
            entry.LocalizedTextIdActivateSpellText,
            english.GetEntry(entry.LocalizedTextIdActivateSpellText) ?? "");
    }

    public bool HasCommunicatorTable => communicatorMessages is not null;

    public PrerequisiteBranchChoice? GetPrerequisiteBranchChoice(ushort questId)
        => prerequisiteBranchChoices.GetValueOrDefault(questId);

    /// <summary>
    /// The spell's own cooldown in milliseconds (Spell4.SpellCoolDown), 0 when the spell is unknown or has none.
    /// </summary>
    // shields carry ItemFlags 0x4000 on every plain one; other gear of the bot is flag-free
    private const uint ShieldItemFlag = 0x4000u;

    /// <summary>
    /// The gear a Warrior wears, by Item2Type (the class is on the type, not on the item): greatsword, heavy armor, shield.
    /// </summary>
    public static readonly IReadOnlyList<GearSlot> WarriorGear =
    [
        new GearSlot(51u, EquippedItem.WeaponPrimary, "greatsword"),
        new GearSlot(15u, EquippedItem.Chest, "chest"),
        new GearSlot(16u, EquippedItem.Legs, "legs"),
        new GearSlot(17u, EquippedItem.Head, "head"),
        new GearSlot(18u, EquippedItem.Shoulder, "shoulders"),
        new GearSlot(19u, EquippedItem.Feet, "boots"),
        new GearSlot(20u, EquippedItem.Hands, "gloves"),
        new GearSlot(53u, EquippedItem.Shields, "shield"),
    ];

    /// <summary>
    /// A plain green item of the type for the level: the highest power level at or below it whose required level the
    /// character meets (a player of that level wears quest and vendor gear of about that power level).
    /// </summary>
    public Item2Entry? ChooseGearForLevel(GearSlot slot, uint level)
        => items.Entries
            .Where(item => item.Item2TypeId == slot.ItemType && item.ClassRequired == 0u && item.ItemQualityId == 2u
                && item.Quest2IdActivation == 0u && ((uint)item.Flags & ~(slot.Slot == EquippedItem.Shields ? ShieldItemFlag : 0u)) == 0u
                && item.RequiredLevel <= level && item.PowerLevel <= level && item.PowerLevel > 0u)
            .OrderByDescending(item => item.PowerLevel)
            .ThenBy(item => item.Id)
            .FirstOrDefault();

    /// <summary>
    /// A plain green weapon of the bot's class for the level: the highest power level at or below it whose required level
    /// the character meets (a player of that level wears quest and vendor gear of about that power level).
    /// </summary>
    public Item2Entry? ChooseWeaponForLevel(uint level)
        => ChooseGearForLevel(WarriorGear[0], level);

    public string ItemName(uint itemId)
        => items.GetEntry(itemId) is Item2Entry item ? english.GetEntry(item.LocalizedTextIdName) ?? itemId.ToString() : itemId.ToString();

    public uint GetSpellCooldownMs(uint spellId)
        => spells.GetEntry(spellId)?.SpellCoolDown ?? 0u;

    public bool IsHealingSpellBase(uint spell4BaseId)
    {
        var visited = new HashSet<uint>();
        return spellsByBase.Value[spell4BaseId].Any(spell => SpellHasHealingEffect(spell.Id, visited));
    }

    public bool IsHealingSpell(uint spell4Id)
        => SpellHasHealingEffect(spell4Id, []);

    public bool IsBlockingCast(uint spell4Id)
        => spells.GetEntry(spell4Id) is Spell4Entry spell
            && (spell.CastTime > 0u || spell.ChannelMaxTime > 0u || spell.ThresholdTime > 0u);

    public float HealthHealingRange(uint spell4BaseId)
        => spellsByBase.Value[spell4BaseId]
            .Where(spell => SpellHasHealthHealingEffect(spell.Id, []))
            .Select(spell => spell.TargetMaxRange)
            .Where(range => range > 0f)
            .DefaultIfEmpty(0f)
            .Min();

    private bool SpellHasHealingEffect(uint spell4Id, HashSet<uint> visited)
    {
        if (!visited.Add(spell4Id))
            return false;
        foreach (Spell4EffectsEntry effect in effectsBySpell.Value[spell4Id])
        {
            if (effect.EffectType is SpellEffectType.Heal or SpellEffectType.HealShields)
                return true;

            uint[] proxySpells = ProxySpellIds(effect);
            uint[] executable = proxySpells.Where(id => id != 0u && spells.GetEntry(id) is not null).ToArray();
            bool healingProxy = effect.EffectType == SpellEffectType.ProxyRandomExclusive
                ? executable.Length > 0 && executable.All(id => SpellHasHealingEffect(id, new HashSet<uint>(visited)))
                : executable.Any(id => SpellHasHealingEffect(id, visited));
            if (healingProxy)
                return true;
        }
        return false;
    }

    private bool SpellHasHealthHealingEffect(uint spell4Id, HashSet<uint> visited)
    {
        if (!visited.Add(spell4Id))
            return false;
        foreach (Spell4EffectsEntry effect in effectsBySpell.Value[spell4Id])
        {
            if (effect.EffectType == SpellEffectType.Heal)
                return true;

            uint[] proxySpells = ProxySpellIds(effect);
            uint[] executable = proxySpells.Where(id => id != 0u && spells.GetEntry(id) is not null).ToArray();
            bool healthHealingProxy = effect.EffectType == SpellEffectType.ProxyRandomExclusive
                ? executable.Length > 0 && executable.All(id => SpellHasHealthHealingEffect(id, new HashSet<uint>(visited)))
                : executable.Any(id => SpellHasHealthHealingEffect(id, visited));
            if (healthHealingProxy)
                return true;
        }
        return false;
    }

    public string DescribeSpell(uint spell4Id)
        => spells.GetEntry(spell4Id) is Spell4Entry spell
            ? $"{spell4Id} ({spell.Description})"
            : spell4Id.ToString();

    public bool IsTauntSpellBase(uint spell4BaseId)
        => spellsByBase.Value[spell4BaseId].Any(spell => SpellHasTauntEffect(spell.Id, []));

    public float DamageThreatMultiplier(uint spell4BaseId)
        => spellsByBase.Value[spell4BaseId]
            .SelectMany(spell => SpellEffectTree(spell.Id, []))
            .Where(effect => effect.EffectType is SpellEffectType.Damage or SpellEffectType.DistanceDependentDamage
                or SpellEffectType.DistributedDamage)
            .Select(effect => effect.ThreatMultiplier)
            .DefaultIfEmpty(0f)
            .Max();

    private bool SpellHasTauntEffect(uint spell4Id, HashSet<uint> visited)
        => SpellEffectTree(spell4Id, visited).Any(effect => effect.EffectType == SpellEffectType.ThreatModification
            && effect.DataBits00 == 5u
            && effect.TargetFlags.HasFlag(SpellEffectTargetFlags.ExplicitTarget));

    private IEnumerable<Spell4EffectsEntry> SpellEffectTree(uint spell4Id, HashSet<uint> visited)
    {
        if (!visited.Add(spell4Id))
            yield break;
        foreach (Spell4EffectsEntry effect in effectsBySpell.Value[spell4Id])
        {
            yield return effect;
            foreach (uint proxySpellId in ProxySpellIds(effect).Where(id => id != 0u && spells.GetEntry(id) is not null))
                foreach (Spell4EffectsEntry descendant in SpellEffectTree(proxySpellId, visited))
                    yield return descendant;
        }
    }

    private static uint[] ProxySpellIds(Spell4EffectsEntry effect)
        => effect.EffectType switch
        {
            SpellEffectType.Proxy => effect.TickTime > 0u ? [effect.DataBits01] : [effect.DataBits00],
            SpellEffectType.ProxyLinearAE => [effect.DataBits00],
            SpellEffectType.ProxyChannelVariableTime or SpellEffectType.ProxyRandomExclusive =>
                [effect.DataBits00, effect.DataBits02, effect.DataBits04, effect.DataBits06, effect.DataBits08],
            _ => []
        };

    public IReadOnlyList<uint> Spell4IdsForBase(uint spell4BaseId)
        => spellsByBase.Value[spell4BaseId]
            .OrderBy(spell => spell.TierIndex)
            .Select(spell => spell.Id)
            .ToArray();

    public IReadOnlyList<(uint Spell4Id, uint Spell4BaseId)> RoleAbilitiesAvailableAtLevel(
        Class characterClass,
        uint level,
        bool healing)
        => spellLevels.Entries
            .Where(entry => entry.ClassId == (uint)characterClass && entry.CharacterLevel <= level)
            .Select(entry => spells.GetEntry(entry.Spell4Id))
            .Where(entry => entry is not null)
            .Select(entry => entry!)
            .Where(entry => healing
                ? SpellHasHealthHealingEffect(entry.Id, [])
                : SpellHasTauntEffect(entry.Id, []))
            .Select(entry => (entry.Id, entry.Spell4BaseIdBaseSpell))
            .Distinct()
            .OrderBy(pair => pair.Id)
            .ToArray();

    private static GameTable<T> Load<T>(string directory, string name) where T : class, new()
        => new(RequiredPath(directory, name));

    private IEnumerable<(QuestDefinition Quest, QuestOrderRule Rule)> SelectPrerequisites(
        QuestDefinition definition,
        BotFaction faction,
        BotPath path,
        IReadOnlySet<uint> spawnedGiverCreatureIds)
    {
        QuestDefinition[] candidates = definition.Entry.PrerequisiteQuests
            .Where(id => id != 0u)
            .Select(id => GetQuest(checked((ushort)id)))
            .ToArray();
        // quests the Prerequisite table requires completed are prerequisites too (Algoroc chains use it instead of PrerequisiteQuests),
        // and so are quests a giver's visibility prerequisite needs done (Belle Walker of Power Struggle stays hidden until
        // Closing the Circuit is at least accepted; this bot completes a prerequisite, which satisfies "accepted or later")
        (QuestDefinition Quest, QuestOrderRule Rule)[] stateRequired = QuestStatePrerequisiteQuests(definition.Entry)
                .Select(id => (Id: id, Rule: QuestOrderRule.QuestStatePrerequisite))
            .Concat(definition.GiverCreatureIds.SelectMany(GiverVisibilityPrerequisiteQuests)
                .Select(id => (Id: id, Rule: QuestOrderRule.GiverVisibilityPrerequisite)))
            .Concat(CommunicatorPrerequisiteQuests(definition, faction, path)
                .Select(id => (Id: id, Rule: QuestOrderRule.CommunicatorPrerequisite)))
            .Where(item => item.Id != definition.Id && quests.GetEntry(item.Id) is not null && candidates.All(candidate => candidate.Id != item.Id))
            .DistinctBy(item => item.Id)
            .Select(item => (GetQuest(item.Id), item.Rule))
            .ToArray();
        if (candidates.Length == 0)
            return stateRequired;
        if ((definition.Entry.PrerequisiteFlags & 1u) == 0u)
            return candidates.Select(candidate => (candidate, QuestOrderRule.Quest2Prerequisite)).Concat(stateRequired).ToArray();

        QuestDefinition[] compatible = candidates.Where(candidate => MatchesFaction(candidate.Entry, faction)).ToArray();
        QuestDefinition selected = (compatible.Length > 0 ? compatible : candidates)
            .OrderByDescending(candidate => HasAvailableGiver(candidate, spawnedGiverCreatureIds))
            .ThenBy(candidate => candidate.Entry.ConLevel)
            .ThenBy(candidate => candidate.Id)
            .First();
        bool hasSpawn = selected.GiverCreatureIds.Any(spawnedGiverCreatureIds.Contains);
        bool hasCommunicator = GetCommunicatorOffers(selected.Id).Count > 0;
        prerequisiteBranchChoices[definition.Id] = new PrerequisiteBranchChoice(
            definition.Id,
            selected.Id,
            selected.Title,
            hasSpawn,
            hasCommunicator);
        return [(selected, QuestOrderRule.Quest2Prerequisite)];
    }

    private bool HasAvailableGiver(QuestDefinition definition, IReadOnlySet<uint> spawnedGiverCreatureIds)
        => definition.GiverCreatureIds.Any(spawnedGiverCreatureIds.Contains)
            || GetCommunicatorOffers(definition.Id).Count > 0;

    /// <summary>
    /// Order a quest before the quest that phases out its only table-listed giver. Spilling Lifeblood (6964), for
    /// example, is available from Alchemist Polovic's earlier creature row while Horizon (6959) is untouched; accepting
    /// Horizon swaps in the later row at the same location. This is an offer-window constraint, not a quest prerequisite.
    /// Both soft rules here go through <see cref="QuestOrderGraph.AddOrderEdge"/>, which refuses (and records) any edge
    /// that would close a cycle with the prerequisite edges already in the graph.
    /// </summary>
    private void AddGiverVisibilityOrderConstraints(QuestOrderGraph graph)
    {
        foreach (QuestDefinition definition in graph.Definitions.Values)
        {
            if (definition.GiverCreatureIds.Count != 1
                || definition.Entry.PrerequisiteItem != 0u
                || GetQuestActivationItem(definition.Id) != 0u
                || GetCommunicatorOffers(definition.Id).Count != 0)
                continue;

            uint giverId = definition.GiverCreatureIds[0];
            foreach (ushort endingQuestId in GiverVisibilityEndingQuests(giverId))
            {
                // If the offered quest needs the phase-changing quest first, the table describes no usable early offer
                // window; AddOrderEdge refuses that edge instead of turning the data problem into a dependency cycle.
                if (endingQuestId != definition.Id && graph.Definitions.ContainsKey(endingQuestId))
                    graph.AddOrderEdge(endingQuestId, definition.Id, QuestOrderRule.GiverVisibilityEnding);
            }
        }

        // a CompleteQuest objective (type 24) is credited when the named quest is turned in while the owner is accepted:
        // the named quest follows its owner (Last-Second Support 4759 owns Defend the Gate 4954, Power Restoration 4955 and
        // Anti-Air Support 4761); the bot plays them inside the owner's objective
        foreach (QuestDefinition definition in graph.Definitions.Values)
        {
            foreach (QuestObjectiveDefinition objective in definition.Objectives)
            {
                if (objective.Type != QuestObjectiveType.CompleteQuest
                    || objective.Data == 0u || objective.Data > ushort.MaxValue
                    || objective.Data == definition.Id
                    || !graph.Definitions.ContainsKey((ushort)objective.Data))
                    continue;
                graph.AddOrderEdge((ushort)objective.Data, definition.Id, QuestOrderRule.CompleteQuestOwner);
            }
        }
    }

    private static bool MatchesFaction(Quest2Entry entry, BotFaction faction)
        => entry.QuestPlayerFactionEnum switch
        {
            0u => faction == BotFaction.Exile,
            1u => faction == BotFaction.Dominion,
            _ => true
        };

    private static bool MatchesPathFaction(PathMissionEntry entry, BotFaction faction)
        => entry.PathMissionFactionEnum switch
        {
            1u => faction == BotFaction.Exile,
            2u => faction == BotFaction.Dominion,
            _ => true
        };

    internal static uint CreatureFromText(string text)
    {
        uint[] ids = Regex.Matches(text, @"creature=([0-9]{1,9})", RegexOptions.IgnoreCase)
            .Select(match => uint.Parse(match.Groups[1].Value))
            .Distinct()
            .ToArray();
        return ids.Length == 1 ? ids[0] : 0u;
    }

    private static uint EquipItemFromText(string text)
    {
        if (!text.TrimStart().StartsWith("Equip", StringComparison.OrdinalIgnoreCase))
            return 0u;

        uint[] ids = Regex.Matches(text, @"item=([0-9]{1,9})", RegexOptions.IgnoreCase)
            .Select(match => uint.Parse(match.Groups[1].Value))
            .Distinct()
            .ToArray();
        return ids.Length == 1 ? ids[0] : 0u;
    }

    private static string RequiredPath(string directory, string name)
    {
        string path = Path.Combine(directory, name);
        if (!File.Exists(path))
            throw new FileNotFoundException($"Required game table was not found: {path}", path);
        return path;
    }
}

/// <summary>An equipment slot of the bot's class with the Item2Type worn there.</summary>
internal sealed record GearSlot(uint ItemType, EquippedItem Slot, string Kind);

/// <summary>Why a quest is ordered after another. Declaration order is priority: earlier rules are added first and win.</summary>
internal enum QuestOrderRule
{
    /// <summary>Quest2.PrerequisiteQuests (the real table prerequisite).</summary>
    Quest2Prerequisite,
    /// <summary>A Prerequisite.tbl quest-state condition on accepting the quest.</summary>
    QuestStatePrerequisite,
    /// <summary>A quest the sole giver's visibility prerequisite needs done.</summary>
    GiverVisibilityPrerequisite,
    /// <summary>A quest-state condition of every usable communicator offer of the quest.</summary>
    CommunicatorPrerequisite,
    /// <summary>Soft: offer the quest before the quest that phases out its only giver.</summary>
    GiverVisibilityEnding,
    /// <summary>Soft: a quest named by a CompleteQuest (type 24) objective follows the objective's owner.</summary>
    CompleteQuestOwner
}

/// <summary>
/// The quest ordering graph of one plan. Every ordering edge goes through <see cref="AddOrderEdge"/>, which refuses an
/// edge that would close a cycle, so the graph is always acyclic and <see cref="TopologicalOrder"/> cannot get stuck.
/// </summary>
internal sealed class QuestOrderGraph
{
    private readonly Dictionary<ushort, Dictionary<ushort, QuestOrderRule>> dependencies;
    private readonly List<string> refusals;

    public QuestOrderGraph(IReadOnlyDictionary<ushort, QuestDefinition> definitions, List<string> refusals)
    {
        Definitions = definitions;
        this.refusals = refusals;
        dependencies = definitions.Keys.ToDictionary(id => id, _ => new Dictionary<ushort, QuestOrderRule>());
    }

    public IReadOnlyDictionary<ushort, QuestDefinition> Definitions { get; }

    /// <summary>Add edges in rule priority (real Quest2 prerequisites first), keeping each rule's own order.</summary>
    public void AddOrderEdges(IEnumerable<(ushort Quest, ushort Dependency, QuestOrderRule Rule)> edges)
    {
        foreach ((ushort quest, ushort dependency, QuestOrderRule rule) in edges.OrderBy(edge => edge.Rule))
            AddOrderEdge(quest, dependency, rule);
    }

    /// <summary>
    /// Order <paramref name="quest"/> after <paramref name="dependency"/>. Returns false, and records why, when the edge
    /// would close a cycle (the dependency already needs the quest, directly or through other edges).
    /// </summary>
    public bool AddOrderEdge(ushort quest, ushort dependency, QuestOrderRule rule)
    {
        if (quest == dependency || !dependencies.TryGetValue(quest, out Dictionary<ushort, QuestOrderRule>? direct)
            || !dependencies.ContainsKey(dependency))
            return false;
        if (direct.ContainsKey(dependency))
            return true;

        IReadOnlyList<(ushort Quest, ushort Dependency, QuestOrderRule Rule)>? path = FindPath(dependency, quest);
        if (path is not null)
        {
            refusals.Add($"refused {rule} edge {Describe(quest)} after {Describe(dependency)}: it would close the cycle "
                + DescribeCycle([(quest, dependency, rule), .. path]));
            return false;
        }

        direct.Add(dependency, rule);
        return true;
    }

    public IReadOnlyList<QuestDefinition> TopologicalOrder()
    {
        var remaining = Definitions.Keys.ToHashSet();
        var result = new List<QuestDefinition>(remaining.Count);
        while (remaining.Count > 0)
        {
            QuestDefinition? next = remaining
                .Where(id => dependencies[id].Keys.All(dependency => !remaining.Contains(dependency)))
                .Select(id => Definitions[id])
                .OrderBy(definition => definition.Entry.ConLevel)
                .ThenBy(definition => definition.Id)
                .FirstOrDefault();
            if (next is null)
                throw new BotFailureException($"Quest prerequisite graph contains a cycle: {DescribeCycle(FindCycle(remaining))}");
            remaining.Remove(next.Id);
            result.Add(next);
        }
        return result;
    }

    /// <summary>The dependency edges leading from <paramref name="from"/> to <paramref name="to"/> (breadth first), or null.</summary>
    private IReadOnlyList<(ushort Quest, ushort Dependency, QuestOrderRule Rule)>? FindPath(ushort from, ushort to)
    {
        var parent = new Dictionary<ushort, (ushort Quest, QuestOrderRule Rule)> { [from] = (from, default) };
        var queue = new Queue<ushort>([from]);
        while (queue.Count > 0)
        {
            ushort current = queue.Dequeue();
            foreach ((ushort dependency, QuestOrderRule rule) in dependencies[current].OrderBy(pair => pair.Key))
            {
                if (!parent.TryAdd(dependency, (current, rule)))
                    continue;
                if (dependency == to)
                {
                    var path = new List<(ushort, ushort, QuestOrderRule)>();
                    for (ushort node = to; node != from; node = parent[node].Quest)
                        path.Add((parent[node].Quest, node, parent[node].Rule));
                    path.Reverse();
                    return path;
                }
                queue.Enqueue(dependency);
            }
        }
        return null;
    }

    /// <summary>One cycle among quests that all still wait on another remaining quest.</summary>
    private IReadOnlyList<(ushort Quest, ushort Dependency, QuestOrderRule Rule)> FindCycle(IReadOnlySet<ushort> remaining)
    {
        var walk = new List<(ushort Quest, ushort Dependency, QuestOrderRule Rule)>();
        var seenAt = new Dictionary<ushort, int>();
        ushort node = remaining.Min();
        while (!seenAt.ContainsKey(node))
        {
            seenAt[node] = walk.Count;
            (ushort dependency, QuestOrderRule rule) = dependencies[node]
                .Where(pair => remaining.Contains(pair.Key))
                .OrderBy(pair => pair.Key)
                .First();
            walk.Add((node, dependency, rule));
            node = dependency;
        }
        return walk.Skip(seenAt[node]).ToArray();
    }

    private string DescribeCycle(IReadOnlyList<(ushort Quest, ushort Dependency, QuestOrderRule Rule)> cycle)
        => string.Join(", ", cycle.Select(edge => $"{Describe(edge.Quest)} after {Describe(edge.Dependency)} [{edge.Rule}]"));

    private string Describe(ushort id)
        => Definitions.TryGetValue(id, out QuestDefinition? definition) ? $"{id} \"{definition.Title}\"" : id.ToString();
}
