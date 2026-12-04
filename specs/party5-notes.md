# Party round 5 investigation notes

## Live evidence

- Tank log lines 1161/2196 show the leader entity at 11.5/12.1 m; line 2209 is the bad 10 m arrival failure. The entity being present already proves that the teleport reached the leader's loaded area.
- Healer lines 1550-1554 reached READY/following at 5.2 m. Heartbeats through line 3187 stayed at 5.2-6.9 m; line 3428 failed only because no group position/stat change arrived for 30 seconds.
- Group position and stat packets are dirty/change updates. Membership (`ServerGroupJoin`, `ServerGroupMemberAdd`), removal/disband (`ServerGroupRemove`, `ServerGroupLeave`) and `ServerGroupMemberFlagsChanged.Disconnected` are the available authoritative group/online signals. Entity create/commands/destroy show local visibility, not logout by themselves. There is no companion friendship/guild relationship to supply another online signal.

## Real client movement protocol

- `ClientEntityCommand` carries client time, a 32-bit command count, then 5-bit command types and their values. `ClientEntityCommandHandler` gives the list and time to the controlled player's `MovementManager`.
- The server accepts the simple client forms `SetTime`, `SetPlatform`, `SetPosition`, `SetVelocity`, `SetMove`, `SetRotation`, `SetState`, and `SetMode`. Key/path/spline command models exist on the wire, but the client handler does not apply those forms. `SetPosition`, velocity, move and rotation each contain their vector plus `Blend`; state is `StateFlags`; mode is `ModeType`.
- The relay packet `ServerEntityCommand` adds entity guid, time, time-reset and server-controlled flags and a 5-bit command count. When any movement group is dirty, `MovementManager` broadcasts the current groups in platform, position, velocity, move, rotation, scale, state, mode order. `StateFlags.Move` is the explicit moving state; `StateFlags.None` ends it. On-foot mode is `ModeType.Walk`. Rotation X is yaw; facing a travel vector uses `atan2(-x,-z)`.
- The old bot sent only one `SetPosition` plus zero `SetRotation`, immediately assigned the final destination, and never sent moving state, velocity/move, heading, or an explicit stop. That accounts for sliding, frozen pose, and abrupt height changes.
- `--dump-entity-commands <name>` now logs every relayed packet for that named character with server time/flags and every fully decoded command/property. This is intentionally not run here: it needs a real connected client.
- For server-summoned companions, set `Realm:PartyBots:DumpLeaderEntityCommands` to `true`; the supervisor then passes the current leader's name to that option. Leave it false outside the capture session because movement produces several detailed lines per second in each companion log.

## Implemented movement model

- Leader entity-create and position commands build a 512-point chronological ground trail. A destination is interpolated four metres back along that trail; movement advances through trail nodes, so every available height comes from ground the leader actually occupied. With no trail after teleport, the fallback uses the leader's current height.
- Follow packets run at roughly 4 Hz and contain position, velocity, move direction, facing rotation, Move state, and Walk mode in relay-group order. Speed uses observed leader speed when sane, otherwise 8 m/s; beyond 15 m it briefly uses at least 12 m/s; the final metre is at most 3 m/s. A zero velocity/move plus `StateFlags.None` packet stops the run animation. Only distance over 80 m or another world uses the logged teleport.
- Medic/ranged combat remains on the trail. Engineer/Warrior melee approaches the reported target horizontally and blends from its last grounded height to the target's reported height; it no longer position-jumps to the target. Debug movement lines once per second contain own xyz, speed, yaw, trail count, and leader distance.

## Role ability setup and dismiss

- Level-up calls `SpellManager.GrantSpells`, and login also grants eligible `SpellLevel` rows. The server additionally implements the real trainer message `ClientAbilityBookActivateSpell`: it checks class, level, prerequisite, and whether the base is already known, then adds it and sends `ServerSpellUpdate`.
- The companion now resolves eligible Medic explicit-target Heal/HealShields or Engineer explicit-target mode-5 ThreatModification rows from configured `SpellLevel`/`Spell4`/effects tables, sends trainer activation for any missing base, drains the resulting book updates, and then rebuilds the active action set with the real client action-set request. Logs distinguish no eligible ability at that level from candidate/learned bases. No spell id or heal is fabricated.
- Dismiss did signal every process, but counted `!HasExited` after writing control files. A fast first exit could make a two-bot request answer 1. The server now snapshots the active processes, signals exactly that snapshot, and reports its stable count.

