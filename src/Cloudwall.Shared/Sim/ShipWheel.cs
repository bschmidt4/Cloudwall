namespace Cloudwall.Shared.Sim;

/// <summary>
/// The wheel of a ship. It stays where it was turned to, whether someone holds it or not, so a ship can be left to fly in circles. The server and
/// whoever steers turn it by the same rules.
/// </summary>
public struct ShipWheel
{
    /// <summary>How far it turns to each side, and how many ticks a key is held down for every step.</summary>
    public const int Most = 4, StepTicks = 6;

    /// <summary>From -<see cref="Most"/> for hard to the left to <see cref="Most"/> for hard to the right.</summary>
    public int At;
    private int _held;
    private bool _caught;

    /// <summary>What someone at the helm does in one tick.</summary>
    /// <param name="press">-1 to the left, 1 to the right, or 0 to leave it as it is.</param>
    public void Turn(int press)
    {
        if (press == 0)
            (_held, _caught) = (0, false);
        // It stops in the middle until they let go of the key, so that nobody has to look for straight ahead.
        else if (!_caught && _held++ % StepTicks == 0 && At != Math.Clamp(At + press, -Most, Most))
            _caught = (At += press) == 0;
    }

    /// <summary>Puts it in the middle, where it stays until whoever turns it lets go once.</summary>
    public void Straighten() => (At, _held, _caught) = (0, 0, true);
}
