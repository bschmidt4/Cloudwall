using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>
/// Lets ships rock a little in the wind, with everything on them. It is only for the eye: a picture is tilted right before it is drawn, and put
/// straight again before anything is worked out for the next one. So nobody aims at, stands on or hits anything else because of it.
/// </summary>
public sealed class Rocking(ClientSession session)
{
    private sealed class Ship
    {
        public Vector2 Jolt, Swings, Leans;
        /// <summary>How far it leans because it turns or changes its speed: to the side and to the front, in degrees, and how fast that changes.</summary>
        public Vector2 Bank, Banks;
        /// <summary>How fast it flew ahead a moment ago, and how fast that changes, evened out.</summary>
        public float Pace, Gains;
        public bool Seen;
        /// <summary>How far it may swing now, in degrees. A hard blow lets it go further for a while.</summary>
        public float Most = Usual;
        public float Free;
        public Transform3D Tilt = Transform3D.Identity;
        public bool Rocks;
    }

    /// <summary>How far they tilt to the side, in degrees: always, how much more in a storm, and in the steepest turn.</summary>
    private const float Always = 0.8f, InStorms = 1.35f, InTurns = 2.8f, SteepTurn = 0.16f;
    /// <summary>How far the bow goes up for each meter a second that it gets faster in a second, and at most.</summary>
    private const float Surges = 1.2f, Surge = 1.6f;
    /// <summary>How fast a small ship starts to lean, and how soon it stops swinging afterwards. It swings past the middle once or twice, which shows how heavy it is.</summary>
    private const float Weighs = 1.7f, Calms = 0.38f;
    /// <summary>How much less they tilt to the front and back, how far they go up and down, and how much of it is left while tied up.</summary>
    private const float Lengthwise = 0.45f, Heaves = 0.06f, Tied = 0.35f;
    /// <summary>How fast they come to rest after a hit, and how much of a tilt the eyes follow.</summary>
    private const float Stiff = 3.2f, Tires = 1.1f, Follows = 0.4f;

    /// <summary>How hard a bolt with a rope hits, next to what a ball does with 1.6. How far they swing at most, usually and after that.</summary>
    public const float Hard = 11f;
    private const float Usual = 1.5f, Wild = 6f;
    /// <summary>How far they lean to a ship that a rope pulls them to, while it is far off and once they lie side by side.</summary>
    private const float Pulled = 3f, Beside = 1f;

    private readonly Dictionary<ushort, Ship> _ships = [];
    private readonly List<(Node3D Node, Transform3D Straight)> _tilted = [];

    /// <summary>In degrees, the most of all ships now. For checks.</summary>
    public float Most { get; private set; }

    /// <summary>How far a ship leans to its right because it turns, and lifts its bow because it gets faster, in degrees. For checks.</summary>
    public Vector2 Banked(ushort ship) => _ships.TryGetValue(ship, out var it) ? it.Bank : default;

    /// <summary>Puts everything straight again.</summary>
    public void Rest()
    {
        foreach (var (node, straight) in _tilted)
            if (GodotObject.IsInstanceValid(node))
                node.Transform = straight;
        _tilted.Clear();
    }

    /// <summary>A ball hit one.</summary>
    /// <param name="way">Which way it flew.</param>
    /// <param name="strong">How hard.</param>
    public void Hit(ushort ship, Vector3 way, float strong = 1.6f)
    {
        if (!_ships.TryGetValue(ship, out var it))
            return;
        it.Swings += new Vector2(way.X, way.Z).LimitLength(1f) * strong;
        if (strong > 1.6f)
            it.Most = Wild;
    }

    /// <summary>How a ship is tilted now, for whatever is drawn at some place on it.</summary>
    public Transform3D Of(ushort ship) => _ships.TryGetValue(ship, out var it) && it.Rocks ? it.Tilt : Transform3D.Identity;

    /// <summary>Lets both ends of every rope lean towards each other. Whatever lets go of them suddenly also lets them swing back.</summary>
    private void Lean(double tick)
    {
        foreach (var it in _ships.Values)
            it.Leans = default;
        foreach (var rope in session.Ropes)
        {
            if (!rope.Holds || rope.Ends(session.Frames, tick) is not var (from, to))
                continue;
            var way = new Vector2(to.X - from.X, to.Z - from.Z);
            float strong = Mathf.Lerp(Beside, Pulled, Mathf.Clamp((way.Length() - 3f) / 12f, 0f, 1f));
            foreach (var (id, sign) in new[] { (rope.From, 1f), (rope.To, -1f) })
                if (_ships.TryGetValue(id, out var it))
                    it.Leans = (it.Leans + way.Normalized() * sign * strong).LimitLength(Pulled * 1.4f);
        }
    }

    /// <param name="tick">The moment that ships are shown at.</param>
    /// <param name="real">The same for everyone, in ticks.</param>
    /// <param name="wind">From 0 to 1.</param>
    /// <param name="still">A ship on which nothing may move now, as someone builds on it.</param>
    public void Move(double tick, double real, float wind, ushort still, float passed)
    {
        Most = 0f;
        foreach (ushort gone in _ships.Keys.Where(id => session.Frames.Ship(id) == null).ToList())
            _ships.Remove(gone);
        double time = real / SimConfig.TickRate;
        Lean(tick);
        foreach (var frame in session.Frames.Ships)
        {
            if (!_ships.TryGetValue(frame.Id, out var it))
                _ships[frame.Id] = it = new Ship();
            var on = frame.PlacedAt(tick, session.Frames);
            var state = session.StateOf(frame.Id);
            bool lies = session.Terrain?.StandingHeightAt(on.Middle.X, on.Middle.Z) is { } ground && on.Middle.Y - ground < 1.5f;
            float free = frame.Id == still || lies ? 0f : state.Tied || state.Moored ? Tied : 1f;
            it.Free = Mathf.MoveToward(it.Free, free, passed * 0.8f);
            // Large ones hardly care.
            int pieces = frame.Hull?.Buildings.Values.Sum(b => b.Pieces.Count) ?? 60;
            float size = Mathf.Clamp(Mathf.Sqrt(50f / Mathf.Max(1, pieces)), 0.6f, 1.15f), pace = 0.75f + 0.25f * size;
            float At(double every, float shift) => (float)System.Math.Sin(time * pace * System.Math.Tau / every + frame.Id * 1.7 + shift);
            // Gusts come and go.
            float gust = 0.7f + 0.3f * At(19, 0f) * At(31, 1f), most = (Always + InStorms * Mathf.Clamp(wind, 0f, 1f)) * size * gust;
            var from = on.In(new System.Numerics.Vector3(SkyState.WindWay.X, 0f, SkyState.WindWay.Y));
            // It leans into turns, and lifts its bow when it gets faster. Large ones take longer for that and for coming back.
            float onward = -on.In(on.Speed).Z, step = Mathf.Min(passed, 0.05f), quick = Weighs * Mathf.Lerp(0.6f, 1.15f, Mathf.InverseLerp(0.6f, 1.15f, size));
            if (it.Seen && passed > 0f)
                it.Gains = Mathf.Lerp(it.Gains, (onward - it.Pace) / passed, 1f - Mathf.Exp(-passed * 3f));
            (it.Pace, it.Seen) = (onward, true);
            var bank = new Vector2(-InTurns * Mathf.Clamp(on.Spin / SteepTurn, -1f, 1f), Mathf.Clamp(it.Gains * Surges, -Surge, Surge)) * size;
            it.Banks += ((bank - it.Bank) * quick * quick - it.Banks * 2f * Calms * quick) * step;
            it.Bank += it.Banks * step;
            // It leans away from the wind and swings around that.
            float side = most * (0.35f * from.X + (0.5f + 0.5f * Mathf.Abs(from.X)) * (0.7f * At(6.3, 0f) + 0.3f * At(3.9, 2f))) + it.Bank.X;
            float ahead = most * Lengthwise * (0.35f * from.Z + (0.5f + 0.5f * Mathf.Abs(from.Z)) * (0.7f * At(7.7, 3f) + 0.3f * At(4.7, 4f))) + it.Bank.Y;
            it.Most = Mathf.MoveToward(it.Most, Usual, passed * 0.8f);
            it.Swings += ((it.Leans - it.Jolt) * Stiff * Stiff - it.Swings * 2f * Tires) * Mathf.Min(passed, 0.05f);
            it.Jolt = (it.Jolt + it.Swings * Mathf.Min(passed, 0.05f)).LimitLength(Mathf.Max(it.Most, Pulled * 1.7f * (it.Leans == default ? 0f : 1f)));
            var hit = on.In(new System.Numerics.Vector3(it.Jolt.X, 0f, it.Jolt.Y)) * size;
            (side, ahead) = ((side + hit.X) * it.Free, (ahead + hit.Z) * it.Free);
            it.Rocks = it.Free > 0f;
            Most = Mathf.Max(Most, Mathf.Sqrt(side * side + ahead * ahead));
            var turned = new Basis(Vector3.Up, on.Yaw);
            // Something above the middle goes to +X with a turn around -Z, and to +Z with one around +X.
            var tilt = turned * new Basis(Vector3.Back, -Mathf.DegToRad(side)) * new Basis(Vector3.Right, Mathf.DegToRad(ahead)) * turned.Inverse();
            var middle = new Vector3(on.Middle.X, on.Middle.Y, on.Middle.Z);
            it.Tilt = new Transform3D(tilt, middle - tilt * middle + Vector3.Up * Heaves * it.Free * size * (0.5f + wind) * At(5.1, 5f));
        }
    }

    /// <summary>Tilts what is on a ship along with it, until the next <see cref="Rest"/>.</summary>
    public void Tilt(Node3D? node, ushort ship)
    {
        if (node == null || !_ships.TryGetValue(ship, out var it) || !it.Rocks)
            return;
        _tilted.Add((node, node.Transform));
        node.Transform = it.Tilt * node.Transform;
    }

    /// <summary>The eyes go along, but keep looking exactly where they did, so that every shot still goes there. They only tilt their head a little.</summary>
    public void Carry(Camera3D eyes, ushort ship)
    {
        if (!_ships.TryGetValue(ship, out var it) || !it.Rocks)
            return;
        _tilted.Add((eyes, eyes.Transform));
        float roll = it.Tilt.Basis.GetRotationQuaternion() is var turn ? 2f * new Vector3(turn.X, turn.Y, turn.Z).Dot(eyes.Basis.Z) * (turn.W < 0f ? -1f : 1f) : 0f;
        eyes.Position = it.Tilt * eyes.Position;
        eyes.RotateObjectLocal(Vector3.Back, roll * Follows);
    }
}
