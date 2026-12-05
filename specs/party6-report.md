PARTY 6 BUILT SERVER TOO
A — Cause: tank C->S 0x0637 lines 1468-2091 sent 41 in-motion intervals averaging 0.316 s (3.2 Hz); at 8-11.5 m/s that is a visible 2-3 m step.
A — Candidate leader 0x0638/67-byte relays while the player moved average 0.132 s (7.6 Hz); sender GUID was not dumped, so exact attribution needs the named option below.
A — Bot packets were not bare positions: replay decoded SetPosition, SetVelocity, SetMove, SetRotation, SetState, SetMode; Environment.TickCount timestamps advanced.
A — Server behavior: `ClientEntityCommandHandler` applies the six values; `MovementManager` relays canonical current groups with its advancing server time and ServerControlled=false, not the raw packet unchanged.
A — Fix: follow and combat chase (including an engaged healer) now target 125 ms/8 Hz with 50 ms polling/gating, actual displacement/time velocity, matching facing/move, locomotion flags, and a clean zero stop.
A — Proven: Release build plus `party6-work` reflection replay decoded the six-command body and advancing time; log arithmetic proves old vs real cadence.
A — Live proof needed: continuous animation and interpolation are client behavior. Set `Realm:PartyBots:DumpLeaderEntityCommands=true` (manual bot: `--dump-entity-commands "<leader>"`) for exact real-client values/order if still imperfect.
B — Strongest cause/inference: tank formed group at level 1 then saw leader 7 (lines 508-509); healer likewise joined before `own=1, leader=7` (lines 576-577). Group characters carry Level/EffectiveLevel/MentoringTarget; the client UI itself was not captured.
B — No mentor/referral exchange reached a companion: neither log has ServerGroupReferral 0x044F; normal group/stat packets are ignored or consumed without ending party mode.
B — The reported tank drop did not occur in its log: it remained following through line 2934 at 06:16:00.
B — The healer stopped instead: lines 1593-1595 are READY, `dismissed`, then ClientGroupLeave 0x042B; tank line 2120 receives ServerGroupRemove 0x0450.
B — Fix: server passes the leader level as `--target-level`; `CliOptions.cs`/`PartyBotRunner.cs` require the server to confirm that level before any join request, otherwise the bot fails without entering the group.
B — Mentor/stat/referral packets do not set dismissal; the companion ends only on leader/group removal, disconnected leader, party-chat dismiss, or a reasoned supervisor control request.
B — Proven: CLI replay parsed target-level=7; full build proves bot/server integration. Live must show no mentor prompt and both companions remaining if the UI is exercised.
C — Cause: healer line 544 intentionally leaves temporary solo group 11 for a join retry; line 553 receives ServerGroupLeave 0x042D, which wrongly set the permanent dismissal flag before its successful group 13 join at line 575.
C — Thus READY line 1593 immediately fell out of the follow loop, line 1594 logged `dismissed`, and line 1595 sent cleanup ClientGroupLeave 0x042B; report PASS proves clean exit, not crash/kill. Mentor click was coincidental.
C — Fix: `PacketCodec.cs` decodes ServerGroupLeave group/reason; `PartyBotRunner.cs` ignores only a tracked old temporary group, never the active group even if an ID is reused.
C — Supervisor control files now say `dismiss: <reason>` and server logs role/PID/reason; legacy `dismiss` remains accepted.
C — Cleanup is bounded to 5 s below the supervisor's 10 s stop limit; normal/failure exits end with `END: <reason>; exit-code=N`; watchdog attempts a synchronous flush and also writes its reason sidecar.
C — If the supervisor must force-kill after 10 s, it waits for process closure then appends the final `END: supervisor forced termination` line itself.
C — Live must run both bots for at least two minutes, then deliberately dismiss and verify both final END lines name `player command`.
Build — exact required Docker command on the final tree: NexusForever.slnx Release succeeded in 21.04 s, 346 warnings, 0 errors; no server/game run, deploy, config change, commit or push.
Validation — `git diff --check` clean apart from line-ending notices; probe proves CLI, six-command encoding/time, and leave parsing (not the handler transition). Dependency warnings are out of scope.
Files — bot: `BotRunner.cs`, `CliOptions.cs`, `PacketCodec.cs`, `PartyBotRunner.cs`, `Reports.cs`; server: `PartyBotManager.cs`; proof: `specs/party6-work/*`; report: this file.
Review — independent final quality pass found no remaining material issue after the healer-stop and supervisor-END fixes.
Parent decision — ship bot and server together. If movement still snaps, capture decoded leader commands with the named option before changing blend/vector semantics.
