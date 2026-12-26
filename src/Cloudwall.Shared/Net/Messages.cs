namespace Cloudwall.Shared.Net;

public enum MessageType : byte
{
    // Client to server
    Hello = 1,
    Input = 2,
    Dig = 3,
    PlaceCellar = 4,
    /// <summary>Offer to exchange names with someone, or accept their offer.</summary>
    Greet = 5,
    /// <summary>Jump to a place. Refused unless the server allows test shortcuts.</summary>
    Teleport = 6,

    // Server to client
    Welcome = 64,
    EntitiesEnter = 65,
    EntitiesLeave = 66,
    Snapshot = 67,
    Frames = 68,
    Hit = 69,
    Ground = 70,
    Cellars = 71,
    /// <summary>Someone offers to exchange names.</summary>
    Greeting = 72,
    /// <summary>Both agreed, so here is their name.</summary>
    Met = 73,
    Died = 74,
}

public enum DeathCause : byte { Void, Drowned }
