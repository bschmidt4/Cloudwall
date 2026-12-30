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
    /// <summary>The name of a picture to take of this frame, or null.</summary>
    string? Picture => null;
    /// <summary>How far up or down it looks, or null if it doesn't matter.</summary>
    float? Pitch => null;
    /// <summary>Whether the pack should be open, or null if it doesn't matter.</summary>
    bool? WantsPack => null;
    /// <summary>From where the camera looks at what instead of over their shoulder, or null.</summary>
    (Vector3 From, Vector3 At)? Camera => null;
    /// <summary>Prints the result and returns the exit code.</summary>
    int Report();
}
