using System.Numerics;

namespace NexusForever.Game.Static.PublicEvent;

/// <summary>
/// Resolves documented replacement start positions for open-world events whose retail entry geometry is unusable.
/// </summary>
public static class OpenWorldEventStartPosition
{
    public static Vector3 Resolve(uint eventId, Vector3 tablePosition) => eventId switch
    {
        262 => new Vector3(3318.12f, -1010.51f, -3850.91f),
        263 => new Vector3(4087.05f, -1052.72f, -3874.28f),
        264 => new Vector3(4574.81f, -1070.34f, -4118.40f),
        _   => tablePosition
    };
}
