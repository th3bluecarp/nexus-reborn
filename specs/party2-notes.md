# Party round 2 working notes

- Started: 2026-12-03 21:03 PST.
- Scope: diagnose the run-1 join/arrival/leader-wait stalls from packet logs and code, then add bounded, visible party setup and runtime behavior.
- Constraints: worktree only; no remote access, deployment, commit, push, merge, or reviewer agent; build only in the specified container after the memory check.
- Initial worktree state: `specs/party-run1/`, `specs/party2-handoff.pid`, and `specs/party2-spec.md` were already untracked.
- Investigation pending: enumerate ignored run logs, inspect packet traffic around each final INFO line, then trace group handlers in bot/world/group code.

## Run-1 evidence and diagnosis

- `tank.log:404-420`: tank sent `ClientGroupRequestJoin` (0x0422), received invite result (0x041D), then `ServerGroupJoin` (0x0427). GroupServer `GroupMemberRequestHandler.Request` creates a group with the requester when the named target is solo, then invites the target.
- `leader.log:1059-1066`: stand-in received `ServerGroupInviteReceived` (0x041F), sent `ClientGroupInviteResponse` (0x041A), then received `ServerGroupJoin` (0x0427). This is the click-Accept path the stand-in must follow.
- `healer.log:383-415` and `tank.log:512-524`: healer requested `Party Lead`; because Party Lead was already in the tank-led group, the real group leader (tank) received 0x0424 and sent 0x0453, then all clients received member-add 0x0405. Tank accepting the healer was correct and occurred after the leader joined; accepting is now additionally restricted to verified party-bot accounts.
- `leader.log:1097-1106`: healer member-add released the old `partyMembers.Count` wait and the stand-in attacked immediately. Membership said nothing about arrival. New readiness requires the stand-in in the group plus N other group members in the same world within 30 m for up to 180 s.
- `tank.log:571-629,721-722` and `healer.log:454-517,596-597`: both companions sent the cheat after the join, received movement-control removal, `ServerChangeWorld` (0x00AD), movement control (0x0636), leader/player entities at about `(5056,-712,-5794)`, and `ServerPlayerEnteredWorld` (0x0061). No log contains `ServerLoadingScreen` (0x083C). `WaitForLocalTeleportAsync` required 0x083C before accepting 0x0636, consumed the real completion packets, and waited forever. Party arrival now follows 0x00AD through 0x0061 with a deadline and confirms distance.
- `leader.log:4467-4468`: stand-in death set `botDied`, but the target-health loop never checked it, so it kept looping with no recovery. The fight loop now detects death, invokes the existing 60 s recovery, logs resurrection/carry-on, and has a 180 s fight bound.
- Stand-in default was accidentally inherited as 720 minutes in `CliOptions.ParsePartyRun`; corrected to 12 while long-running companion mode retains 720. Companion join+arrival is bounded at 240 s, leader silence at 30 s, target discovery at 60 s, and heartbeats report idle/follow state every 15 s.

## Validation

- Required full build, final pass after self-review: PASS, 339 warnings, 0 errors, 25.80 s. Existing package-vulnerability and nullable warnings remain; no new compile error.
- Live server rerun is prohibited in this worktree, so packet interoperability after these changes, actual three-member arrival/follow, death recovery, and leader-kill exit timing remain unproven.
- Self-review (reviewer agents prohibited): corrected the 12-minute default to apply to stand-in only (companions keep their intentional 720-minute long-running cap), made invite authorization depend on account email rather than character-name shape, bounded that database lookup at 5 s, put the stand-in's own initial teleport on the bounded 0x00AD→0x0061 path too, and re-ran the full build.
