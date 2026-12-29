using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector2 = System.Numerics.Vector2;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks life on an island that drifts. "settler" walks into its trees and walls, picks a plant, empties a chest, makes a fire
/// and leaves a bag. "islander" stands beside them and must see all of it in the same places. "castaway" finds it there after a restart.
/// </summary>
public sealed class AboardPilot : IPilot
{
    private readonly ClientSession _session;
    private readonly string _role;
    private readonly List<string> _problems = [], _notes = [];
    private int _step, _stage, _since, _corrections, _bumps;
    private float _yaw, _worst, _largest;
    private double _clock;
    private bool _done;
    private MovingFrame? _island;
    private IslandShape _shape = null!;
    private Prop _find;
    private ChestSpot _chest;
    private uint _opened;
    private NVector3 _left;

    public AboardPilot(ClientSession session, string role)
    {
        (_session, _role) = (session, role);
        session.Died += (cause, _) => Fail($"died of {cause}");
    }

    public string? Picture { get; private set; }

    private ushort Item(string id) => _session.Data.Find(id)!.Index;
    private int Has(string id) => _session.Pack.CountOf(Item(id));
    private int Slot(string id) => Enumerable.Range(0, _session.Pack.Slots.Count).FirstOrDefault(i => _session.Pack.KindIn(i)?.Id == id, -1);
    private IEnumerable<RemoteObject> Aboard(ObjectKind kind) => _session.Objects.Values.Where(o => o.Kind == kind && o.Frame == _island!.Id);
    private RemoteObject? Chest => Aboard(ObjectKind.Cache).FirstOrDefault(o => NVector3.Distance(o.Placed.Position, _chest.At) < 0.01f);

    /// <summary>Something that came out of the chest and still lies there.</summary>
    private RemoteObject? Around => Aboard(ObjectKind.Drop).FirstOrDefault(o => o.Items.Empty || !_session.Data.Items[o.Items.Item].Large);

    private void Next(string note = "")
    {
        if (note != "")
            _notes.Add(note);
        (_stage, _since) = (_stage + 1, _step);
    }

    private void Fail(string problem)
    {
        _problems.Add(problem);
        _done = true;
    }

    /// <summary>To a place on the island, looking at another.</summary>
    private void GoTo(NVector3 local, NVector3 facing)
    {
        var at = local + _island!.PositionAt(_session.FrameTick(_clock));
        _session.Teleport(at.X, at.Z);
        var way = facing - local;
        _yaw = MathF.Atan2(-way.X, -way.Z);
    }

    /// <summary>Somewhere this far from a thing, where nothing is in the way.</summary>
    private NVector3 Beside(NVector3 thing, float far, NVector3? otherwise = null)
    {
        for (int i = 0; i < 24; i++)
            if (new NVector2(thing.X + MathF.Cos(i * MathF.Tau / 24f) * far, thing.Z + MathF.Sin(i * MathF.Tau / 24f) * far) is var at
                && _shape.GroundAt(at.X, at.Y) is var y && MathF.Abs(y - thing.Y) < 1.2f && !_shape.Covers(at, 0.7f))
                return new NVector3(at.X, y, at.Y);
        return otherwise ?? throw new InvalidOperationException("nowhere to stand");
    }

    /// <summary>How much the ground goes up and down around a thing, where a fire has to stand and people have to walk.</summary>
    private float Unevenness(NVector3 thing)
    {
        float worst = 0f;
        for (int i = 0; i < 36; i++)
        {
            (float sin, float cos) = MathF.SinCos(i * MathF.Tau / 12f);
            var at = new NVector2(thing.X + cos * (1 + i / 12), thing.Z + sin * (1 + i / 12));
            float y = _shape.GroundAt(at.X, at.Y);
            worst += float.IsNaN(y) || _shape.Covers(at, 0.7f) ? 10f : MathF.Abs(y - thing.Y);
        }
        return worst;
    }

    private (NVector3 At, NVector3 Way) _wall;

    /// <summary>The middle of a high wall, and which way from it there is level ground to walk up to it, or null if there is none.</summary>
    private (NVector3 At, NVector3 Way)? FindWall()
    {
        foreach (var wall in _shape.Walls)
        {
            float ground = _shape.GroundAt(wall.Center.X, wall.Center.Z);
            // Anyone who comes a little off the middle of a pillar slides round it.
            if (wall.Size == IslandShape.ChestSize || wall.Center.Y + wall.Size.Y / 2f < ground + 1.5f || MathF.Max(wall.Size.X, wall.Size.Z) < 1.5f)
                continue;
            foreach (float side in new[] { 1f, -1f })
            {
                var way = NVector3.Transform((wall.Size.X < wall.Size.Z ? NVector3.UnitX : NVector3.UnitZ) * side, wall.Turn);
                float thick = MathF.Min(wall.Size.X, wall.Size.Z) / 2f;
                bool free = true;
                for (float far = 2.4f; far > thick + 0.4f; far -= 0.2f)
                    free &= wall.Center + way * far is var from && MathF.Abs(_shape.GroundAt(from.X, from.Z) - ground) < 0.25f
                        && (far < thick + 0.8f || !_shape.Covers(new NVector2(from.X, from.Z), 0.45f));
                if (free)
                    return (wall.Center with { Y = ground }, way);
            }
        }
        return null;
    }

    private NVector3 InFront(ChestSpot chest, float far) => chest.At + new NVector3(MathF.Sin(chest.Yaw), 0f, MathF.Cos(chest.Yaw)) * far;

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        (_step, _clock, Picture) = (_step + 1, clock, null);
        if (_step < 60 || _done)
            return default;
        if (_island == null)
        {
            // Everyone picks the same one, and it is still there after a restart.
            _island = _session.Frames.All.Where(f => (f.LeavesAt - _session.ServerTick(clock)) * SimConfig.TickDelta > 200).MinBy(f => f.Id);
            if (_island == null)
            {
                Fail("no island stays long enough");
                return default;
            }
            _shape = IslandShape.Of(_island.ShapeSeed, _island.Radius);
            _find = _shape.Small(_session.Data.Wild).MinBy(p => Unevenness(p.Position));
            _chest = _shape.Chests[0];
            _since = _step - 1;
            _notes.Add($"on {_shape.Name} ({_island.Id}, {_shape.Biome})");
        }
        int waited = _step - _since;
        if (waited > 30 * 45)
            Fail($"stuck at stage {_stage}, {_session.Predicted.Position} on {_session.Predicted.Frame}, the plant at {_find.Position}, the chest at {_chest.At}, pack {string.Join(", ", _session.Pack.Slots.Where(s => !s.Empty).Select(s => $"{s.Count} {_session.Data.Items[s.Item].Id}"))}");
        else if (_role == "settler")
            return (Settle(waited) ? new Vector2(0, 1) : Vector2.Zero, _yaw, Buttons.None);
        else if (_role == "islander")
            Visit(waited);
        else
            Return(waited);
        return (Vector2.Zero, _yaw, Buttons.None);
    }

    /// <summary>Returns whether to walk.</summary>
    private bool Settle(int waited)
    {
        // Into a tree, a boulder and a wall, where the client and the server must agree on what is solid.
        // The last one is a wall that can be walked at from in front.
        int[] into = [_shape.Rooted.ToList().FindIndex(p => p.IsTree), _shape.Rooted.ToList().FindIndex(p => p.Kind == PropKind.Rock && p.Scale > 0.8f), -2];
        if (_bumps < into.Length)
        {
            int which = into[_bumps];
            if (which == -1)
            {
                _bumps++;
                _since = _step;
                return false;
            }
            if (waited == 1)
            {
                if (which != -2)
                {
                    var goal = _shape.Rooted[which].Position;
                    GoTo(Beside(goal, _shape.Rooted[which].Radius + 2.5f), goal);
                }
                else if (FindWall() is { } found)
                {
                    _wall = found;
                    GoTo(_wall.At + _wall.Way * 2.2f, _wall.At);
                }
                else
                {
                    // Some ruins lie on slopes.
                    _notes.Add("no wall on level ground");
                    _bumps++;
                    _since = _step;
                    return false;
                }
            }
            if (waited == 30)
                (_corrections, _worst) = (_session.Corrections, 0f);
            if (_session.Corrections > _corrections && waited > 30)
                _worst = MathF.Max(_worst, _session.VisualOffset.Length());
            var me = _session.Predicted.Position;
            // On top of a boulder is fine.
            if (waited > 30 && which != -2 && me.Y < _shape.GroundAt(me.X, me.Z) + 0.2f
                && NVector2.Distance(new(me.X, me.Z), new(_shape.Rooted[which].Position.X, _shape.Rooted[which].Position.Z)) < _shape.Rooted[which].Radius * 0.7f)
                Fail($"walked through a {_shape.Rooted[which].Kind}");
            if (waited > 30 && which == -2 && NVector3.Dot(me - _wall.At, _wall.Way) < 0.2f)
                Fail($"walked through a wall: {me - _wall.At} from its foot, which faces {_wall.Way}, after {waited - 30} steps, climbing {_session.Predicted.Climbing}");
            if (waited == 80 && which == -2 && NVector3.Dot(me - _wall.At, _wall.Way) > 1.2f)
                Fail("never reached the wall");
            if (waited == 90)
            {
                // One small one happens when a packet comes late.
                if (_session.Corrections - _corrections is var often && (often > 3 || _worst > (often > 1 ? 0.05f : 0.3f)))
                    _problems.Add($"corrected {_session.Corrections - _corrections} times by up to {_worst:0.00} m at obstacle {_bumps}");
                (_bumps, _since, _largest) = (_bumps + 1, _step, MathF.Max(_largest, _worst));
            }
            return waited is > 30 and < 80;
        }
        switch (_stage)
        {
            case 0 when waited == 2:
                GoTo(Beside(_find.Position, 1.4f), _find.Position);
                _session.GiveItem(Item("stone"), 14);
                _session.GiveItem(Item("branch"), 6);
                break;
            case 0 when waited == 30:
                Picture = "aboard-plants";
                _session.Gather(PropId.OnIsland(_island!.Id, _find.Index));
                Next();
                break;
            case 1 when _session.PickedOn(_island!.Id).Has(_find.Index):
                Next("picked");
                // From the side, so that the chest is seen past them
                GoTo(_chest.At + NVector3.Transform(new NVector3(0.35f, 0f, 1.15f), System.Numerics.Quaternion.CreateFromAxisAngle(NVector3.UnitY, _chest.Yaw)), _chest.At + NVector3.Transform(new NVector3(-0.6f, 0f, 0.15f), System.Numerics.Quaternion.CreateFromAxisAngle(NVector3.UnitY, _chest.Yaw)));
                break;
            // A step closer, so that they face it like people do
            case 2 when waited is > 140 and <= 143:
                return true;
            case 2 when waited > 150 && Chest is { Full: true } chest:
                Picture = "aboard-chest";
                _opened = chest.Id;
                Next();
                break;
            case 3 when waited == 5:
                _session.PickUp(_opened);
                break;
            // The lid goes up, and one thing after another flies out.
            case 3 when waited is 16 or 24 or 32 or 40 or 48 or 56 or 72 or 100:
                Picture = $"aboard-chest-{waited}";
                break;
            case 3 when waited > 130 && waited % 14 == 0 && Around is { } lies:
                GoTo(Beside(lies.Placed.Position, 1f, InFront(_chest, 1.1f)), lies.Placed.Position);
                break;
            case 3 when waited > 130 && waited % 14 == 9 && Around is { } lies:
                _session.PickUp(lies.Id);
                break;
            case 3 when waited > 130 && Around == null && Chest is { State: CacheState.Empty or CacheState.Offers } && _session.Pack.Slots.Count(s => !s.Empty) >= 3:
                Next("chest: " + string.Join(", ", _session.Pack.Slots.Where(s => !s.Empty).Select(s => $"{s.Count} {_session.Data.Items[s.Item].Id}")));
                break;
            case 4 when waited == 30:
                Picture = "aboard-chest-open";
                GoTo(Beside(_find.Position, 1.4f), _find.Position);
                break;
            case 4 when waited == 60:
                _session.Craft(_session.Data.RecipeFor(_session.Data.Items.First(i => i.Stands == ObjectKind.Campfire))!, 1);
                Next();
                break;
            case 5 when Aboard(ObjectKind.Campfire).FirstOrDefault() is { } fire:
                _left = fire.Placed.Position;
                _session.AddFuel(fire.Id, Slot("branch"));
                _session.DropItem(Slot("stone"), 9);
                Next($"fire at {Say(_left)}");
                break;
            case 6 when waited > 60 && Aboard(ObjectKind.Drop).FirstOrDefault(o => o.Items.Count == 9) is { } bag:
                Picture = "aboard-fire";
                Next($"bag at {Say(bag.Placed.Position)}");
                break;
            // The guest looks at all this meanwhile.
            case 7 when waited > 150:
                Compare();
                _done = true;
                break;
        }
        return false;
    }

    private static string Say(NVector3 at) => FormattableString.Invariant($"{at.X:0.00} {at.Y:0.00} {at.Z:0.00}");

    /// <summary>Prints what everyone must agree on.</summary>
    private void Compare()
    {
        foreach (var o in _session.Objects.Values.Where(o => o.Frame == _island!.Id && o.Kind != ObjectKind.Cache).OrderBy(o => o.Kind))
            GD.Print($"[same] {o.Kind} {o.Items.Count} {Say(o.Placed.Position)}");
        GD.Print($"[same] picked {_session.PickedOn(_island!.Id).Finds:x} {_session.PickedOn(_island.Id).Plants:x}");
        _notes.Add($"animals: {_session.Creatures.Values.Count(c => c.Frame == _island.Id)}");
        foreach (var c in _session.Creatures.Values.Where(c => c.Frame == _island.Id))
            if (float.IsNaN(c.PositionAt(_session.ViewTick(_clock), _session.Terrain!).Y))
                _problems.Add($"a {c.Kind} is nowhere");
    }

    private void Visit(int waited)
    {
        switch (_stage)
        {
            case 0 when waited == 2:
                GoTo(Beside(_find.Position, 2.2f), _find.Position);
                break;
            case 0 when waited > 30 && _session.PickedOn(_island!.Id).Has(_find.Index):
                Next("saw it picked");
                break;
            case 1 when Aboard(ObjectKind.Campfire).Any() && Aboard(ObjectKind.Drop).Any(o => o.Items.Count == 9):
                Next("saw the fire and the bag");
                break;
            case 2 when waited > 60:
                var other = _session.Entities.Values.FirstOrDefault(e => e.Sample(_session.ViewTick(_clock)).Frame == _island!.Id);
                if (other == null || NVector3.Distance(other.Sample(_session.ViewTick(_clock)).Position, _session.Predicted.Position) > 6f)
                    _problems.Add("the settler isn't beside them");
                Compare();
                _done = true;
                break;
        }
    }

    private void Return(int waited)
    {
        switch (_stage)
        {
            case 0 when waited == 2:
                GoTo(Beside(_find.Position, 1.8f), _find.Position);
                break;
            case 0 when waited > 60 && Aboard(ObjectKind.Drop).FirstOrDefault(o => o.Items.Count == 9) is { } bag:
                Compare();
                if (Aboard(ObjectKind.Campfire).FirstOrDefault() is not { } fire || fire.SecondsLeft(_session.ServerTick(_clock)) <= 0f)
                    _problems.Add("the fire went out");
                _session.PickUp(bag.Id);
                Next();
                break;
            case 1 when Has("stone") == 9 && !Aboard(ObjectKind.Drop).Any(o => o.Items.Count == 9):
                Next("took the bag");
                GoTo(InFront(_chest, 1.6f), _chest.At);
                break;
            case 2 when waited > 40 && Chest is { } chest:
                if (chest.Full)
                    _problems.Add("the chest is full again");
                Next("the chest is still empty");
                _done = true;
                break;
        }
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        foreach (string p in _problems)
            GD.Print($"[aboard] {_role} PROBLEM: {p}");
        GD.Print($"[aboard] RESULT role={_role} problems={_problems.Count} largest correction {_largest:0.000} m; {string.Join("; ", _notes)}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
