using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>Building with what was chosen in the build menu: one piece after another, or a whole ship.</summary>
public partial class BuildView
{
    /// <summary>The server takes no more than one in three ticks.</summary>
    private const ulong Pause = 140, TryAgain = 2500, Refused = 1500;
    private const float PlanRange = 40f;

    private readonly StandardMaterial3D _later = Glass(new Color(0.35f, 0.7f, 1f, 0.28f));
    private readonly Node3D _plan = new() { Visible = false };
    private readonly List<(PieceKind Kind, Place At, MeshInstance3D Ghost)> _missing = [];
    /// <summary>Which ship, with how many pieces, the plan was drawn for.</summary>
    private (ushort Ship, int Pieces, ShipDesign? Design) _planned;
    private readonly Dictionary<Slot, ulong> _tried = [];
    /// <summary>The ship that is being built by the design, once it was begun.</summary>
    private ushort _on;
    private bool _begun;
    private int _noRoom;
    private ulong _nextPiece, _nextLook, _layedAt;

    /// <summary>What a click makes, over and over.</summary>
    public PieceKind? Chosen { get; private set; }
    public ShipDesign? Design { get; private set; }
    /// <summary>Whether the player builds with the menu, so that clicks do nothing else.</summary>
    public bool Active => Chosen != null || Design != null || Raised != null;
    /// <summary>Something worth saying in the middle of the screen.</summary>
    public event Action<string>? Told;

    /// <summary>Building takes both hands.</summary>
    private bool HandsFull()
    {
        if (session.Predicted.Burden == Burden.None)
            return false;
        Told?.Invoke(Why(BuildProblem.HandsFull) + ".");
        return true;
    }

    public void Choose(PieceKind kind)
    {
        Stop();
        if (!HandsFull())
            Chosen = kind;
    }

    public void Choose(ShipDesign design)
    {
        Stop();
        if (!HandsFull())
            Design = design;
    }

    public void Stop()
    {
        (Chosen, Design, Raised, _on, _begun, _turns, _planned) = (null, null, null, 0, false, 0, default);
        _tried.Clear();
        _plan.Visible = _ghost.Visible = _stood.Visible = false;
    }

    /// <summary>What is missing in the pack to make some pieces.</summary>
    public List<(ItemKind Kind, int Count)> Lacks(IEnumerable<PieceKind> pieces) => session.God ? []
        : [.. ShipDesign.Needs(pieces, session.Data).Select(n => (n.Kind, Count: n.Count - session.Pack.CountOf(n.Kind.Index))).Where(n => n.Count > 0)];

    private static string Say(IEnumerable<(ItemKind Kind, int Count)> things) => string.Join(", ", things.Select(n => $"{n.Count} {n.Kind.Name.ToLowerInvariant()}"));

    /// <summary>The ship they stand on, if they may build on it, or else the nearest one.</summary>
    public (ShipFrame Ship, Building Home)? OwnShip(float within)
    {
        double tick = session.FrameNow;
        return session.Frames.Ships.Where(s => s.Mine && s.Hull is { Buildings.Count: > 0 })
            .Select(s => (Ship: s, Home: s.Hull!.Buildings.Values.First(), Far: s.Id == session.Predicted.Frame ? -1f : FromShip(s, tick)))
            .Where(s => s.Far < within).OrderBy(s => s.Far).Select(s => ((ShipFrame, Building)?)(s.Ship, s.Home)).FirstOrDefault();
    }

    /// <summary>How far they are from the nearest side of its hull.</summary>
    private float FromShip(ShipFrame ship, double tick)
    {
        var at = ship.PlacedAt(tick, session.Frames).ToLocal(session.Here);
        var (least, most) = ship.Box;
        return NVector3.Distance(at, NVector3.Clamp(at, least, most));
    }

    /// <summary>Where on the line of sight the chosen piece fits best, if that ends in the air, as beside a deck or at the top of a mast.</summary>
    private Vector3? Along(Vector3 from, Vector3 look, float far, float yaw)
    {
        if (Chosen is not { OnShips: true } kind || kind.Shape == PieceShape.Keel)
            return null;
        Vector3? best = null;
        float least = float.MaxValue;
        foreach (var (map, ship) in session.Built)
        {
            if (ship is not { Mine: true })
                continue;
            var on = Under(ship);
            for (float t = 1.5f; t < far; t += 1f)
            {
                var at = from + look * t;
                // Of two that are as close to the line, the nearer one is meant.
                if (map.Nearest(kind, on.ToLocal(at.ToShared()), on.FacingIn(yaw), _turns, out _) is var (_, distance) && distance + t * 0.08f < least)
                    (best, least) = (at, distance + t * 0.08f);
            }
        }
        return best;
    }

    /// <summary>Shows what was chosen, and goes on with a design that was begun.</summary>
    private void AimChosen(Vector3 at, bool hit, float yaw, NVector3 eyes, BuildingMap builds, TerrainMap ground)
    {
        if (Chosen is { } kind)
        {
            Preview(kind, at, hit, yaw, eyes, builds, ground, shipsOnly: !kind.OnLand);
            if (Placing && Lacks([kind]) is { Count: > 0 } lacks)
            {
                (Placing, Problem, _ghost.MaterialOverride) = (false, BuildProblem.Materials, _wrong);
                Prompt = $"The {kind.Item.Name.ToLowerInvariant()} takes {Say(lacks)} more";
            }
            else if (Prompt == "")
                Prompt = kind.OnShips ? "Look at open ground, or at a ship of yours" : "Look at open ground";
        }
        else if (Design is { } design)
            AimDesign(design, at.ToShared(), yaw, eyes, ground);
        if (!Active)
            return;
        var near = !_begun && session.FindPiece(_piece)?.Ship is { Mine: true } ? "X: take it apart   " : "";
        Prompt += $"\n{near}B: other pieces   Right click: stop";
        if (Chosen is { OnShips: true } && OwnShip(12f) is var (_, home))
            Prompt += $"\n{home.Pieces.Count} of {session.Data.Ships!.Pieces} pieces. {BuildMenu.Flies(ShipShape.Of(home), session.Data)}";
    }

    private void AimDesign(ShipDesign design, NVector3 aim, float yaw, NVector3 eyes, TerrainMap ground)
    {
        ulong now = Time.GetTicksMsec();
        if (_on == 0 || session.Frames.Ship(_on)?.Hull is not { Buildings.Count: > 0 })
        {
            if (_on != 0)
            {
                // It was lost, or taken down again.
                Stop();
                return;
            }
            // One that was begun before, or just now
            var begun = session.Frames.Ships.Where(s => s.Mine && s.Hull is { Buildings.Count: > 0 } && design.Begins(s.Hull.Buildings.Values.First()) && FromShip(s, _tick) < PlanRange).OrderBy(s => FromShip(s, _tick)).FirstOrDefault();
            if (begun != null)
                _on = begun.Id;
            else if (_begun && now > _layedAt + Refused)
                // The server refused the first keel.
                _begun = false;
        }
        if (_on == 0)
        {
            LayDesign(design, aim, yaw, eyes, ground, now);
            return;
        }
        var ship = session.Frames.Ship(_on)!;
        var home = ship.Hull!.Buildings.Values.First();
        var on = Under(ship);
        Draw(design, home, on);
        if (_missing.Count == 0)
        {
            Told?.Invoke($"\"{design.Name}\" is finished.");
            Stop();
            return;
        }
        // Only now and then, as it asks the ground about each piece.
        bool look = now >= _nextLook;
        if (look)
            (_nextLook, _noRoom) = (now + 300, 0);
        (PieceKind Kind, Place At)? next = null;
        bool reach = false;
        // What was sent but is not there yet is not paid for either.
        var sent = _missing.Where(m => now < _tried.GetValueOrDefault(PieceForm.SlotOf(m.Kind.Shape, m.At))).Select(m => m.Kind).ToList();
        foreach (var (kind, at, ghost) in _missing)
        {
            bool room = !look && ghost.MaterialOverride != _wrong || look && Shipyard.Room(home, on, kind, at, ground) == BuildProblem.None;
            var middle = on.ToWorld(home.MiddleOf(kind.Shape, at));
            bool can = room && NVector3.Distance(middle, eyes) <= BuildingMap.ShipReach && home.Fits(kind, at) == BuildProblem.None && !StandsIn(kind.Shape, Shipyard.BoxesOf(home, on, kind.Shape, at), middle);
            if (look)
            {
                ghost.MaterialOverride = can ? _fits : room ? _later : _wrong;
                _noRoom += room ? 0 : 1;
            }
            reach |= can;
            if (can && next == null && now >= _tried.GetValueOrDefault(PieceForm.SlotOf(kind.Shape, at)) && Lacks([.. sent, kind]).Count == 0)
                next = (kind, at);
        }
        if (_begun && next is var (make, place) && now >= _nextPiece)
        {
            session.Place(new Site(home.Id, place), make);
            (_nextPiece, _tried[PieceForm.SlotOf(make.Shape, place)]) = (now + Pause, now + TryAgain);
        }
        Placing = !_begun;
        var lacks = Lacks(_missing.Select(m => m.Kind));
        Prompt = $"\"{design.Name}\": {home.Pieces.Count} of {design.Pieces.Count} pieces."
            + (!_begun ? " Click: go on building it" : lacks.Count > 0 && next == null ? " It still takes " + Say(lacks) : reach ? "" : _noRoom == _missing.Count ? " There is no room for the rest here" : " Walk around it, the rest is shown in blue");
    }

    /// <summary>Shows the whole ship where it would lie, stretching away from whoever builds it.</summary>
    private void LayDesign(ShipDesign design, NVector3 aim, float yaw, NVector3 eyes, TerrainMap ground, ulong now)
    {
        var empty = Shipyard.Empty(session.Data.Hulls);
        if (Shipyard.Lay(ground, aim, yaw + MathF.PI + _turns * (MathF.PI / 12f), out var problem) is not { } on)
        {
            _plan.Visible = false;
            Prompt = "Look at open ground to choose where it goes";
            return;
        }
        Draw(design, empty, on);
        if (now >= _nextLook)
        {
            (_nextLook, _noRoom) = (now + 200, 0);
            var others = session.Built.Select(b => (b.Map, Under(b.Ship))).ToList();
            foreach (var (kind, at, ghost) in _missing)
            {
                bool room = Shipyard.Room(empty, on, kind, at, ground) == BuildProblem.None && !Shipyard.Meets(kind.Shape, Shipyard.BoxesOf(empty, on, kind.Shape, at), others);
                ghost.MaterialOverride = room ? _fits : _wrong;
                _noRoom += room ? 0 : 1;
            }
        }
        var (keel, first) = design.Pieces[0];
        Problem = problem != BuildProblem.None ? problem : NVector3.Distance(on.Middle, eyes) > BuildingMap.Reach ? BuildProblem.TooFar
            : NearStart(on.Middle) is not BuildProblem.None and var not ? not : Shipyard.Check(empty, on, keel, first, ground);
        if (Problem == BuildProblem.None && Shipyard.Meets(keel.Shape, Shipyard.BoxesOf(empty, on, keel.Shape, first), session.Built.Select(b => (b.Map, Under(b.Ship)))))
            Problem = BuildProblem.Taken;
        var lacks = Lacks([keel]);
        // The first keel may be on its way.
        Placing = Problem == BuildProblem.None && lacks.Count == 0 && now > _layedAt + Refused;
        _site = new Site(0, default, on.Middle, on.Yaw);
        var all = Lacks(design.Pieces.Select(p => p.Kind));
        Prompt = (Problem != BuildProblem.None ? Why(Problem) : lacks.Count > 0 ? $"To begin, it takes {Say(lacks)} more" : $"Click: begin to build \"{design.Name}\" here") + "   R: turn it"
            + (_noRoom > 0 && Problem == BuildProblem.None ? $"\n{_noRoom} of its pieces have no room here" : "") + (all.Count > 0 && lacks.Count == 0 ? $"\nAll of it takes {Say(all)} more" : "");
    }

    /// <summary>Shows what is missing.</summary>
    private void Draw(ShipDesign design, Building home, in Placed on)
    {
        _plan.Transform = new Transform3D(new Basis(Vector3.Up, on.Yaw), on.Middle.ToGodot());
        _plan.Visible = true;
        var key = (_on, home.Pieces.Count, design);
        if (_planned == key)
            return;
        // What stays keeps its color.
        var before = _missing.ToDictionary(m => PieceForm.SlotOf(m.Kind.Shape, m.At), m => m.Ghost.MaterialOverride);
        _planned = key;
        _nextLook = 0;
        foreach (var (_, _, ghost) in _missing)
            ghost.QueueFree();
        _missing.Clear();
        foreach (var (kind, at) in design.Missing(home))
        {
            var (place, turn) = home.PoseOfNew(kind.Shape, at);
            var ghost = new MeshInstance3D
            {
                Mesh = BuildingField.MeshOf(kind, Prow.Low(kind.Shape, at)), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, MaterialOverride = before.GetValueOrDefault(PieceForm.SlotOf(kind.Shape, at)) ?? _later,
                Transform = new Transform3D(new Basis(new Quaternion(turn.X, turn.Y, turn.Z, turn.W)).Scaled(Vector3.One * 1.005f), place.ToGodot()),
            };
            _plan.AddChild(ghost);
            _missing.Add((kind, at, ghost));
        }
    }

    /// <summary>What a click does with what was chosen.</summary>
    private void BuildChosen()
    {
        if (!Placing)
        {
            if (Problem != BuildProblem.None)
                Told?.Invoke(Why(Problem) + ".");
            return;
        }
        if (Raised is { } raised && _stand is var (yaw, ahead, turned))
            session.StandUp(yaw, ahead, turned, raised);
        else if (Chosen is { Shape: PieceShape.Hatch } hatch && _hatch is { } down)
            session.PlaceHatch(down, hatch);
        else if (Chosen is { } kind && _site is { } site)
            session.Place(site, kind);
        else if (Design is { } design)
        {
            _begun = true;
            if (_on == 0 && _site is { } where)
            {
                session.Place(where, design.Pieces[0].Kind);
                _layedAt = Time.GetTicksMsec();
            }
        }
    }
}
