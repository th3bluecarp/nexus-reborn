# Party bots, round 2: fix what the first live run showed (Fable, Thu 2026-12-03 21:05). Work folder: this worktree

Round 1 (`specs/party-spec.md`, your report `specs/party-report.md`) is committed as 14b41cf9 and was deployed to the test server. I ran the three-process self-test against it. The logs of that run are in `specs/party-run1/` (`leader.log`, `tank.log`, `healer.log`; times are UTC; the processes were started at 04:44:51, 04:45:16 and 04:45:24 and were killed from outside at 05:01, so the logs end without a final line).

## What the run showed
1. **Leader stand-in** (character "Party Lead"; a one-word name was refused by character creation with result 2, a two-word name works: say in the usage text that a name needs two words): logged in, level 1 to 5 confirmed, logged `leader stand-in waiting for 2 companion(s)`, then went on to fight ALONE: `leader stand-in engaged 112 (1/2)`, fight of 65 s that left it at 235/1600, `engaged 113 (2/2)`, then `bot death` and nothing more for ten minutes. So (a) it stopped waiting although no companion was with it, or it counted group members that were not there; (b) after its death it hung instead of ending.
2. **Tank companion** (Bot 2041's peer): logged `join requested: Party Lead`, then `accepted companion join request from Bot 2041`, then a second `path initialise`, then no INFO line at all for 15 minutes. Its entity lines show it still at the character start position (about 29, -854, -560), not at the leader's place (5056, -712, -5789, world 426). It never logged joined, following or engaged.
3. **Healer companion:** `join requested: Party Lead`, a second `path initialise`, then silence, same as the tank.
4. Nobody logged a level raise for the companions, a teleport to the leader, a group formed line, or any follow movement.

## Your job
Find from the three logs and the code why the companions stalled after the join request and why the stand-in leader left its wait, fix it, and make every stage visible and bounded. Read the packet lines around the last INFO lines of each log (opcodes are logged with direction and size) before you theorise.
- **Join:** the stand-in leader must answer a join request the way Brian's client would after he clicks accept (it is a bot: it accepts requests from characters whose account email matches the party bot pattern, and logs it). Work out from the server's group code which packets really flow for "X asks to join Y who has no group" and for the second companion, and make both ends follow them. If the tank accepted the healer's request before the leader was in any group, decide whether that is right and fix the order so that all three end in ONE group whose members list contains the leader.
- **Arrive:** a companion must reach the leader's world and position (level first, then the cheat teleport, wait for the world entry to finish, confirm own position within 10 m of the leader) BEFORE it reports ready. Log each step with the numbers.
- **Stand-in leader:** counts only companions that are group members AND within 30 m, waits up to 180 s, and ends with a clear FAIL line and a nonzero exit if they never arrive. It never starts a fight before that.
- **No silent hangs anywhere:** every wait in companion and leader-standin mode has a time limit and a log line when it expires. A companion that has not joined and arrived within 240 s ends nonzero with the reason. After the leader's death, the stand-in resurrects as the test bot does and carries on, or ends with a clear line. When the leader disappears (logout, process killed), companions end within 30 s. A whole stand-in run that lasts longer than `--max-minutes` (default 12) ends nonzero.
- **Heartbeat line:** in companion mode one INFO line every 15 s while idle or following: state, distance to leader, group size, own health. This is what makes a stall readable next time.
- Keep everything from round 1 that the run did not contradict. Do not weaken any rule from round 1 (group content stays group content; no pulling; no quests; pass on loot). Update `docs/reborn/SEMANTICS.md`, `CHANGELOG.md` and `parity.csv` only where behaviour changed.
- Prefer fixes in the bot (`Source/NexusForever.Bot`): a bot-only change can go to the test server in minutes. If the cause is on the server side (group handling in the world or group server), fix it there too, and say clearly in the first lines of the report that a full server deploy is needed.

## Limits (unchanged from round 1)
- This machine only: no `ssh`, no `scp`, no other host, virtual machine, hypervisor tool or container except the build container; no network scans. You cannot run against the game server; say what stays unproven.
- Stay inside this work folder; no recursive search or listing outside it, never `..` or a path above this folder in `find`, `ls`, `rg` or `grep`; do not look for other `AGENTS.md` files.
- No commit, no push, no merge, no deploy, no reviewer agents. Leave changes uncommitted.
- Build (only when `free -m` shows at least 3000 MB available; otherwise wait three minutes and look again):
  `docker run --rm --name nf-build-party --memory 3g --cpus 3 -v /mnt/user/appdata/nexusforever/wt/party:/src -v /mnt/cache/appdata/ai-tmp/nuget:/root/.nuget/packages -w /src mcr.microsoft.com/dotnet/sdk:10.0 dotnet build Source/NexusForever.slnx -c Release -nologo`
  0 errors required. No other container started or stopped.
- Ordinary errors are yours to fix. If a step would need anything outside this folder and the build container: report ACCESS-ONLY and stop.
- **Hard stop 22:10 tonight.** A test window closes at 22:45; a fix that arrives later waits a day. If you are not sure of the cause by 21:50, ship the logging, the time limits and your best-supported fix, and say which is which.

## Deliver
`specs/party2-notes.md` from the first minute; `specs/party2-report.md`, at most 30 lines. Line 1: `PARTY ROUND 2` then `BOT ONLY` or `SERVER TOO`, and the build result. Then: the cause of each of the four observations with the log lines (file and line number) and code lines that show it; what you changed; what the next run's logs should show at each stage if the fix is right; what is still unproven; files changed.
