# Batch 17, round 2: the Part A data pull and the event rows (Fable, Fri 2026-12-04 23:35). Work folder: this worktree (`wt/b17`, branch `b17`, now rebased on main a83c41e3, commit 45af786b, builds with 0 errors)

Read `specs/b17-report.md` (your round 1), `specs/b17-spec.md` and the study. Round 1 left `-- TODO Part A:` lines in `data/events.sql` for objectives 978, 979, 218, 60 and 61. This round gets the data and fills them.

## Job
1. **Run the Part A pull on the gaming PC** with `tools/PublicEventDataPull/`. For this round only you may use `ssh tower-blender` and `scp` to the same name (Windows, cmd shell; PowerShell via `powershell -NoProfile -Command`). The PC has the server's own dotnet at `D:\NexusForever\tools\dotnet\dotnet.exe` (10.0), the client tables in the folder the live server uses (find the path in the live `WorldServer.json` under `D:\NexusForever\merge\Source\NexusForever.WorldServer\bin\Release\net10.0\`, read only; never print its password values), and the world database. Publish the tool on this machine (docker, name beginning `nf-build-b17b`, as round 1's build command), copy the published folder to `D:\NexusForever\bot\b17-pull\` (a new folder you may create; nothing else on the PC is written), run it there with output to `D:\NexusForever\bot\b17-pull\out\`, copy the JSON back to `specs/b17-partA/`. Database login: source `/mnt/user/appdata/_secrets/nexusforever-db.env` on this machine (never print, echo or log its values; pass them without putting them in a file on the PC or in your report). The session must only SELECT.
   - PC rules: no build on the PC. Do nothing on the PC while a process `WildStar64`, `victory` or `Blackwake` is running (check with `tasklist` first; if one is, wait and re-check every few minutes; if it is still running at 01:15, stop and report). No server restart, no config change, no kill of any process, nothing under `D:\BlackwakeReconstruction`, `D:\VIctory-build`, `D:\victory`. Never touch the user's desktop session.
2. **Fill `data/events.sql`** from that evidence: for each TODO objective choose positions, spawn counts and respawn seconds from the real spawns around the event locations (prefer where the same creature kinds already stand; for event 245 the two Purifiers inside the control room; for 49 the Stumpkin and Rockgnasher areas). Stalagmight (61) stays group content: give it one spawn at its location only if the evidence shows where it stood, otherwise leave the objective open with no unit and say so. Every value is ours: mark it invented in `SEMANTICS.md` with the evidence it leans on. No TODO line may remain unless you explain why.
3. Rebuild (0 errors), re-run the migration + `data/events.sql` against a throwaway MySQL (`nf-b17b-` name, `--rm`, 1 GB) to prove the SQL loads, re-run `tools/OpenWorldEventRunnerChecks`.
4. Write the exact acceptance run for the parent: the bot command lines (zone, `--events 1`, level, minutes) for events 245 and 49 and the log lines that mean pass.

## Hard rules
- **Time:** hard stop Saturday 2026-12-05 01:30.
- Hosts: this machine and `tower-blender` under the rules above. No other host, no network scans.
- **Containers:** only ones you start yourself with names beginning `nf-build-b17b` or `nf-b17b-`. Never stop, kill, restart or remove any other container, never kill by image name.
- **Files here:** only inside this worktree. No recursive search outside `/mnt/user/appdata/nexusforever`. Scratch under `specs/b17-work/`, not `/tmp`.
- **Git:** no commit, no push, no merge, no branch change. No deploy, no bot run.
- Never put a real person's name in code, comments or docs.
- If a step needs anything outside these rules: write ACCESS-ONLY and the reason in the report and stop.

## Deliver
`specs/b17b-report.md`, at most 40 lines. Line 1: `BATCH 17 DATA` then `FILLED` or `PARTLY` and why. Then: what the pull returned (files, row counts), the rows written per objective with the evidence, anything left open, build and SQL load proof, the acceptance run for the parent, anything to decide.
