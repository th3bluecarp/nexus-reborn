using System.Collections.Immutable;
using System.Diagnostics;
using NexusForever.Database;
using NexusForever.Database.Auth;
using NexusForever.Game.Abstract.Server;
using NexusForever.Shared;
using NexusForever.Shared.Configuration;
using NexusForever.Shared.Game;
using NLog;

namespace NexusForever.Game.Server
{
    public sealed class ServerManager : Singleton<ServerManager>, IServerManager
    {
        private static readonly ILogger log = LogManager.GetCurrentClassLogger();

        public ImmutableList<IServerInfo> Servers { get; private set; }
        public ImmutableList<IServerMessageInfo> ServerMessages { get; private set; }

        private ushort? serverRealmId;

        private readonly UpdateTimer checkTimer = new(60d);
        private readonly UpdateTimer pingCheckTimer = new(15d);
        private const string DatabasePollOperation = "server-manager-poll";

        private Thread serverPollThread;
        private readonly ManualResetEventSlim waitHandle = new();

        private volatile CancellationTokenSource cancellationToken;

        /// <summary>
        /// Initialise <see cref="IServerManager"/> and any related resources.
        /// </summary>
        public void Initialise(ushort? realmId = null)
        {
            if (cancellationToken != null)
                throw new InvalidOperationException();

            log.Info("Initialising server manager...");

            serverRealmId = realmId;

            InitialiseServersAndMessages();

            // make sure the assigned realm id in the configuration file exists in the database
            if (realmId != null && Servers.All(s => s.Model.Id != realmId))
                throw new ConfigurationException($"Realm id {realmId} in configuration file doesn't exist in the database!");

            cancellationToken = new CancellationTokenSource();

            serverPollThread = new Thread(ServerPollThread);
            serverPollThread.Start();

            // wait for poll thread to start before continuing
            waitHandle.Wait();
        }

        private void InitialiseServersAndMessages()
        {
            // keep the last ping result: a fresh entry starts offline, so the realm read as unavailable
            // for the seconds between this reload and the next ping and logins got NoRealmsAvailable
            Dictionary<byte, bool> online = Servers?.ToDictionary(s => s.Model.Id, s => s.IsOnline) ?? new();
            AuthDatabase database = DatabaseManager.Instance.GetDatabase<AuthDatabase>();
            ImmutableList<IServerInfo> servers = database.GetServers()
                .Select(s => (IServerInfo)new ServerInfo(s, online.GetValueOrDefault(s.Id)))
                .ToImmutableList();
            ImmutableList<IServerMessageInfo> messages = database.GetServerMessages()
                .GroupBy(m => m.Index)
                .Select(g => (IServerMessageInfo)new ServerMessageInfo(g))
                .ToImmutableList();

            // Publish both snapshots only after both queries have succeeded. A failed refresh therefore leaves all
            // readers on the last complete data set rather than exposing half of a refresh.
            Servers = servers;
            ServerMessages = messages;
        }

        private void ServerPollThread()
        {
            waitHandle.Set();

            var stopwatch = new Stopwatch();
            double lastTick = 0d;

            while (!cancellationToken.IsCancellationRequested)
            {
                stopwatch.Restart();

                // check for updates to the server definitions in the database every 60 seconds
                checkTimer.Update(lastTick);
                if (checkTimer.HasElapsed)
                {
                    try
                    {
                        InitialiseServersAndMessages();
                        BackgroundDatabaseFailureThrottle.RecordSuccess(DatabasePollOperation);
                    }
                    catch (Exception exception) when (BackgroundDatabaseFailureThrottle.IsDatabaseFailure(exception))
                    {
                        BackgroundDatabaseFailureNotice notice = BackgroundDatabaseFailureThrottle.RecordFailure(DatabasePollOperation);
                        if (notice.ShouldLog)
                        {
                            string state = notice.ConsecutiveFailures == 1 ? "failed" : "is still failing";
                            log.Warn($"Server database refresh {state} ({notice.ConsecutiveFailures} consecutive failure(s)); "
                                + $"keeping the last good server data and retrying on the next poll: {BackgroundDatabaseFailureThrottle.GetMessage(exception)}");
                        }
                    }

                    checkTimer.Reset();
                }

                // check for server heartbeats every 15 seconds
                pingCheckTimer.Update(lastTick);
                if (pingCheckTimer.HasElapsed)
                {
                    Task.WaitAll(Servers
                        .Where(server => server.Model.Id != serverRealmId)
                        .Select(server => server.PingHostAsync())
                        .ToArray());
                    pingCheckTimer.Reset();
                }

                Thread.Sleep(1000);
                lastTick = (double)stopwatch.ElapsedTicks / Stopwatch.Frequency;
            }
        }

        /// <summary>
        /// Requests for the <see cref="IServerManager"/> to begin shutdown.
        /// </summary>
        public void Shutdown()
        {
            if (cancellationToken == null)
                throw new InvalidOperationException();

            log.Info("Shutting down server manager...");

            cancellationToken.Cancel();

            serverPollThread.Join();
            serverPollThread = null;

            cancellationToken = null;
        }
    }
}
