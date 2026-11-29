using System.Numerics;
using System.Text.RegularExpressions;
using NexusForever.Database.Character;
using NexusForever.Database.Character.Model;
using NexusForever.Game.Abstract.Entity;
using NexusForever.Game.Static.Entity;
using NexusForever.Game.Spell;
using NexusForever.GameTable;
using NexusForever.GameTable.Model;
using NexusForever.Network.World.Message.Model.PlayerPath;
using NexusForever.Network.World.Message.Static;
using Path = NexusForever.Game.Static.PlayerPath.Path;

namespace NexusForever.Game.Entity
{
    /// <summary>
    /// Settler expansion missions (mission type 19): gather the hub's resources and build its improvements at the depots.
    /// </summary>
    /// <remarks>
    /// The mission's object is a PathSettlerHub. A hub's depot creature stands at the display point its improvement groups share
    /// and offers all of them (one ServerPathSettlerAddImprovementInfoToUnit per group for the same unit), building a tier costs the hub resources listed by its PathSettlerImprovement and adds the group's
    /// contribution to every expansion mission of the hub, the hub's MissionCount completes it. Built improvements last
    /// DurationPerBundleMs. Retail shared improvements between all settlers of the zone, here they are per player.
    /// Resource nodes give the hub resource whose item name is the node's name (Salvaged Machine Parts), the lost server
    /// scripts did this.
    /// </remarks>
    public partial class PathMissionManager
    {
        private class BuiltImprovement
        {
            public uint HubId { get; init; }
            public uint Tier { get; init; }
            public DateTime? Expires { get; set; }
            public uint Bundles { get; set; } = 1u;
            public bool IsNew { get; set; }
            public bool IsDirty { get; set; }
        }

        private readonly Dictionary<uint, BuiltImprovement> builtImprovements = [];
        private readonly HashSet<uint> removedSettlerImprovements = [];

        private void InitialiseSettlerImprovements(CharacterModel model)
        {
            foreach (CharacterSettlerImprovementModel improvementModel in model.SettlerImprovement)
            {
                PathSettlerImprovementGroupEntry group = GameTableManager.Instance.PathSettlerImprovementGroup.GetEntry(improvementModel.GroupId);
                if (group == null || group.PathSettlerHubId != improvementModel.HubId || improvementModel.Tier == 0u
                    || improvementModel.Tier > ImprovementTiers(group).Length)
                {
                    removedSettlerImprovements.Add(improvementModel.GroupId);
                    continue;
                }

                builtImprovements[improvementModel.GroupId] = new BuiltImprovement
                {
                    HubId   = improvementModel.HubId,
                    Tier    = improvementModel.Tier,
                    Expires = improvementModel.Expires,
                    Bundles = Math.Max(improvementModel.Bundles, 1u)
                };
            }
        }

        private void SaveSettlerImprovements(CharacterContext context)
        {
            foreach (uint groupId in removedSettlerImprovements)
            {
                context.Remove(new CharacterSettlerImprovementModel
                {
                    Id      = player.CharacterId,
                    GroupId = groupId
                });
            }
            removedSettlerImprovements.Clear();

            foreach ((uint groupId, BuiltImprovement built) in builtImprovements)
            {
                if (!built.IsNew && !built.IsDirty)
                    continue;

                var model = new CharacterSettlerImprovementModel
                {
                    Id      = player.CharacterId,
                    HubId   = built.HubId,
                    GroupId = groupId,
                    Tier    = built.Tier,
                    Expires = built.Expires,
                    Bundles = built.Bundles
                };

                if (built.IsNew)
                    context.Add(model);
                else
                {
                    var entity = context.Attach(model);
                    entity.Property(p => p.HubId).IsModified   = true;
                    entity.Property(p => p.Tier).IsModified    = true;
                    entity.Property(p => p.Expires).IsModified = true;
                    entity.Property(p => p.Bundles).IsModified = true;
                }

                built.IsNew   = false;
                built.IsDirty = false;
            }
        }

        /// <summary>
        /// Reborn choice (Brian 2026-10-20): built improvements never expire. Retail ran them for DurationPerBundleMs per bundle,
        /// topped up by any settler up to MaxBundleCount. Set to false to go back to the timed retail behaviour.
        /// </summary>
        private const bool PermanentImprovements = true;

        private static Dictionary<string, uint> settlerResourceItems;

        /// <summary>
        /// Item id of every settler hub resource by its item name.
        /// </summary>
        private static Dictionary<string, uint> SettlerResourceItems()
        {
            if (settlerResourceItems != null)
                return settlerResourceItems;

            var items = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
            foreach (PathSettlerHubEntry hub in GameTableManager.Instance.PathSettlerHub.Entries)
            {
                foreach (uint itemId in new[] { hub.Item2IdResource00, hub.Item2IdResource01, hub.Item2IdResource02 }.Where(i => i != 0u))
                {
                    Item2Entry item = GameTableManager.Instance.Item.GetEntry(itemId);
                    string name = item == null ? null : GameTableManager.Instance.TextEnglish?.GetEntry(item.LocalizedTextIdName);
                    if (!string.IsNullOrEmpty(name))
                        items.TryAdd(Regex.Replace(name, @"\{p:[^}]*\}", ""), itemId);
                }
            }

            return settlerResourceItems = items;
        }

        /// <summary>
        /// Item id of the hub resource a settler resource node gives, 0 when the creature is not one.
        /// </summary>
        private static uint SettlerResourceItem(uint creatureId)
        {
            Creature2Entry creature = GameTableManager.Instance.Creature2.GetEntry(creatureId);
            string name = creature == null ? null : GameTableManager.Instance.TextEnglish?.GetEntry(creature.LocalizedTextIdName);
            if (name == null)
                return 0u;

            // the node is named in the singular where the item is plural (Structural Carbon Rod / Structural Carbon Rods,
            // Algoroc's three hubs): both spellings name the same resource
            string stripped = Regex.Replace(name, @"\{p:[^}]*\}", "");
            if (SettlerResourceItems().TryGetValue(stripped, out uint itemId)
                || SettlerResourceItems().TryGetValue(stripped + "s", out itemId)
                || (stripped.EndsWith('s') && SettlerResourceItems().TryGetValue(stripped[..^1], out itemId)))
                return itemId;

            return 0u;
        }

        public bool IsSettlerResource(uint creatureId)
        {
            return player.Path == Path.Settler && SettlerResourceItem(creatureId) != 0u;
        }

        private void GatherSettlerResource(uint creatureId)
        {
            if (!IsSettlerResource(creatureId))
                return;

            player.Inventory.ItemCreate(InventoryLocation.Inventory, SettlerResourceItem(creatureId), 1u, ItemUpdateReason.Loot);
        }

        private const float DepotRange = 10f;

        /// <summary>
        /// The improvement groups a depot unit offers: the groups using its creature whose display point is within <see cref="DepotRange"/>.
        /// </summary>
        private List<PathSettlerImprovementGroupEntry> DepotGroups(IWorldEntity entity)
        {
            if (entity.CreatureId == 0u || player.Map == null)
                return [];

            return GameTableManager.Instance.PathSettlerImprovementGroup.Entries
                .Where(g => g.Creature2IdDepot == entity.CreatureId)
                .Select(g => (Group: g, Location: GameTableManager.Instance.WorldLocation2.GetEntry(g.WorldLocation2IdDisplayPoint)))
                .Where(g => g.Location != null && g.Location.WorldId == player.Map.Entry.Id
                    && Vector3.Distance(new Vector3(g.Location.Position0, g.Location.Position1, g.Location.Position2), entity.Position) <= DepotRange)
                .Select(g => g.Group)
                .ToList();
        }

        private static uint[] ImprovementTiers(PathSettlerImprovementGroupEntry group)
        {
            return new[] { group.PathSettlerImprovementIdTier00, group.PathSettlerImprovementIdTier01, group.PathSettlerImprovementIdTier02, group.PathSettlerImprovementIdTier03 }
                .TakeWhile(t => t != 0u)
                .ToArray();
        }

        private BuiltImprovement GetBuilt(uint groupId)
        {
            if (!builtImprovements.TryGetValue(groupId, out BuiltImprovement built))
                return null;

            if (built.Expires != null && built.Expires < DateTime.UtcNow)
            {
                builtImprovements.Remove(groupId);
                if (!built.IsNew)
                    removedSettlerImprovements.Add(groupId);
                return null;
            }

            return built;
        }

        private void SendDepot(IWorldEntity depot, PathSettlerImprovementGroupEntry group)
        {
            BuiltImprovement built = GetBuilt(group.Id);
            var message = new ServerPathSettlerAddImprovementInfoToUnit
            {
                UnitId                        = depot.Guid,
                PathSettlerImprovementGroupId = group.Id,
                RemainingTime                 = built == null ? 0u : RemainingMs(group, built)
            };

            if (built != null)
            {
                message.Owners.Add(player.Name);
                message.Improvements.Add(new ServerPathSettlerAddImprovementInfoToUnit.ImprovementInfo
                {
                    Name = player.Name,
                    Tier = built.Tier
                });
            }

            player.Session.EnqueueMessageEncrypted(message);
        }

        private void MarkSettlerDepot(IWorldEntity entity)
        {
            if (player.Path != Path.Settler)
                return;

            List<PathSettlerImprovementGroupEntry> groups = DepotGroups(entity);
            foreach (PathSettlerImprovementGroupEntry group in groups)
                SendDepot(entity, group);
            SendBuildStatusList(groups);
        }

        private SettlerImprovementGroupStatus BuildStatus(PathSettlerImprovementGroupEntry group)
        {
            // the client treats a group with no status as tier 0 built with no time left, its build button then shows a blank time
            BuiltImprovement built = GetBuilt(group.Id);
            return new SettlerImprovementGroupStatus
            {
                PathSettlerImprovementGroupId = (ushort)group.Id,
                Tier                          = built == null ? -1 : (int)built.Tier - 1,
                RemainingTimeMS               = built == null ? 0u : RemainingMs(group, built),
                BundleCount                   = built?.Bundles ?? 0u
            };
        }

        private static uint RemainingMs(PathSettlerImprovementGroupEntry group, BuiltImprovement built)
        {
            // a permanent improvement shows the full top-up time, the client has no "forever" for timed groups and shows a blank button at 0
            if (built.Expires == null)
                return group.DurationPerBundleMs == uint.MaxValue ? 0u : Math.Max(group.DurationPerBundleMs, 60000u) * Math.Max(group.MaxBundleCount, 1u);

            return (uint)Math.Max(0d, (built.Expires.Value - DateTime.UtcNow).TotalMilliseconds);
        }

        private void SendBuildStatus(PathSettlerImprovementGroupEntry group)
        {
            player.Session.EnqueueMessageEncrypted(new ServerPathSettlerBuildStatus
            {
                PathSettlerHubId = (ushort)group.PathSettlerHubId,
                Status           = BuildStatus(group)
            });
        }

        private void SendBuildStatusList(IEnumerable<PathSettlerImprovementGroupEntry> groups)
        {
            foreach (IGrouping<uint, PathSettlerImprovementGroupEntry> hub in groups.GroupBy(g => g.PathSettlerHubId))
                player.Session.EnqueueMessageEncrypted(new ServerPathSettlerBuildStatusList
                {
                    PathSettlerHubId         = (ushort)hub.Key,
                    ImprovementGroupStatuses = hub.Select(BuildStatus).ToList()
                });
        }

        public bool OpenSettlerDepot(IWorldEntity entity)
        {
            if (entity == null || player.Path != Path.Settler)
                return false;

            List<PathSettlerImprovementGroupEntry> groups = DepotGroups(entity);
            if (groups.Count == 0)
                return false;

            // the window lists the groups the client knows for the unit, so refresh them first
            foreach (PathSettlerImprovementGroupEntry group in groups)
                SendDepot(entity, group);
            SendBuildStatusList(groups);

            player.Session.EnqueueMessageEncrypted(new ServerPathSettlerBuildInvoke
            {
                SettlerHubUnitId               = entity.Guid,
                PathSettlerImprovementGroupIds = groups.Select(g => g.Id).ToList()
            });
            return true;
        }

        public void BuildImprovement(uint improvementGroupId, uint tier)
        {
            if (player.Path != Path.Settler || player.Map == null)
                return;

            PathSettlerImprovementGroupEntry group = GameTableManager.Instance.PathSettlerImprovementGroup.GetEntry(improvementGroupId);
            PathSettlerHubEntry hub = group == null ? null : GameTableManager.Instance.PathSettlerHub.GetEntry(group.PathSettlerHubId);
            if (hub == null)
                return;

            uint[] tiers = ImprovementTiers(group);
            if (tier >= tiers.Length)
                return;

            // a tier is built over the one before it, building the active tier again adds a bundle of time (recontribution)
            BuiltImprovement built = GetBuilt(group.Id);
            bool recontribute = built != null && built.Tier == tier + 1u;
            if (built != null && built.Tier > tier + 1u)
                return;
            if (recontribute && (built.Expires == null || built.Bundles >= Math.Max(group.MaxBundleCount, 1u)))
                return;

            PathSettlerImprovementEntry improvement = GameTableManager.Instance.PathSettlerImprovement.GetEntry(tiers[tier]);
            if (improvement == null)
                return;

            var costs = (recontribute
                ? new[] { (hub.Item2IdResource00, improvement.CountRecontributionResource00), (hub.Item2IdResource01, improvement.CountRecontributionResource01), (hub.Item2IdResource02, improvement.CountRecontributionResource02) }
                : new[] { (hub.Item2IdResource00, improvement.CountResource00), (hub.Item2IdResource01, improvement.CountResource01), (hub.Item2IdResource02, improvement.CountResource02) })
                .Where(c => c.Item1 != 0u && c.Item2 != 0u)
                .ToList();
            if (costs.Any(c => !player.Inventory.HasItemCount(c.Item1, c.Item2)))
            {
                player.Session.EnqueueMessageEncrypted(new ServerPathSettlerBuildResult
                {
                    Result                        = 1u,
                    PathSettlerImprovementGroupId = group.Id
                });
                return;
            }

            foreach ((uint itemId, uint count) in costs)
                player.Inventory.ItemDelete(itemId, count, ItemUpdateReason.NoReason);

            uint bundleMs = Math.Max(group.DurationPerBundleMs, 60000u);
            if (recontribute)
            {
                // a permanent improvement never reaches this point (returned above): nothing to add, nothing charged
                built.Expires = built.Expires.Value.AddMilliseconds(bundleMs);
                built.Bundles++;
                built.IsDirty = true;
            }
            else
            {
                bool replacesStoredImprovement = removedSettlerImprovements.Remove(group.Id) || built is { IsNew: false };
                builtImprovements[group.Id] = new BuiltImprovement
                {
                    HubId   = group.PathSettlerHubId,
                    Tier    = tier + 1u,
                    Expires = PermanentImprovements || group.DurationPerBundleMs == uint.MaxValue ? null : DateTime.UtcNow.AddMilliseconds(bundleMs),
                    IsNew   = !replacesStoredImprovement,
                    IsDirty = replacesStoredImprovement
                };
            }

            player.Session.EnqueueMessageEncrypted(new ServerPathSettlerBuildResult
            {
                Result                        = 0u,
                Unknown                       = 1u,
                PathSettlerImprovementGroupId = group.Id
            });

            // the depot shows the structure
            IWorldEntity depot = player.GetVisible()
                .OfType<IWorldEntity>()
                .Where(e => e.CreatureId == group.Creature2IdDepot && DepotGroups(e).Any(g => g.Id == group.Id))
                .FirstOrDefault();
            SendBuildStatus(group);
            if (depot != null)
            {
                SendDepot(depot, group);
                if (!recontribute && improvement.Spell4IdDisplay != 0u && depot is IUnitEntity unit)
                    unit.CastSpell(improvement.Spell4IdDisplay, new SpellParameters { UserInitiatedSpellCast = false });
            }

            // adding time keeps the improvement up but is not a new build for the expansion missions
            if (recontribute)
                return;

            uint contribution = Math.Max(group.ContributionValue + tier * group.PerTierBonusContributionValue, 1u);
            foreach (PathMission mission in missions.Values.Where(m => m.Kind == MissionKind.Expansion && !m.IsComplete && m.Objects[0] == hub.Id).ToList())
                Advance(mission, Math.Min(mission.Progress + contribution, mission.Count));
        }
    }
}
