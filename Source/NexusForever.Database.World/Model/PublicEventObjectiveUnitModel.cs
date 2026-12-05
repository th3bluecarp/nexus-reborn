namespace NexusForever.Database.World.Model
{
    public class PublicEventObjectiveUnitModel
    {
        public uint ObjectiveId { get; set; }
        public uint CreatureId { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public uint Count { get; set; }
        public uint RespawnSeconds { get; set; }
    }
}
