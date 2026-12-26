using System;
using Godot;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>Stands still and slowly turns all the way around, for measuring frame times.</summary>
public sealed class LookPilot(int seconds) : IPilot
{
    private const double Settle = 8;
    private double _start = -1, _clock;

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _start = _start < 0 ? clock : _start;
        _clock = clock - _start;
        return (Vector2.Zero, MathF.Tau * (float)(Math.Max(0, _clock - Settle) / (seconds - Settle)), Buttons.None);
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _clock >= seconds;

    public int Report() => 0;
}
