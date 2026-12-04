# Party bots, first slice (Fable, Thu 2026-12-03 20:00). Work folder: this worktree (`wt/party`, branch `party` on main 87d6d5a3)

## Goal in one sentence
Brian plays WildStar alone on his own server; he wants two or three AI groupmates that join his group, follow him, fight what he fights and keep the group alive, so that content made for a group can be played as a group. The headless test bot in `Source/NexusForever.Bot` already logs in, moves, fights, levels and quests by itself: build the groupmate out of it.

Rule that shapes everything: **group content stays group content.** Never make a group mob weaker, never give solo credit for group content, never change loot or experience rules to help. The bots are ordinary characters on ordinary accounts that play by the same packets a client sends. Every approximation (anything a real player's client would do differently) is written into `docs/reborn/SEMANTICS.md` and `docs/reborn/CHANGELOG.md`, and the tracker `docs/reborn/parity.csv` gets a row or a note, in the style already used there.

## Part A: study first, written down (`specs/party-study.md`)
Read before you design, and write what you find with file and line:
1. Groups on the server: `Source/NexusForever.Server.GroupServer`, `NexusForever.Database.Group` and the group code in the world server. Which group packets exist and work (invite, accept, decline, leave, kick, promote, member position and health sync, ready check, loot rules)? How does kill credit, quest credit and experience reach group members today, and inside what range? What is missing or stubbed?
2. What a companion needs to know from the server and whether the bot already receives it: the leader's position and movement, the leader's current target, who is in combat with whom (threat or damage events), group members' health, deaths, zone changes and teleports of the leader.
3. What the bot can already do (movement on the ground and along paths, combat rotation, target choice, cheats it uses for level and teleport, resurrection), and what it cannot.
4. Healing and taunting: which class spells that heal an ally or draw aggro have working effects on this server today (name the Spell4 ids, the effect handlers, and whether an ally can be the target). If no ally heal works, say so plainly and name the smallest server work that would make one real class heal work; do not invent a fake heal.
5. Instances: can a group enter any dungeon or adventure on this server today? Just report; instance work is not part of this slice.
End the study with the design you chose and what you left out.

## Part B: build the first slice
### B1. Companion mode in the bot
A new run mode beside the existing ones (keep every existing mode and option working unchanged; the nightly test runs depend on them):
`companion --leader "<character name>" --role tank|healer|dps [--account-suffix N]` plus the connection options the other modes take. One process is one companion.
- **Join:** log in on its own bot account and character (create them the way the test bot does; same faction as the leader; a class that suits the role, chosen from what Part A found to work), set its level to the leader's level, come to the leader's zone and position by the cheat commands the test bot already uses, then get into the leader's group. Prefer the path that needs the least from Brian: the companion invites the leader and he accepts once; if the leader already leads a group, the companion asks to join or accepts an invite sent to it. Say which you built.
- **Follow:** stay within about 5 m behind the leader, stop inside 3 m, run when he runs, never stand in his way. Follow through teleports, mounts-as-speed (just keep up; if too far, more than 80 m or another zone, come by cheat teleport and log it), and zone changes. No falling through the world: use the same ground handling the test bot uses.
- **Fight:** fight only when the group fights. A companion attacks the leader's target once the leader has damaged it or been damaged by it, and anything that attacks a group member. It never pulls by itself, never attacks a neutral creature the leader has not engaged, never runs off after a fleeing mob beyond 40 m from the leader.
  - `tank`: stands on the target, uses what Part A found for holding aggro, picks the creature attacking the weakest group member first.
  - `healer`: stays 15 to 25 m from the fight, heals the group member with the lowest health percentage when anyone is under 80 percent, fights the leader's target otherwise. Only with real spells (Part A item 4). If none work yet, the healer role does damage and the report says so in its first line.
  - `dps`: the leader's target, lowest health first when the leader has none.
- **After a fight:** rest until health is back if the leader stands still, resurrect the way the test bot does and return to the leader after a death, accept a resurrection or wait for the group if that is what a client would do.
- **Loot and quests:** never roll need, never loot a corpse the leader has rights to before he does, pass on everything rollable. Do not accept, advance or hand in quests of its own.
- **Leave:** when the leader logs out, leaves the group, kicks it, or says a stop word in group chat (`stay` = stop following and hold position, `follow` = resume, `dismiss` = leave the group and log out), it obeys within a few seconds. On `dismiss` or leader logout the process exits 0.
- **Logging:** one line per state change (joined, following, engaged target X, healed Y for Z, died, returned, dismissed), to stdout and a log file like the other modes.

### B2. Summon from inside the game (server)
A chat command for the owner only (same permission level as the existing cheat commands Brian's account uses): `!party summon [tank] [healer] [dps]` (default: tank and healer) and `!party dismiss`.
- The world server starts one bot process per role with the leader's character name, and stops them on dismiss or when the leader logs out.
- Off unless switched on: config section `Realm:PartyBots` with `Enabled` (default false), `BotPath` (path of the bot's dll), `MaxBots` (default 3) and the connection values the bot needs; documented in `WorldServer.example.json`. With `Enabled` false the command answers that party bots are switched off. No secrets in the example file.
- The server never waits on those processes, never crashes if the dll is missing (it answers in chat), and never starts more than `MaxBots` per leader.

### B3. A test that needs no human
`bot/party-selftest.sh` in the main checkout is NOT yours to write (that folder is outside this work folder). Instead add a bot run mode or option that lets one bot act as a stand-in leader (`leader-standin`: logs in, stands at a given place in a starter zone, waits until N companions are in its group, kills K creatures of a given kind one after another, walks 60 m between kills, then says `dismiss`). With it a later run can prove join, follow, assist, heal and dismiss with three bot processes and no client. Describe the exact three commands in the report.

## Limits
- **This machine only.** No `ssh`, no `scp`, no other host, virtual machine, hypervisor tool or container except the one build container below; no network scans. The game server runs on another machine that is not yours: you cannot run or test against it, so everything is proven by reading and by the compiler, and the report must say so.
- Stay inside this work folder. No recursive search or listing outside it, never `..` or a path above this folder in `find`, `ls`, `rg` or `grep`, and do not look for other `AGENTS.md` files.
- No commit, no push, no merge, no deploy, no reviewer agents. Leave the changes uncommitted in this worktree.
- Nothing that touches accounts or characters other than the bots' own. No change to how existing bot modes behave.
- Keep the changes readable: the bot's new mode in its own file(s) where that is natural, not woven through `BotRunner.cs` more than needed.
- Build (only when `free -m` shows at least 4500 MB available; if not, wait five minutes and look again):
  `docker run --rm --name nf-build-party --memory 3g --cpus 3 -v /mnt/user/appdata/nexusforever/wt/party:/src -v /mnt/cache/appdata/ai-tmp/nuget:/root/.nuget/packages -w /src mcr.microsoft.com/dotnet/sdk:10.0 dotnet build Source/NexusForever.slnx -c Release -nologo`
  The build must end with 0 errors. Do not start any other container and do not stop any container other than `nf-build-party`.
- Ordinary errors are yours to fix and continue. Stop the task only if a step would need anything outside this folder and the build container: then report ACCESS-ONLY and stop; never look for another way.
- Hard stop: Friday 2026-12-04 03:00.

## Deliver
- `specs/party-study.md` (Part A), `specs/party-notes.md` from the first minute, `specs/party-report.md` (at most 50 lines).
- Report line 1: `PARTY BOTS` then `BUILT` or `PARTLY` or `NOT BUILT`, the build result line, and in plain words what Brian would see when he types `!party summon`. Then: what each role really does today (with the spell ids used), every approximation, everything not proven because no server was available, the three self-test commands, the config lines to switch it on, and the list of files changed.
