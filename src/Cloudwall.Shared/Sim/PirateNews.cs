namespace Cloudwall.Shared.Sim;

/// <summary>What sky pirates do that concerns a player.</summary>
public enum PirateNews : byte
{
    /// <summary>Their ship is after the one the player is on, or after their mount.</summary>
    Hunts,
    /// <summary>It gave up.</summary>
    GaveUp,
    /// <summary>The last of a crew is dead, and nobody holds their ship any more.</summary>
    Beaten,
    /// <summary>The player came to an island where they have their hideout.</summary>
    Hideout,
    /// <summary>Everyone in that hideout is dead.</summary>
    HideoutBeaten,
}
