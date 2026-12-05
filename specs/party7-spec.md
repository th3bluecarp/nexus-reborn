# Party bots, round 7: the real client crashes on login on the round 6 build (Fable, Fri 2026-12-04 23:20). Work folder: this worktree (`wt/party`, branch `party` = main 1c4f197c)

## Facts
- Round 6 (commit 1c4f197c; the PC built the identical tree as d700e863) was deployed 22:41 local. The three-bot self-test ran 22:43:32 to 22:45:23 and passed (logs copied into `specs/party-live3/`: leader, tank, healer).
- The player then logged in with the real client twice. Both times the CLIENT process died with an access violation (0xc0000005 inside WildStar64.exe, fault offsets 0x5706d0 at 22:47:39 and 0x489590 at 22:53:27) a few seconds after the character entered the world (map 426). The server stayed up and logged only the dropped socket. No party command was typed; no bot was running.
- World server log of that whole server run: `specs/party-live3/world-crashing-build.log` (trace level, no timestamps). Just before each crash an unidentified connection appears: `New client <guid> connected`, `Sent packet ServerHello`, `disconnected`.
- At 22:57 the server was redeployed at 3b642069 (the commit before round 6). The same character then logged in fine. Its login on that build: `specs/party-live3/world-good-build-login.log` (first 9,000 lines, MapCell lines removed; the start of the file is server start-up).
- During the self-test the GroupServer log had 18 and the CharacterServer log 10 error lines, all of the form `Failed executing DbCommand ... GroupContext` / `QueryContext` `DbUpdateException` (logs since overwritten; unknown whether round 5 had the same).
- The same client also crashed on 2026-12-03 at 22:33, 22:34 and 22:41 during the first live party-bot tries (offsets 0xb1e21, 0x489590, 0xb12f8). Offset 0x489590 repeats.

## Job: find the cause, then fix it
The difference between the crashing and the working server is either (a) the round 6 code (`git diff 3b642069 1c4f197c`: five bot files and `PartyBotManager.cs`), or (b) state left in the running server or its databases by the self-test's bot characters under the round 6 behaviour (for example characters raised to the leader's level before joining, group rows that failed to save, entities or group membership left in memory that a restart cleared), or (c) something else that differs between the two logins. Do not assume.

1. Compare what the server sent the real client in the two crashing logins against the good login: packet kinds and order after `ServerPlayerCreate`, entities created near the character, anything present only in the crashing runs (leftover player entities of bot characters, group or mentor packets, stat updates for entities the client was never told about, a packet whose content could be malformed). Report the concrete differences with line numbers.
2. Follow the round 6 changes: what the level raise before the join does to a bot character on the server, what remains after the bot logs out (ghost entity in the map, pending logout, group membership, vision lists), and whether a later player entering the same map could be sent something the client cannot handle. Check the self-test logs for the bot characters' positions against the player's login position on map 426.
3. Identify the unidentified connect/hello/disconnect: is it the game client's own second connection, the server guard's probe, or something else, and can it matter.
4. Look at the group and character database errors: find which save fails in a party-bot run and why (schema, key, value range), whether round 6 introduced it, and fix it.
5. Fix what you find. If you cannot prove a single cause, harden every candidate you found (bot characters leave no trace in the world or group when they end; no packet about a bot character reaches a client that was never sent its entity create; database saves in the bot path succeed) and say clearly that the cause is not proven.

## Proof tonight
- Build with 0 errors: `docker run --rm --name nf-build-party7 --memory 3g --cpus 3 -v /mnt/user/appdata/nexusforever/wt/party:/src -v /mnt/cache/appdata/ai-tmp/nuget:/root/.nuget/packages -w /src mcr.microsoft.com/dotnet/sdk:10.0 dotnet build Source/NexusForever.slnx -c Release -nologo`
- Whatever replay or unit proof the code allows. State what is proven and what only a live login can show, and give the exact test order for the parent to run on the PC later (for example: deploy, run self-test, then log a second test-bot character in at the same spot and check it stays connected; or which log lines to look for).

## Hard rules
- **Time:** hard stop Saturday 2026-12-05 01:30.
- **This machine only.** No `ssh`, no `scp`, no other host, no network scans. No deploy, no bot run, no config or database change on the PC. The player is in the game right now.
- **Containers:** only ones you start yourself with a name beginning `nf-build-party7` or `nf-p7-` (`--rm`, at most 3 GB). Never stop, kill, restart or remove any other container, never kill by image name.
- **Files:** only inside this worktree. No recursive search outside `/mnt/user/appdata/nexusforever`. Scratch under `specs/party7-work/`, not `/tmp`.
- **Git:** no commit, no push, no merge, no branch change.
- Never put a real person's name in code, comments or docs.
- If a step needs anything outside these rules: write ACCESS-ONLY and the reason in the report and stop.

## Deliver
`specs/party7-report.md`, at most 45 lines. Line 1: `PARTY 7` then `CAUSE FOUND` or `CAUSE NOT PROVEN`, and `SERVER TOO` if server code changed. Then: the differences between crashing and good logins (line numbers), the cause or the ranked candidates with the evidence for each, what you changed (files), build result, what is proven, the exact test order for the PC, anything the parent must decide.
