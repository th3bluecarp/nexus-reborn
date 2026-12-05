# Batch 17: open world public events, first slice (Fable, Fri 2026-12-04 22:20). Work folder: this worktree (`wt/b17`, branch `b17` on main 3b642069)

Read first: `specs/b17-public-events-study.md` (the study and spec draft; sections 3 and 4 are the plan), then `SEMANTICS.md`, `CHANGELOG.md` and the code under `Source/NexusForever.Game/PublicEvent/`.

## Build tonight (code only, no data pull, no deploy)
The data pull on the PC (study Part A) is NOT yours and has not been done. Build everything that does not depend on it, and make the data a file that can be filled in afterwards.

1. **Part B, server:** `OpenWorldEventRunner` (stages from data, event creatures from data, kill credit, one alternative per stage, bonus objective with a failure time), world tables `public_event_stage` and `public_event_objective_unit` with an EF migration, loader, switch `Realm:OpenWorldEventRunner` (default true; off, or an event with no rows, must behave exactly as today). Follow how batch 12 did its migration.
2. **`data/events.sql`:** the rows for events 245 and 49 with what the tables on Tower already give (`/mnt/user/appdata/nexusforever/tbl-json/`, read-only; the world database dump under `/mnt/user/appdata/nexusforever/db-backup/` is read-only too, do not load it into any server). Every value you could NOT get from Tower (creature ids, positions, counts) goes in as a clearly marked `-- TODO Part A:` line, never a guess written as fact.
3. **Part A tool:** a small read-only console (or script for the server's own `GameTableManager`) that the parent can run later on the PC to pull exactly the rows the study lists in Part A, writing JSON files to one output folder. Build it, do not run it against the PC. Write the exact command line in the report.
4. **Part C, test bot:** parse the public event start, objective update, objective status and end packets, log them, and the run option `--events 1` as drafted.
5. `SEMANTICS.md` (per event, marked invented), `CHANGELOG.md` (not "deployed"), `parity.csv`, `WorldServer.example.json`.

## Proof you can give tonight
- Build: `docker run --rm --name nf-build-b17 --memory 3g --cpus 3 -v /mnt/user/appdata/nexusforever/wt/b17:/src -v /mnt/cache/appdata/ai-tmp/nuget:/root/.nuget/packages -w /src mcr.microsoft.com/dotnet/sdk:10.0 dotnet build Source/NexusForever.slnx -c Release -nologo` ends with 0 errors.
- The migration applied to a throwaway MySQL container you start yourself (name beginning `nf-b17-`, `--rm`, `--memory 1g`), as batch 12 did, then that container removed.
- Unit-level proof of the runner where the code allows it (stage order, kill credit, switch off = no change). Say plainly what is proven and what waits for the data and a bot run.

## Hard rules
- **Time:** hard stop Saturday 2026-12-05 01:30. If you are not done, leave the tree building and write what is left.
- **This machine only.** No `ssh`, no `scp`, no request to any other host, no network scans. The desktop PC and its live server are not yours tonight: no deploy, no bot run, no config change there.
- **Containers:** only ones you start yourself by a name beginning `nf-build-b17` or `nf-b17-`. Never stop, restart, kill or remove any other container, and never kill by image name.
- **Files:** work only inside this worktree, plus read-only on the two folders named above. No recursive search outside `/mnt/user/appdata/nexusforever`. Scratch files under `specs/b17-work/`, not `/tmp`.
- **Git:** no commit, no push, no merge, no branch change. The parent commits.
- Never put a real person's name in code, comments or docs.
- Ordinary errors are yours to fix. If a step needs anything outside these rules, write ACCESS-ONLY and the reason in the report and stop.

## Deliver
`specs/b17-report.md`, at most 50 lines. Line 1: `BATCH 17` then `BUILT` or `PARTLY` and why. Then: what was built (files), build result (warnings, errors), migration proof, what is proven and how, the list of `TODO Part A` values still needed, the exact Part A tool command, anything the parent must decide.
