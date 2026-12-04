# Party bots: source study and first-slice design

Study date: 2026-12-03. This is a source-only study of the requested worktree. The game server and its installed client tables were not available, so “works” below means a complete source path exists; it is not a live-client claim.

## 1. Groups, packets and rewards

`NexusForever.Database.Group` is a real persistence service, not an in-world list. `GroupContext` maps characters, character/group associations and stats/properties plus groups, leaders, members, invites, requests, markers and the outbox (`Source/NexusForever.Database.Group/GroupContext.cs:6`, `:91`, `:176`). GroupServer subscribes to disband, flags, loot, marker, kick, leave, promote, request/request-response, invite/invite-response and ready-check messages, plus login/logout/position/stat/world changes (`Source/NexusForever.Server.GroupServer/HostedService.cs:23`).

An open-world group defaults to Need Before Greed / Good / First Tagger and has five members (raid: twenty) (`Source/NexusForever.Server.GroupServer/Group/Group.cs:127`, `:182`). Adding sets the first member as leader and admin; leave/kick/disband and automatic promotion are implemented (`Group.cs:227`, `:273`, `:324`, `:359`). Direct invite and its accept/decline bit are implemented (`Group.cs:388`, `:432`). “Request to join” is also implemented (`Group.cs:511`, `:563`): if both characters are solo, the requester is put in a new group and invites the named target; if the target is grouped, the request goes to that group (`Source/NexusForever.Server.GroupServer/Network/Internal/Handler/Group/GroupMemberRequestHandler.cs:69`). Promotion (`Group.cs:628`) and loot-rule changes (`Group.cs:719`) enforce group permissions.

World handlers exist for invite/invite response, request/request response, leave, kick, promote, flags, roles, markers, loot rules and ready-check start under `Source/NexusForever.WorldServer/Network/Message/Handler/Group/` (for example `ClientGroupInviteHandler.cs:10`, `ClientGroupRequestJoinHandler.cs:10`, `ClientGroupLootRulesChangeHandler.cs:10`, `ClientGroupSendReadyCheckHandler.cs:10`). Server join/add/remove, stats, positions, flags, loot rules and promotion messages are emitted by `Source/NexusForever.WorldServer/Network/Internal/Handler/Group/` (`GroupMemberJoinedHandler.cs:31`, `GroupMemberAddedHandler.cs:39`, `GroupMemberPositionUpdatedHandler.cs:32`, `GroupMemberStatsUpdatedHandler.cs:27`).

Ready check is only a start/broadcast with pending identities (`Group.cs:746`); there is no client ready-check response handler or completion/result state. Group character absorption, heal-absorb and phase fields are TODO (`Source/NexusForever.Server.GroupServer/Character/Character.cs:116`, `:132`, `:165`). Positions are batched every five seconds and stats every two (`Source/NexusForever.Server.GroupServer/Job/ServiceCollectionExtensions.cs:17`, `:22`); the jobs publish dirty members at `GroupDirtyPositionScheduledJob.cs:41` and `CharacterDirtyStatsScheduledJob.cs:41`.

On death, the killing player/pet owner and every player/pet owner on the creature threat list seed the reward set. For each seed, living members of the same group, on the same map, within 100 m of the corpse join it (`Source/NexusForever.Game/Entity/UnitEntity.cs:1082`, `:1108`, `:1135`). Every rewarded player then gets creature and target-group quest credit, path mission and challenge kill callbacks, and independently calculated kill XP (`UnitEntity.cs:1147`, `:1188`). Loot and achievements are still TODO in this reward method (`UnitEntity.cs:1192`). This slice does not weaken content, broaden the 100 m rule, grant solo credit, or alter XP/loot.

## 2. What a companion can know

| Need | Available evidence | Result used |
|---|---|---|
| Leader position/movement | Visible players arrive in `ServerEntityCreate` and `ServerEntityCommand`; the bot parses them at `EntityTracker.cs:347` and `:433`. Group position updates are emitted at `GroupMemberPositionUpdatedHandler.cs:32`. | Use visible player movement first, five-second group position as fallback. |
| Leader target | `UnitEntity.SetTarget` is server-local (`UnitEntity.cs:1196`); no group selected-target packet/handler exists. | Infer only from completed damage in a named leader’s visible `ServerSpellGo`. |
| Combat/threat relation | Threat is server-internal; spell start/go packets already reach the bot (`BotRunner.cs:7900`, `:8014`). | A hostile is eligible only after group→hostile damage or hostile→group damage. Record the damaged member for tank priority. |
| Member health | Join/add sends full stat messages and dirty stats continue (`GroupMemberJoinedHandler.cs:42`, `GroupMemberStatsUpdatedHandler.cs:27`). | Lowest health percentage below 80%; the player must also be visible to be an explicit spell target. |
| Death | `ServerEntityDeathState` is handled at `BotRunner.cs:7866`. | Reuse existing recovery. |
| Leader world/teleport | Group positions include world; `ServerChangeWorld` and visible despawn/create are handled (`BotRunner.cs:7701`, `:7794`). | Catch up by the existing coordinate cheat on world change or distance over 80 m. |
| Logout/group removal | Group flags and remove/leave packets exist. | Exit zero after leader disconnect/removal/dismiss; world supervisor also signals on logout. |

The important absence is explicit: there is no new server target/threat feed in this slice. Non-damaging aggro changes and attacks outside the bot’s visible spell stream can therefore be missed.

## 3. Existing bot capability and gaps

The bot already authenticates, creates/enters an ordinary character, parses all entity models and movement, extrapolates server spline paths, chooses visible creatures, selects/faces targets and casts the active action set. Its main fight loop begins at `Source/NexusForever.Bot/BotRunner.cs:6316`; combat reposition uses the same `ClientEntityCommand` packet at `:6644`. It already teleports through the cheat command (`:7491`), raises level and waits for the server stat report (`:7521`), and attempts normal resurrection/wake-here recovery (`:2921`).

Before this slice it had no group packet codec/state, named leader tracking, party chat, loot-roll pass, ally targeting, group-gated target selection or process-supervised run mode. Its quest mode deliberately chooses its own targets and loots/advances quests, so companion mode is a separate runner path rather than a flag through the quest loop (`BotRunner.cs:361`; new implementation in `PartyBotRunner.cs:39`). Existing run/info/prep parsing and behavior are unchanged.

## 4. Real healing and taunting

There is a real ally heal path. `SpellEffectHealHandler` rejects dead targets and targets the caster can attack, then calculates and applies capped health and writes a combat log (`Source/NexusForever.Game/Spell/Effect/Handler/SpellEffectHealHandler.cs:14`, `:36`). `SpellEffectHealShieldsHandler` does the same for shield capacity (`SpellEffectHealShieldsHandler.cs:14`, `:36`). Spell target selection adds the visible primary unit as `ExplicitTarget`, and an effect runs against the target flags in its table row (`Source/NexusForever.Game/Spell/Spell.cs:588`, `:675`). Thus an effect row with `Heal`/`HealShields` plus `ExplicitTarget` can really heal a friendly ally; no fake health packet or companion-only heal is needed.

There is also a real taunt-like path. `SpellEffectThreatModificationHandler` mode 5 adds `DataBits02` threat for the caster only when the target can attack the caster (`Source/NexusForever.Game/Spell/Effect/Handler/SpellEffectThreatModificationHandler.cs:12`, `:48`). It is a threat add, not a forced top-of-list guarantee.

No `Spell4.tbl` or `Spell4Effects.tbl` binary is tracked anywhere in this worktree, only their schemas (`Source/NexusForever.GameTable/Model/Spell4Entry.cs:1`, `Spell4EffectsEntry.cs:1`). Therefore this checkout cannot truthfully name the numeric Medic heal or Engineer taunt Spell4 ids, and none was “used” in a live run. The implementation does not invent ids: after login it reads the character’s ability book, joins each learned Spell4Base to the configured real tables, selects explicit-target Heal/HealShields for the Medic and explicit-target mode-5 ThreatModification for the Engineer, rebuilds the ordinary action set, and logs all candidate Spell4 ids plus each successful heal’s actual `ServerSpellGo` id (`Source/NexusForever.Bot/GameData.cs:1953`; `PartyBotRunner.cs:370`). If the Medic has no such learned spell, its first role line says `DAMAGE ONLY`. Live table/run evidence is required to turn those runtime ids into a static list.

## 5. Instances

Party queue and transfer packets have handlers (`Source/NexusForever.WorldServer/Network/Message/Handler/Matching/ClientMatchingQueuePartyHandler.cs:21`, `ClientMatchingMatchTeleportInstanceHandler.cs:21`), and matching recognizes Dungeon and Adventure types (`Source/NexusForever.Game/Matching/MatchingDataManager.cs:47`, `:178`). However the instance project declares dungeon/adventure names as empty folders (`Source/NexusForever.Script.Instance/NexusForever.Script.Instance.csproj:17`, `:26`); the tracked scripts are arenas, battlegrounds and expeditions, not those dungeons/adventures. Source inspection therefore does not establish that any dungeon or adventure is playable. No instance work is included.

## Chosen first-slice design

One process owns one bot account/character. STS/password mode prepares only that configured bot account, then creates an Engineer tank, Medic healer or Warrior DPS of the leader’s faction. A companion requests the named leader. With a solo leader the first bot becomes protocol group leader and Brian accepts its one invite; simultaneous unaccepted solo groups are left/retried, then the first bot auto-accepts later companion requests. If Brian already leads a group, he must accept a request unless a bot is group leader; a direct invite from Brian is accepted.

The bot follows about 5 m behind plus 1.5 m sideways, stops inside 3 m, uses the leader’s reported ground height, and catches up by the existing cheat over 80 m or across worlds. It engages only damage-proven hostiles, stays within 40 m of the leader, passes every roll, never invokes quest or corpse-loot actions, obeys `stay`, `follow`, `dismiss`, and reuses death recovery. Tank prioritizes the hostile that damaged the weakest member and casts a real learned threat-add first; healer stays about 20 m away, casts real learned explicit-target heals below 80%, otherwise attacks; DPS uses the leader’s damage-proven target, then lowest health.

Left out: a new target/threat protocol, navigation mesh/pathfinding, mounts/vehicles, active resurrection acceptance logic, loot ownership changes, quest behavior, reward changes, fake heals, hard-coded table ids and all instance content. Runtime server validation is also left for the later three-process self-test.
