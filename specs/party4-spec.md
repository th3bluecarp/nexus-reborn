# Party bots, round 4: let the stand-in leader type the summon command (Fable, Thu 2026-12-03 22:27). Work folder: this worktree

State: main = af0559e8 is live on the test server with `Realm:PartyBots:Enabled=true`. The three-process self-test passed (logs `specs/party-run4-PASS/`). What nobody has proven is the in-game command path: a player types `!party summon`, the WORLD SERVER starts the companion processes, they join. No human client is available tonight, so the stand-in leader must do the typing.

## Change (bot only, small)
`leader-standin` gets one new option: `--summon-command 1`. With it the stand-in, once it stands at its place, sends the chat command `!party summon` exactly as the test bot sends its other `!` commands, logs the server's chat answer lines, and then waits for the companions the same way as today (the companions are now started by the server, not by me). At the end, after the kills, it sends `!party dismiss`, logs the answer, waits up to 20 s for the group to shrink to itself and logs the group size, then ends. Without the option nothing changes.
- Log lines to add: `summon command sent`, every server chat line received in the 15 s after it, `dismiss command sent`, the answer, and `group after dismiss: size N`.
- If the server answers that party bots are switched off or the dll is missing, end at once with a FAIL line that quotes the answer.
- Update the usage text. No other behaviour change, no server change.

## Limits (unchanged from earlier rounds)
This machine only; no `ssh`, no `scp`, no other host, virtual machine, hypervisor tool or container except the build container; no network scans. Stay inside this work folder; no recursive search or listing outside it, never `..` or a path above this folder in `find`, `ls`, `rg` or `grep`; do not look for other `AGENTS.md` files. No commit, push, merge, deploy or reviewer agents. Build only the bot project to save time (only when `free -m` shows at least 2500 MB available):
`docker run --rm --name nf-build-party --memory 3g --cpus 3 -v /mnt/user/appdata/nexusforever/wt/party:/src -v /mnt/cache/appdata/ai-tmp/nuget:/root/.nuget/packages -w /src mcr.microsoft.com/dotnet/sdk:10.0 dotnet build Source/NexusForever.Bot/NexusForever.Bot.csproj -c Release -nologo`
0 errors required. If a step would need anything outside this folder and the build container: report ACCESS-ONLY and stop.
**Hard stop 22:42 tonight.** Keep it minimal.

## Deliver
`specs/party4-report.md`, at most 12 lines: line 1 `PARTY ROUND 4` then `BUILT` or `NOT BUILT` and the build result; the exact command line for the test; files changed.
