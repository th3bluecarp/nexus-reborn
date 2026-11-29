using System;

namespace NexusForever.Database.Character.Model
{
    public class CharacterSettlerImprovementModel
    {
        public ulong Id { get; set; }
        public uint HubId { get; set; }
        public uint GroupId { get; set; }
        public uint Tier { get; set; }
        public DateTime? Expires { get; set; }
        public uint Bundles { get; set; }

        public CharacterModel Character { get; set; }
    }
}
