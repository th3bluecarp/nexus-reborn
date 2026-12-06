using System.Net;
using System.Numerics;

namespace NexusForever.Bot;

internal sealed record PrepOptions(string Database, string Email, string Password);

internal enum CompanionRole
{
    Tank,
    Healer,
    Dps
}

internal interface IPartyModeOptions
{
    RunOptions Run { get; }
}

internal sealed record CompanionOptions(
    RunOptions Run,
    string Leader,
    CompanionRole Role,
    int AccountSuffix,
    string? ControlFile,
    uint? TargetLevel) : IPartyModeOptions;

internal sealed record LeaderStandinOptions(
    RunOptions Run,
    ushort WorldId,
    Vector3 Position,
    uint Level,
    int CompanionCount,
    int KillCount,
    uint CreatureId,
    bool SummonCommand,
    bool RequireHeal,
    bool RequireTank,
    bool MovementProof) : IPartyModeOptions;

internal sealed record PartyObserverOptions(
    RunOptions Run,
    string Leader,
    int AccountSuffix,
    int DurationSeconds) : IPartyModeOptions;

internal sealed record ReviewProofOptions(
    RunOptions Run,
    ushort WorldId,
    Vector3 Position,
    uint CreatureId,
    int Finding) : IPartyModeOptions;

internal sealed record RunOptions(
    IReadOnlyList<ushort> QuestIds,
    IReadOnlyList<ushort> OnlyQuestIds,
    uint? ZoneId,
    BotFaction Faction,
    BotPath Path,
    bool Paths,
    bool Chain,
    BotCharacterStart Start,
    Endpoint? Sts,
    Endpoint Auth,
    Endpoint World,
    string Database,
    string Tables,
    string Email,
    string? Password,
    Guid? Token,
    string Report,
    string Log,
    int MaxMinutes,
    string? KeepCharacter = null,
    bool MissionsFirst = false,
    bool MissionsOnly = false,
    bool RelogCheck = false,
    int MissionsReserveMinutes = 0,
    string? DumpEntityCommands = null,
    bool Events = false,
    uint? EventId = null,
    uint? EventLevel = null);

internal enum BotFaction
{
    Exile,
    Dominion
}

internal enum BotCharacterStart
{
    Arkship,
    Nexus
}

internal sealed record Endpoint(string Host, int? Port)
{
    public int GetPort(int defaultPort) => Port ?? defaultPort;

    public override string ToString() => Port is null ? Host : $"{Host}:{Port}";

    public static Endpoint Parse(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("Endpoint cannot be empty.");

        if (value[0] == '[')
        {
            int close = value.IndexOf(']');
            if (close < 0)
                throw new ArgumentException($"Invalid endpoint: {value}");

            string host = value[1..close];
            if (close == value.Length - 1)
                return new Endpoint(host, null);
            if (value[close + 1] != ':' || !int.TryParse(value[(close + 2)..], out int bracketPort))
                throw new ArgumentException($"Invalid endpoint: {value}");
            return Validated(host, bracketPort);
        }

        int colon = value.LastIndexOf(':');
        if (colon > 0 && value.IndexOf(':') == colon && int.TryParse(value[(colon + 1)..], out int port))
            return Validated(value[..colon], port);

        return new Endpoint(value, null);
    }

    private static Endpoint Validated(string host, int port)
    {
        if (string.IsNullOrWhiteSpace(host) || port is < IPEndPoint.MinPort or > IPEndPoint.MaxPort)
            throw new ArgumentException($"Invalid endpoint: {host}:{port}");
        return new Endpoint(host, port);
    }
}

internal static class CliOptions
{
    public const string Usage = """
        Usage:
          NexusForever.Bot prep --db <connection-string> --email <email> --password <password>
          NexusForever.Bot info --tables <path> (--quest <id[,id...]> [--chain 1] [--db <connection-string>] | --path <zone-id>)
          NexusForever.Bot run (--zone <id> --faction exile|dominion [--only-quests <id[,id...]>] [--events 0|1] [--event <id>] [--level <1..50>] [--path soldier|settler|scientist|explorer] [--paths 0|1] [--missions-first 0|1] [--missions-only 0|1] [--missions-reserve-minutes <n>] [--relog-check 0|1] | --quest <id[,id...]|none>) [--keep-character <name>] [--chain 0|1] [--start arkship|nexus] [--max-minutes <n>] (--sts <host:port> --password <password> | --token <guid>) --auth <host:port> --world <host[:port]> --db <connection-string> --tables <path> --email <email> --report <file.json> --log <file.log>
          NexusForever.Bot companion --leader <two-word-name> --role tank|healer|dps [--account-suffix <n>] [--target-level <1..50>] [--faction exile|dominion] [--control-file <path>] [--dump-entity-commands <two-word-name>] <connection options from run>
          NexusForever.Bot leader-standin --world-id <id> --x <x> --y <y> --z <z> [--level <n>] --companions <n> --kills <n> --creature <id> [--summon-command 0|1] [--require-heal 0|1] [--require-tank 0|1] [--movement-proof 0|1] [--faction exile|dominion] <connection options from run>
          NexusForever.Bot party-observer --leader <two-word-name> [--account-suffix <n>] [--duration-seconds 60] [--faction exile|dominion] <connection options from run>
          NexusForever.Bot review-proof --finding <1|2|3> --world-id <id> --x <x> --y <y> --z <z> --creature <id> [--faction exile|dominion] <connection options from run>

        Party character names must contain two words (for example, "Party Lead"); character creation refuses a one-word name.
        Leader stand-in mode defaults to --max-minutes 12; companion mode keeps its long-running 720-minute default.

        Path missions of a zone run (--paths 1). The run has one budget, --max-minutes: the quests come first and the
        missions get what is left, each mission 6 minutes at most (settler hub missions 15).
          --only-quests 4532  in a zone run, run only the listed quests and the prerequisite quests needed to offer them
          --missions-first 1   the missions come first, the quests get what is left
          --missions-only 1    only the missions, no quest phase. Before each mission the bot takes the level of the
                               toughest solo enemy the mission has it kill or that is spawned within 150 m of it,
                               plus 3, and gear for that level (no quest phase has levelled it)
          --missions-reserve-minutes 30
                               quests first, but the quest phase ends when only this many minutes of --max-minutes are
                               left, so the missions always get that time. The quest cut off is reported UNFINISHED
          --relog-check 1      after a Settler mission phase, cleanly log out, re-enter the same character, and verify
                               that every server-reported built improvement returns at its depot with the same tier
        """;

    public static object Parse(string[] args)
    {
        if (args.Length == 0)
            throw new ArgumentException(Usage);

        Dictionary<string, string> values = ParsePairs(args[1..]);
        return args[0].ToLowerInvariant() switch
        {
            "prep" => ParsePrep(values),
            "run" => ParseRun(values),
            "info" => ParseInfo(values),
            "companion" => ParseCompanion(values),
            "leader-standin" => ParseLeaderStandin(values),
            "party-observer" => ParsePartyObserver(values),
            "review-proof" => ParseReviewProof(values),
            _ => throw new ArgumentException(Usage)
        };
    }

    private static CompanionOptions ParseCompanion(Dictionary<string, string> values)
    {
        string leader = Required(values, "leader").Trim();
        CompanionRole role = Required(values, "role").ToLowerInvariant() switch
        {
            "tank" => CompanionRole.Tank,
            "healer" => CompanionRole.Healer,
            "dps" => CompanionRole.Dps,
            _ => throw new ArgumentException("--role must be tank, healer or dps.")
        };
        if (!int.TryParse(values.GetValueOrDefault("account-suffix", "1"), out int suffix) || suffix < 0)
            throw new ArgumentException("--account-suffix must be zero or a positive integer.");
        uint? targetLevel = null;
        if (values.TryGetValue("target-level", out string? targetLevelValue))
        {
            if (!uint.TryParse(targetLevelValue, out uint parsedLevel) || parsedLevel is < 1 or > 50)
                throw new ArgumentException("--target-level must be from 1 through 50.");
            targetLevel = parsedLevel;
        }
        string? controlFile = values.GetValueOrDefault("control-file");
        RunOptions run = ParsePartyRun(values, 720, "leader", "role", "account-suffix", "control-file", "target-level");
        run = run with { Email = ApplyAccountSuffix(run.Email, suffix) };
        return new CompanionOptions(run, leader, role, suffix, string.IsNullOrWhiteSpace(controlFile) ? null : controlFile, targetLevel);
    }

    private static LeaderStandinOptions ParseLeaderStandin(Dictionary<string, string> values)
    {
        if (!ushort.TryParse(Required(values, "world-id"), out ushort worldId) || worldId == 0)
            throw new ArgumentException("--world-id must be a positive 16-bit integer.");
        if (!float.TryParse(Required(values, "x"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float x)
            || !float.TryParse(Required(values, "y"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float y)
            || !float.TryParse(Required(values, "z"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float z))
            throw new ArgumentException("--x, --y and --z must be invariant-culture numbers.");
        if (!int.TryParse(Required(values, "companions"), out int companions) || companions is < 1 or > 3)
            throw new ArgumentException("--companions must be from 1 through 3.");
        if (!int.TryParse(Required(values, "kills"), out int kills) || kills < 1)
            throw new ArgumentException("--kills must be positive.");
        if (!uint.TryParse(Required(values, "creature"), out uint creatureId) || creatureId == 0)
            throw new ArgumentException("--creature must be positive.");
        if (!uint.TryParse(values.GetValueOrDefault("level", "1"), out uint level) || level is < 1 or > 50)
            throw new ArgumentException("--level must be from 1 through 50.");
        bool summonCommand = values.TryGetValue("summon-command", out string? summonCommandValue) switch
        {
            false => false,
            true when summonCommandValue is "1" or "true" => true,
            true when summonCommandValue is "0" or "false" => false,
            _ => throw new ArgumentException("--summon-command must be 0 or 1.")
        };
        bool requireHeal = values.TryGetValue("require-heal", out string? requireHealValue) switch
        {
            false => false,
            true when requireHealValue is "1" or "true" => true,
            true when requireHealValue is "0" or "false" => false,
            _ => throw new ArgumentException("--require-heal must be 0 or 1.")
        };
        bool movementProof = values.TryGetValue("movement-proof", out string? movementProofValue) switch
        {
            false => false,
            true when movementProofValue is "1" or "true" => true,
            true when movementProofValue is "0" or "false" => false,
            _ => throw new ArgumentException("--movement-proof must be 0 or 1.")
        };
        bool requireTank = values.TryGetValue("require-tank", out string? requireTankValue) switch
        {
            false => false,
            true when requireTankValue is "1" or "true" => true,
            true when requireTankValue is "0" or "false" => false,
            _ => throw new ArgumentException("--require-tank must be 0 or 1.")
        };
        if (requireTank && !requireHeal)
            throw new ArgumentException("--require-tank 1 requires --require-heal 1 so the tank can be observed through a heal.");
        RunOptions run = ParsePartyRun(values, 12, "world-id", "x", "y", "z", "level", "companions", "kills", "creature", "summon-command", "require-heal", "require-tank", "movement-proof");
        return new LeaderStandinOptions(run, worldId, new Vector3(x, y, z), level, companions, kills, creatureId, summonCommand, requireHeal, requireTank, movementProof);
    }

    private static PartyObserverOptions ParsePartyObserver(Dictionary<string, string> values)
    {
        string leader = Required(values, "leader").Trim();
        if (!int.TryParse(values.GetValueOrDefault("account-suffix", "3"), out int suffix) || suffix < 0)
            throw new ArgumentException("--account-suffix must be zero or a positive integer.");
        if (!int.TryParse(values.GetValueOrDefault("duration-seconds", "60"), out int durationSeconds)
            || durationSeconds != 60)
            throw new ArgumentException("--duration-seconds must be 60; the proof course has a fixed audited duration.");
        RunOptions run = ParsePartyRun(values, 5, "leader", "account-suffix", "duration-seconds");
        run = run with { Email = ApplyAccountSuffix(run.Email, suffix) };
        return new PartyObserverOptions(run, leader, suffix, durationSeconds);
    }

    private static ReviewProofOptions ParseReviewProof(Dictionary<string, string> values)
    {
        if (!ushort.TryParse(Required(values, "world-id"), out ushort worldId) || worldId == 0)
            throw new ArgumentException("--world-id must be a positive 16-bit integer.");
        if (!float.TryParse(Required(values, "x"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float x)
            || !float.TryParse(Required(values, "y"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float y)
            || !float.TryParse(Required(values, "z"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float z))
            throw new ArgumentException("--x, --y and --z must be invariant-culture numbers.");
        if (!uint.TryParse(Required(values, "creature"), out uint creatureId) || creatureId == 0)
            throw new ArgumentException("--creature must be positive.");
        if (!int.TryParse(Required(values, "finding"), out int finding) || finding is < 1 or > 3)
            throw new ArgumentException("--finding must be 1, 2 or 3.");
        RunOptions run = ParsePartyRun(values, 4, "finding", "world-id", "x", "y", "z", "creature");
        return new ReviewProofOptions(run, worldId, new Vector3(x, y, z), creatureId, finding);
    }

    private static RunOptions ParsePartyRun(Dictionary<string, string> values, int defaultMaxMinutes, params string[] modeKeys)
    {
        var runValues = new Dictionary<string, string>(values, StringComparer.OrdinalIgnoreCase);
        foreach (string key in modeKeys)
            runValues.Remove(key);

        BotFaction faction = runValues.GetValueOrDefault("faction", "exile").ToLowerInvariant() switch
        {
            "exile" => BotFaction.Exile,
            "dominion" => BotFaction.Dominion,
            _ => throw new ArgumentException("--faction must be exile or dominion.")
        };
        runValues.Remove("faction");
        runValues["quest"] = "none";
        runValues["start"] = "arkship";
        if (!runValues.ContainsKey("max-minutes"))
            runValues["max-minutes"] = defaultMaxMinutes.ToString(System.Globalization.CultureInfo.InvariantCulture);

        RunOptions run = ParseRun(runValues);
        return run with { Faction = faction };
    }

    private static string ApplyAccountSuffix(string email, int suffix)
    {
        if (email.Contains("{0}", StringComparison.Ordinal))
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, email, suffix);
        int at = email.IndexOf('@');
        return at > 0 ? $"{email[..at]}{suffix}{email[at..]}" : email + suffix;
    }

    private static InfoOptions ParseInfo(Dictionary<string, string> values)
    {
        RequireOnly(values, "tables", "quest", "path", "chain", "db");
        bool hasQuest = values.TryGetValue("quest", out string? questValue);
        bool hasPath = values.TryGetValue("path", out string? pathValue);
        if (hasQuest == hasPath)
            throw new ArgumentException("Specify exactly one of --quest or --path.");

        List<ushort> ids = hasQuest
            ? questValue!.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(ushort.Parse).ToList()
            : [];
        uint? pathZone = null;
        if (hasPath)
        {
            if (!uint.TryParse(pathValue, out uint parsedZone) || parsedZone == 0u)
                throw new ArgumentException("--path must be a positive zone id.");
            pathZone = parsedZone;
        }
        bool chain = values.TryGetValue("chain", out string? c) && c is "1" or "true";
        if (hasPath && (values.ContainsKey("chain") || values.ContainsKey("db")))
            throw new ArgumentException("--chain and --db apply only to --quest.");
        return new InfoOptions(Required(values, "tables"), ids, pathZone, chain, values.GetValueOrDefault("db"));
    }

    private static PrepOptions ParsePrep(Dictionary<string, string> values)
    {
        RequireOnly(values, "db", "email", "password");
        return new PrepOptions(Required(values, "db"), Required(values, "email"), Required(values, "password"));
    }

    private static RunOptions ParseRun(Dictionary<string, string> values)
    {
        RequireOnly(values, "quest", "only-quests", "zone", "faction", "path", "paths", "events", "event", "level", "missions-first", "missions-only", "missions-reserve-minutes", "relog-check", "chain", "start", "max-minutes", "keep-character", "dump-entity-commands", "sts", "auth", "world", "db", "tables", "email", "password", "token", "report", "log");

        bool hasQuest = values.TryGetValue("quest", out string? questValue);
        bool hasZone = values.TryGetValue("zone", out string? zoneValue);
        if (hasQuest == hasZone)
            throw new ArgumentException("Specify exactly one of --quest or --zone.");

        List<ushort> questIds = [];
        List<ushort> onlyQuestIds = [];
        uint? zoneId = null;
        if (hasQuest && string.Equals(questValue, "none", StringComparison.OrdinalIgnoreCase))
        {
            // no quests: log in, create (and with --keep-character keep) a character, log out
        }
        else if (hasQuest)
        {
            foreach (string item in questValue!.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!ushort.TryParse(item, out ushort questId) || questId == 0)
                    throw new ArgumentException("--quest must be a comma-separated list of positive 16-bit integers.");
                questIds.Add(questId);
            }
            if (questIds.Count == 0 || questIds.Count != questIds.Distinct().Count())
                throw new ArgumentException("--quest must contain one or more distinct quest ids.");
        }
        else
        {
            if (!uint.TryParse(zoneValue, out uint parsedZone) || parsedZone == 0)
                throw new ArgumentException("--zone must be a positive integer.");
            zoneId = parsedZone;
        }

        if (values.TryGetValue("only-quests", out string? onlyQuestValue))
        {
            if (!hasZone)
                throw new ArgumentException("--only-quests is available only with --zone.");
            foreach (string item in onlyQuestValue.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!ushort.TryParse(item, out ushort questId) || questId == 0)
                    throw new ArgumentException("--only-quests must be a comma-separated list of positive 16-bit integers.");
                onlyQuestIds.Add(questId);
            }
            if (onlyQuestIds.Count == 0 || onlyQuestIds.Count != onlyQuestIds.Distinct().Count())
                throw new ArgumentException("--only-quests must contain one or more distinct quest ids.");
        }

        BotFaction faction = values.GetValueOrDefault("faction", "exile").ToLowerInvariant() switch
        {
            "exile" => BotFaction.Exile,
            "dominion" => BotFaction.Dominion,
            _ => throw new ArgumentException("--faction must be exile or dominion.")
        };
        if (hasZone && !values.ContainsKey("faction"))
            throw new ArgumentException("--faction is required with --zone.");
        BotPath path = values.GetValueOrDefault("path", "soldier").ToLowerInvariant() switch
        {
            "soldier" => BotPath.Soldier,
            "settler" => BotPath.Settler,
            "scientist" => BotPath.Scientist,
            "explorer" => BotPath.Explorer,
            _ => throw new ArgumentException("--path must be soldier, settler, scientist or explorer.")
        };
        if (values.ContainsKey("path") && !hasZone)
            throw new ArgumentException("--path is available only with --zone.");
        bool paths = values.TryGetValue("paths", out string? pathsValue) switch
        {
            false => false,
            true when pathsValue is "1" or "true" => true,
            true when pathsValue is "0" or "false" => false,
            _ => throw new ArgumentException("--paths must be 0 or 1.")
        };
        if (values.ContainsKey("paths") && !hasZone)
            throw new ArgumentException("--paths is available only with --zone.");
        if (onlyQuestIds.Count > 0 && paths)
            throw new ArgumentException("--only-quests cannot be combined with --paths 1; it runs quests only.");
        bool events = values.TryGetValue("events", out string? eventsValue) switch
        {
            false => false,
            true when eventsValue is "1" or "true" => true,
            true when eventsValue is "0" or "false" => false,
            _ => throw new ArgumentException("--events must be 0 or 1.")
        };
        if (events && !hasZone)
            throw new ArgumentException("--events 1 is available only with --zone.");
        if (events && onlyQuestIds.Count > 0)
            throw new ArgumentException("--events 1 cannot be combined with --only-quests.");
        uint? eventId = null;
        if (values.TryGetValue("event", out string? eventValue))
        {
            if (!uint.TryParse(eventValue, out uint parsedEvent) || parsedEvent == 0u)
                throw new ArgumentException("--event must be a positive integer.");
            if (!events)
                throw new ArgumentException("--event needs --events 1.");
            eventId = parsedEvent;
        }
        uint? eventLevel = null;
        if (values.TryGetValue("level", out string? levelValue))
        {
            if (!uint.TryParse(levelValue, out uint parsedLevel) || parsedLevel is < 1u or > 50u)
                throw new ArgumentException("--level must be from 1 through 50.");
            if (!events)
                throw new ArgumentException("--level needs --events 1.");
            eventLevel = parsedLevel;
        }
        Endpoint? sts = values.TryGetValue("sts", out string? stsValue) ? Endpoint.Parse(stsValue) : null;
        string? password = values.TryGetValue("password", out string? passwordValue) && !string.IsNullOrWhiteSpace(passwordValue)
            ? passwordValue
            : null;
        Guid? token = null;
        if (values.TryGetValue("token", out string? tokenValue))
        {
            if (!Guid.TryParse(tokenValue, out Guid parsedToken))
                throw new ArgumentException("--token must be a GUID.");
            token = parsedToken;
        }
        if (sts is not null && password is null)
            throw new ArgumentException("--password is required with --sts.");
        if (sts is null && password is not null)
            throw new ArgumentException("--password requires --sts.");
        if (sts is null && token is null)
            throw new ArgumentException("Specify --sts with --password, or use --token as a debugging fallback.");
        if (sts is not null && token is not null)
            throw new ArgumentException("--sts and --token are alternatives; STS failures do not fall back to a supplied token.");

        bool chain = values.TryGetValue("chain", out string? chainValue) switch
        {
            false => false,
            true when chainValue is "1" or "true" => true,
            true when chainValue is "0" or "false" => false,
            _ => throw new ArgumentException("--chain must be 0 or 1.")
        };
        BotCharacterStart start = values.GetValueOrDefault("start", "arkship").ToLowerInvariant() switch
        {
            "arkship" => BotCharacterStart.Arkship,
            "nexus" => BotCharacterStart.Nexus,
            _ => throw new ArgumentException("--start must be arkship or nexus; zone runs always use the novice PreTutorial start.")
        };
        if (!int.TryParse(values.GetValueOrDefault("max-minutes", "180"), out int maxMinutes) || maxMinutes <= 0)
            throw new ArgumentException("--max-minutes must be a positive integer.");
        bool missionsFirst = values.TryGetValue("missions-first", out string? missionsFirstValue) switch
        {
            false => false,
            true when missionsFirstValue is "1" or "true" => true,
            true when missionsFirstValue is "0" or "false" => false,
            _ => throw new ArgumentException("--missions-first must be 0 or 1.")
        };
        if (missionsFirst && !paths)
            throw new ArgumentException("--missions-first needs --paths 1.");
        bool missionsOnly = values.TryGetValue("missions-only", out string? missionsOnlyValue) switch
        {
            false => false,
            true when missionsOnlyValue is "1" or "true" => true,
            true when missionsOnlyValue is "0" or "false" => false,
            _ => throw new ArgumentException("--missions-only must be 0 or 1.")
        };
        if (missionsOnly && !paths)
            throw new ArgumentException("--missions-only needs --paths 1.");
        if (missionsOnly && missionsFirst)
            throw new ArgumentException("--missions-only and --missions-first are alternatives.");
        if (missionsOnly && events)
            throw new ArgumentException("--events 1 needs the quest phase and cannot be combined with --missions-only 1.");
        int missionsReserveMinutes = 0;
        if (values.TryGetValue("missions-reserve-minutes", out string? missionsReserveValue))
        {
            if (!int.TryParse(missionsReserveValue, out missionsReserveMinutes) || missionsReserveMinutes < 0)
                throw new ArgumentException("--missions-reserve-minutes must be zero or a positive integer.");
            if (missionsReserveMinutes > 0 && !paths)
                throw new ArgumentException("--missions-reserve-minutes needs --paths 1.");
            if (missionsReserveMinutes > 0 && (missionsFirst || missionsOnly))
                throw new ArgumentException("--missions-reserve-minutes is for a quests-first run; it cannot be combined with --missions-first 1 or --missions-only 1.");
            if (missionsReserveMinutes >= maxMinutes)
                throw new ArgumentException("--missions-reserve-minutes must be below --max-minutes.");
        }
        bool relogCheck = values.TryGetValue("relog-check", out string? relogCheckValue) switch
        {
            false => false,
            true when relogCheckValue is "1" or "true" => true,
            true when relogCheckValue is "0" or "false" => false,
            _ => throw new ArgumentException("--relog-check must be 0 or 1.")
        };
        if (relogCheck && (!paths || path != BotPath.Settler))
            throw new ArgumentException("--relog-check 1 needs --paths 1 and --path settler.");

        return new RunOptions(
            questIds,
            onlyQuestIds,
            zoneId,
            faction,
            path,
            paths,
            chain,
            start,
            sts,
            Endpoint.Parse(Required(values, "auth")),
            Endpoint.Parse(Required(values, "world")),
            Required(values, "db"),
            Required(values, "tables"),
            Required(values, "email"),
            password,
            token,
            Required(values, "report"),
            Required(values, "log"),
            maxMinutes,
            values.TryGetValue("keep-character", out string? keepCharacter) && !string.IsNullOrWhiteSpace(keepCharacter) ? keepCharacter.Trim() : null,
            missionsFirst,
            missionsOnly,
            relogCheck,
            missionsReserveMinutes,
            values.TryGetValue("dump-entity-commands", out string? dumpName) && !string.IsNullOrWhiteSpace(dumpName) ? dumpName.Trim() : null,
            events,
            eventId,
            eventLevel);
    }

    private static Dictionary<string, string> ParsePairs(string[] args)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Length; i += 2)
        {
            if (i + 1 >= args.Length || !args[i].StartsWith("--", StringComparison.Ordinal))
                throw new ArgumentException(Usage);
            string key = args[i][2..];
            if (!result.TryAdd(key, args[i + 1]))
                throw new ArgumentException($"Duplicate option --{key}.");
        }
        return result;
    }

    private static string Required(IReadOnlyDictionary<string, string> values, string name)
    {
        if (!values.TryGetValue(name, out string? value) || string.IsNullOrWhiteSpace(value))
            throw new ArgumentException($"Missing --{name}.\n{Usage}");
        return value;
    }

    private static void RequireOnly(IReadOnlyDictionary<string, string> values, params string[] allowed)
    {
        HashSet<string> names = allowed.ToHashSet(StringComparer.OrdinalIgnoreCase);
        string? unexpected = values.Keys.FirstOrDefault(k => !names.Contains(k));
        if (unexpected is not null)
            throw new ArgumentException($"Unknown option --{unexpected}.\n{Usage}");
    }
}
