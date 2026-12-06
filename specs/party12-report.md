PARTY 12 — NOT ACCEPTED; LAST PROVEN BUILD RESTORED
Prepared head: `1c21ca7b`; one proof-harness repair `8d3f99ab` (author th3bluecarp); neither is live.
Finding 1 — PASS `20261206-141344-party`: selected hostile received 0 Mind Over Body heal effects and health stayed 1039->1039.
Finding 2 — FAILED `20261206-141344-party`: root Self passed on caster 1, but Self-mechanic proxy child 16583 also targeted caster 1 instead of hostile 112.
Finding 3 — NOT PROVEN `20261206-141344-party`: HoT recast and finite periodic checks were not reached after finding 2 failed.
Finding 4 — NOT PROVEN `20261206-141344-party`: combined threat/heal proof did not reach a healer ServerSpellGo.
Finding 5 — NOT PROVEN `20261206-141344-party`: combined healer decision proof did not reach the injury/heal assertion.
Finding 6 — NOT PROVEN `20261206-141344-party`: HoT recast proof was not reached; movement remained live during the party course.
Finding 7 — PASS `20261206-141344-party`: observer saw no rewind; movement proof passed.
Finding 8 — NOT PROVEN `20261206-141344-party`: healer never reached its release/cast phase in the combined setup.
Finding 9 — NOT PROVEN `20261206-141344-party`: held tank was attacked before the leader injury phase, so priority/rotation proof was inconclusive.
Finding 10 — PASS `20261206-141344-party`: both companions stayed within the observer's <=8 m end-distance gate.
Finding 11 — PASS `20261206-141344-party`: every step <=1.5x velocity*time, moving interval <=300 ms, stall <=2 s, end distance <=8 m.
Finding 12 — PARTIAL `20261206-141344-party`: four-member group formed with clean logs; focused Focus/replica assertion not reached.
First proof `20261206-140132-party`: movement passed; proxy assertion and combined heal setup failed.
Repair `8d3f99ab`: exact compensated proxy-test position plus tank/healer pre-hold; independent review found no material issue.
Re-proof `20261206-141344-party`: pre-hold was received before movement; proxy still failed, so no second repair/deploy was attempted.
Fallback ordinary party `20261206-142126-party`: two kills; leader/tank/healer rc 0.
Fallback event 245 `20261206-142256-event245-party12-final`: 978/979/980 Succeeded; Success 117429 ms; rc 0.
Fallback zone 35 Explorer `20261206-142521-zone35`: 36/38, 0 failed, missions 4/4, no regressions/new failures.
Logs: 33 proof/regression artifacts and fallback deploy's ten service logs have 0 error/fatal/unhandled/exception matches.
Services: fallback build 0 errors; WorldServer listens on 24000; nine services are up.
Deploy completions PST: prepared head 14:01; repaired head 14:13; fallback 14:21; raw-hash fallback attempt at 14:18 changed nothing.
Live: last proven `781478595252c53f564d0b5483bcc185ef2f6179`; source branch intentionally not pushed.
Blackwake overlap: `BlackwakeServer.exe` was running at every deploy/test gate; no `Blackwake.exe` client or `WildStar64.exe` was seen or touched.
