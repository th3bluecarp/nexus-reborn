namespace NexusForever.WorldServer.PartyBots;

public sealed class PartyBotsConfig
{
    public bool Enabled { get; set; }
    public string BotPath { get; set; } = "";
    public uint MaxBots { get; set; } = 3;
    public string Sts { get; set; } = "";
    public string Auth { get; set; } = "";
    public string World { get; set; } = "";
    public string Database { get; set; } = "";
    public string Tables { get; set; } = "";
    public string Email { get; set; } = "partybot{0}@localhost";
    public string Password { get; set; } = "";
    public string Token { get; set; } = "";
    public string ReportDirectory { get; set; } = "party-bots";
    public bool DumpLeaderEntityCommands { get; set; }
}
