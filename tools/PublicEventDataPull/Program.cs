using System.Text.Json;
using MySqlConnector;
using NexusForever.GameTable;
using NexusForever.GameTable.Model;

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
PublicEventTeamEntry[] teams = Table<PublicEventTeamEntry>("PublicEventTeam").Entries;
PublicEventObjectiveStateEntry[] objectiveStates = Table<PublicEventObjectiveStateEntry>("PublicEventObjectiveState").Entries;
PublicEventUnitPropertyModifierEntry[] unitModifiers = Table<PublicEventUnitPropertyModifierEntry>("PublicEventUnitPropertyModifier").Entries;

uint[] locationIds = [15672u, 16836u, 16309u, 14022u, 16147u, 15868u, 15869u, 29370u, 29371u, 29372u, 12792u];
WorldLocation2Entry[] locations = Table<WorldLocation2Entry>("WorldLocation2").Entries
    .Where(row => locationIds.Contains(row.Id))
    .OrderBy(row => row.Id)
    .ToArray();

string[] creatureTerms = ["Pikefall", "Stumpkin", "Rockgnasher", "Stalagmight", "Purifier", "Caretaker", "Security Avatar", "Hidden Mine", "Kain"];
var creatures = Table<Creature2Entry>("Creature2").Entries
    .Select(row => new { Row = row, Name = english.GetEntry(row.LocalizedTextIdName) ?? "" })
    .Where(item => creatureTerms.Any(term => item.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
        || (item.Row.Description?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)))
    .OrderBy(item => item.Row.Id)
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
Write("Quest2-5284", new { Quest = quest, Prerequisites = prerequisites });

await using var connection = new MySqlConnection(worldConnection);
await connection.OpenAsync();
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
        uint[] nearLocations = locations
            .Where(location => DistanceSquared(x, y, z, location.Position0, location.Position1, location.Position2) <= 150f * 150f)
            .Select(location => location.Id)
            .ToArray();
        if (!inNamedSubZone && nearLocations.Length == 0)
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
            InHiddenMineSubZone = inNamedSubZone
        });
    }
}
Write("WorldSpawns", spawns);
Console.WriteLine($"Wrote Part A JSON to {Path.GetFullPath(outputPath)} ({creatures.Length} named creature rows, {targetGroups.Length} target groups, {spawns.Count} world spawns). No database writes were issued.");

static float DistanceSquared(float ax, float ay, float az, float bx, float by, float bz)
{
    float dx = ax - bx;
    float dy = ay - by;
    float dz = az - bz;
    return dx * dx + dy * dy + dz * dz;
}
