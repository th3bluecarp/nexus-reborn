using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NexusForever.Database;
using NexusForever.Database.Group;
using NexusForever.Database.Group.Model;
using NexusForever.Database.Group.Repository;
using Quartz;

namespace NexusForever.Server.GroupServer.Job
{
    [DisallowConcurrentExecution]
    public class GroupInviteExpiredScheduledJob : IJob
    {
        #region Dependency Injection

        private readonly IServiceProvider _serviceProvider;
        private readonly GroupRepository _repository;
        private readonly GroupContext _context;
        private readonly ILogger<GroupInviteExpiredScheduledJob> _log;

        public GroupInviteExpiredScheduledJob(
            IServiceProvider serviceProvider,
            GroupRepository repository,
            GroupContext context,
            ILogger<GroupInviteExpiredScheduledJob> log)
        {
            _serviceProvider = serviceProvider;
            _repository      = repository;
            _context         = context;
            _log             = log;
        }

        #endregion

        public async Task Execute(IJobExecutionContext context)
        {
            await BackgroundDatabaseFailureThrottle.RunAsync("group expired-invite poll", async () =>
            {
                while (!context.CancellationToken.IsCancellationRequested)
                {
                    GroupModel model = await _repository.GetNextGroupWithExpiredInvite();
                    if (model == null)
                        break;

                    var group = _serviceProvider.GetRequiredService<Group.Group>();
                    group.Initialise(model);
                    await group.InvitesExpireAsync();

                    await _context.SaveChangesAsync();
                }
            }, warning => _log.LogWarning("{Warning}", warning));
        }
    }
}
