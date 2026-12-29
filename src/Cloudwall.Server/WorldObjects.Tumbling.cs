using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>
/// How dropped things fall on islands and ships. Those move, and the physics only knows a world that stands still, so there they are moved here: along
/// with what they are on, one step for each tick, until they lie flat.
/// </summary>
public sealed partial class WorldObjects
{
    /// <summary>As strong as in the physics.</summary>
    private const float Pull = 15.7f;
    /// <summary>How much of its speed something keeps when it bounces, and in each tick that it slides.</summary>
    private const float Springs = 0.3f, BallSprings = 0.5f, Slides = 0.8f, BallRolls = 0.92f;
    /// <summary>Ground that is steeper than this holds nothing, and what lands there slides down.</summary>
    private const float Steep = 0.5f, SteepSlides = 0.93f;
    /// <summary>After this long it lies still, wherever that is.</summary>
    private const int LongestTumble = 6 * SimConfig.TickRate;
    /// <summary>What falls further than this has missed what it was on.</summary>
    private const float Missed = 200f;

    /// <summary>Dropped things on islands and ships that haven't come to rest.</summary>
    private readonly HashSet<uint> _tumbling = [];
    private readonly List<uint> _still = [];

    /// <summary>What there is to fall on. Without it, nothing on islands and ships falls.</summary>
    internal ICollisionWorld? Ground { get; set; }

    private Lump LumpOf(Item item) => item.Kind == ObjectKind.Drop ? Lying.Of(item.Contents, _data) : default;
    internal Lump LumpOf(uint id) => LumpOf(_items[id]);

    /// <summary>Lying across the way it is thrown, so that nothing long is pushed through the wall behind.</summary>
    private static Quaternion Tossed(Vector3 velocity)
    {
        float yaw = velocity.X * velocity.X + velocity.Z * velocity.Z > 0.01f ? MathF.Atan2(velocity.X, velocity.Z) + MathF.PI / 2f + (Random.Shared.NextSingle() - 0.5f) * 0.7f : Random.Shared.NextSingle() * MathF.Tau;
        return Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
    }

    /// <summary>Turns over the way it is thrown, and a little to the sides.</summary>
    private static Vector3 SpinOf(Vector3 velocity)
    {
        static float Any() => Random.Shared.NextSingle() - 0.5f;
        var over = Vector3.Cross(Vector3.UnitY, velocity);
        return (over.LengthSquared() > 0.01f ? Vector3.Normalize(over) * (3f + 3f * Random.Shared.NextSingle()) : default) + new Vector3(Any(), Any(), Any()) * 2f;
    }

    /// <summary>Something that leans on another thing stays that way after this many tries.</summary>
    private const int MostTips = 3;

    /// <summary>
    /// Which way to turn something flat that has come to rest on its edge, or null if it lies as it should. Its body is a box, which can stand there, but
    /// a feather or a piece of meat can't.
    /// </summary>
    private Vector3? Topple(Item item)
    {
        var lump = LumpOf(item);
        var up = Vector3.Transform(Vector3.UnitY, item.Pose.Rotation);
        if (lump.Round || lump.Size.Y == 0f || lump.Size.Y > 0.6f * MathF.Min(lump.Size.X, lump.Size.Z) || MathF.Abs(up.Y) > 0.75f)
            return null;
        // Whichever side is nearer
        var over = Vector3.Cross(up, up.Y < 0f ? -Vector3.UnitY : Vector3.UnitY);
        return Vector3.Normalize(over) * 9f;
    }

    /// <summary>Lets items fall on an island or ship.</summary>
    /// <param name="local">Where they start, and <paramref name="velocity"/> how fast, both measured from it.</param>
    public uint ThrowAboard(ushort island, Vector3 local, ItemStack[] contents, Vector3 velocity, Quaternion? lies = null)
    {
        uint id = AddAboard(island, new ObjectPose(local, lies ?? Tossed(velocity)), ObjectForm.Drop, contents);
        Loosen(id);
        (_items[id].Velocity, _items[id].Turning) = (velocity, SpinOf(velocity));
        return id;
    }

    /// <summary>Lets something that lies on an island or ship fall again, as what it lay on may be gone.</summary>
    internal void Loosen(uint id)
    {
        if (_items[id] is not { Kind: ObjectKind.Drop, Frame: not 0, Prop: false } item)
            return;
        if (item.Moving)
            return;
        (item.Moving, item.Velocity, item.Turning, item.ReachedTick, item.SlowTicks) = (true, default, default, _tick, 0);
        _tumbling.Add(id);
    }

    /// <summary>Lets one object fall on as another one did that it takes the place of.</summary>
    private void GoOn(Item old, Item next)
    {
        if (!old.Moving || old.Frame == 0 || next.Frame != old.Frame)
            return;
        Loosen(next.Id);
        (next.Velocity, next.Turning, next.ReachedTick) = (old.Velocity, old.Turning, old.ReachedTick);
    }

    /// <summary>Moves everything on by a tick.</summary>
    private void Tumble()
    {
        if (_tumbling.Count == 0 || Ground == null)
            return;
        _still.Clear();
        List<uint>? lost = null;
        foreach (uint id in _tumbling)
            switch (Tumble(_items[id]))
            {
                case true: _still.Add(id); break;
                case null: (lost ??= []).Add(id); break;
            }
        foreach (uint id in _still)
        {
            var item = _items[id];
            _tumbling.Remove(id);
            (item.Moving, item.Velocity, item.Turning) = (false, default, default);
            item.Round();
            item.Pose = _frames.At(item.Frame, _tick).ToWorld(item.Local);
            _rested.Add(id);
            _unsaved.Add(id);
        }
        // One of them may have joined another already.
        foreach (uint id in _still)
            JoinPile(id);
        foreach (uint id in lost ?? [])
        {
            // Over the edge, and on through the open air
            var item = _items[id];
            var on = _frames.At(item.Frame, _tick);
            var pose = on.ToWorld(item.Local);
            Vector3 speed = on.Out(item.Velocity) + on.VelocityAt(pose.Position), spin = on.Out(item.Turning);
            Push(Move(id, 0, pose), speed, spin);
        }
    }

    /// <returns>Whether it lies still now, or null if there is nothing below it any more.</returns>
    private bool? Tumble(Item item)
    {
        const float dt = SimConfig.TickDelta;
        var on = _frames.At(item.Frame, _tick);
        var lump = LumpOf(item);
        var (at, turn) = item.Local;
        Vector3 v = item.Velocity - new Vector3(0f, Pull * dt, 0f), spin = item.Turning;
        bool Meets(Vector3 from, Vector3 to, out Vector3 hit)
        {
            bool any = Ground!.Ray(on.ToWorld(from), on.ToWorld(to), out hit);
            hit = on.ToLocal(hit);
            return any;
        }

        // Ahead, for walls. What is not steep is ground, and dealt with below.
        var ahead = new Vector3(v.X, 0f, v.Z) * dt;
        if (ahead.LengthSquared() > 1e-8f)
        {
            Vector3 way = Vector3.Normalize(ahead), aside = new(-way.Z, 0f, way.X), before = at + new Vector3(0f, 0.05f, 0f);
            // Never further than its own middle is from the wall, or something long would be thrown back from far away.
            float room = MathF.Min(lump.Above(turn, way), 0.25f);
            if (Meets(before, before + ahead + way * room, out var wall))
            {
                var normal = -way;
                if (Meets(before + aside * 0.08f, before + aside * 0.08f + way * (Vector3.Distance(before, wall) + 0.3f), out var beside) && Meets(before + new Vector3(0f, 0.08f, 0f), before + new Vector3(0f, 0.08f, 0f) + way * (Vector3.Distance(before, wall) + 0.3f), out var over)
                    && Vector3.Cross(beside - wall, over - wall) is var c && c.LengthSquared() > 1e-10f)
                    normal = Vector3.Normalize(Vector3.Dot(c, way) > 0f ? -c : c);
                if (normal.Y < 0.6f)
                {
                    normal = Vector3.Normalize(normal with { Y = 0f });
                    float into = Vector3.Dot(v, normal);
                    if (into < 0f)
                        v -= normal * into * (1f + (lump.Round ? BallSprings : Springs));
                    ahead = default;
                }
            }
        }
        at += ahead;

        // Below
        float above = lump.Above(turn, Vector3.UnitY), sinks = v.Y * dt;
        const float start = 0.25f;
        bool lies = false;
        Vector3 up = Vector3.UnitY;
        if (v.Y <= 0f)
        {
            Vector3 top = at + new Vector3(0f, start, 0f), down = new(0f, -start + sinks - above - 0.02f, 0f);
            // Something may be right above it.
            if (Meets(at, top, out var roof))
                top = roof - new Vector3(0f, 0.02f, 0f);
            if (Meets(top, at + down with { Y = sinks - above - 0.02f }, out var ground))
            {
                lies = true;
                item.Waits = false;
                const float apart = 0.1f, near = 0.45f;
                float? Rise(float x, float z) => Meets(ground + new Vector3(x, near, z), ground + new Vector3(x, -near, z), out var there) ? (there.Y - ground.Y) / apart : null;
                // At a step or a crease the two sides differ, and it lies on the one that is flatter.
                static float Slope(float? ahead, float? behind) => (ahead, -behind) switch
                {
                    ({ } a, { } b) => MathF.Abs(a - b) < 0.5f ? (a + b) / 2f : MathF.Abs(a) < MathF.Abs(b) ? a : b,
                    var (a, b) => a ?? b ?? 0f,
                };
                up = Vector3.Normalize(new Vector3(-Slope(Rise(apart, 0f), Rise(-apart, 0f)), 1f, -Slope(Rise(0f, apart), Rise(0f, -apart))));
                bool steep = up.Y < Steep;
                if (steep)
                {
                    // Pushed out of it sideways, as upwards would be far
                    float inside = lump.Above(turn, up) - (at.Y + sinks - ground.Y) * up.Y;
                    at += new Vector3(0f, sinks, 0f) + up * Math.Clamp(inside, 0f, 0.15f);
                }
                else
                    at.Y = ground.Y + lump.Above(turn, up) / up.Y;
                float into = Vector3.Dot(v, up);
                if (into < 0f)
                    v -= up * into * (into < -1.2f ? 1f + (lump.Round ? BallSprings : Springs) : 1f);
                // Only a steep slope keeps something sliding that is slow already.
                v *= lump.Round ? BallRolls : steep ? SteepSlides : v.Length() < 1f && up.Y > 0.75f ? 0.3f : Slides;
                if (lump.Round)
                    spin = Vector3.Cross(up, v) / (lump.Size.X / 2f);
                else
                {
                    var flat = lump.Flat(turn, up);
                    turn = Quaternion.Slerp(turn, flat, 0.3f);
                    spin *= 0.75f;
                }
            }
            else if (!Ground!.Ray(on.ToWorld(at), on.ToWorld(at) - new Vector3(0f, Missed, 0f), out var far, out ushort ship) || _frames.FrameOf(far, ship, item.Frame, _tick) != item.Frame)
            {
                if (item.Waits)
                    return _tick - item.ReachedTick >= LongestTumble;
                (item.Local, item.Velocity, item.Turning) = (new ObjectPose(at, turn), v, spin);
                return null;
            }
            else
                at.Y += sinks;
        }
        else
            at.Y += sinks;
        if (spin.LengthSquared() > 1e-6f)
            turn = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.Normalize(spin), spin.Length() * dt) * turn);

        var rest = lump.Flat(turn, up);
        bool settled = lies && v.Length() < 0.25f && MathF.Abs(Quaternion.Dot(turn, rest)) > 0.9998f;
        item.SlowTicks = settled ? item.SlowTicks + 1 : 0;
        bool still = item.SlowTicks >= 4 || (lies && _tick - item.ReachedTick >= LongestTumble);
        if (still)
            (at, turn) = (at with { Y = at.Y + (lump.Above(rest, up) - lump.Above(turn, up)) / MathF.Max(up.Y, Steep) }, rest);
        (item.Local, item.Velocity, item.Turning) = (new ObjectPose(at, turn), v, spin);
        return still;
    }
}
