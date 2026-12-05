using System.Text.Json;
using System.Text.RegularExpressions;
using MySqlConnector;
using NexusForever.GameTable;
using NexusForever.GameTable.Model;
using NexusForever.Game.Static.PublicEvent;
using NexusForever.Game.Static.Quest;

const string usage = "Usage: dotnet run --project tools/PublicEventDataPull -- --tables <tbl-folder> --world <read-only-connection-string> --output <folder>";
if (args.Length != 6)
    throw new ArgumentException(usage);

var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
for (int i = 0; i < args.Length; i += 2)
{
    if (!args[i].StartsWith("--", StringComparison.Ordinal) || !values.TryAdd(args[i][2..], args[i + 1]))
        throw new ArgumentException(usage);
}
if (!values.TryGetValue("tables", out string? tablePath)
    || !values.TryGetValue("world", out string? worldConnection)
    || !values.TryGetValue("output", out string? outputPath)
    || values.Count != 3)
    throw new ArgumentException(usage);
if (!Directory.Exists(tablePath))
    throw new DirectoryNotFoundException(tablePath);

Directory.CreateDirectory(outputPath);
var jsonOptions = new JsonSerializerOptions { IncludeFields = true, WriteIndented = true };

GameTable<T> Table<T>(string name) where T : class, new()
    => new(Path.Combine(tablePath, name + ".tbl"));
void Write(string name, object rows)
    => File.WriteAllText(Path.Combine(outputPath, name + ".json"), JsonSerializer.Serialize(rows, jsonOptions) + Environment.NewLine);

TextTable english = new(Path.Combine(tablePath, "en-US.bin"));
WorldZoneEntry[] worldZones = Table<WorldZoneEntry>("WorldZone").Entries;
var algorocZoneIds = new HashSet<uint> { 13u };
var zoneFrontier = new Queue<uint>(algorocZoneIds);
while (zoneFrontier.TryDequeue(out uint parentZoneId))
    foreach (WorldZoneEntry child in worldZones.Where(zone => zone.ParentZoneId == parentZoneId && zone.Id != parentZoneId))
        if (algorocZoneIds.Add(child.Id))
            zoneFrontier.Enqueue(child.Id);

PublicEventEntry[] algorocEvents = Table<PublicEventEntry>("PublicEvent").Entries
    .Where(row => row.PublicEventTypeEnum == PublicEventType.WorldEvent
        && row.PublicEventIdParent == 0u
        && algorocZoneIds.Contains(row.WorldZoneId))
    .OrderBy(row => row.MinPlayerLevel)
    .ThenBy(row => row.Id)
    .ToArray();
HashSet<uint> algorocEventIds = algorocEvents.Select(row => row.Id).ToHashSet();
PublicEventObjectiveEntry[] algorocObjectives = Table<PublicEventObjectiveEntry>("PublicEventObjective").Entries
    .Where(row => algorocEventIds.Contains(row.PublicEventId))
    .OrderBy(row => row.PublicEventId)
    .ThenBy(row => row.DisplayOrder)
    .ThenBy(row => row.Id)
    .ToArray();

var publicEventInventory = algorocEvents.Select(row => new
{
    Row = row,
    Name = english.GetEntry(row.LocalizedTextIdName) ?? "",
    ZoneName = english.GetEntry(worldZones.Single(zone => zone.Id == row.WorldZoneId).LocalizedTextIdName) ?? "",
    Objectives = algorocObjectives.Where(objective => objective.PublicEventId == row.Id).Select(objective => new
    {
        Row = objective,
        Type = objective.PublicEventObjectiveTypeEnum.ToString(),
        Category = objective.PublicEventObjectiveCategoryEnum.ToString(),
        Text = english.GetEntry(objective.LocalizedTextId) ?? "",
        ShortText = english.GetEntry(objective.LocalizedTextIdShort) ?? ""
    }).ToArray()
}).ToArray();

HashSet<uint> inventoryLocationIds = algorocEvents.Select(row => row.WorldLocation2Id)
    .Concat(algorocObjectives.Select(row => row.WorldLocation2Id))
    .Where(id => id != 0u)
    .ToHashSet();
foreach (string text in publicEventInventory.SelectMany(item => item.Objectives).Select(objective => objective.Text))
    foreach (Match match in Regex.Matches(text, @"Location:([0-9]{1,9})", RegexOptions.IgnoreCase))
        inventoryLocationIds.Add(uint.Parse(match.Groups[1].Value));

WorldLocation2Entry[] inventoryLocations = Table<WorldLocation2Entry>("WorldLocation2").Entries
    .Where(row => inventoryLocationIds.Contains(row.Id))
    .OrderBy(row => row.Id)
    .ToArray();

TargetGroupEntry[] allTargetGroups = Table<TargetGroupEntry>("TargetGroup").Entries;
var targetGroupIds = algorocObjectives
    .Where(row => row.PublicEventObjectiveTypeEnum is PublicEventObjectiveType.KillTargetGroup
        or PublicEventObjectiveType.KillClusterTargetGroup
        or PublicEventObjectiveType.ActivateTargetGroup
        or PublicEventObjectiveType.ActivateTargetGroupChecklist
        or PublicEventObjectiveType.TalkTo
        or PublicEventObjectiveType.TalkToChecklist)
    .Select(row => row.ObjectId)
    .Where(id => id != 0u)
    .ToHashSet();
var groupFrontier = new Queue<uint>(targetGroupIds);
while (groupFrontier.TryDequeue(out uint targetGroupId))
{
    TargetGroupEntry? group = allTargetGroups.SingleOrDefault(row => row.Id == targetGroupId);
    if (group is null || (TargetGroupType)group.Type is not (TargetGroupType.OtherTargetGroup or TargetGroupType.OtherTargetGroupCreatures))
        continue;
    foreach (uint nestedId in group.DataEntries.Where(id => id != 0u))
        if (targetGroupIds.Add(nestedId))
            groupFrontier.Enqueue(nestedId);
}
TargetGroupEntry[] inventoryTargetGroups = allTargetGroups
    .Where(row => targetGroupIds.Contains(row.Id))
    .OrderBy(row => row.Id)
    .ToArray();

Creature2Entry[] allCreatures = Table<Creature2Entry>("Creature2").Entries;
var inventoryCreatureIds = new HashSet<uint>();
foreach (TargetGroupEntry group in inventoryTargetGroups)
{
    var groupValues = group.DataEntries.Where(id => id != 0u).ToHashSet();
    switch ((TargetGroupType)group.Type)
    {
        case TargetGroupType.CreatureIdGroup:
            inventoryCreatureIds.UnionWith(groupValues);
            break;
        case TargetGroupType.FactionIdGroup:
            inventoryCreatureIds.UnionWith(allCreatures.Where(creature => groupValues.Contains((uint)creature.FactionId)).Select(creature => creature.Id));
            break;
        case TargetGroupType.CreatureRaceIdGroup:
            inventoryCreatureIds.UnionWith(allCreatures.Where(creature => groupValues.Contains(creature.UnitRaceId)).Select(creature => creature.Id));
            break;
    }
}
foreach (uint objectId in algorocObjectives.Select(row => row.ObjectId).Where(id => id != 0u))
    if (allCreatures.Any(creature => creature.Id == objectId))
        inventoryCreatureIds.Add(objectId);
Creature2DifficultyEntry[] difficulties = Table<Creature2DifficultyEntry>("Creature2Difficulty").Entries;
var inventoryCreatures = allCreatures
    .Where(row => inventoryCreatureIds.Contains(row.Id))
    .OrderBy(row => row.Id)
    .Select(row => new
    {
        Row = row,
        Name = english.GetEntry(row.LocalizedTextIdName) ?? "",
        GroupValue = difficulties.SingleOrDefault(difficulty => difficulty.Id == row.Creature2DifficultyId)?.GroupValue ?? 0u
    })
    .ToArray();

Write("Algoroc-PublicEvents", publicEventInventory);
Write("Algoroc-WorldZones", worldZones.Where(row => algorocZoneIds.Contains(row.Id)).OrderBy(row => row.Id).Select(row => new
{
    Row = row,
    Name = english.GetEntry(row.LocalizedTextIdName) ?? ""
}));
Write("Algoroc-WorldLocations", inventoryLocations);
Write("Algoroc-TargetGroups", inventoryTargetGroups);
Write("Algoroc-Creatures", inventoryCreatures);

PublicEventTeamEntry[] teams = Table<PublicEventTeamEntry>("PublicEventTeam").Entries;
PublicEventObjectiveStateEntry[] objectiveStates = Table<PublicEventObjectiveStateEntry>("PublicEventObjectiveState").Entries;
PublicEventUnitPropertyModifierEntry[] unitModifiers = Table<PublicEventUnitPropertyModifierEntry>("PublicEventUnitPropertyModifier").Entries;

uint[] locationIds = [15672u, 16836u, 16309u, 14022u, 16147u, 15868u, 15869u, 29370u, 29371u, 29372u, 12792u];
WorldLocation2Entry[] locations = Table<WorldLocation2Entry>("WorldLocation2").Entries
    .Where(row => locationIds.Contains(row.Id))
    .OrderBy(row => row.Id)
    .ToArray();

string[] creatureTerms = ["Pikefall", "Stumpkin", "Rockgnasher", "Stalagmight", "Purifier", "Caretaker", "Security Avatar", "Hidden Mine", "Kain", "Marauder", "Cartel", "Skeech", "Augmented"];
var creatures = Table<Creature2Entry>("Creature2").Entries
    .Select(row => new { Row = row, Name = english.GetEntry(row.LocalizedTextIdName) ?? "" })
    .Where(item => creatureTerms.Any(term => item.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
        || (item.Row.Description?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)))
    .OrderBy(item => item.Row.Id)
    .ToArray();
string[] hiddenMineTerms = ["Marauder", "Cartel", "Skeech", "Augmented"];
var hiddenMineCandidates = creatures
    .Where(item => hiddenMineTerms.Any(term => item.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
            || (item.Row.Description?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false))
        && (item.Row.Description?.Contains("Algoroc", StringComparison.OrdinalIgnoreCase) ?? false))
    .ToArray();
HashSet<uint> creatureIds = creatures.Select(item => item.Row.Id).ToHashSet();

uint[] requiredTargetGroups = [4267u, 12406u, 14190u];
TargetGroupEntry[] targetGroups = Table<TargetGroupEntry>("TargetGroup").Entries
    .Where(row => requiredTargetGroups.Contains(row.Id) || row.DataEntries.Any(creatureIds.Contains))
    .OrderBy(row => row.Id)
    .ToArray();

Quest2Entry quest = Table<Quest2Entry>("Quest2").Entries.Single(row => row.Id == 5284u);
PrerequisiteEntry[] prerequisites = Table<PrerequisiteEntry>("Prerequisite").Entries
    .Where(row => row.Id == quest.PrerequisiteId)
    .ToArray();

Write("PublicEventTeam", teams);
Write("PublicEventObjectiveState", objectiveStates);
Write("PublicEventUnitPropertyModifier", unitModifiers);
string rewardModifierPath = Path.Combine(tablePath, "PublicEventRewardModifier.tbl");
if (File.Exists(rewardModifierPath))
    Write("PublicEventRewardModifier", Table<PublicEventRewardModifierEntry>("PublicEventRewardModifier").Entries);
else
    Console.WriteLine("Optional PublicEventRewardModifier.tbl is absent; skipped it.");
Write("TargetGroup", targetGroups);
Write("WorldLocation2", locations);
Write("Creature2-matches", creatures);
Write("Algoroc-HiddenMine-Candidates", hiddenMineCandidates);
Write("Quest2-5284", new { Quest = quest, Prerequisites = prerequisites });

await using var connection = new MySqlConnection(worldConnection);
await connection.OpenAsync();
await connection.ChangeDatabaseAsync("nexus_forever_world");
await using (MySqlCommand readOnly = connection.CreateCommand())
{
    readOnly.CommandText = "SET SESSION TRANSACTION READ ONLY";
    await readOnly.ExecuteNonQueryAsync();
}

var spawns = new List<object>();
await using (MySqlCommand command = connection.CreateCommand())
{
    command.CommandText = "SELECT id, creature, world, area, x, y, z, type FROM entity WHERE world = 51";
    await using MySqlDataReader reader = await command.ExecuteReaderAsync();
    while (await reader.ReadAsync())
    {
        float x = reader.GetFloat("x");
        float y = reader.GetFloat("y");
        float z = reader.GetFloat("z");
        ushort area = reader.GetUInt16("area");
        bool inNamedSubZone = area is 1980 or 1981 or 1982;
        WorldLocation2Entry[] allRelevantLocations = locations.Concat(inventoryLocations)
            .DistinctBy(location => location.Id)
            .ToArray();
        uint[] nearLocations = allRelevantLocations
            .Where(location => DistanceSquared(x, y, z, location.Position0, location.Position1, location.Position2) <= 150f * 150f)
            .Select(location => location.Id)
            .ToArray();
        uint[] horizontallyNearLocations = allRelevantLocations
            .Where(location => HorizontalDistanceSquared(x, z, location.Position0, location.Position2) <= 150f * 150f)
            .Select(location => location.Id)
            .ToArray();
        if (!inNamedSubZone && horizontallyNearLocations.Length == 0)
            continue;

        spawns.Add(new
        {
            Id = reader.GetUInt32("id"),
            CreatureId = reader.GetUInt32("creature"),
            World = reader.GetUInt16("world"),
            Area = area,
            X = x,
            Y = y,
            Z = z,
            Type = reader.GetByte("type"),
            NearWorldLocation2Ids = nearLocations,
            HorizontallyNearWorldLocation2Ids = horizontallyNearLocations,
            InHiddenMineSubZone = inNamedSubZone
        });
    }
}
Write("WorldSpawns", spawns);
Console.WriteLine($"Wrote Part A JSON to {Path.GetFullPath(outputPath)} ({algorocEvents.Length} Algoroc events, {algorocObjectives.Length} objectives, {creatures.Length} named creature rows, {targetGroups.Length} legacy target groups, {spawns.Count} world spawns). No database writes were issued.");

static float DistanceSquared(float ax, float ay, float az, float bx, float by, float bz)
{
    float dx = ax - bx;
    float dy = ay - by;
    float dz = az - bz;
    return dx * dx + dy * dy + dz * dz;
}

static float HorizontalDistanceSquared(float ax, float az, float bx, float bz)
{
    float dx = ax - bx;
    float dz = az - bz;
    return dx * dx + dz * dz;
}
