using System.Threading.Tasks;
using NexusForever.Game;
using NexusForever.Game.Abstract.Entity;
using NexusForever.Game.Abstract.Group;
using NexusForever.Network.Internal.Message.Group;
using NexusForever.Network.Internal.Message.Group.Shared;
using NexusForever.Network.World.Message.Model;
using Rebus.Handlers;

namespace NexusForever.WorldServer.Network.Internal.Handler.Group
{
    public class GroupMemberAddedHandler : IHandleMessages<GroupMemberAddedMessage>
    {
        #region Dependency Injection

        private readonly IPlayerManager playerManager;
        private readonly IGroupManager groupManager;

        public GroupMemberAddedHandler(
            IPlayerManager playerManager,
            IGroupManager groupManager)
        {
            this.playerManager = playerManager;
            this.groupManager  = groupManager;
        }

        #endregion

        public Task Handle(GroupMemberAddedMessage message)
        {
            groupManager.AddGroup(message.Group);

            var serverGroupMemberAdd = new ServerGroupMemberAdd
            {
                GroupId     = message.Group.Id,
                AddedMember = message.AddedMember.ToNetworkGroupMember(),
            };

            IPlayer addedPlayer = playerManager.GetPlayer(message.AddedMember.Identity.ToGameIdentity());
            ServerGroupMemberStatUpdate groupMemberStatUpdate = message.AddedMember.ToNetworkGroupMemberStatUpdate(message.Group.Id, addedPlayer);
            ServerGroupPositionUpdate[] positionUpdates = [.. new[] { message.AddedMember }.ToNetworkGroupPositionUpdates(message.Group.Id)];

            foreach (GroupMember member in message.Group.Members)
            {
                if (member.Identity == message.AddedMember.Identity)
                    continue;

                IPlayer player = playerManager.GetPlayer(member.Identity.ToGameIdentity());
                if (player == null)
                    continue;

                player.Session.EnqueueMessageEncrypted(serverGroupMemberAdd);
                player.Session.EnqueueMessageEncrypted(groupMemberStatUpdate);
                foreach (ServerGroupPositionUpdate positionUpdate in positionUpdates)
                    player.Session.EnqueueMessageEncrypted(positionUpdate);
            }

            return Task.CompletedTask;
        }
    }
}
