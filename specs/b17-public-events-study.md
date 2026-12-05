# Algoroc public events: study and spec draft for batch 17 (2026-12-03, written with batch 16, no code)

Sources read: `tbl-json/PublicEvent.json` (642 rows), `tbl-json/PublicEventObjective.json` (3,703 rows), `tbl-json/text.json`, the server code under `Source/NexusForever.Game/PublicEvent/` on branch b16, `specs/algoroc-gap-study-1129.md`. Both event dumps have no string column, so the column shift of the PC dump tool (floats read one column late after a string) does not touch them; the values check out (failure times of 300,000 and 600,000 ms, world 51, text ids that resolve to the right names). Tables that are NOT on Tower are listed at the end.

## 1. What the client tables hold

**All zones.** 224 events of type 0 (world event), 279 of type 11 (sub event, 152 with a parent), 89 live events, the rest instances. 100 type 0 events have a world location and no parent: these are the ones `OpenWorldEventStarter` starts. They carry 620 objectives:

| objective type | count | moves on the server today |
|---|---:|---|
| Script (5), ScriptWithoutCount (9), ScriptWithoutMax (25) | 229 | no: only a script could move them and no open world event has one |
| TimedWin (13) | 69 | yes (the objective's own timer) |
| KillTargetGroup (0) | 59 | yes (`UnitEntity.GenerateRewards`) |
| Exterminate (20) | 55 | no |
| KillEventObjectiveUnit (8), KillEventUnit (1), the three cluster kinds (14 to 16) | 74 | KillTargetGroup cluster no; the event unit kinds no (the unit lists were in the lost scripts) |
| ActivateTargetGroup (3) and its checklist (4) | 53 | yes (`WorldEntity` activation) |
| DefendObjectiveUnit (12) | 21 | no |
| InteractDepot (7), type 28 (not in our enum, depot hand-in by its texts) | 25 | no |
| Turnstile (19), ParticipantsInTriggerVolume (6) | 24 | yes, where the trigger entities exist |
| TalkTo (17) | 8 | no |

- Category: 580 main, 33 bonus (1), 7 other. The server already ends an event as won when every main objective of a team has succeeded (`PublicEventTeam.RequiredObjectivesCompleted`, `PublicEvent.UpdateObjective`).
- Flag bit 0x1 (InitialObjective, known): 37 events have it on every main objective, 53 on some, 8 on none. `DisplayOrder` is 0 on every row and only 3 objectives name a parent, so **the order of the later stages is not in the tables**. It was in the scripts.
- Flag bit 0x80 (DynamicObjective, known): 73 objectives, almost all Script and depot kinds: their target count was set by the script when the stage started.
- Unknown flag bits with enough rows to guess from: 0x4 (171 rows, 26 of the 33 bonus objectives and most ScriptWithoutCount rows: reads like "does not block the event"), 0x200 (70 rows, 50 of them ScriptWithoutCount), 0x10, 0x400, 0x1000, 0x2000 (kill and exterminate kinds). None is needed for the first slice; do not act on the guesses.
- 30 of the 100 events have a failure time, 36 have event flag 256, 36 ask for level 45 or more.

**Algoroc.**

| event | level, time limit | objectives (id, type, count, flags) | reading |
|---|---|---|---|
| 49 Pikefall Expedition, Demonclaw Pass | 4, none, flag 256 | 59 "Return supplies to expedition depots" (type 28, 15, dynamic); 218 "Kill Demonroot Stumpkin" (KillEventObjectiveUnit, 15, dynamic); 60 "Deploy mining drills or kill Rockgnasher Canimid" (Script, 50, dynamic); 61 "Kill Stalagmight" (KillEventObjectiveUnit, 1, 0x10); 214 bonus "complete within 10 minutes" (Script, 600 s, category 1) | three stages by the texts: set up camp (59 or 218), drills (60), boss (61). **No objective has the Initial flag.** Quest 5284 Mining Opportunity needs the event running. Stalagmight is the 5-player boss the bot notes already name: group content, stays. |
| 245 Security Avatar Shutdown, Annihilator Control Room 14A | 7, 300 s | 4681 and 4682 "Listen to the Security Avatar" (Script, 1); 978 and 979 "Eliminate the first / second Purifier" (KillEventObjectiveUnit, 1, 0x400); 980 "Deactivate the Caretaker using the Eldan Control Panel" (ActivateTargetGroup 4267, 0x410) | a short chain: listen, kill, listen, kill, use the panel. No Initial flag. |
| 262, 263, 264 Hidden Mine | 0, 600 s | one each: "Wipe out the Marauders / Skeech / Augmented creatures" (Exterminate, count 0, flags 0x3411, Initial) | one objective, already active at start. The cave is its own sub zone (1980 to 1982); on retail a mining node opened the way in. Whether anything is spawned there, and how a player gets in, is not known on Tower. |
| 169 Kraggar the Earth-Render [GROUP 20+] | 47, none | kill target group 14190, a 120 s and a 3,600 s TimedWin, a depot objective | group content, stays as it is |
| 242 Kain's Arrival | sub event without a parent, 300 s | "Defend the injured Judge Kain against Morek's thugs" (ScriptWithoutCount, 0x10) | never created today (the starter takes type 0 only). Belongs to a quest scene. |

## 2. What the server has and what it lacks

Has: events, teams, objectives with status and count packets, dynamic maximum, timers, bonus category, votes, stats, the end packet, the quest hooks (CompleteEvent on a win, prerequisite 117 "event is running"), entities per event and phase from the world database (`PublicEventEntityFactory.SpawnEntities(phase)`), a script interface (`IPublicEventScript`) used by arenas and expeditions, start by proximity with a 5 minute restart, end at the event's failure time.

Lacks, for an open world event to be played through:
1. **Stage order.** Nothing activates an objective that is not Initial. 61 of the 100 events have such objectives; 8, with events 49 and 245 among them, have nothing active at all after the start.
2. **Event creatures.** KillEventObjectiveUnit, KillEventUnit and DefendObjectiveUnit name a small unit slot (2, 0), not a creature. Which creature fills the slot and where it stands was script data. Nothing spawns them and no kill is counted.
3. **Exterminate.** No rule (55 objectives, 19 of them Initial and alone, like the Hidden Mines).
4. **Script counters.** 229 objectives move only when a script says so (drills deployed, supplies returned, "listen").
5. **Depots** (type 7 and 28) and TalkTo.
6. **Losing.** An event with a failure time ends as failed for everyone at the limit; that part works.
7. **The bot** sees no event packet, so there is no evidence run for any of this.

## 3. Smallest playable first slice

A **generic runner for events without a script**, driven by one small data file of ours, proven on **event 245 Security Avatar Shutdown** and **stages 1 and 2 of event 49**.

Why these: 245 is short, soloable at level 7, has a time limit and uses three of the missing mechanisms in their simplest form (stage order, one event creature per kill objective, one existing activation objective). 49 is the event a quest waits for (5284), and its first two stages are solo work; its boss stays group content and is left as the retail objective with no change. The Hidden Mines look simpler (one Exterminate objective) but nobody can say today how a player gets into the cave, so they come second.

The runner (one class attached where `OpenWorldEventStarter` creates the event, only for events with no script of their own):
- **Stages from data.** New world table `public_event_stage` (ours): event id, stage number, objective id, optional target count for a dynamic objective. At start the runner activates stage 1 (in addition to whatever the Initial flag activated). When every active main objective of the stage has succeeded it activates the next stage. After the last stage the existing rule ends the event as won. An event with no rows behaves as today.
- **Event creatures from data.** New world table `public_event_objective_unit` (ours): objective id, creature id, position, count to spawn, respawn seconds. Spawned through the existing event entity factory when the objective becomes active, removed when the event ends. A kill of such a creature counts 1 on its objective. This also gives stage 1 of event 49 its Demonroot Stumpkin and event 245 its two Purifiers.
- **One alternative per stage.** Where the texts give two ways (49: supplies or Stumpkin; drills or Rockgnasher kills), the first slice implements the kill way only and leaves the other objective inactive. Logged as ours.
- **Bonus objectives** with a failure time (49's "within 10 minutes") are activated with stage 1 and run on the existing objective timer.
- Not in the slice: Exterminate, depots, TalkTo, DefendObjectiveUnit, sub events, rewards beyond the existing end packet and quest credit, contribution tiers.

What a player would see after the slice: walking into the Annihilator Control Room at level 7 starts "Security Avatar Shutdown" with a 5 minute clock; the first Purifier appears, killing it lights the second, then the panel can be used and the event ends as won. In Demonclaw Pass "Pikefall Expedition" starts, "Kill Demonroot Stumpkin 0/15" counts kills, then "kill Rockgnasher Canimid" counts to its number, then "Kill Stalagmight" stays open as group content; quest 5284 can be taken while the event runs.

Everything about order, creature choice, positions and counts is **ours** (the retail scripts are lost) and goes to SEMANTICS as invented, per event.

## 4. Spec draft for batch 17

**Part A, data pull on the PC (parent only, read-only, not while Blackwake matches run).** With a dump tool rebuilt on the current table reader (the old one shifts columns after a string), or a small console on the server's own `GameTableManager`:
- `PublicEventTeam` (all), `PublicEventObjectiveState`, `PublicEventUnitPropertyModifier`, `PublicEventReward*` if present, `TargetGroup` rows 4267, 12406, 14190 and every row whose creature list contains a creature named below.
- `WorldLocation2` rows 15672, 16836, 16309, 14022 (event 49), 16147, 15868, 15869 (245), 29370, 29371, 29372 (Hidden Mines), 12792 (242).
- `Creature2` rows (id, name text, description, difficulty, faction) whose description or name contains Pikefall, Stumpkin, Rockgnasher, Stalagmight, Purifier, Caretaker, Security Avatar, Hidden Mine, Kain. The description column is the one the dump on Tower dropped.
- From the world database: spawns within 150 m of each of those locations (creature id, position), and whether anything is spawned in sub zones 1980 to 1982.
- `Quest2` row 5284 with its prerequisite rows.

**Part B, server (one batch, worktree `wt/b17`).**
1. `OpenWorldEventRunner` in `Game/PublicEvent/`, created by `OpenWorldEventStarter` for events without an owned script; hooks: event start, `OnPublicEventObjectiveStatus`, creature death.
2. World tables `public_event_stage` and `public_event_objective_unit` with an EF migration (prove it on a throwaway MySQL as batch 12 did), loaded once at start; `data/events.sql` with the rows for events 245 and 49 built from Part A.
3. Kill credit: a creature spawned for an objective counts on that objective (KillEventObjectiveUnit and KillEventUnit) for the team of the killer; for stage 2 of event 49 a Script objective counts kills of the listed creature (ours).
4. Switch `Realm:OpenWorldEventRunner` (default true). With it off, or for an event with no rows, behaviour is exactly as today.
5. SEMANTICS (one entry per event, marked invented), CHANGELOG, parity.csv, the dashboard's event status source.

**Part C, test bot.** Parse `ServerPublicEventStart`, objective update, objective status update and end; log them; a run option `--events 1` that after the quest phase walks to each startable event of the zone whose level fits, fights what the active objectives name for at most 8 minutes per event and reports per event: started, objectives seen, counts reached, result. No event cheat exists and none is added.

**Acceptance (bot evidence on the test server, then Brian with a real client).**
- 245: started, objectives 978, 979, 980 succeed in that order inside 300 s, end packet with Success; a second bot run 5 minutes later starts it again.
- 49: started, 218 reaches 15 of 15, the stage 2 objective becomes active and reaches its count, 61 becomes active and stays open; quest 5284 is offered while the event runs (today the bot reports it SKIPPED).
- An event with no rows (169, 262) behaves as before: zero new log lines, zero errors.
- World server log: 0 errors over a zone 13 soldier run.

**Then, in this order:** Exterminate with the Hidden Mines (once Part A shows what is in the caves and how they are entered), depots for the supplies half of event 49, the other zones' events by level (58 startable events ask for level 14 or less).

## 5. Not on Tower (needed before coding)
`TargetGroup`, `PublicEventTeam`, `PublicEventObjectiveState`, `WorldLocation2`, `Creature2` descriptions, the world database spawns. Part A gets them. Until then the creature ids and positions in `data/events.sql` cannot be written.
