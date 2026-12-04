PARTY ROUND 3 — SERVER TOO — BUILD PASS: 346 warnings, 0 errors (26.72 s).
No usable named-character move command exists; companions retain owner-level `!tele coordinates`, now fed by the repaired group position packet.
Packets: 0x0427/0x0405 group join/add carry level+zone; 0x0466 carries level/health/resources; 0x0467 changes realm/zone/map; only 0x0469 carries world+position.
Before: `GroupMemberJoinedHandler.cs:31-45` and `GroupMemberAddedHandler.cs:33-53` sent join/add and stats but no position snapshot.
Changes: stats dirty-poll every 2 s (`Job/ServiceCollectionExtensions.cs:17-21`, `CharacterDirtyStatsScheduledJob.cs:47-73`); positions publish after 1 s relocation sampling and a 5 s dirty poll (`Player.cs:552-566`, `GroupDirtyPositionScheduledJob.cs:47-69`), never unconditionally.
Tank got 0x0469 before leader add (`tank.log:434-439`), so it was a prior member dirty update; healer's full join had 0x0427+two 0x0466 and no 0x0469 (`healer.log:410-417`).
Leader receiving tank's 0x0469 (`leader.log:1044-1045`) proves the dirty transport worked; a stationary leader had no post-join dirty event, so companions waited forever.
Tank's leader add/stat decoded level 1 (`tank.log:436-442`) and healer's join/stats did too (`healer.log:410-420`), despite the leader's confirmed 5 (`leader.log:424`).
Cause: group login/stat/position/world handlers used local-only `GetCharacterAsync`, which returns null before the first group import (`CharacterManager.cs:31-47`); they discarded the leader's pre-group level 5 and destination updates.
The later group request imported saved level 1, and with no post-membership leader change the dirty-only paths sent no correction; handlers now import-on-miss before applying events (`Network/Internal/Handler/Player/Player*Handler.cs`).
Server: join now sends all retained member positions; add sends the new member position (`GroupMemberJoinedHandler.cs:47-51`, `GroupMemberAddedHandler.cs:39-55`).
Server: join stat snapshots prefer the authoritative online player level/health/shield/focus, falling back to group data for remote/offline members (`GroupMemberMappingExtensions.cs:50-69`).
Server: join and dirty paths share per-world 0x0469 construction (`GroupMemberMappingExtensions.cs:72-99`, `GroupMemberPositionUpdatedHandler.cs:25-35`).
Bot: logs group-position source/world/zone/coordinates, teleports, then requires the leader entity within 10 m and logs entity coordinates/distance (`PartyBotRunner.cs:228-264`).
Bot: post-arrival entity level beats group data and triggers another raise if initially low (`PartyBotRunner.cs:251-259`).
Next run should show 0x0469 after join/add, `leader location: source=group-position`, arrival `source=entity ... distance<=10.0 m`, entity level 5, any needed raise, then READY.
Unproven: server deployment/live three-process arrival, cross-world snapshots, live-stat override, import-on-miss ordering, follow/combat; build only, no server access permitted.
Files: Bot `PartyBotRunner.cs`; GroupServer six player handlers; WorldServer four group handlers/mapping files; `docs/reborn/{SEMANTICS.md,CHANGELOG.md,parity.csv}`; `specs/{party3-notes.md,party3-report.md}`.
No stand-in change; no commit, push, merge, deploy, external access or reviewer agent.
