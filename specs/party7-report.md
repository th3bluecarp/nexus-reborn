PARTY 7 CAUSE NOT PROVEN SERVER TOO

## Packet comparison
- Crash login 1 teleports at crashing log 6697, sends 13 `ServerEntityCreate`s at 6704-6707/6710-6718, then `ServerPlayerCreate` at 6729; the socket resets at 8497-8502.
- Crash login 2 teleports at 10351, sends 91 creates at 10356-10397/10400-10448, then player-create at 10459; reset is 10588-10593.
- Good cold login teleports at good log 693, sends only its own create/path/player-changed at 705-707, then player-create at 718; nearby spawns appear at 790-929 and their creates start at 930.
- From player-create onward, crash 1 lines 6729-6793 and good lines 718-782 have identical packet kinds/order; both crashes add no packet kind absent from good. No group/mentor packet occurs in any login window.

## Diagnosis
- Leading cause: first-map `base.OnAddToMap` discovers already-active nearby entities and `Player.AddVisible` sent their creates before the client's `ServerPlayerCreate`. A cold restarted map hid the bug by spawning NPCs later; the self-test warmed map 426, and the second login found still more active entities.
- This explains the only concrete protocol difference and the restart recovery, but without a client dump/replay or a successful warm-map live login it is not proven to be the access-violation cause.
- Bots are not ghosts: player entities 140/141 leave map 426 at crash-log 6413-6415/6431-6433 and leader entity 1 at 6456-6458, before the real connection at 6515. Reciprocal vision is cleared on map removal.
- IDs 140/141 are then reused for ordinary spawns at 6482/6491. Bots were near (5056,-712,-5790), while the player enters at (4522,-743,-5512), about 602 m away.
- Round 6 can request a pre-join level. `SetLevel` changes XP/level, grants spells/points and publishes stat/property updates; it creates no map entity. These live logs instead show post-join raises (tank 450/477; healer 471/498), so that pre-join path was not exercised here.
- The hello-only connection is a periodic local health/guard probe: the good run has 21 at 445-507 before the real client at 508-512; crash-adjacent probes 8485-8487/10583-10585 never send `ClientHelloRealm`, authenticate, or enter a map and cannot contribute player packets.
- Exact DB exceptions cannot be recovered because the Group/Character logs were overwritten. The concrete race is concurrent login/stat/property/world handlers all seeing a missing Group/Query character replica, adding the same primary key, then failing `SaveChangesAsync`; level-up increases that fan-out. The race predates round 6.

## Changes and proof
- `Player.cs`: retain vision bookkeeping but defer every non-self initial visible-entity packet until after `ServerPlayerCreate`; preserve the known-good self create/path/player-changed order.
- Both server `CharacterManager.cs` files: per-identity serialization plus isolated, rechecked replica insert/save, without prematurely saving unrelated handler state.
- `PartyBotRunner.cs`: wait up to four seconds for matching `ServerGroupLeave` before character deletion; clear cached group state on acknowledgement; cleanup budget is eight seconds.
- Required Release solution build: SUCCESS, 338 warnings, 0 errors. `git diff --check`: clean (only Git's informational CRLF notice). No test project exists; log replay proves counts/order and packet-kind equivalence, not client survival or DB execution.
- Independent review found and rechecked the replica-creation edge case after correction; no unresolved material code finding. Static semaphore lifetime/cancellation is optional long-run polish.

## PC test order
1. Deploy this tree and start clean with trace logs; do not use the real player first.
2. Run the three-bot self-test on map 426; require PASS, `group leave ... confirmed before cleanup` in both companions, bot entity removals, and no GroupContext/QueryContext `DbUpdateException`.
3. Without restarting, log a disposable client at the real player's map-426 location; require exactly one self `ServerEntityCreate` before `ServerPlayerCreate`, all other creates after it, and two minutes connected.
4. Log that client out/in again without restarting and repeat the order/stability check; then test the real player.
5. If any crash remains, preserve world/group/character logs plus the client dump before rollback; payload-level analysis is then required.

Parent decision: deploy for this warm-map validation or hold; no commit, push, deployment, bot run, config or database change was made here per the hard rules.
