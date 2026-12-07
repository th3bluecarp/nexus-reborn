PARTY 12 — SHARED FINDINGS 1–4 PROVEN; HEAD LIVE; BOT FINDINGS 5, 6, 7 AND 11 UNPROVEN
Live: `4f951dd2e866a198a7b3e77b21218c1452d7f7e2`; source branch intentionally not pushed.
Regression source: `348435e1` let proxy Self rows inherit the parent target, but then re-applied the child's Self/range/disposition validation and rejected hostile 112; `9645e06f` preserves a proxy parent's resolved target.
Game rows: Spell4 16579/base 8479 mechanics row 6 has TargetType=2 Flags=16; effect 26874 has TargetFlags=2 EffectType=26 DataBits00=16583.
Game rows: child Spell4 16583/base 8483 mechanics row 1 has TargetType=0 Self Flags=1; effect 26883 has TargetFlags=2 EffectType=3, so the child must keep the parent's hostile explicit target.
Finding 1 — PASS `20261206-145239-party-f1`: hostile 112 received 0 Mind Over Body heal effects; health 1039->1039.
Finding 2 — PASS `20261206-145259-party-f2`: Self root stayed on caster 1; proxy child 16583 and ServerSpellGo targeted hostile 112.
Finding 3 — PASS `20261206-145318-party-f3`: HoT recast completed; both periodic proxy schedules were finite.
Finding 4 — PASS `20261206-150140-party-f4`: heal 1371->1654 (+283); threat window hit tank 3, other party 0.
Finding 5 — NOT PROVEN `20261206-150327-party-f5`: living injured-member healing passed (+26), but no dead member was staged to prove exclusion.
Finding 6 — NOT PROVEN `20261206-150459-party-f6`: observer movement passed, but the run lacked the required healer ServerSpellGo/HoT correlation for the no-freeze edge.
Finding 7 — NOT PROVEN `20261206-150805-party-f7`: dedicated observer failed the <=1.5 step-ratio gate (reported 1.50 after rounding); no-rewind proof is inconclusive.
Finding 8 — PASS `20261206-151016-party-f8`: GCD and PrereqCasterCast disabled/skipped only their slots; Emission then healed +25 without global backoff.
Finding 9 — PASS `20261206-151159-party-f9`: heal 1380->1672 (+292); tank-priority window hit tank 3, other party 0.
Finding 10 — PASS `20261206-151347-party-f10`: both companions passed movement and ended within 8 m (4.129 m and 3.628 m).
Finding 11 — NOT PROVEN `20261206-151555-party-f11`: one companion's arrival/command interval was 323 ms, above the 300 ms gate.
Finding 12 — PASS targeted `20261206-160149-party-f12`: four-member group formed and heal attempts retained positive Focus (932); GroupServer stayed at 0 exceptions across this and all-rc0 teardown `20261206-155837-party-f12`.
Finding 12 repair `4f951dd2`: serialize group create/request and leave/disband mutations; the first proposed per-character-key version was rejected by review and never committed/deployed.
Independent proofs: `c6ec750f` splits findings 1–3; findings 4–12 each ran from their own setup, so one failure did not hide another.
Ordinary regression `20261206-160520-party`: two kills, leader/tank/healer rc 0; Emission healed 1297->1324 (+27).
Event 245 regression `20261206-160722-event245-party12-final`: 978/979/980 Succeeded; Success 128414 ms; rc 0.
Zone 35 Explorer `20261206-160956-zone35`: 36/38, 0 failed, missions 4/4, no regressions/new failures.
Artifacts: all listed proof/regression artifacts have 0 real error/fatal/unhandled/exception matches (`no exception` in finding 3 is a PASS phrase).
Services: build 0 errors; WorldServer listens on 24000; nine services; GroupServer 0 errors after repair.
Service exceptions: ChatServer has 1 pre-existing party-disband concurrency warning; WorldServer has 3 socket-abort entries from intentionally stopped invalid-name setup attempts; the other eight logs are clean.
Deploy completions PST: `c6ec750f` 14:52; repair `4f951dd2` 15:51; local failed invocations transferred nothing and were not deploys.
Review: independent review found the proxy repair sound, blocked the first group-lock key, and passed the corrected global create/teardown gate before deploy.
Blackwake overlap: `BlackwakeServer.exe` ran throughout; no `Blackwake.exe` client or `WildStar64.exe` was seen or touched.
