using System.Collections.Concurrent;
using NexusForever.Database.Group;
using NexusForever.Game.Static.Entity;
using NexusForever.Network.Internal.Message.Player;
using NexusForever.Server.GroupServer.Character;
using Rebus.Handlers;

namespace NexusForever.Server.GroupServer.Network.Internal.Handler.Player
{
    public class PlayerStatUpdatedHandler : IHandleMessages<PlayerStatUpdatedMessage>
    {
        private sealed class StatUpdateLock
        {
            public readonly object Gate = new();
            public readonly SemaphoreSlim Semaphore = new(1, 1);
            public int Users;
            public bool Retired;
        }

        private static readonly ConcurrentDictionary<Identity, StatUpdateLock> statUpdateLocks = [];

        #region Dependency Injection

        private readonly GroupContext _groupContext;
        private readonly CharacterManager _characterManager;

        public PlayerStatUpdatedHandler(
            GroupContext groupContext,
            CharacterManager characterManager)
        {
            _groupContext     = groupContext;
            _characterManager = characterManager;
        }

        #endregion

        public async Task Handle(PlayerStatUpdatedMessage message)
        {
            if (!IsStatValid(message.Stat))
                return;

            Identity identity = message.Identity.ToGroupIdentity();
            StatUpdateLock statUpdateLock = ReserveLock(identity);
            await statUpdateLock.Semaphore.WaitAsync();
            try
            {
                // Login publishes several stat changes concurrently. Scoped handlers can otherwise all
                // materialise the same new replica before its stat rows exist and race to insert one key.
                var character = await _characterManager.GetCharacterRemoteAsync(identity);
                if (character == null)
                    return;

                character.SetStat(message.Stat, message.Value);

                await _groupContext.SaveChangesAsync();
            }
            finally
            {
                statUpdateLock.Semaphore.Release();
                ReleaseLock(identity, statUpdateLock);
            }
        }

        private static StatUpdateLock ReserveLock(Identity identity)
        {
            while (true)
            {
                StatUpdateLock entry = statUpdateLocks.GetOrAdd(identity, _ => new StatUpdateLock());
                lock (entry.Gate)
                {
                    if (entry.Retired)
                        continue;
                    entry.Users++;
                    return entry;
                }
            }
        }

        private static void ReleaseLock(Identity identity, StatUpdateLock entry)
        {
            lock (entry.Gate)
            {
                entry.Users--;
                if (entry.Users != 0)
                    return;

                entry.Retired = true;
                ((ICollection<KeyValuePair<Identity, StatUpdateLock>>)statUpdateLocks)
                    .Remove(new KeyValuePair<Identity, StatUpdateLock>(identity, entry));
                entry.Semaphore.Dispose();
            }
        }

        private static bool IsStatValid(Stat stat)
        {
            return stat is Stat.Level
                or Stat.MentorLevel
                or Stat.Health
                or Stat.Shield
                or Stat.InterruptArmour
                or Stat.Focus;
        }
    }
}
