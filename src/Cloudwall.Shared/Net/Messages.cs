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
    /// <summary>Drop a loose log nearby. Refused unless the server allows test shortcuts.</summary>
    DropLog = 7,
    /// <summary>Move things between two slots of the pack.</summary>
    MoveItem = 8,
    DropItem = 9,
    PickUp = 10,
    /// <summary>Create items. Refused unless the server allows test shortcuts.</summary>
    GiveItem = 11,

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
    ObjectsEnter = 75,
    ObjectsLeave = 76,
    /// <summary>Where moving objects are now. May be lost.</summary>
    ObjectsMove = 77,
    /// <summary>Objects that stopped, and exactly where.</summary>
    ObjectsRest = 78,
    /// <summary>The items and rules this server uses. Comes before Welcome.</summary>
    GameData = 79,
    /// <summary>Everything in the player's own pack.</summary>
    Pack = 80,
}

public enum DeathCause : byte { Void, Drowned }
