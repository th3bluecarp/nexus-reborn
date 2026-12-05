BATCH 18 EVENTS — PROVEN
Algoroc game-table inventory (top-level type-0 events, ordered by minimum level): 262, 263, 264, 49, 245, 169; no script-owned event exists.
Event 262 (level 0 Hidden Mine): DEAD at start -> NEW PROVEN; objective 1020 `Succeeded 1/0`; `public event 262 ended reason=Success elapsed=53706ms`.
Event 262 evidence: `bot/runs/20261205-114951-events/` (`262.out`, `b18-262.json`, `worldserver-262.txt`); bot exit 0, world errors 0.
Event 263 (level 0 Hidden Mine): DEAD at start -> NEW PROVEN; objective 1021 `Succeeded 1/0`; `public event 263 ended reason=Success elapsed=56700ms`.
Event 263 evidence: `bot/runs/20261205-114951-events/` (`263.out`, `b18-263.json`, `worldserver-263.txt`); bot exit 0, world errors 0.
Event 264 (level 0 Hidden Mine): DEAD at start -> NEW PROVEN; objective 1022 `Succeeded 1/0`; `public event 264 ended reason=Success elapsed=136804ms`.
Event 264 evidence: `bot/runs/20261205-114951-events/` (`264.out`, `b18-264.json`, `worldserver-264.txt`); bot exit 0, world errors 0.
Event 49 (level 4 Pikefall Expedition): ALREADY PLAYABLE (Batch 17), CONTROL PASS; 218 `Succeeded 15/15`, 60 `Succeeded 50/50`, 61 left Active as five-player content; exit 0/world errors 0.
Event 245 (level 7 Security Avatar Shutdown): ALREADY PLAYABLE (Batch 17), CONTROL PASS; 978/979/980 each `Succeeded 1/1`; server end Success; exit 0/world errors 0.
Control evidence: `bot/runs/20261205-114951-events/` (`49.*`, `245.*`, `worldserver-49.txt`, `worldserver-245.txt`).
Event 169 (level 47 Kraggar the Earth-Render [GROUP 20+]): DEAD/LEFT; legacy objectives exist but no stage/unit rows or owned script; not deployed.
Approximation: lost Hidden Mine interiors are staged outdoors at the nearest evidenced surface entities above locations 29370/29371/29372; server starter and bot share those anchors.
Approximation: each zero-count Exterminate objective gets the minimum playable boundary: one evidenced hostile Algoroc solo representative, six metres from its anchor, with no respawn; the final configured death supplies one completion credit.
Rejected acceptance retained in the evidence folder: first 262 invocation omitted `--level 18` and exposed an invented five-mob simultaneous pull; rows were reduced 5 -> 1 per event and re-reviewed.
Pre-fix 264 passed but `prefx-worldserver-264.txt` caught one CC removal NRE; reviewed fix retains the original spell target for cleanup; final 264 and controls have zero errors.
Deploy 1, 11:43-11:46: b18 75fc1459; build 0 errors, world listening, nine processes, all logs 0 errors (code before row load).
Deploy 2, 11:46-11:49: b18 75fc1459 after row load; build 0 errors, world listening, nine processes, all logs 0 errors.
Deploy 3, 11:53-11:56: b18 d2389f57 after solo-population retune; build 0 errors, world listening, nine processes, all logs 0 errors.
Deploy 4, 12:08-12:11: b18 8baf55dc after spell cleanup fix; build 0 errors, world listening, nine processes, all logs 0 errors.
SQL: extra backups `events-before-b18-20261205-114642.sql` and `...-115348.sql`; target rows 6/19 -> 9/34 -> 9/22; startup cache activated by guarded restarts.
Validation: final Docker full solution build 185 warnings/0 errors; focused checks 17/17; SQL twice-load proof 9 stages/22 units; independent review and focused re-reviews have no unresolved finding.
Final live state: b18 commit 8baf55dc, event rows 9/22, world port listening; whole current `WorldServer.log` has 0 error/exception/fatal matches (`final-worldserver.txt`).
Left: only event 169 remains dead; its multi-objective group-20 behavior is unsupported by the surviving data. No known defect remains in the five deployed events.
