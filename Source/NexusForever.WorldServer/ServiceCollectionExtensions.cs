using Microsoft.Extensions.DependencyInjection;
using NexusForever.Shared;
using NexusForever.WorldServer.Command;
using NexusForever.WorldServer.PartyBots;

namespace NexusForever.WorldServer
{
    public static class ServiceCollectionExtensions
    {
        public static void AddWorld(this IServiceCollection sc)
        {
            sc.AddSingletonLegacy<ICommandManager, CommandManager>();
            sc.AddSingletonLegacy<ILoginQueueManager, LoginQueueManager>();
            sc.AddSingleton<PartyBotManager>();
        }
    }
}
