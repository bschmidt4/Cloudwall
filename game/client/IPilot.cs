using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>Plays the game in place of a person, for automated checks.</summary>
public interface IPilot
{
    (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock);
    /// <summary>Called once per drawn frame. Returns true when finished.</summary>
    bool Observe(double tick, NVector3 local, ushort frame);
    /// <summary>Prints the result and returns the exit code.</summary>
    int Report();
}
