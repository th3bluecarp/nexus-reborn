# Party bots, round 6: second run with a real player (Fable, Fri 2026-12-04 23:25). Work folder: this worktree (`wt/party`, branch `party` = main 3b642069)

The player summoned a tank and a healer in the live game at 22:13 local (06:13 UTC) with a real client. Logs of both companions: `specs/party-live2/` (UTC). Read `specs/party5-spec.md`, `party5-report.md` and `party5-notes.md` first for what round 5 changed.

His words: "The bot is better, it stays on the ground and follows but still is teleporting every few feet to move, not sure if you can fix that. The tank, it pops up a window saying choose something to mentor, I click the name then the button and the tank disconnects."

## What to find and fix
**A. Movement still looks like teleporting every few feet.** Staying on the ground and following now work. On his screen the companion moves in short jumps, not a run. Work out from the companion's own movement log lines and from the code what the real client would receive: how often the bot sends movement, whether each send is a bare position (which a client shows as a snap) or carries velocity/move/state so the client animates between sends, whether time stamps advance correctly, and whether the server relays the bot's commands unchanged. Compare with how the server relays a real client's movement (the entity command set). Fix so a real client sees continuous running: correct command set, a sensible send rate, velocity and facing consistent with the step. If ground truth from a real client's relayed commands is needed and is not in these logs, say exactly which option to switch on for the next live run (`--dump-entity-commands` / `Realm:PartyBots:DumpLeaderEntityCommands`) and still ship your best fix now.

**B. Mentor window, then the tank disconnects.** When the tank joins, the player gets a window asking him to choose someone to mentor. He picks the name, presses the button, and the tank drops. Find in the tank's log what the server sent around the join and what arrived just before the tank ended (packet opcodes are logged; map them to names in the network code). Find why a mentor prompt is raised at all (the companion's level against the leader's? a group flag the bot sets? a server rule on join?). Wanted result: no mentor prompt for a party bot, and if a mentor request does reach a companion it must never end the companion: handle or ignore it and stay in the group. Fix on the side where the fault is; if the server must change, say SERVER TOO.

**C. Healer ended after about 37 seconds.** Its log stops at 06:13:48 without a FAIL line and the tank then reports `group-size=2`. Find out why it ended (crash, clean leave, kicked, killed by the server's process handling) and fix it. Every way a companion ends must leave a last log line that says why.

## Proof tonight
- Build with 0 errors: `docker run --rm --name nf-build-party6 --memory 3g --cpus 3 -v /mnt/user/appdata/nexusforever/wt/party:/src -v /mnt/cache/appdata/ai-tmp/nuget:/root/.nuget/packages -w /src mcr.microsoft.com/dotnet/sdk:10.0 dotnet build Source/NexusForever.slnx -c Release -nologo`
- Unit or replay proof where the code allows (for example feed the logged packet bytes of the mentor exchange to the handler). Say plainly what is proven and what only the next live run can show.

## Hard rules
- **Time:** hard stop Saturday 2026-12-05 01:30.
- **This machine only.** No `ssh`, no `scp`, no other host, no network scans. No deploy, no bot run against the live server, no config change on the PC.
- **Containers:** only ones you start yourself with a name beginning `nf-build-party6`. Never stop, kill, restart or remove any other container (another build `nf-build-b17` may be running: leave it alone), never kill by image name.
- **Files:** only inside this worktree. No recursive search outside `/mnt/user/appdata/nexusforever`. Scratch under `specs/party6-work/`, not `/tmp`.
- **Git:** no commit, no push, no merge, no branch change.
- Never put a real person's name in code, comments or docs (the character name in logs is fine to read, not to copy into code).
- If a step needs anything outside these rules: write ACCESS-ONLY and the reason in the report and stop.

## Deliver
`specs/party6-report.md`, at most 45 lines. Line 1: `PARTY 6` then `BUILT` or `PARTLY`, and `SERVER TOO` if server code changed. Then per item A, B, C: cause found (with the log lines that show it), the fix (files), what is proven and how, what the next live run must show. Then build result and anything the parent must decide.
