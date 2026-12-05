BATCH 17 BUILT — code, migration, extractor and bot support complete; runtime unit rows and live evidence await Part A.

Built
- Server: `Game/PublicEvent/OpenWorldEventRunner*`, stage/kill/status hooks, killer-team objective credit, timed bonus activation, runtime unit spawn/cleanup/respawn, and compatibility bypass for switch-off/no rows/owned scripts.
- World DB: `PublicEventStageModel`, `PublicEventObjectiveUnitModel`, `WorldContext`/`WorldDatabase` loader, and migration `20261205061920_PublicEventRunner`.
- Data: `data/events.sql` has invented stage order (documented) plus Tower-supported objective counts and creature ids; no unknown unit row is executable.
- Part A: `tools/PublicEventDataPull/` reads current `.tbl` files and a read-only world-DB session, then writes the requested JSON set to one folder.
- Bot: public-event start/objective update/objective status/end decoding and logging; zone `--events 1` walks to all startable level-fitting events after quests, works visible kill/activation objectives for <=8 minutes each, and reports per-event evidence.
- Proof utility: `tools/OpenWorldEventRunnerChecks/`; docs/config: `SEMANTICS.md`, `CHANGELOG.md`, `parity.csv`, `WorldServer.example.json`.

Build
- Exact requested Docker build: succeeded, 350 warnings, 0 errors.
- Warnings are package vulnerability advisories plus compiler warnings; no build error remains.

Migration proof
- Applied the complete EF history through `20261205061920_PublicEventRunner` to `nf-b17-mysql-proof2` (MySQL 8, `--rm`, 1 GiB).
- Verified both tables and every column in `information_schema`; the unit key supports multiple positions, count/respawn are required with no guessed defaults, and the latest history row was the new migration.
- Stopped it and confirmed the `--rm` container was removed.

Runner proof
- `dotnet run --project tools/OpenWorldEventRunnerChecks/OpenWorldEventRunnerChecks.csproj -c Release`: 10/10 passed.
- Proven by focused pure-rule checks: next-stage selection for 1->2->3/end, active-only pre-finish credit eligibility, and attach bypass for switch off/no rows/owned script.
- Proven by build: packet parsers, bot option/report plumbing, EF mappings/migration, loader and Part A tool compile in the solution.
- Waiting for Part A + server/bot run: actual spawns, packet sequence, 245 completion/restart, 49 progression/quest offer, no-row event observation and zero-error server log.

TODO Part A values
- 978/21009 and 979/21571: x/y/z, spawn count and respawn seconds.
- 218/22287: x/y/z, spawn count and respawn seconds (objective target 15 is known).
- 60/21809: x/y/z, spawn count and respawn seconds (objective target 50 is known).
- 61/18628: x/y/z, spawn count and respawn seconds (Stalagmight remains group content).

Part A command (PowerShell, replace only the three bracketed environment values)
`dotnet run --project tools/PublicEventDataPull/PublicEventDataPull.csproj -c Release -- --tables "<PC-TBL-FOLDER>" --world "<READ-ONLY-WORLD-CONNECTION-STRING>" --output "<EMPTY-B17-OUTPUT-FOLDER>"`

Parent decisions
- Use Part A spawn evidence to choose the invented positions/spawn counts/respawn intervals, fill the TODOs as explicit unit INSERTs, then run the bot acceptance cases.
- Keep the pre-existing untracked `specs/b17-handoff.pid` out of the parent commit.
- No data pull, live config change, bot run, deploy, commit or push was performed.
