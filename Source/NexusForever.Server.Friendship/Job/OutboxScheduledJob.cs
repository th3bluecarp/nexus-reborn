using System.Text.Json;
using Microsoft.Extensions.Logging;
using NexusForever.Database;
using NexusForever.Database.Friendship;
using NexusForever.Database.Friendship.Model;
using NexusForever.Database.Friendship.Repository;
using NexusForever.Network.Internal;
using Quartz;

namespace NexusForever.Server.Friendship.Job
{
    [DisallowConcurrentExecution]
    public class OutboxScheduledJob : IJob
    {
        #region Dependency Injection

        private readonly IInternalMessagePublisher _messagePublisher;
        private readonly InternalMessageRepository _repository;
        private readonly FriendshipContext _context;
        private readonly ILogger<OutboxScheduledJob> _log;

        public OutboxScheduledJob(
            IInternalMessagePublisher messagePublisher,
            InternalMessageRepository repository,
            FriendshipContext context,
            ILogger<OutboxScheduledJob> log)
        {
            _messagePublisher = messagePublisher;
            _repository       = repository;
            _context          = context;
            _log              = log;
        }

        #endregion

        public async Task Execute(IJobExecutionContext context)
        {
            await BackgroundDatabaseFailureThrottle.RunAsync("friendship outbox poll", async () =>
            {
                while (!context.CancellationToken.IsCancellationRequested)
                {
                    InternalMessageModel message = await _repository.GetNextMessageAsync();
                    if (message == null)
                        break;

                    var type = Type.GetType(message.Type);
                    if (type == null)
                        continue;

                    object payload = JsonSerializer.Deserialize(message.Payload, type);
                    await _messagePublisher.PublishAsync(payload);

                    message.ProcessedAt = DateTime.UtcNow;

                    await _context.SaveChangesAsync();
                }
            }, warning => _log.LogWarning("{Warning}", warning));
        }
    }
}
