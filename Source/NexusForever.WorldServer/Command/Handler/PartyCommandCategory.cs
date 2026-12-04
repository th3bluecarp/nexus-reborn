using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using NexusForever.Game.Abstract.Entity;
using NexusForever.Game.Static.RBAC;
using NexusForever.Shared;
using NexusForever.WorldServer.Command.Context;
using NexusForever.WorldServer.Command.Static;
using NexusForever.WorldServer.PartyBots;

namespace NexusForever.WorldServer.Command.Handler;

[Command(Permission.CharacterLevel, "Summon or dismiss ordinary-character party bots.", "party")]
public sealed class PartyCommandCategory : CommandCategory
{
    [Command(Permission.CharacterLevel, "Summon roles (default: tank healer).", "summon")]
    public void Summon(ICommandContext context,
        [Parameter("tank, healer or dps", ParameterFlags.Optional)] string? role1,
        [Parameter("tank, healer or dps", ParameterFlags.Optional)] string? role2,
        [Parameter("tank, healer or dps", ParameterFlags.Optional)] string? role3)
    {
        if (context.Invoker is not IPlayer leader)
        {
            context.SendError("This command can only be used in game by a player.");
            return;
        }
        PartyBotManager manager = LegacyServiceProvider.Provider.GetRequiredService<PartyBotManager>();
        context.SendMessage(manager.Summon(leader, new[] { role1, role2, role3 }.Where(role => !string.IsNullOrWhiteSpace(role)).Cast<string>().ToArray()));
    }

    [Command(Permission.CharacterLevel, "Dismiss this character's party bots.", "dismiss")]
    public void Dismiss(ICommandContext context)
    {
        if (context.Invoker is not IPlayer leader)
        {
            context.SendError("This command can only be used in game by a player.");
            return;
        }
        PartyBotManager manager = LegacyServiceProvider.Provider.GetRequiredService<PartyBotManager>();
        context.SendMessage(manager.Dismiss(leader.CharacterId));
    }
}
