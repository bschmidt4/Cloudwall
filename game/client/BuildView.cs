using System;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>Shows where the piece in the player's hand or on their shoulder would go, and finds the piece they look at.</summary>
public partial class BuildView(ClientSession session, BuildingCollision solid, ICollisionWorld world) : Node3D
{
    private const float UseReach = 3.5f;
    private readonly ICollisionWorld _world = world;

    private readonly MeshInstance3D _ghost = new() { Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    private readonly StandardMaterial3D _fits = Glass(new Color(0.35f, 0.9f, 0.45f, 0.45f)), _wrong = Glass(new Color(0.95f, 0.3f, 0.25f, 0.45f));
    private readonly PhysicsRayQueryParameters3D _ray = new() { CollisionMask = GodotCollision.WorldLayer | GodotCollision.CartLayer };
    /// <summary>What goes in the ground for a cellar: the way down, and the room at the end of it.</summary>
    private readonly ArrayMesh _cellar = new();
    private Site? _site;
    private NVector3? _hatch;
    private int _turns;
    private ushort? _carried;
    private uint _piece;
    /// <summary>Whether what is shown is in hand, and not on the shoulder.</summary>
    private bool _inHand;

    public BuildView() : this(null!, null!, null!) { }

    /// <summary>What the player last asked about, and when.</summary>
    private uint _asked;
    private ulong _askedAt;
    private bool _mends;

    /// <summary>What the keys would do right now.</summary>
    public string Prompt { get; private set; } = "";
    private bool IsMyBed => _piece != 0 && session.Bed.Piece == _piece;
    /// <summary>Whether E would open a door or chest, or choose a bed.</summary>
    public bool CanUse => !IsMyBed && _piece != 0 && _near && session.Predicted.Burden != Burden.Helm && session.FindPiece(_piece)?.Piece.Shape is { } shape
        && (shape == PieceShape.Door || shape is PieceShape.Chest or PieceShape.Bed or PieceShape.Engine or PieceShape.Post && !session.Predicted.Burden.Mounted() || shape == PieceShape.Helm && AtHelm);
    private bool AtHelm => session.Predicted is { Burden: Burden.None, Grounded: true } me && session.FindPiece(_piece) is var (_, building, piece, ship) && ship?.Id == me.Frame
        && ShipRules.AtHelm(building.MiddleOf(piece), me.Position);
    public string UsePrompt => session.FindPiece(_piece)?.Piece is not { } p ? "" : p.Shape switch
    {
        PieceShape.Chest => "E: open the chest",
        PieceShape.Engine => "E: put fuel into the engine",
        PieceShape.Post => "E: see where your ships are",
        PieceShape.Helm => session.StateOf(session.Predicted.Frame).Steered ? "Someone else is steering" : "E: take the helm",
        PieceShape.Bed => "E: make this your bed",
        _ => p.Open ? "E: close the door" : "E: open the door",
    };
    /// <summary>There is nothing to do with it, so other things nearby can still be used.</summary>
    private string MyBed => !IsMyBed || !_near ? "" : session.Bed.In is > 0 and var wait
        ? $"Your bed. You can wake up here again in {(wait > 90 ? $"{Math.Ceiling(wait / 60)} minutes" : $"{Math.Ceiling(wait)} seconds")}\n" : "Your bed. You wake up here if you die\n";
    /// <summary>The middle of the piece the player looks at, if there is one.</summary>
    public Vector3? LooksAt => session.FindPiece(_piece) is var (_, building, piece, ship) ? Under(ship).ToWorld(building.MiddleOf(piece)).ToGodot() : null;
    private bool _near;
    /// <summary>The moment that ships are drawn at, which is not where they are solid.</summary>
    private double _tick;
    /// <summary>Where the grid of a building is, as drawn.</summary>
    /// <summary>Whether it shows where something would go.</summary>
    public bool Plans => _ghost.Visible || _plan.Visible || _stood.Visible;

    private Placed Under(ShipFrame? ship) => ship?.PlacedAt(_tick, session.Frames) ?? default;
    public BuildProblem Problem { get; private set; }
    public bool Placing { get; private set; }

    private static StandardMaterial3D Glass(Color color) => new()
    {
        AlbedoColor = color, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, NoDepthTest = false,
    };

    public override void _Ready()
    {
        AddChild(_ghost);
        AddChild(_plan);
        AddChild(_stood);
        foreach (var (at, size) in new[]
        {
            (new Vector3(1f, 0f, 2.5f), new Vector3(2f, 0.3f, 5f)), (new Vector3(1f, 0f, 8f), new Vector3(6f, 0.1f, 6f)),
        })
        {
            var box = new BoxMesh { Size = size }.SurfaceGetArrays(0);
            box[(int)Mesh.ArrayType.Vertex] = box[(int)Mesh.ArrayType.Vertex].AsVector3Array().Select(v => v + at).ToArray();
            _cellar.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, box);
        }
    }

    public static string Why(BuildProblem problem) => problem switch
    {
        BuildProblem.Taken => "Something is already there",
        BuildProblem.Unsupported => "Nothing there is strong enough to hold it up",
        BuildProblem.NeedsDoorway => "A door needs a doorway",
        BuildProblem.NeedsFloor => "That needs a floor to stand on",
        BuildProblem.Uneven => "The ground there is too high, too low or too wet. Dig or raise it with a shovel",
        BuildProblem.Blocked => "Something is in the way",
        BuildProblem.TooFar => "That is too far away",
        BuildProblem.Claimed => "Someone else has built close by. Only people they allow can build, dig or plant here",
        BuildProblem.NearStart => "Nobody can build, dig or plant this close to where new players arrive",
        BuildProblem.Full => "There is no room for any more pieces",
        BuildProblem.Private => "Only the owner and people they allow can do that",
        BuildProblem.NotEmpty => "Empty it first",
        BuildProblem.NeedsHammer => "You need a hammer in hand for that",
        BuildProblem.HandsFull => "Your hands are full",
        BuildProblem.Materials => "You don't have enough materials for that",
        BuildProblem.TooThin => "There is not enough ground above. Raise it with a shovel, or dig another way",
        BuildProblem.BuiltAbove => "Something built above reaches down there. Take it down and build it again",
        BuildProblem.NotYours => "You can only dig tunnels where your own claim is above",
        BuildProblem.TunnelsFull => "This cellar already has as many tunnels as it can hold",
        BuildProblem.NearCave => "Nobody can build, dig or plant this close to a cave",
        BuildProblem.Littered => "Too much is lying around in the world. Use up some logs first, or cut them into planks",
        BuildProblem.TakenBed => "Someone else sleeps in this bed",
        BuildProblem.PackFull => "Your pack is full",
        BuildProblem.Soil => "That does not grow in this region",
        BuildProblem.TreesTooClose => "Another tree is too close. Leave about 8 m between them",
        BuildProblem.JustHit => "Someone just damaged it. Wait a moment",
        BuildProblem.NearArrivals => "Nobody can break into anything from here. This is where new players arrive",
        BuildProblem.NotHere => "Fire powder can't be set off here",
        BuildProblem.NeedsMast => "It hangs on a mast. Build one of pillars first",
        BuildProblem.NeedsTallMast => "It needs a mast of two pillars, and hangs from the upper one",
        BuildProblem.OnlyOnShips => "That is only for ships, which begin with a keel",
        BuildProblem.NotOnShips => "That can't be built on a ship",
        BuildProblem.ShipTooLarge => "A ship can't get any larger that way",
        BuildProblem.NeedsProw => "It hangs on the tip of a bow that points ahead. Build one first",
        BuildProblem.OneFigurehead => "This ship already has a figurehead",
        BuildProblem.OneHelm => "This ship already has a helm",
        BuildProblem.NeedsSky => "There is no open sky above",
        BuildProblem.Moves => "The ground there is moving. Wait until it stands still",
        BuildProblem.FirstKeel => "The whole ship hangs from this keel. Take down everything else first",
        BuildProblem.Crewed => "Its crew still holds this ship",
        BuildProblem.OwnShip => "Your own ship is in the way of the shot",
        BuildProblem.NoShore => "To tie up a ship, stop it close to land or an island",
        BuildProblem.HelmTaken => "Someone else is steering",
        BuildProblem.OnlyFuel => "Only things that burn go into an engine, such as charcoal",
        BuildProblem.TooManyShips => "You can't have any more ships. Take one of yours apart first",
        BuildProblem.NotAboard => "That can't be set up here",
        BuildProblem.TooManyCrops => "You already have as many plants in the ground as you can look after",
        _ => "",
    };

    /// <summary>Works out what the player looks at. Call once per frame.</summary>
    /// <param name="skip">How far from the camera to begin, which is where the player's head is.</param>
    /// <param name="tick">The moment that islands and ships are drawn at.</param>
    public void Aim(Camera3D camera, float skip, in MoveState me, float yaw, double tick)
    {
        (Prompt, Placing, Problem, _site, _hatch, _piece, _mends, _tick) = ("", false, BuildProblem.None, null, null, 0, false, tick);
        _ghost.Visible = _plan.Visible = _stood.Visible = false;
        _stand = null;
        // Whoever steers, rides or carries something has other uses for the same keys.
        if (Active && me.Burden != Burden.None)
            Stop();
        if (session.Builds is not { } builds || session.Terrain is not { } ground || me.Swimming || me.Climbing)
            return;
        Vector3 look = -camera.Basis.Z, from = camera.Position + look * skip;
        _ray.From = from;
        _ray.To = from + look * ((Active ? BuildingMap.ShipReach : BuildingMap.Reach) + 1.5f);
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(_ray);
        NVector3 eyes = session.Frames.At(me.Frame, tick).ToWorld(me.Position) + new NVector3(0, 1.5f, 0);
        Vector3? at = hit.Count > 0 ? hit["position"].AsVector3() : null;
        uint id = hit.Count > 0 ? solid.PieceOf(hit["rid"].AsRid()) : 0;
        if (OnShips(from.ToShared(), at?.ToShared() ?? _ray.To.ToShared()) is var (part, there))
            (id, at) = (part, there.ToGodot());
        if (id > 0 && session.FindPiece(id) is var (_, building, piece, ship))
        {
            var seen = Under(ship).ToLocal(eyes);
            float distance = building.BoxesOf(piece).Min(b => b.DistanceTo(seen));
            _piece = distance <= (Active && ship is { Mine: true } ? BuildingMap.ShipReach : BuildingMap.Reach) ? id : 0;
            _near = distance <= UseReach;
        }
        // Nearly everything that is built goes right out of the hand to where it belongs.
        _inHand = me.Burden == Burden.None && !Active && session.InHand is { Large: false } held && (held.Form != null || session.Data.PieceOf(session.Pack.Slots[session.Hand]) != null);
        ushort? carried = me.Burden == Burden.Shoulder ? session.Shoulder : _inHand ? session.InHand!.Index : null;
        if (carried != _carried)
            (_carried, _turns) = (carried, 0);
        if (_inHand && session.InHand is { Stands: not null } stands)
            AimStanding(stands, false, at, yaw, me);
        else if (Raised is { } raised && me.Burden == Burden.None)
        {
            AimStanding(raised, true, at, yaw, me);
            Prompt += "\nB: something else   Right click: stop";
        }
        else if (carried != null && session.Data.PieceOf(_inHand ? session.Pack.Slots[session.Hand] : session.OnShoulder) is { } kind)
            Preview(kind, at is { } spot ? spot - look * 0.3f : from + look * 4.5f, at != null, yaw, eyes, builds, ground, shipsOnly: !kind.OnLand);
        else if (Active && me.Burden == Burden.None)
            AimChosen(at is { } where ? where - look * 0.3f : Along(from, look, BuildingMap.ShipReach, yaw) ?? from + look * 4.5f, at != null, yaw, eyes, builds, ground);
        else if (_piece != 0 && me.Burden == Burden.None)
            Prompt = (MyBed + Condition(session.FindPiece(_piece)!.Value.Piece.Kind.Item, session.InHand?.Tool == ToolKind.Hammer)).TrimEnd('\n');
    }

    /// <summary>The first piece of a ship on a line. Not found by their bodies, because a ship is drawn a little further on than it is solid.</summary>
    private (uint Piece, NVector3 At)? OnShips(NVector3 from, NVector3 to)
    {
        (uint, NVector3)? first = null;
        float nearest = 1f;
        foreach (var ship in session.Frames.Ships)
        {
            var on = Under(ship);
            NVector3 a = on.ToLocal(from), b = on.ToLocal(to);
            foreach (var building in ship.Hull?.Near(a, (to - from).Length()) ?? [])
                foreach (var piece in building.Around(a, (to - from).Length()))
                    foreach (var box in building.BoxesOf(piece))
                        if (box.Meets(a, b) is { } far && far < nearest)
                            (first, nearest) = ((piece.Id, NVector3.Lerp(from, to, far)), far);
        }
        return first;
    }

    /// <summary>The place someone means for a piece, what it would be a part of, and why it can't go there.</summary>
    private (Site Site, Building Building, ShipFrame? Ship, Placed On, BuildProblem Problem)? Find(PieceKind kind, NVector3 aim, float yaw, BuildingMap builds, TerrainMap ground, bool shipsOnly)
    {
        (Site Site, BuildingMap Map, ShipFrame? Ship, BuildProblem Problem)? best = null, second = null, theirs = null;
        float nearest = float.MaxValue;
        var uneven = BuildProblem.None;
        foreach (var (map, ship) in session.Built)
        {
            if (shipsOnly && ship == null)
                continue;
            var on = Under(ship);
            if (map.Nearest(kind, on.ToLocal(aim), on.FacingIn(yaw), _turns, out var refused) is var (site, distance))
            {
                if (ship is { Mine: false })
                    theirs ??= (site, map, ship, BuildProblem.Private);
                else if (distance < nearest)
                    (best, nearest) = ((site, map, ship, BuildProblem.None), distance);
            }
            // Houses refuse every keel, but one beside a house begins a ship.
            if (refused is var (wrong, why) && (ship != null || kind.Shape != PieceShape.Keel))
                second ??= (wrong, map, ship, why);
        }
        second = theirs ?? second;
        // A keel that belongs to nothing begins a ship.
        Placed? laid = best == null && kind.Shape == PieceShape.Keel ? Shipyard.Lay(ground, aim, yaw + _turns * (MathF.PI / 12f), out uneven) : null;
        if (laid is { } free)
        {
            var hull = Shipyard.Empty(session.Data.Hulls);
            if (second == null || uneven == BuildProblem.None && !Shipyard.Meets(kind.Shape, Shipyard.BoxesOf(hull, free, kind.Shape, default), session.Built.Select(b => (b.Map, Under(b.Ship)))))
                return (new Site(0, default, free.Middle, free.Yaw), hull, null, free, uneven);
        }
        if (best == null && kind.Shape == PieceShape.Foundation && builds.Snap(kind, aim, yaw, _turns, ground) is { } first)
            best = (first, builds, null, BuildProblem.None);
        if ((best ?? second) is var (where, of, its, problem))
            return of.TryOpen(where, out var building) ? (where, building, its, Under(its), problem) : null;
        return null;
    }

    /// <summary>Whatever has a name of its own keeps it.</summary>
    private static string Called(ItemKind kind) => kind.Find.Rare ? kind.Name : kind.Name.ToLowerInvariant();

    /// <summary>How worn the piece is that the player looks at, and what they can do about it.</summary>
    private string Condition(ItemKind kind, bool hammer)
    {
        string name = Called(kind);
        // The server ignores anyone who asks more often than ten times a second.
        if (session.Data.Wear != null && Time.GetTicksMsec() - _askedAt is var ago && ago > (_asked != _piece ? 150u : 1000u))
        {
            session.Inspect(_piece);
            (_asked, _askedAt) = (_piece, Time.GetTicksMsec());
        }
        var known = session.Condition is { } c && c.Piece == _piece ? c : default;
        string worn = $"{known.Worn * 100f:0}% worn", down = $"X: take down the {name}";
        // What it is shows even without a hammer, as nobody else can tell.
        if (!hammer && kind.Find.Made && _near)
            return $"{kind.Name}. {PackView.About(kind, kind.Find)}{(known.Mine ? "\nIt can be taken down with a hammer" : "")}";
        if (!hammer)
            return known.Worn > 0.5f && known.Mine && _near ? $"The {name} is {worn}. It can be repaired with a hammer" : "";
        bool mine = known.Piece != _piece || known.Mine;
        if (!mine && known.Cost is not { Count: > 0 })
            return $"The {name} belongs to someone else" + (session.Data.Raiding != null ? ". An axe, a pick or fire powder can break it" : "");
        if (known.Cost is not { Count: > 0 } cost)
            return known.Worn >= WearRules.Least ? $"{down} ({worn})" : down;
        string takes = string.Join(" and ", cost.Select(n => $"{n.Count} {n.Kind.Name.ToLowerInvariant()}{(n.Count > 1 ? n.Kind.Name.EndsWith("ch") ? "es" : "s" : "")}"));
        _mends = cost.All(n => session.Pack.CountOf(n.Kind.Index) >= n.Count);
        return $"{(_mends ? $"Click: repair it with {takes}" : $"Repairing it takes {takes}")} ({worn}){(mine ? $"   {down}" : "")}";
    }

    /// <summary>Repairs the piece the player looks at, if it needs that and they can.</summary>
    public void Mend()
    {
        if (!_mends)
            return;
        session.Mend(_piece);
        // The answer says what it is like afterwards.
        _askedAt = Time.GetTicksMsec();
    }

    private void Preview(PieceKind kind, Vector3 at, bool hit, float yaw, NVector3 eyes, BuildingMap builds, TerrainMap ground, bool shipsOnly = false)
    {
        string name = Called(kind.Item);
        NVector3 aim = at.ToShared();
        if (kind.Shape == PieceShape.Hatch)
        {
            if (!hit)
            {
                Prompt = $"Look at the ground to choose where the {name} goes";
                return;
            }
            var corner = new NVector3(MathF.Round(aim.X), 0, MathF.Round(aim.Z));
            corner.Y = ground.HeightAt(corner.X, corner.Z);
            Problem = !float.IsFinite(corner.Y) || !ground.CanPlaceCellar(corner) ? BuildProblem.Uneven : NearStart(corner);
            if (Problem == BuildProblem.None && NVector3.Distance(corner, eyes - new NVector3(0, 1.5f, 0)) > TerrainMap.DigReach)
                Problem = BuildProblem.TooFar;
            _hatch = corner;
            Show(_cellar, new Transform3D(Basis.Identity, float.IsFinite(corner.Y) ? corner.ToGodot() + new Vector3(0, 0.1f, 0) : at), name, "");
            return;
        }
        if (Find(kind, aim, yaw, builds, ground, shipsOnly) is not var (site, building, ship, on, problem))
        {
            Prompt = kind.Shape is PieceShape.Foundation or PieceShape.Keel ? _inHand ? $"Look at open ground to choose where the {name} goes" : "" : shipsOnly ? $"Look at where on your ship {(kind.Item.Find.Rare ? name : $"the {name}")} should go" : $"Look at where the {name} should go. It needs something to hold it up";
            return;
        }
        _site = site;
        bool afloat = ship != null || kind.Shape == PieceShape.Keel, shallow = false;
        var middle = on.ToWorld(building.MiddleOf(kind.Shape, site.At));
        Problem = problem != BuildProblem.None ? problem : afloat ? Shipyard.Check(building, on, kind, site.At, ground) : BuildingMap.Check(building, kind, site.At, ground, out shallow);
        if (Problem == BuildProblem.None && !afloat && builds.OverlapsAnother(building, kind.Shape, site.At, shallow))
            Problem = BuildProblem.Taken;
        var boxes = afloat ? Shipyard.BoxesOf(building, on, kind.Shape, site.At) : building.BoxesOf(kind.Shape, site.At, open: false, shallow);
        // Other pieces of the same house or ship don't count, but a new ship is not a part of anything.
        if (Problem == BuildProblem.None && Shipyard.Meets(kind.Shape, boxes, session.Built.Where(b => b.Ship != ship || afloat && ship == null).Select(b => (b.Map, Under(b.Ship)))))
            Problem = BuildProblem.Taken;
        if (Problem == BuildProblem.None)
            Problem = NVector3.Distance(middle, eyes) > (ship != null ? BuildingMap.ShipReach : BuildingMap.Reach) ? BuildProblem.TooFar : NearStart(middle) is var not && ship != null && not != BuildProblem.NearStart ? BuildProblem.None : not;
        bool stoodOn = Problem == BuildProblem.None && StandsIn(kind.Shape, boxes, middle);
        if (stoodOn)
            Problem = BuildProblem.Blocked;
        var (place, turn) = building.PoseOfNew(kind.Shape, site.At);
        // Slightly larger, so that it isn't lost inside whatever it touches.
        var pose = new Transform3D(new Basis(Vector3.Up, on.Yaw) * new Basis(new Quaternion(turn.X, turn.Y, turn.Z, turn.W)).Scaled(Vector3.One * 1.01f), on.ToWorld(place).ToGodot());
        Show(BuildingField.MeshOf(kind, shallow || Prow.Low(kind.Shape, site.At)), pose, name, PieceForm.Turns(kind.Shape) || site is { Building: 0, AtCellar: false } ? "   R: turn it" : "");
        if (stoodOn)
            Prompt = Prompt.Replace(Why(BuildProblem.Blocked), "You are standing in the way");
    }

    /// <summary>Whether the player is where a new piece would be, as the server sees it: they can only step up onto a floor that is not above their knees.</summary>
    private bool StandsIn(PieceShape shape, SolidBox[] boxes, NVector3 middle) =>
        BuildingMap.Touches(boxes, session.Here) && (shape is not (PieceShape.Foundation or PieceShape.Floor or PieceShape.Keel) || session.Here.Y < middle.Y - 0.7f);

    private BuildProblem NearStart(NVector3 at) => NearStart(session, at);

    public static BuildProblem NearStart(ClientSession session, NVector3 at)
    {
        int clear = session.Data.Building.StartClear;
        return session.Terrain!.Land.Starts.Any(s => new Vector2(s.X - at.X, s.Z - at.Z).LengthSquared() < clear * clear) ? BuildProblem.NearStart
            : session.Data.Tunnels is { } tunnels && session.Terrain.NearCave(at.X, at.Z, tunnels.CaveClear) ? BuildProblem.NearCave : BuildProblem.None;
    }

    private void Show(Mesh mesh, Transform3D at, string name, string turn)
    {
        Placing = Problem == BuildProblem.None;
        (_ghost.Mesh, _ghost.Transform, _ghost.Visible) = (mesh, at, true);
        _ghost.MaterialOverride = Placing ? _fits : _wrong;
        Prompt = (Placing ? $"Click: build the {name}" : Why(Problem)) + turn;
    }

    public void Turn() => _turns++;

    /// <summary>Builds what is shown. Returns whether there was anything to build.</summary>
    public bool Build()
    {
        if (Active && session.Predicted.Burden == Burden.None)
        {
            BuildChosen();
            return true;
        }
        // A click with something to build in hand is never a blow.
        if (!Placing)
            return _inHand;
        if (_stand is var (yaw, ahead, turned))
            session.StandUp(yaw, ahead, turned);
        else if (_hatch is { } at)
            session.Place(new Site(0, default, at), fromHand: _inHand);
        else if (_site is { } site)
            session.Place(site, fromHand: _inHand);
        return true;
    }

    public void Use() => session.UsePiece(_piece);

    /// <summary>Takes down the piece the player looks at. Returns whether there is one.</summary>
    public bool TakeDown()
    {
        // A design that is being built would only put it back.
        if (_begun)
            return false;
        if (_piece != 0)
            session.TakeDown(_piece, apart: Active && session.FindPiece(_piece)?.Ship != null);
        return _piece != 0;
    }
}
