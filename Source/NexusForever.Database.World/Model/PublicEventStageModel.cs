namespace NexusForever.Database.World.Model
{
    public class PublicEventStageModel
    {
        public uint EventId { get; set; }
        public uint Stage { get; set; }
        public uint ObjectiveId { get; set; }
        public uint? TargetCount { get; set; }
    }
}
