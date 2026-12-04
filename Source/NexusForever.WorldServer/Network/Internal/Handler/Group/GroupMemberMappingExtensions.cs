using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using NexusForever.Game.Abstract.Entity;
using NexusForever.Game.Static.Entity;
using NexusForever.Network.World.Entity;
using NexusForever.Network.World.Message.Model;
using InternalGroupMember = NexusForever.Network.Internal.Message.Group.Shared.GroupMember;
using NetworkGroupMember = NexusForever.Network.World.Message.Model.Shared.GroupMember;

namespace NexusForever.WorldServer.Network.Internal.Handler.Group
{
    public static class GroupMemberMappingExtensions
    {
        public static NetworkGroupMember ToNetworkGroupMember(this InternalGroupMember member)
        {
            return new NetworkGroupMember
            {
                MemberIdentity = member.Identity.ToNetworkIdentity(),
                Flags          = member.Flags,
                Member         = member.Character.ToNetworkGroupCharacter(),
                GroupIndex     = member.GroupIndex
            };
        }

        public static ServerGroupMemberStatUpdate ToNetworkGroupMemberStatUpdate(this InternalGroupMember member, ulong groupId)
        {
            return new ServerGroupMemberStatUpdate
            {
                GroupId          = groupId,
                TargetPlayer     = member.Identity.ToNetworkIdentity(),
                Level            = member.Character.Level,
                EffectiveLevel   = member.Character.EffectiveLevel,
                Health           = member.Character.Health,
                HealthMax        = member.Character.HealthMax,
                Shield           = member.Character.Shield,
                ShieldMax        = member.Character.ShieldMax,
                Absorption       = member.Character.Absorption,
                AbsorptionMax    = member.Character.AbsorptionMax,
                Mana             = member.Character.Focus,
                ManaMax          = member.Character.FocusMax,
                HealingAbsorb    = member.Character.HealingAbsorb,
                HealingAbsorbMax = member.Character.HealingAbsorbMax,
                PhaseFlags1      = member.Character.PhaseFlags1,
                PhaseFlags2      = member.Character.PhaseFlags2,
                Path             = member.Character.Path
            };
        }

        /// <summary>
        /// Prefer the authoritative online world entity when it is hosted by this world server. The group service copy can
        /// lag a just-changed stat; the retained values remain the fallback for remote or offline members.
        /// </summary>
        public static ServerGroupMemberStatUpdate ToNetworkGroupMemberStatUpdate(this InternalGroupMember member, ulong groupId, IPlayer player)
        {
            ServerGroupMemberStatUpdate update = member.ToNetworkGroupMemberStatUpdate(groupId);
            if (player == null)
                return update;

            update.Level = (byte)player.Level;
            update.Health = player.Health;
            update.HealthMax = player.MaxHealth;
            update.Shield = player.Shield;
            update.ShieldMax = player.MaxShieldCapacity;
            update.InterruptArmor = player.InterruptArmour;
            update.InterruptArmorMax = player.MaxInterruptArmour;
            update.Mana = player.Focus;
            update.ManaMax = player.GetPropertyValue(Property.BaseFocusPool);
            return update;
        }

        /// <summary>
        /// Build the per-world position packets used both for a join snapshot and dirty position updates.
        /// A stationary member may have no dirty update after somebody joins, so the join path must send a snapshot.
        /// </summary>
        public static IEnumerable<ServerGroupPositionUpdate> ToNetworkGroupPositionUpdates(this IEnumerable<InternalGroupMember> members, ulong groupId)
        {
            foreach (IGrouping<uint, InternalGroupMember> world in members.GroupBy(member => member.Character.WorldId))
            {
                var update = new ServerGroupPositionUpdate
                {
                    GroupId = groupId,
                    WorldId = world.Key
                };

                foreach (InternalGroupMember member in world)
                {
                    update.Updates.Add(new ServerGroupPositionUpdate.UnknownStruct0
                    {
                        Identity = member.Identity.ToNetworkIdentity(),
                        Position = new Position(new Vector3(member.Character.Position.X, member.Character.Position.Y, member.Character.Position.Z)),
                        WorldZoneId = member.Character.WorldZoneId,
                        Flags = 0
                    });
                }

                yield return update;
            }
        }
    }
}
