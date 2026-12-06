PARTY 11 — REPAIRED; TANK HOLDS
Data: read-only final PC JSON/TBL tables, 14,145 class-tagged Spell4 rows; audit artifact `specs/party11-work/game-data-audit-summary.json`.
Finding 1 — CONFIRMED: 298 self-mechanic and 609 healing-effect explicit-target rows omit Caster; union 876 (learnable 2 self/3 heal).
F1 examples: Field Probes 41398, Nullifier 70757; Mind Over Body 32820, Bolster 32821.
F1 repair: self/invalid ids fall back to caster; friendly/enemy/player disposition is enforced, while real quest activations retain neutral targets.
F1 proof `20261206-073030-party`: hostile 112 selected; Field Probes root/proxy targeted caster 1, hostile effects 0; Mind Over Body hostile heals 0, health 1039->1039.
Finding 2 — CONFIRMED: no-duration periodic proxy 831 rows (257 player/574 nonplayer), 729 parents; duration periodic proxy 757 (176/581), 682 parents.
F2 no-duration examples: Water Twister 35605->35794, 250 ms/8000 ms=32; Water Hazard 35804->35879, 250/15000=60.
F2 duration examples: Alpha Call 2149->2150, 5000/60000=12; Energy Pulse 4002->4010, 2000/60000=30.
F2 repair: one schedule per cast/effect/target, bounded by effect duration or parent/channel lifetime; finalization cancels only its own target effect.
F2 proof `20261206-073030-party`: Water Twister 32/32 and parent finished; Blight Grasp 42439->42436 4/4 and parent finished.
Finding 3 — CONFIRMED: 761 player implicit-heal roots; Mending Probes 41333 is 15 m, Crisis Wave 41382 is 17.5 m.
F3 repair: named heals require Friendly disposition, `TargetMaxRange`, and every active telegraph; neutral/hostile targets are excluded.
F3 proof: final run healed leader 1365->1659 with Crisis Wave 41382 for 294; hostile-target heal proof remained 0 effects.
Low items: Focus relog refill and 0.5 effective-heal threat are documented approximations; bot echo keys on managed-bot account state; stat locks are reference-counted and removed.
Tank data: Engineer level 7 has 10 SpellLevel abilities and 0 recursive mode-5 taunts; Zap 41438 x2, Particle Ejector 34658 x1.35, Flak Cannon child x1.25.
Tank repair: damage threat now uses table `ThreatMultiplier`; companion recursively ranks proxy damage and logs learned values, with no invented role multiplier.
Tank proof `20261206-073030-party`: healer restored 294 while creature damage hit tank 3, other party 0; all four processes rc 0.
Regression repair: zone cuts exposed quest 1817 and multi-effect 34512; quest-type Activate waives only contradicted Friendly/Player flags, not enemy/mixed guards (2,211 rows audited).
Ordinary party `20261206-073247-party`: two kills; leader/tank/healer rc 0.
Event 245 `20261206-073425-event245-party11-final2`: 978/979/980 Succeeded, Success 129564 ms, rc 0.
Zone 35 Explorer `20261206-073701-zone35`: 36/38, 0 failed, 4/4 missions, no regressions/new failures; both quest-activation shapes passed.
Validation: all 12 final bot/world/prep logs and all ten service logs have 0 error/fatal/unhandled/exception matches; deploy build 0 errors, world listens, nine services.
Independent review: final implementation and both activation follow-ups reviewed; findings resolved, no material issue remains.
Deploy completions PST: 05:52, 06:02, 06:19, 06:30, 07:01 and final 07:30; every actual deploy followed a clear Blackwake/WildStar64 check.
Live: repaired `party8` code commit `781478595252`; source branch intentionally not pushed.
