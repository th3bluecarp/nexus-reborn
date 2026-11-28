using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NexusForever.Database;
using NexusForever.Database.Group;
using NexusForever.Database.Group.Model;
using NexusForever.Database.Group.Repository;
using NexusForever.Network.Internal;
using NexusForever.Network.Internal.Message.Group;
using NexusForever.Server.GroupServer.Group;
using Quartz;

namespace NexusForever.Server.GroupServer.Job
{
    [DisallowConcurrentExecution]
    public class CharacterDirtyRealmScheduledJob : IJob
    {
        #region Dependency Injection

        private readonly IServiceProvider _serviceProvider;
        private readonly IInternalMessagePublisher _messagePublisher;
        private readonly CharacterRepository _repository;
        private readonly GroupContext _context;
        private readonly ILogger<CharacterDirtyRealmScheduledJob> _log;

        public CharacterDirtyRealmScheduledJob(
            IServiceProvider serviceProvider,
            IInternalMessagePublisher messagePublisher,
            CharacterRepository repository,
            GroupContext context,
            ILogger<CharacterDirtyRealmScheduledJob> log)
        {
            _serviceProvider  = serviceProvider;
            _messagePublisher = messagePublisher;
            _repository       = repository;
            _context          = context;
            _log              = log;
        }

        #endregion

        public async Task Execute(IJobExecutionContext context)
        {
            await BackgroundDatabaseFailureThrottle.RunAsync("group dirty-realm poll", async () =>
            {
                while (!context.CancellationToken.IsCancellationRequested)
                {
                    CharacterModel model = await _repository.GetNextCharacterWithDirtyRealm();
                    if (model == null)
                        break;

                    var character = _serviceProvider.GetRequiredService<Character.Character>();
                    character.Initialise(model);

                    foreach (Character.CharacterGroup characterGroup in character.GetGroups())
                    {
                        Group.Group group = await characterGroup.GetGroupAsync();
                        if (group == null)
                            continue;

                        GroupMember member = group.GetMember(character.Identity);
                        if (member == null)
                            continue;

                        await _messagePublisher.PublishAsync(new GroupMemberRealmUpdatedMessage
                        {
                            Group  = await group.ToInternalGroup(),
                            Member = await member.ToInternalGroupMember(),
                        });
                    }

                    character.RealmDirty = false;

                    await _context.SaveChangesAsync();
                }
            }, warning => _log.LogWarning("{Warning}", warning));
        }
    }
}
