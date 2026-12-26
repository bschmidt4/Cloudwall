using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// "ranger" visits the swamp, the jungle and the volcanic land. They breathe poison air until a mask and an herb end that, pick a lotus
/// where it grows, break a boulder for black glass, and fight what lives in each region with an iron spear.
/// </summary>
public sealed class RegionPilot : IPilot
{
    private readonly ClientSession _session;
    private readonly BeastFighter _fighter;
    private readonly List<string> _problems = [], _notes = [];
    private readonly Dictionary<uint, CreatureKind> _kinds = [];
    private readonly HashSet<CreatureKind> _killed = [];
    private readonly HashSet<string> _taken = [];
    private IEnumerator<(Vector2, float, Buttons)>? _script;
    private int _deaths;
    private bool _done, _shot;

    public RegionPilot(ClientSession session)
    {
        (_session, _fighter) = (session, new BeastFighter(session));
        session.CreatureGone += (id, killed) =>
        {
            if (killed && _kinds.TryGetValue(id, out var kind))
                _killed.Add(kind);
        };
        session.Died += (cause, _) =>
        {
            _deaths++;
            _notes.Add($"died of {cause}");
        };
    }

    public string? Picture { get; private set; }
    private double _clock;
    private NVector3 Me => _session.Predicted.Position;
    private TerrainMap Map => _session.Terrain!;
    private LandMap Land => Map.Land;

    private int Slot(string id) => _session.Pack.Slots.ToList().FindIndex(s => !s.Empty && s.Item == _session.Data.Find(id)!.Index);
    private int Count(string id) => _session.Pack.Slots.Where(s => !s.Empty && s.Item == _session.Data.Find(id)!.Index).Sum(s => s.Count);

    private void Check(bool ok, string problem)
    {
        if (!ok)
            _problems.Add(problem);
    }

    private void Shoot(string name)
    {
        if (_taken.Add(name))
            Picture = name;
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _clock = clock;
        foreach (var c in _session.Creatures.Values)
            _kinds[c.Id] = c.Kind;
        _script ??= Tour().GetEnumerator();
        if (!_done && _script.MoveNext())
            return _script.Current;
        _done = true;
        return default;
    }

    private static IEnumerable<(Vector2, float, Buttons)> Wait(int ticks, float yaw = 0f)
    {
        for (int i = 0; i < ticks; i++)
            yield return (Vector2.Zero, yaw, Buttons.None);
    }

    private float Toward(NVector3 at) => MathF.Atan2(Me.X - at.X, Me.Z - at.Z);

    /// <summary>What grows or stands near a place, nearest first.</summary>
    private IEnumerable<(PropId Id, Prop Prop)> Near(NVector3 at, Func<Prop, bool> suits)
    {
        var (tx, tz) = TerrainMap.TileOf((int)at.X, (int)at.Z);
        return (from x in Enumerable.Range(tx - 8, 17) from z in Enumerable.Range(tz - 8, 17)
                from p in Map.Flora.InTile((x, z)).Concat(Map.Flora.PlantsIn((x, z))) where suits(p)
                select (new PropId((short)x, (short)z, p.Index), p)).OrderBy(p => NVector3.DistanceSquared(p.p.Position, at));
    }

    private IEnumerable<(Vector2, float, Buttons)> Outfit()
    {
        foreach (var (item, count) in new[] { ("iron_spear", 1), ("iron_pick", 1), ("iron_vest", 1), ("herb", 10) })
            if (Slot(item) < 0 && !_session.Pack.Worn.Any(s => !s.Empty && s.Item == _session.Data.Find(item)!.Index))
                _session.GiveItem(_session.Data.Find(item)!.Index, count);
        foreach (var s in Wait(30)) yield return s;
        if (Slot("iron_vest") is >= 0 and var vest)
            _session.Wear(vest);
        foreach (var s in Wait(20)) yield return s;
    }

    private IEnumerable<(Vector2, float, Buttons)> Fight(CreatureKind kind, Landmark place)
    {
        // Level ground, or neither of them gets anywhere
        var at = Near(new NVector3(place.X, 0f, place.Z), p => p.Kind != PropKind.Rock && p.Index < Prop.FirstFind).Select(p => p.Prop.Position).Append(new NVector3(place.X, 0f, place.Z))
            .FirstOrDefault(t => Enumerable.Range(0, 60).All(i => MathF.Abs(Land.HeightAt((int)(t.X + 8f + MathF.Cos(i) * i * 0.2f), (int)(t.Z + MathF.Sin(i) * i * 0.2f)) - t.Y) < 3f
                && !Land.HasWater((int)(t.X + 8f + MathF.Cos(i) * i * 0.2f), (int)(t.Z + MathF.Sin(i) * i * 0.2f))), new NVector3(place.X, 0f, place.Z));
        for (int tries = 0; tries < 3 && !_killed.Contains(kind); tries++)
        {
            foreach (var s in Outfit()) yield return s;
            _session.Teleport(at.X + 8f, at.Z);
            foreach (var s in Wait(45)) yield return s;
            _session.Hold(Math.Max(0, Slot("iron_spear")));
            _session.Summon(kind);
            _fighter.Only = kind;
            int deaths = _deaths;
            for (int i = 0; i < 30 * 35 && !_killed.Contains(kind) && _deaths == deaths; i++)
            {
                if (_session.Vitals is { Poison: > 0f } && Slot("herb") is >= 0 and var herb && i % 15 == 0)
                    _session.Eat(herb);
                var (x, y, yaw, buttons) = _fighter.Decide(_clock);
                if (_fighter.Foe is { } foe && foe.Trail.LegAt(_session.ViewTick(_clock)) is var leg && _session.ViewTick(_clock) - leg.Start > 5)
                    Shoot($"{kind}-{leg.Stance}".ToLowerInvariant());
                yield return (new Vector2(x, y), yaw, buttons);
            }
            foreach (var s in Wait(30)) yield return s;
        }
        Check(_killed.Contains(kind), $"no {kind} was killed");
    }

    private IEnumerable<(Vector2, float, Buttons)> Tour()
    {
        foreach (var s in Wait(60)) yield return s;
        Landmark Place(string name) => Land.Places.First(p => p.Name == name + " 1");

        // The swamp
        var swamp = Place("Swamp");
        var hollow = Map.Flora.Air.Near(swamp.X, swamp.Z, 1500f).Select(h => h.Hollow).Where(h => Near(h.At, p => p.Kind == PropKind.Lotus).Any(p => h.Holds(p.Prop.Position)))
            .MinBy(h => (h.At.X - swamp.X) * (h.At.X - swamp.X) + (h.At.Z - swamp.Z) * (h.At.Z - swamp.Z));
        _session.GiveItem(_session.Data.Find("reed_mask")!.Index, 1);
        foreach (var s in Outfit()) yield return s;
        _session.Teleport(hollow.At.X + hollow.Radius + 9f, hollow.At.Z);
        foreach (var s in Wait(75, Mathf.Pi / 2f)) yield return s;
        Shoot("hollow");
        Check(_session.Vitals is { Poison: 0f }, "poisoned outside of the hollow");
        foreach (var s in Wait(5, Mathf.Pi / 2f)) yield return s;
        var lotus = Near(hollow.At, p => p.Kind == PropKind.Lotus).First(p => hollow.Holds(p.Prop.Position));
        _session.Teleport(lotus.Prop.Position.X + 1.2f, lotus.Prop.Position.Z);
        foreach (var s in Wait(90, Mathf.Pi / 2f)) yield return s;
        Check(_session.Vitals is { Poison: > 0f, Health: < 100f }, "the air did no harm");
        Shoot("lotus");
        _session.Gather(lotus.Id);
        foreach (var s in Wait(30)) yield return s;
        Check(Count("lotus") > 0, "got no lotus");
        _session.Wear(Slot("reed_mask"));
        foreach (var s in Wait(20)) yield return s;
        _session.Eat(Slot("herb"));
        foreach (var s in Wait(90)) yield return s;
        Check(_session.Vitals is { Poison: 0f }, "the mask let poison through");
        foreach (var s in Fight(CreatureKind.Toad, swamp)) yield return s;

        // The jungle
        foreach (var s in Fight(CreatureKind.Cat, Place("Jungle"))) yield return s;
        var fruit = Near(Me, p => p.Kind == PropKind.Fruit).First();
        _session.Teleport(fruit.Prop.Position.X + 1.3f, fruit.Prop.Position.Z);
        foreach (var s in Wait(60, Mathf.Pi / 2f)) yield return s;
        Shoot("fruit");
        _session.Gather(fruit.Id);
        foreach (var s in Wait(30)) yield return s;
        Check(Count("fruit") > 0, "got no fruit");

        // The volcanic land
        var volcano = Place("Volcanic");
        foreach (var s in Outfit()) yield return s;
        var rock = Near(new NVector3(volcano.X, 0f, volcano.Z), p => p.Kind == PropKind.Rock && p.Scale is > 0.7f and < 1.3f
            && MathF.Abs(Land.SurfaceAt(p.Position.X + p.Radius + 0.7f, p.Position.Z) - p.Position.Y) < 0.5f).First();
        _session.Teleport(rock.Prop.Position.X + rock.Prop.Radius + 0.7f, rock.Prop.Position.Z);
        foreach (var s in Wait(45, Mathf.Pi / 2f)) yield return s;
        _session.Hold(Slot("iron_pick"));
        Shoot("volcanic");
        for (int i = 0; i < 30 * 25 && Map.Flora.Stands(rock.Id.Tile, rock.Prop); i++)
            yield return (Vector2.Zero, Toward(rock.Prop.Position), Buttons.Attack);
        Check(!Map.Flora.Stands(rock.Id.Tile, rock.Prop), "the boulder did not break");
        foreach (var s in Wait(45)) yield return s;
        Check(_session.Objects.Values.Any(o => !o.Items.Empty && _session.Data.KindOf(o.Items).Id == "black_glass"), "there was no black glass in the boulder");
        foreach (var s in Fight(CreatureKind.Lizard, volcano)) yield return s;
        Check(_deaths <= 2, $"died {_deaths} times");
    }

    public bool Observe(double tick, NVector3 local, ushort frame)
    {
        bool taken = _shot;
        _shot = Picture != null;
        if (taken)
            Picture = null;
        return _done && !_shot;
    }

    public int Report()
    {
        foreach (string p in _problems)
            GD.Print($"[region] PROBLEM: {p}");
        GD.Print($"[region] RESULT problems={_problems.Count} killed={string.Join(" ", _killed)} corrections={_session.Corrections} {string.Join(", ", _notes)}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
