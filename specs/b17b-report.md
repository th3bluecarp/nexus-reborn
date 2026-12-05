BATCH 17 DATA FILLED — all five Part A objectives now have evidence-backed invented unit rows; no TODO remains.

Part A pull
- Published `tools/PublicEventDataPull` in `nf-build-b17b-publish`, copied it to the authorized PC folder, and ran it with the live table path plus a read-only world-DB session.
- Tool result: 462 named creatures, 83 target groups, 189 nearby world spawns; it reported that no database writes were issued.
- `specs/b17-partA/`: Creature2-matches 462, PublicEventObjectiveState 1, PublicEventRewardModifier 6, PublicEventTeam 13, PublicEventUnitPropertyModifier 0, Quest2-5284 1, TargetGroup 83, WorldLocation2 11, WorldSpawns 189.

Rows written in `data/events.sql`
- 978/21009 and 979/21571: one Purifier each, respawn 0, 3 m beside Security Avatar entities 2667/2668 in the two interior holdouts.
- 980/22115: one event-scoped Avatar Control Panel at 5036/-1222.1/-4218, respawn 0; group 4267/global panel X/Z plus evidenced floor height (the global Y=-796 is wrong/out of range).
- 218/22287: 5 one-unit Stumpkin rows, respawn 60, 3 m beside real vegetation/tree nodes around location 16309; no standing event-only Stumpkin was found.
- 60/21809: 10 one-unit Rockgnasher rows, respawn 60, 3 m beside real Grimstones around location 16309; no standing event-only Rockgnasher was found.
- 61/18628: 1 Stalagmight at exact real entity 1134 position 2883.34/-967.185/-3906.28, respawn 0; remains group content.
- Counts/positions/intervals are explicitly Invented in `docs/reborn/SEMANTICS.md`; 60 seconds is the server's normal open-world respawn cadence.
- Nothing left open. Parent may retune the invented 5/10 population only if live bot timing or playability shows a problem.

Proof
- Solution Docker build: 351 warnings, 0 errors; acceptance CLI parsed `--event 245 --level 18` and reached the expected missing-connection guard.
- Fresh MySQL 8 `nf-b17b-mysql-proof2` (`--rm`, 1 GiB): full history through `20261205061920_PublicEventRunner`; `events.sql` loaded 6 stage rows and unit rows/spawn totals 978=1/1, 979=1/1, 980=1/1, 218=5/5, 60=10/10, 61=1/1; container stopped and removed.
- `tools/OpenWorldEventRunnerChecks`: 10/10 passed.

Parent acceptance run (Tower shell; each line sources and substitutes the approved secrets before Windows `cmd.exe`; zone 13 is the proven Algoroc quest path)
- 245: `. /mnt/user/appdata/_secrets/nexusforever-db.env; ssh tower-blender "set DOTNET_ROOT=D:\NexusForever\tools\dotnet&& D:\NexusForever\tools\dotnet\dotnet.exe D:\NexusForever\merge\Source\NexusForever.Bot\bin\Release\net10.0\NexusForever.Bot.dll run --zone 13 --faction exile --path soldier --paths 0 --events 1 --event 245 --level 18 --max-minutes 150 --sts 127.0.0.1:6600 --password \"$NF_BOT_PASSWORD\" --auth 127.0.0.1:23115 --world 127.0.0.1:24000 --db \"$NF_DB\" --tables D:\NexusForever\data\tbl --email bot@nexus.local --report D:\NexusForever\bot\b17-245.json --log D:\NexusForever\bot\b17-245.log"`; repeat after 5 minutes.
- 245 pass: `public event 245 started`; ordered status logs 978 Succeeded, 979 Active/Succeeded, 980 Active/Succeeded; `public event 245 ended reason=Success elapsed=<under 300000>ms`; second run logs another start.
- 49: `. /mnt/user/appdata/_secrets/nexusforever-db.env; ssh tower-blender "set DOTNET_ROOT=D:\NexusForever\tools\dotnet&& D:\NexusForever\tools\dotnet\dotnet.exe D:\NexusForever\merge\Source\NexusForever.Bot\bin\Release\net10.0\NexusForever.Bot.dll run --zone 13 --faction exile --path soldier --paths 0 --events 1 --event 49 --level 18 --max-minutes 150 --sts 127.0.0.1:6600 --password \"$NF_BOT_PASSWORD\" --auth 127.0.0.1:23115 --world 127.0.0.1:24000 --db \"$NF_DB\" --tables D:\NexusForever\data\tbl --email bot@nexus.local --report D:\NexusForever\bot\b17-49.json --log D:\NexusForever\bot\b17-49.log"`.
- 49 pass: updates reach `218 ... data=15 dynamicMax=15`, then 60 Active and `data=50 dynamicMax=50`, then `61:Active data=0` and `objective 61 left active: group content creatures [18628] (5-player difficulty)`; report says solo stages complete/PASS.
- While 49 is running, confirm quest 5284 is offered with the real client; the event bot does not emit a distinct quest-offer log.
- Also require zero new world-server errors; no deploy, restart, bot run, commit, push or config change was performed.
