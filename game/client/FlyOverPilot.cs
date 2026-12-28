using System;
using Godot;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>Flies low across the land without a body, for measuring how evenly frames come while the world around changes. The server has to allow shortcuts.</summary>
public sealed class FlyOverPilot(ClientSession session, int seconds, float speed) : IPilot
{
    /// <summary>Everything around the start may load first.</summary>
    private const double Settle = 9;
    private const float Above = 14f;
    private double _start = -1, _clock;
    private bool _asked;
    private NVector3 _at;
    private Vector2 _way;

    public float? Pitch => -0.12f;

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _start = _start < 0 ? clock : _start;
        _clock = clock - _start;
        if (!_asked && _clock > 1)
        {
            _asked = true;
            session.Soar(true);
            _at = session.Predicted.Position;
            // Through the middle and out on the other side
            _way = new Vector2(-_at.X, -_at.Z).Normalized();
        }
        if (session.Soaring && _clock > Settle)
        {
            var next = session.Predicted.Position + new NVector3(_way.X, 0f, _way.Y) * speed * SimConfig.TickDelta;
            // Out beyond the cliffs it stays as high as it is.
            float ground = session.Terrain!.HeightAt(next.X, next.Z) is var land && float.IsNaN(land) ? next.Y : land + Above;
            next.Y = Mathf.MoveToward(next.Y, ground, speed * SimConfig.TickDelta);
            session.SoarOn(next - session.Predicted.Position);
        }
        return (Vector2.Zero, MathF.Atan2(-_way.X, -_way.Y), Buttons.None);
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _clock >= seconds;

    public int Report()
    {
        GD.Print(FormattableString.Invariant($"[flyover] {NVector3.Distance(_at, session.Predicted.Position):0} m at {speed:0} m/s"));
        return session.Soaring ? 0 : 1;
    }
}
