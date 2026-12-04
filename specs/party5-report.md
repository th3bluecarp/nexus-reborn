PARTY ROUND 5 — SERVER TOO — BUILD PASS: NexusForever.slnx Release, 0 errors (346 existing warnings).
A — Cause: tank log 1161/2196 rejected a visible leader at 11.5/12.1 m; 2209 failed on the hard 10 m rule (`PartyBotRunner.cs` old arrival check).
A — Changed: any visible leader entity confirms arrival; only absence waits for a newly received group position and retries, at most three teleports (`PartyBotRunner.cs:277-318`).
A — Player sees: a leader who walked a few metres is followed on foot, not treated as an arrival failure.
A — Unproven: moving-leader retry and three-miss failure need the next live game.
B — Cause: healer log 1550 was READY, 1554-3187 stayed 5.2-6.9 m away, but 3428 treated 30 s of change-driven packet silence as disappearance.
B — Changed: presence is entity visibility OR online group membership; removal/disband and the group Disconnected flag are authoritative. An out-of-view leader is followed from fresh group positions; failure requires 120 s with neither entity nor fresh location (`PartyBotRunner.cs:225-253`).
B — Signals present: group join/add/remove/leave, full member `Disconnected` flags, local entity create/command/destroy, party `dismiss`, and supervisor control file. No guild/friend signal applies to these bots.
B — Player sees: standing still is safe; teleport/mount/zone loss starts re-location instead of quitting. Unproven: live logout, zone and 120 s paths.
C — Cause: old bot emitted one final SetPosition plus zero rotation, so it slid/jumped with no run state and used invented destination height.
C — Protocol: client time + typed commands enters `MovementManager`; relay order is platform, position, velocity, move, rotation, scale, state, mode. Move state starts locomotion; None plus zero velocity/move stops it. Full details: `party5-notes.md`.
C — Changed: ~4 Hz incremental position/velocity/move/facing/Move/Walk packets, explicit stop, observed run speed, >15 m sprint, last-metre walk-in, >80 m-only teleport (`PacketCodec.cs:348`, `PartyBotRunner.cs:348-575`).
C — Grounding: 512 leader ground points feed a point four metres back; the bot advances through that trail with trail heights. Ranged stays on it; melee blends last ground height to reported target height.
C — Player sees: running animation, travel-facing, clean stop and slope-following instead of floating in one pose. Unproven: exact animation/packet match and terrain appearance require Brian's client.
C — Capture next live run: set `Realm:PartyBots:DumpLeaderEntityCommands` true, restart the world server with this build, `!party summon`, walk/run/turn/stop for 20 s, then set it false; each bot log will contain `ENTITY COMMAND name=Square Gravy ...` decoded lines.
C — Manual equivalent: add `--dump-entity-commands "Square Gravy"` to a `NexusForever.Bot companion ...` invocation (`CliOptions.cs`, `BotRunner.cs:7848-7851`).
D — Dismiss cause: all bots were signalled, but the reply counted `!HasExited` after signalling; one could exit before the count. It now snapshots active processes first (`PartyBotManager.cs:127-137`). Player sees the correct stable count.
D — Medic/Engineer: server login/level-up already grants eligible `SpellLevel` abilities and supports real `ClientAbilityBookActivateSpell`; bot now table-resolves qualifying role rows, requests missing trainer activations, consumes book updates, and slots learned bases via the normal action-set packet (`PartyBotRunner.cs:748-819`).
D — No fake ability: next logs state whether level 7 has no qualifying table row, or list candidate Spell4/base and actually learned bases. Live casting remains unproven.
Validation: bot Release build passed twice; final full solution build passed; example JSON parses; `git diff --check` has no errors. No server/game was run.
Files changed: Bot `BotRunner.cs`, `CliOptions.cs`, `EntityTracker.cs`, `GameData.cs`, `PacketCodec.cs`, `PartyBotRunner.cs`; server `PartyBotManager.cs`, `PartyBotsConfig.cs`, `WorldServer.example.json`; specs `party5-notes.md`, `party5-ab-ready.md`, `party5-report.md`.
