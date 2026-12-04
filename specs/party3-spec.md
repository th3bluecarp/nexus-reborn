# Party bots, round 3: arrival (Fable, Thu 2026-12-03 21:32). Work folder: this worktree

Round 2 is committed as fb8141b7 and its bot build ran against the test server at 21:25 local. Logs: `specs/party-run3/` (`leader.log`, `tank.log`, `healer.log`, UTC). Read `specs/party2-report.md` for what round 2 changed.

## What the run showed (good news first)
- The join now works: `group joined: group 2 ... members [Lead 9451, Bot 8664, Bot 0707]`, `group formed: group 2, leader member Lead 9451, size 3` on both companions, and the stand-in leader sees `members=3`.
- The stand-in leader reached its place (`position confirmed: world=426, distance=0.0 m`), waited, and ended cleanly at 180 s: `nearby companions=0/2 ... Bot 8664=not-present, Bot 0707=not-present`.
- Both companions ended with `FAIL: join/arrival timeout: no leader group-position packet arrived`.
- Both companions logged `level sync: own=1, leader=1 (member=1, stat=1)` although the leader had been raised to level 5 before the group formed (`level raise 1 -> 5: confirmed by the server`). So the group's member data about the leader is stale or never refreshed, and no position for a member in another zone ever reaches the companions.

## Your job
Make arrival and level matching work with what this server really sends, and find out why it does not send what the companions waited for.
1. From the server code, establish what a group member is told about another member who is in a different zone or out of view: which packets carry level, health, world and position, when they are sent (on join, on change, on a timer), and whether that path works on this server. Name the file and line where the update should come from and why it did not come in this run (use the packet lines in the logs around the group join).
2. Fix it, in this order of preference:
   a. If the server already has a working way for a character to learn or go to another character's location that a normal or owner-level account may use (a group or social packet, or an existing owner chat command that moves you to a named character), use it in the companion and say which. Bot-only.
   b. Otherwise repair the server so that group members receive the member updates the live game sent (level, health, world, position) on join and on change, at a sensible rate. That is real parity work and is welcome: log it in `docs/reborn/SEMANTICS.md`, `CHANGELOG.md` and `parity.csv`. Then the companion uses those updates. Report line 1 must then say `SERVER TOO`.
   c. Whatever you choose, the companion must also re-check after arriving that the leader is really within 10 m (its own entity list), and take the leader's level from the freshest source (the leader's entity once in view beats stale group data), raising its own level again if the first value was wrong.
3. Keep every bound and log line from round 2. Add the missing ones for this stage: which source gave the leader's location, the values, and the distance after arrival.
4. The stand-in leader: nothing to change unless you find a fault; its wait and its clean failure worked.

## Limits (unchanged)
- This machine only: no `ssh`, no `scp`, no other host, virtual machine, hypervisor tool or container except the build container; no network scans. You cannot run against the game server.
- Stay inside this work folder; no recursive search or listing outside it, never `..` or a path above this folder in `find`, `ls`, `rg` or `grep`; do not look for other `AGENTS.md` files.
- No commit, no push, no merge, no deploy, no reviewer agents. Leave changes uncommitted.
- Build (only when `free -m` shows at least 2500 MB available; otherwise wait three minutes and look again):
  `docker run --rm --name nf-build-party --memory 3g --cpus 3 -v /mnt/user/appdata/nexusforever/wt/party:/src -v /mnt/cache/appdata/ai-tmp/nuget:/root/.nuget/packages -w /src mcr.microsoft.com/dotnet/sdk:10.0 dotnet build Source/NexusForever.slnx -c Release -nologo`
  0 errors required. No other container started or stopped.
- If a step would need anything outside this folder and the build container: report ACCESS-ONLY and stop.
- **Hard stop 22:05 tonight** (a test window closes at 22:45).

## Deliver
`specs/party3-notes.md` from the first minute; `specs/party3-report.md`, at most 25 lines. Line 1: `PARTY ROUND 3` then `BOT ONLY` or `SERVER TOO`, and the build result. Then: why no position and a stale level reached the companions (code and log lines); what you changed; what the next run's logs should show; what is unproven; files changed.
