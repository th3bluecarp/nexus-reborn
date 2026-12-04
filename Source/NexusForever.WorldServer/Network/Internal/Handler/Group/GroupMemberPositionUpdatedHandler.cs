using System.Threading.Tasks;
using NexusForever.Game;
using NexusForever.Game.Abstract.Entity;
using NexusForever.Network.Internal.Message.Group;
using NexusForever.Network.Internal.Message.Group.Shared;
using NexusForever.Network.World.Message.Model;
using Rebus.Handlers;

namespace NexusForever.WorldServer.Network.Internal.Handler.Group
{
    public class GroupMemberPositionUpdatedHandler : IHandleMessages<GroupMemberPositionUpdatedMessage>
    {
        #region Dependency Injection

        private readonly IPlayerManager playerManager;

        public GroupMemberPositionUpdatedHandler(
            IPlayerManager playerManager)
        {
            this.playerManager = playerManager;
        }

        #endregion

        public Task Handle(GroupMemberPositionUpdatedMessage message)
        {
            foreach (ServerGroupPositionUpdate groupPositionUpdate in
                message.UpdatedMembers.ToNetworkGroupPositionUpdates(message.Group.Id))
            {
                foreach (GroupMember groupMember in message.Group.Members)
                {
                    IPlayer player = playerManager.GetPlayer(groupMember.Identity.ToGameIdentity());
                    player?.Session.EnqueueMessageEncrypted(groupPositionUpdate);
                }
            }

            return Task.CompletedTask;
        }
    }
}
