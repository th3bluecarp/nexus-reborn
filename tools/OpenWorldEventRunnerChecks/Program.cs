using NexusForever.Database.World.Model;
using NexusForever.Game.PublicEvent;
using NexusForever.Game.Static.PublicEvent;

PublicEventStageModel[] stages =
[
    new() { EventId = 245, Stage = 3, ObjectiveId = 980 },
    new() { EventId = 245, Stage = 1, ObjectiveId = 978 },
    new() { EventId = 245, Stage = 2, ObjectiveId = 979 }
];

Check(OpenWorldEventRunnerRules.NextStage(stages, 1) == 2, "stage 1 advances to stage 2");
Check(OpenWorldEventRunnerRules.NextStage(stages, 2) == 3, "stage 2 advances to stage 3");
Check(OpenWorldEventRunnerRules.NextStage(stages, 3) is null, "last stage has no successor");
Check(OpenWorldEventRunnerRules.CanCreditKill(PublicEventStatus.Active, false), "active objective accepts kill credit");
Check(!OpenWorldEventRunnerRules.CanCreditKill(PublicEventStatus.Inactive, false), "inactive objective rejects kill credit");
Check(!OpenWorldEventRunnerRules.CanCreditKill(PublicEventStatus.Active, true), "finished event rejects kill credit");
Check(OpenWorldEventRunnerRules.KillCredit(PublicEventObjectiveType.Exterminate, 4) == 0, "exterminate waits while configured units remain");
Check(OpenWorldEventRunnerRules.KillCredit(PublicEventObjectiveType.Exterminate, 0) == 1, "exterminate credits once when configured units are gone");
Check(OpenWorldEventRunnerRules.KillCredit(PublicEventObjectiveType.KillEventObjectiveUnit, 4) == 1, "ordinary kill objective credits every death");
Check(!OpenWorldEventRunnerRules.ShouldAttach(false, false, stages.Length), "switch off bypasses runner");
Check(!OpenWorldEventRunnerRules.ShouldAttach(true, false, 0), "no stage rows bypass runner");
Check(!OpenWorldEventRunnerRules.ShouldAttach(true, true, stages.Length), "owned script bypasses runner");
Check(OpenWorldEventRunnerRules.ShouldAttach(true, false, stages.Length), "configured scriptless event attaches runner");
var tablePosition = new System.Numerics.Vector3(1f, 2f, 3f);
Check(OpenWorldEventStartPosition.Resolve(262, tablePosition) == new System.Numerics.Vector3(3318.12f, -1010.51f, -3850.91f), "hidden mine resolves to documented surface start");
Check(OpenWorldEventStartPosition.Resolve(263, tablePosition) == new System.Numerics.Vector3(4087.05f, -1052.72f, -3874.28f), "second hidden mine resolves to documented surface start");
Check(OpenWorldEventStartPosition.Resolve(264, tablePosition) == new System.Numerics.Vector3(4574.81f, -1070.34f, -4118.40f), "third hidden mine resolves to documented surface start");
Check(OpenWorldEventStartPosition.Resolve(245, tablePosition) == tablePosition, "ordinary event keeps table start");

Console.WriteLine("OpenWorldEventRunner checks: 17 passed.");

static void Check(bool condition, string description)
{
    if (!condition)
        throw new InvalidOperationException($"FAILED: {description}");
    Console.WriteLine($"PASS: {description}");
}
