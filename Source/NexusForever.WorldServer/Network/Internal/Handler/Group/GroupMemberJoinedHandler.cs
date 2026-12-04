using System.Threading.Tasks;
using NexusForever.Game;
using NexusForever.Game.Abstract.Entity;
using NexusForever.Network.Internal.Message.Group;
using NexusForever.Network.Internal.Message.Group.Shared;
using NexusForever.Network.World.Message.Model;
using Rebus.Handlers;

namespace NexusForever.WorldServer.Network.Internal.Handler.Group
{
    public class GroupMemberJoinedHandler : IHandleMessages<GroupMemberJoinedMessage>
    {
        #region Dependency Injection

        private readonly IPlayerManager playerManager;

        public GroupMemberJoinedHandler(
            IPlayerManager playerManager)
        {
            this.playerManager = playerManager;
        }

        #endregion

        public Task Handle(GroupMemberJoinedMessage message)
        {
            IPlayer player = playerManager.GetPlayer(message.AddedMember.Identity.ToGameIdentity());
            if (player == null)
                return Task.CompletedTask;

            player.Session.EnqueueMessageEncrypted(new ServerGroupJoin
            {
                Group        = message.Group.ToNetworkGroup(),
                TargetPlayer = message.AddedMember.Identity.ToNetworkIdentity()
            });

            foreach (GroupMember member in message.Group.Members)
            {
                if (message.AddedMember.Identity == member.Identity)
                    continue;

                IPlayer memberPlayer = playerManager.GetPlayer(member.Identity.ToGameIdentity());
                ServerGroupMemberStatUpdate groupMemberStatUpdate = member.ToNetworkGroupMemberStatUpdate(message.Group.Id, memberPlayer);
                player.Session.EnqueueMessageEncrypted(groupMemberStatUpdate);
            }

            // Dirty position broadcasts only happen after movement. Send the complete current snapshot on join so
            // members in another zone can locate stationary group members immediately.
            foreach (ServerGroupPositionUpdate positionUpdate in
                message.Group.Members.ToNetworkGroupPositionUpdates(message.Group.Id))
                player.Session.EnqueueMessageEncrypted(positionUpdate);

            return Task.CompletedTask;
        }
    }
}
