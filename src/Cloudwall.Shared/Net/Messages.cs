namespace Cloudwall.Shared.Net;

public enum MessageType : byte
{
    // Client to server
    Hello = 1,
    Input = 2,
    Dig = 3,
    PlaceCellar = 4,

    // Server to client
    Welcome = 64,
    EntitiesEnter = 65,
    EntitiesLeave = 66,
    Snapshot = 67,
    Frames = 68,
    Hit = 69,
    Ground = 70,
    Cellars = 71,
}
