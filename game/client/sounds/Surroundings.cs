using System;
using System.Collections.Generic;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>How things are where the player is, for what is heard all around.</summary>
/// <param name="Buried">1 for someone well below the ground.</param>
/// <param name="Roofed">Whether something keeps the rain off.</param>
/// <param name="Speed">How fast the air goes past them, in meters per second.</param>
/// <param name="Aloft">Whether they are over the void: on a cloud island, on a ship or in the air there.</param>
public readonly record struct Whereabouts(Biome Region, SkyState Sky, FallKind Falls, float Buried, float Daylight, bool Roofed, float Speed, bool Aloft, Vector3 At);

/// <summary>Wind, rain, birds and water: what is heard without anything happening. All of it fades from one place to the next.</summary>
public sealed class Surroundings(ClientSession session)
{
    private double _time, _look, _water;
    private double _single = 12.0;
    private float _roof;
    private Vector3? _stream, _falls;
    private readonly Dictionary<ushort, double> _creaks = [];

    /// <summary>How much there is of each loop, from 0 to 1. Public for checks.</summary>
    public static IEnumerable<(string Name, float Share)> Mix(Whereabouts w, float roof)
    {
        float open = 1f - w.Buried, sky = open * (1f - 0.45f * roof), night = 1f - w.Daylight;
        float wet = w.Falls == FallKind.Rain ? w.Sky.Falling : 0f, wild = MathF.Max(MathF.Max(w.Sky.Sand, w.Sky.Frost), w.Falls == FallKind.Snow ? w.Sky.Falling * 0.4f : 0f);
        // Nobody sings in the rain, or while a storm blows.
        float calm = open * Math.Clamp(1f - wet * 1.6f - wild * 1.5f - w.Sky.Ash - w.Sky.Bolts, 0f, 1f) * (1f - 0.35f * roof) * (w.Aloft ? 0.55f : 1f) * Math.Clamp(1.4f - w.Speed / 12f, 0f, 1f);
        float birds = w.Region switch { Biome.Meadow => 0.8f, Biome.Forest => 1f, Biome.Highlands => 0.5f, Biome.Jungle => 0.25f, _ => 0f };
        float crickets = w.Region switch { Biome.Meadow => 0.9f, Biome.Forest => 0.75f, Biome.Highlands => 0.45f, Biome.Canyon => 0.5f, Biome.Jungle => 0.4f, _ => 0f };
        yield return ("around-birds", birds * calm * w.Daylight);
        yield return ("around-crickets", crickets * calm * night * 0.8f);
        yield return ("around-swamp", (w.Region == Biome.Swamp ? 0.9f : 0f) * calm);
        yield return ("around-jungle", (w.Region == Biome.Jungle ? 0.9f : 0f) * calm);
        float blows = w.Region switch { Biome.Void => 0.75f, Biome.Mountains => 0.7f, Biome.Highlands => 0.45f, Biome.Volcanic => 0.6f, Biome.Canyon => 0.45f, _ => 0.28f };
        if (w.Aloft)
            blows = MathF.Max(blows, 0.6f);
        yield return ("around-wind", sky * Math.Clamp(blows * (0.6f + 0.6f * w.Sky.Wind) + MathF.Min(0.5f, w.Speed / 30f), 0f, 1f));
        yield return ("around-gale", sky * Math.Clamp(MathF.Max(wild, MathF.Max((w.Sky.Wind - 0.65f) * 2f, (w.Speed - 9f) / 14f)), 0f, 1f));
        yield return ("around-rain", open * (1f - roof) * Math.Clamp(wet * 1.5f, 0f, 0.9f));
        yield return ("around-roof", open * roof * Math.Clamp(wet * 1.5f, 0f, 0.9f));
        yield return ("around-downpour", sky * Math.Clamp((wet - SkyState.Heavy) * 2.2f, 0f, 1f));
        yield return ("around-cave", w.Buried * 0.8f);
        yield return ("around-drips", w.Buried * 0.7f);
        yield return ("around-depths", w.Buried * (w.Region == Biome.Volcanic ? 0.9f : 0.35f));
    }

    public void Draw(in Whereabouts w, float delta)
    {
        _time += delta;
        _roof = Mathf.MoveToward(_roof, w.Roofed ? 1f : 0f, delta * 1.5f);
        if (_time < _look)
            return;
        _look = _time + 0.15;
        foreach (var (name, share) in Mix(w, _roof))
            Sounds.Keep(this, name, null, share);
        Sounds.Echo(w.Buried);
        Water(w);
        Islands(w);
        Ships(w.At);
        if (_time > _single)
            Single(w);
    }

    /// <summary>Looks for running water around, and hears it from there.</summary>
    private void Water(in Whereabouts w)
    {
        if (_time > _water)
        {
            _water = _time + 0.7;
            (_stream, _falls) = (null, null);
            if (session.Terrain?.Land is { } land && w.At.Y > -60f)
            {
                float nearest = float.MaxValue, nearestFall = float.MaxValue;
                for (int ring = 0; ring < 6; ring++)
                    for (int i = 0; i < (ring == 0 ? 1 : 12); i++)
                    {
                        float far = ring switch { 0 => 0f, 1 => 6f, 2 => 14f, 3 => 26f, 4 => 60f, _ => 110f };
                        var (sin, cos) = MathF.SinCos((i + ring * 0.5f) * MathF.Tau / 12f);
                        float x = w.At.X + sin * far, z = w.At.Z + cos * far, top = land.WaterAt(x, z, out var flow);
                        if (!float.IsFinite(top) || flow.LengthSquared() < 0.09f)
                            continue;
                        var at = new Vector3(x, top, z);
                        float away = at.DistanceTo(w.At);
                        var way = System.Numerics.Vector3.Normalize(flow with { Y = 0f } + new System.Numerics.Vector3(1e-4f, 0f, 0f)) * 9f;
                        float after = land.WaterAt(x + way.X, z + way.Z, out _);
                        // It drops, or runs over the edge of the land.
                        bool falls = float.IsFinite(after) ? top - after > 3.5f : !land.IsLand((int)MathF.Floor(x + way.X), (int)MathF.Floor(z + way.Z));
                        if (falls && away < nearestFall)
                            (_falls, nearestFall) = (at, away);
                        else if (!falls && ring < 4 && away < nearest)
                            (_stream, nearest) = (at, away);
                    }
            }
        }
        // One place moves along with the player, instead of many that begin and end.
        if (_stream is { } stream)
            Sounds.Keep(this, "stream", stream, 0.9f * (1f - w.Buried));
        if (_falls is { } drop)
            Sounds.Keep(this, "falls", drop, 1f - 0.7f * w.Buried);
    }

    /// <summary>Rivers, lava and fires on the islands around. They are heard from wherever they are closest, and rivers also from where they fall off the edge.</summary>
    private void Islands(in Whereabouts w)
    {
        foreach (var frame in session.Frames.All)
        {
            Vector3 middle = frame.PositionAt(session.FrameNow).ToGodot(), here = w.At - middle;
            if ((here with { Y = 0f }).Length() > frame.Radius + 150f || IslandShape.Seen(frame.ShapeSeed, frame.Radius) is not { } shape)
                continue;
            var flat = new System.Numerics.Vector2(here.X, here.Z);
            if (shape.Stream.Count > 1)
            {
                bool lava = shape.Wonders.Stream == StreamKind.Lava;
                var (near, last) = (shape.Stream[0], shape.Stream[^1]);
                foreach (var step in shape.Stream)
                    if (System.Numerics.Vector2.DistanceSquared(step.At, flat) < System.Numerics.Vector2.DistanceSquared(near.At, flat))
                        near = step;
                Sounds.Keep(shape, lava ? "lava" : "stream", middle + new Vector3(near.At.X, near.Level, near.At.Y), 0.9f);
                Sounds.Keep(shape, "falls", middle + new Vector3(last.At.X, last.Level - 4f, last.At.Y), lava ? 0.6f : 1f, lava ? 0.6f : 1f);
            }
            if (shape.Embers is not { Squares.Count: > 0 } embers)
                continue;
            var (fire, away, many) = (System.Numerics.Vector2.Zero, float.MaxValue, 0);
            foreach (var square in embers.Squares.Keys)
            {
                var at = Wildfire.MiddleOf(square);
                float far = System.Numerics.Vector2.Distance(at, flat);
                many += far < 25f ? 1 : 0;
                if (far < away)
                    (fire, away) = (at, far);
            }
            Sounds.Keep(embers, "fire", middle + new Vector3(fire.X, shape.GroundAt(fire.X, fire.Y) + 0.5f, fire.Y), MathF.Min(1f, 0.6f + many * 0.05f), 0.85f);
        }
    }

    /// <summary>Wood and ropes of ships close by.</summary>
    private void Ships(Vector3 here)
    {
        foreach (var ship in session.Frames.Ships)
        {
            var placed = ship.PlacedAt(session.FrameNow, session.Frames);
            Vector3 at = placed.Middle.ToGodot();
            if (at.DistanceTo(here) > 70f)
                continue;
            float speed = placed.Speed.Length();
            if (!_creaks.TryGetValue(ship.Id, out double next))
                _creaks[ship.Id] = next = _time + 2.0 + 4.0 * GD.Randf();
            if (_time < next)
                continue;
            _creaks[ship.Id] = _time + (3.5 + 7.0 * GD.Randf()) / (1.0 + speed * 0.12 + Mathf.Abs(placed.Spin) * 6.0);
            var (least, most) = ship.Box;
            var there = placed.ToWorld(new System.Numerics.Vector3(Mathf.Lerp(least.X, most.X, GD.Randf()), Mathf.Lerp(least.Y, most.Y, 0.2f + 0.3f * GD.Randf()), Mathf.Lerp(least.Z, most.Z, GD.Randf()))).ToGodot();
            float which = GD.Randf();
            Sounds.At(which < 0.6f ? "ship-creaks" : which < 0.8f ? "ship-groans" : "sail-flaps", which < 0.8f ? there : there + Vector3.Up * 5f, speed < 1f ? -5f : 0f);
        }
    }

    /// <summary>A single animal somewhere, now and then.</summary>
    private void Single(in Whereabouts w)
    {
        _single = _time + 14.0 + 30.0 * GD.Randf();
        float turn = GD.Randf() * Mathf.Tau, far = 18f + 22f * GD.Randf();
        Vector3 there = w.At + new Vector3(Mathf.Cos(turn) * far, 4f + 10f * GD.Randf(), Mathf.Sin(turn) * far);
        bool dry = w.Sky.Falling < 0.3f && w.Sky.Sand + w.Sky.Ash + w.Sky.Frost < 0.2f, day = w.Daylight > 0.6f;
        if (w.Buried > 0.8f)
        {
            Sounds.At("bat-calls", w.At + new Vector3(Mathf.Cos(turn) * 9f, 2f, Mathf.Sin(turn) * 9f));
            return;
        }
        if (!dry || w.Buried > 0f)
            return;
        // Gulls live along the edge of the land, and on the islands beyond.
        bool shore = w.Aloft || session.Terrain?.Land is { } land && new Vector2(w.At.X, w.At.Z) is var flat && flat.Length() > 1f && land.EdgeRadius(flat.X / flat.Length(), flat.Y / flat.Length()) - flat.Length() < 160f;
        string? call = (w.Region, day) switch
        {
            (Biome.Swamp, _) => "frog-calls", (Biome.Jungle, false) => "frog-calls",
            _ when shore && day => "gulls",
            (Biome.Canyon or Biome.Volcanic or Biome.Mountains or Biome.Highlands, true) => "crow-calls",
            (Biome.Forest, true) when GD.Randf() < 0.4f => "crow-calls",
            (Biome.Forest or Biome.Mountains, false) when GD.Randf() < 0.3f => "wolf-howls",
            _ => null,
        };
        if (call == "frog-calls")
            there.Y = w.At.Y;
        if (call == "wolf-howls")
            there = w.At + (there - w.At) * 5f;
        if (call != null)
            Sounds.At(call, there);
    }
}
