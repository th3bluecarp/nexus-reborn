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
        private static readonly ConcurrentDictionary<Identity, SemaphoreSlim> statUpdateLocks = [];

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
            SemaphoreSlim statUpdateLock = statUpdateLocks.GetOrAdd(identity, _ => new SemaphoreSlim(1, 1));
            await statUpdateLock.WaitAsync();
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
                statUpdateLock.Release();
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
