PARTY 8 — PARTLY
Build: full `NexusForever.slnx` Release in `nf-build-party8-*`; final offline review fix build 186 warnings and 0 errors.
Healing policy: every companion tick prefers the lowest server-reported health ratio below 70%; leader wins exact ties, then tank/self.
Health source: visible `ServerEntityHealthUpdate` state first, group-member stat packets as the out-of-interest fallback.
Medic level 5: no level-earned Heal/HealShields spell exists in SpellLevel; Energize innate 69450 is excluded as a false role heal.
Medic level 7 table heals: Mending Probes 41333/base 25530; Crisis Wave 41382/base 25579; Urgency 41551/base 25747.
Medic level 7 table heals: Emission 58841/base 38210; Dual Shock 70975/base 47807. All five were learned and placed in the requested action set.
Other classes: companions still use Medic for healer, so no other class heal was selected or claimed.
Server: `ClientCastSpell` primary target now reaches character spells; friendly explicit targets are admitted for implicit direct/proxy-descendant Heal/HealShields effects.
Server: existing Heal and HealShields handlers remain authoritative; effective health and shield restoration add half-value threat to relevant hostile NPCs.
Server: fixed periodic proxy scheduling (finite durations formerly scheduled zero ticks; open durations formerly failed to enqueue the next tick).
Spell discovery follows supported proxy spells to their real Heal/HealShields child effects and only accepts level-earned role bases.
Self-test: `party-selftest.sh` now requires a correlated creature hit, positive leader health update and healer `ServerSpellGo`; default proof level is 7.
Deciding run `20261205-185704-party`: FAIL — no `PARTY HEAL PROOF PASS` and no positive healer `ServerSpellGo` were received.
Server health evidence: leader reached 16/2000 at 18:58:49, then 44/2000, 1/2000, 63/2000 and 60/2000 before repeated deaths/resurrections; no in-combat health rise was attributable to the healer.
Healer evidence: repeated server results were SpellAlreadyCasting for 29874 and SpellCooldown for 42352/69450; no `healed ... for N` line occurred.
Therefore the requested real heal is not proved and `HEALER HEALS` is not claimed.
Tank: level 7 Engineer has no table-qualified explicit-target mode-5 ThreatModification spell; ordinary damage only, as requested rather than faking threat.
Tank implementation will prefer a learned mode-5 taunt when a hostile attacks leader/healer, with damage fallbacks and a five-second retry gate.
Deploys: party8 candidates at about 18:08, 18:12, 18:15, 18:22, 18:28, 18:35, 18:45 and final 18:57 PST; every deploy reported all ten logs at 0 errors.
Final post-test check: all ten named server logs contained no ERROR/FATAL/unhandled match; WorldServer still listens on 24000.
Live build: party8 `0674c05d` remains live because the 19:00 no-deploy cutoff passed while the final started-before-cutoff proof was running; main could not legally be restored afterward.
Branch head contains the independently reviewed proxy-target/scheduler corrections, built but not deployed or live-proved after the cutoff.
Approximations: a friendly explicit target is promoted to an implicit target only when the real spell tree contains Heal/HealShields.
Approximations: healing threat is half effective restoration and only applies to visible NPC/turret threat managers already tracking the healed unit.
Approximations: target/victim knowledge comes from visible server damage and group/entity packets; no authoritative group threat feed exists.
Real client only: login/crash regression, action-bar presentation, heal/target animations, movement appearance and perceived aggro ownership.
Protected paths: `Player.cs` initial visibility and character replica inserts were not changed.
