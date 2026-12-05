BATCH 17 EVENTS — PROVEN
Event 245 PASS: `public event 245 started`; 978 `Succeeded data=1`, 979 Active then Succeeded, 980 Active then Succeeded; `ended reason=Success elapsed=112297ms` (<300000).
Event 245 restart PASS: a fresh `public event 245 started` after five full minutes; second run also exited 0/PASS.
Event 245 evidence: `bot/runs/20261205-001957-events/` and `bot/runs/20261205-002736-events/`.
Event 49 PASS: 218 `Succeeded data=15 dynamicMax=15`; 60 Active then `Succeeded data=50 dynamicMax=50`; 61 `Active data=0` and `left active: group content creatures [18628] (5-player difficulty)`.
Event 49 report: PASS, `solo stages complete; objective 61 left active as 5-player group content [18628]`; evidence `bot/runs/20261205-003553-events/`.
Control 169 PASS: no stage rows; for five minutes it stayed at legacy 4997 Active and 506/507/4998 Inactive, with no objective update, runner stage, or runtime-unit behavior.
Control evidence: `bot/runs/20261205-005432-events/`; observation ended intentionally; `WorldServer.log` remained 0 errors.
Deploy 1, 2026-12-04 23:56-2026-12-05 00:00: b17 9b3a5ddf; build 0 errors; migration `20261205061920_PublicEventRunner` applied; all logs 0 errors; world listening.
Deploy 2, 00:08-00:11: b17 127cbf3e; build 0 errors; all logs 0 errors; world listening.
Final deploy 3, 01:02-01:05: main a83c41e3; build 0 errors; all ten logs 0 errors; world listening; 9 processes.
SQL load: sourced `_secrets/nexusforever-db.env` without displaying/storing values; connection passed on stdin to guarded `tools/apply-events.ps1`; PC table backup then idempotent `data/events.sql` load.
SQL proof: initial backup `events-before-b17-20261205-0001.sql`; target rows 0/0 -> 6 stages/19 units; retune backup `...-0018.sql`; 6/19 -> 6/19; startup-only rows activated by graceful guarded restarts.
Fix 127cbf3e: focused `--event` skips the full zone quest/path phases; the first 20-minute acceptance was otherwise consumed before reaching 245.
Fix d5b1ac38: focused event runs cross worlds with the existing bot teleport helper; fresh characters start in world 3460 while both events are in world 51.
Fix 23d99422: 245 uses hostile difficulty-4 Eldan Purifiers 18347/18425; exact Mark I/II 21009/21571 are `FriendlyToAll` and live casts dealt no damage.
Fix 73557921: focused high-count events receive up to 40 minutes inside `--max-minutes`; ordinary multi-event zone runs retain the eight-minute/event cap.
Fix ec9fc51d: corrected live CHANGELOG status, added restart `deploying.flag` coordination, and made backup names second-unique after independent review.
Validation: final full solution build 350 warnings/0 errors; OpenWorldEventRunner checks 10/10; independent review and focused re-review passed with no unresolved material finding.
Owner view on b17: 245 kills two Purifiers then uses the panel and succeeds; 49 completes 15 Stumpkins and 50 Rockgnashers, then leaves the real 5-player Stalagmight stage.
Final owner view: server runs exactly main a83c41e3; loaded event rows remain in the world database but main ignores both runner tables, so they cause no new event behavior.
Left: no event defect known; event 49's optional ten-minute bonus failed during the 17m50s solo acceptance and was not a pass criterion.
