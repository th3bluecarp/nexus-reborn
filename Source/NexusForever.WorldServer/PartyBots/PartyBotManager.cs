using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NexusForever.Game.Abstract.Entity;
using NexusForever.Game.Entity;

namespace NexusForever.WorldServer.PartyBots;

public sealed class PartyBotManager
{
    private sealed record BotProcess(Process Process, string ControlFile, string LogFile, string Role, int Suffix)
    {
        public DateTimeOffset? DismissedAt { get; set; }
        public string DismissReason { get; set; } = "unknown reason";
        public bool ForceStopIssued { get; set; }
    }

    private readonly ILogger<PartyBotManager> log;
    private readonly PartyBotsConfig config;
    private readonly Dictionary<ulong, List<BotProcess>> processes = [];
    private double updateElapsed;

    public PartyBotManager(ILogger<PartyBotManager> log, IOptions<PartyBotsConfig> options)
    {
        this.log = log;
        config = options.Value;
    }

    /// <summary>
    /// Mark a player session only when its authenticated account is in the configured party-bot account family.
    /// Character names are intentionally irrelevant: a real client may create the same generated-name shape. The
    /// account-family check also covers externally launched, headless integration-test bots which are not children
    /// of this manager process.
    /// </summary>
    public void ConfigurePlayer(IPlayer player)
    {
        if (!config.Enabled)
            return;
        BotProcess? bot = processes.Values.SelectMany(value => value)
            .FirstOrDefault(candidate => !candidate.Process.HasExited
                && string.Equals(AccountEmail(candidate.Suffix), player.Account.Email, StringComparison.OrdinalIgnoreCase));
        if (bot == null && !IsConfiguredBotAccount(player.Account.Email))
            return;

        player.IsManagedPartyBot = true;
        log.LogInformation("Authenticated account {AccountId} is managed party bot role {Role}; owner movement acknowledgement enabled.",
            player.Account.Id, bot?.Role ?? "external-test");
    }

    private bool IsConfiguredBotAccount(string email)
    {
        int placeholder = config.Email.IndexOf("{0}", StringComparison.Ordinal);
        string prefix;
        string suffix;
        if (placeholder >= 0)
        {
            prefix = config.Email[..placeholder];
            suffix = config.Email[(placeholder + 3)..];
        }
        else
        {
            int at = config.Email.IndexOf('@');
            prefix = at > 0 ? config.Email[..at] : config.Email;
            suffix = at > 0 ? config.Email[at..] : string.Empty;
        }

        if (!email.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            || !email.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
            || email.Length <= prefix.Length + suffix.Length)
            return false;
        ReadOnlySpan<char> accountSuffix = email.AsSpan(prefix.Length, email.Length - prefix.Length - suffix.Length);
        foreach (char character in accountSuffix)
            if (!char.IsAsciiDigit(character))
                return false;
        return true;
    }

    private string AccountEmail(int suffix)
    {
        if (config.Email.Contains("{0}", StringComparison.Ordinal))
            return string.Format(CultureInfo.InvariantCulture, config.Email, suffix);
        int at = config.Email.IndexOf('@');
        return at > 0 ? $"{config.Email[..at]}{suffix}{config.Email[at..]}" : config.Email + suffix;
    }

    public string Summon(IPlayer leader, IReadOnlyList<string> requestedRoles)
    {
        if (!config.Enabled)
            return "Party bots are switched off (Realm:PartyBots:Enabled is false).";
        string botPath;
        try
        {
            botPath = Path.GetFullPath(config.BotPath, AppContext.BaseDirectory);
        }
        catch (Exception exception)
        {
            return $"Party bots could not resolve BotPath: {exception.Message}";
        }
        if (string.IsNullOrWhiteSpace(config.BotPath) || !File.Exists(botPath))
            return $"Party bots could not start: BotPath does not name an existing dll ({config.BotPath}).";
        if (string.IsNullOrWhiteSpace(config.Auth) || string.IsNullOrWhiteSpace(config.World)
            || string.IsNullOrWhiteSpace(config.Database) || string.IsNullOrWhiteSpace(config.Tables)
            || string.IsNullOrWhiteSpace(config.Email))
            return "Party bots could not start: Auth, World, Database, Tables and Email must be configured.";
        if (string.IsNullOrWhiteSpace(config.Sts) == string.IsNullOrWhiteSpace(config.Token))
            return "Party bots could not start: configure exactly one of Sts (with Password) or Token.";
        if (!string.IsNullOrWhiteSpace(config.Sts) && string.IsNullOrWhiteSpace(config.Password))
            return "Party bots could not start: Password is required with Sts.";

        string[] roles = (requestedRoles.Count == 0 ? ["tank", "healer"] : requestedRoles)
            .Select(role => role.ToLowerInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        string? invalid = roles.FirstOrDefault(role => role is not ("tank" or "healer" or "dps"));
        if (invalid is not null)
            return $"Unknown party role '{invalid}'; use tank, healer or dps.";
        uint limit = Math.Clamp(config.MaxBots, 1u, 3u);
        List<BotProcess> active = ActiveFor(leader.CharacterId);
        if (active.Count + roles.Length > limit)
            return $"Party bots could not start: this would exceed MaxBots ({limit}) for {leader.Name}.";

        string directory = Path.GetFullPath(config.ReportDirectory, AppContext.BaseDirectory);
        try
        {
            Directory.CreateDirectory(directory);
        }
        catch (Exception exception)
        {
            return $"Party bots could not create their report directory: {exception.Message}";
        }

        int started = 0;
        foreach (string role in roles)
        {
            int suffix = NextSuffix(active);
            string stamp = $"{leader.CharacterId}-{role}-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{suffix}";
            string control = Path.Combine(directory, stamp + ".control");
            string reportPath = Path.Combine(directory, stamp + ".json");
            string logPath = Path.Combine(directory, stamp + ".log");
            try
            {
                if (File.Exists(control))
                    File.Delete(control);
                // Start the bot with the same dotnet that runs this server: the one on PATH may be an older
                // system install without this runtime (the test PC has only 5.0 and 8.0 there).
                string host = Environment.ProcessPath is string self
                    && Path.GetFileNameWithoutExtension(self).Equals("dotnet", StringComparison.OrdinalIgnoreCase) ? self : "dotnet";
                var start = new ProcessStartInfo(host)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = AppContext.BaseDirectory
                };
                Add(start, botPath, "companion", "--leader", leader.Name, "--role", role,
                    "--account-suffix", suffix.ToString(), "--faction", leader.Faction1.ToString().ToLowerInvariant(),
                    "--target-level", leader.Level.ToString(CultureInfo.InvariantCulture),
                    "--auth", config.Auth, "--world", config.World, "--db", config.Database, "--tables", config.Tables,
                    "--email", config.Email, "--report", reportPath,
                    "--log", logPath, "--control-file", control);
                if (config.DumpLeaderEntityCommands)
                    Add(start, "--dump-entity-commands", leader.Name);
                if (!string.IsNullOrWhiteSpace(config.Sts))
                    Add(start, "--sts", config.Sts, "--password", config.Password);
                else
                    Add(start, "--token", config.Token);

                Process? process = Process.Start(start);
                if (process is null)
                    throw new InvalidOperationException("Process.Start returned no process.");
                var bot = new BotProcess(process, control, logPath, role, suffix);
                active.Add(bot);
                started++;
                log.LogInformation("Started {Role} party bot process {ProcessId} for {Leader}.", role, process.Id, leader.Name);
            }
            catch (Exception exception)
            {
                log.LogError(exception, "Could not start {Role} party bot for {Leader}.", role, leader.Name);
                if (started == 0)
                    return $"Party bots could not start the {role}: {exception.Message}";
                return $"Started {started} party bot(s), but the {role} could not start: {exception.Message}";
            }
        }
        return $"Starting {string.Join(" and ", roles)} for {leader.Name}. Accept the first group invitation once; later companions request to join automatically.";
    }

    public string Dismiss(ulong leaderId)
    {
        if (!processes.TryGetValue(leaderId, out List<BotProcess>? bots))
            return "There are no running party bots to dismiss.";
        BotProcess[] active = bots.Where(bot => !bot.Process.HasExited).ToArray();
        if (active.Length == 0)
            return "There are no running party bots to dismiss.";
        foreach (BotProcess bot in active)
            RequestDismiss(bot, "player command");
        return $"Dismissing {active.Length} party bot(s).";
    }

    public void Update(double elapsedSeconds)
    {
        updateElapsed += elapsedSeconds;
        if (updateElapsed < 2d)
            return;
        updateElapsed = 0d;
        foreach ((ulong leaderId, List<BotProcess> bots) in processes.ToArray())
        {
            if (PlayerManager.Instance.GetPlayer(leaderId) is null)
                foreach (BotProcess bot in bots)
                    RequestDismiss(bot, "leader unavailable from world server");
            foreach (BotProcess bot in bots.Where(bot => bot.DismissedAt is not null && !bot.Process.HasExited
                && DateTimeOffset.UtcNow - bot.DismissedAt.Value > TimeSpan.FromSeconds(10)))
            {
                try
                {
                    bot.Process.Kill(entireProcessTree: true);
                    bot.ForceStopIssued = true;
                    log.LogWarning("Party bot process {ProcessId} did not obey dismiss within 10 seconds and was stopped.", bot.Process.Id);
                }
                catch (Exception exception)
                {
                    log.LogWarning(exception, "Could not stop party bot process {ProcessId}.", bot.Process.Id);
                }
            }
            foreach (BotProcess bot in bots.Where(bot => bot.ForceStopIssued && bot.Process.HasExited))
                AppendForcedStopEnd(bot);
            bots.RemoveAll(bot => bot.Process.HasExited && !bot.ForceStopIssued);
            if (bots.Count == 0)
                processes.Remove(leaderId);
        }
    }

    public void DismissAll()
    {
        foreach (List<BotProcess> bots in processes.Values)
            foreach (BotProcess bot in bots)
                RequestDismiss(bot, "world server shutdown");
    }

    private List<BotProcess> ActiveFor(ulong leaderId)
    {
        if (!processes.TryGetValue(leaderId, out List<BotProcess>? bots))
        {
            bots = [];
            processes[leaderId] = bots;
        }
        foreach (BotProcess bot in bots.Where(bot => bot.ForceStopIssued && bot.Process.HasExited))
            AppendForcedStopEnd(bot);
        bots.RemoveAll(bot => bot.Process.HasExited && !bot.ForceStopIssued);
        return bots;
    }

    private static int NextSuffix(IEnumerable<BotProcess> active)
    {
        HashSet<int> used = active.Select(bot => bot.Suffix).ToHashSet();
        for (int suffix = 1; ; suffix++)
            if (!used.Contains(suffix))
                return suffix;
    }

    private void RequestDismiss(BotProcess bot, string reason)
    {
        if (bot.Process.HasExited || bot.DismissedAt is not null)
            return;
        try
        {
            File.WriteAllText(bot.ControlFile, $"dismiss: {reason}\n");
            bot.DismissedAt = DateTimeOffset.UtcNow;
            bot.DismissReason = reason;
            log.LogInformation("Requested {Role} party bot process {ProcessId} stop: {Reason}.", bot.Role, bot.Process.Id, reason);
        }
        catch (Exception exception)
        {
            log.LogWarning(exception, "Could not signal party bot process {ProcessId} to dismiss.", bot.Process.Id);
        }
    }

    private void AppendForcedStopEnd(BotProcess bot)
    {
        try
        {
            File.AppendAllText(bot.LogFile,
                $"{DateTimeOffset.UtcNow:O} INFO END: supervisor forced termination after dismiss timeout ({bot.DismissReason}); exit-code={bot.Process.ExitCode}{Environment.NewLine}");
            bot.ForceStopIssued = false;
        }
        catch (Exception exception)
        {
            log.LogWarning(exception, "Could not append the forced-stop reason for party bot process {ProcessId}.", bot.Process.Id);
        }
    }

    private static void Add(ProcessStartInfo start, params string[] arguments)
    {
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
    }
}
