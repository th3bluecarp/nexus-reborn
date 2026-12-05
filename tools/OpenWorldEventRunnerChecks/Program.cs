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
Check(!OpenWorldEventRunnerRules.ShouldAttach(false, false, stages.Length), "switch off bypasses runner");
Check(!OpenWorldEventRunnerRules.ShouldAttach(true, false, 0), "no stage rows bypass runner");
Check(!OpenWorldEventRunnerRules.ShouldAttach(true, true, stages.Length), "owned script bypasses runner");
Check(OpenWorldEventRunnerRules.ShouldAttach(true, false, stages.Length), "configured scriptless event attaches runner");

Console.WriteLine("OpenWorldEventRunner checks: 10 passed.");

static void Check(bool condition, string description)
{
    if (!condition)
        throw new InvalidOperationException($"FAILED: {description}");
    Console.WriteLine($"PASS: {description}");
}
