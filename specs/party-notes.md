# Party bots working notes

- Started: 2026-12-03 (America/Los_Angeles), branch `party` at requested base `87d6d5a3`.
- Scope: study current group/bot/spell/instance behavior, add companion and leader-standin bot modes, add owner-only `!party` process supervision, document every approximation, and compile the full solution.
- Constraints acknowledged: worktree-only reads/writes; no external game server, SSH, deploy, commit, push, or reviewer agent; one permitted SDK build container after the memory check.
- Initial tree state: `specs/` was already untracked and contained `party-spec.md` and `party-handoff.pid`; preserve both.
- Validation available here: source inspection and compiler/build only. Runtime packet behavior cannot be proven without the separate game server.

## Investigation log

- GroupServer persists groups, members, leaders, requests, invites and markers; invite/request/accept, leave/disband, kick, promote, flags, roles, markers, loot rules and ready-check start are wired. There is no ready-check response handler.
- Group position and stat messages exist. Dirty stats are published every 2 s and dirty positions every 5 s. World-visible player entity movement is faster when the leader is in sight.
- Kill, quest, path, challenge and XP credit are shared to living group members on the same map within 100 m. Loot reward remains marked TODO in `UnitEntity.RewardKiller`; this slice does not change any reward rule.
- The server sends no group member selected-target or threat-list stream. Combat association must be inferred from visible `ServerSpellGo` damage. Zone/world, death and player entity create/movement packets already reach the bot.
- Existing bot primitives cover entity tracking, server spline extrapolation, client movement commands, combat action sets/rotations, level and coordinate cheats, and death recovery. Existing normal modes remain on their original runner path.
- Real `Heal` and `HealShields` handlers restore friendly living targets; real mode-5 `ThreatModification` adds caster threat on a hostile. The repository contains table schemas but no `Spell4.tbl`/`Spell4Effects.tbl` binaries, so static class Spell4 ids cannot be named honestly here. Party mode resolves learned explicit-target spells from the configured tables and logs candidate and successful ids at runtime.
- Matching can queue a party and transfer it into a match, but the instance project has empty dungeon/adventure folders and no dungeon/adventure scripts; entry plumbing is not evidence of playable content.
- Design: ordinary Engineer tank, Medic healer and Warrior DPS characters; a solo leader accepts the first bot's invitation once, subsequent bots retry into that group and its bot leader auto-accepts them. Visible damage gates all attacks; no target/threat packet was invented.
- Validation: the exact required full solution container build passed after the final review fixes: 339 warnings, 0 errors, 22.98 s. No game server was available, so packet interoperability, chosen table spell ids, AI behavior and process supervision remain runtime-unproven.
