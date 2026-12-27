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

/// <summary>Shows where the piece on the player's shoulder would go, and finds the piece they look at.</summary>
public partial class BuildView(ClientSession session, BuildingCollision solid) : Node3D
{
    private const float UseReach = 3.5f;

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

    public BuildView() : this(null!, null!) { }

    /// <summary>What the player last asked about, and when.</summary>
    private uint _asked;
    private ulong _askedAt;
    private bool _mends;

    /// <summary>What the keys would do right now.</summary>
    public string Prompt { get; private set; } = "";
    private bool IsMyBed => _piece != 0 && session.Bed.Piece == _piece;
    /// <summary>Whether E would open a door or chest, or choose a bed.</summary>
    public bool CanUse => !IsMyBed && _piece != 0 && _near && session.Builds?.Find(_piece)?.Piece.Shape is { } shape
        && (shape == PieceShape.Door || shape is PieceShape.Chest or PieceShape.Bed && !session.Predicted.Burden.Mounted());
    public string UsePrompt => session.Builds?.Find(_piece)?.Piece is not { } p ? "" : p.Shape switch
    {
        PieceShape.Chest => "E: open the chest",
        PieceShape.Bed => "E: make this your bed",
        _ => p.Open ? "E: close the door" : "E: open the door",
    };
    /// <summary>There is nothing to do with it, so other things nearby can still be used.</summary>
    private string MyBed => !IsMyBed || !_near ? "" : session.Bed.In is > 0 and var wait
        ? $"Your bed. You can wake up here again in {(wait > 90 ? $"{Math.Ceiling(wait / 60)} minutes" : $"{Math.Ceiling(wait)} seconds")}\n" : "Your bed. You wake up here if you die\n";
    /// <summary>The middle of the piece the player looks at, if there is one.</summary>
    public Vector3? LooksAt => session.Builds?.Find(_piece) is var (building, piece) ? building.MiddleOf(piece.Shape, piece.At).ToGodot() : null;
    private bool _near;
    public BuildProblem Problem { get; private set; }
    public bool Placing { get; private set; }

    private static StandardMaterial3D Glass(Color color) => new()
    {
        AlbedoColor = color, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, NoDepthTest = false,
    };

    public override void _Ready()
    {
        AddChild(_ghost);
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
        BuildProblem.NotEmpty => "Empty the chest first",
        BuildProblem.NeedsHammer => "You need a hammer in hand for that",
        BuildProblem.HandsFull => "Your hands are full",
        BuildProblem.Materials => "You don't have enough materials to repair it",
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
        BuildProblem.JustHit => "Someone just damaged it. Wait a minute",
        BuildProblem.NearArrivals => "Nobody can break into anything from here. This is where new players arrive",
        BuildProblem.NotHere => "Fire powder can't be set off here",
        BuildProblem.OnlyOnShips => "That is only for ships, which begin with a keel",
        BuildProblem.NotOnShips => "That can't be built on a ship",
        BuildProblem.ShipTooLarge => "A ship can't get any larger that way",
        BuildProblem.OneHelm => "This ship already has a helm",
        BuildProblem.TooManyCrops => "You already have as many plants in the ground as you can look after",
        _ => "",
    };

    /// <summary>Works out what the player looks at. Call once per frame.</summary>
    /// <param name="skip">How far from the camera to begin, which is where the player's head is.</param>
    public void Aim(Camera3D camera, float skip, in MoveState me, float yaw)
    {
        (Prompt, Placing, Problem, _site, _hatch, _piece, _mends) = ("", false, BuildProblem.None, null, null, 0, false);
        _ghost.Visible = false;
        if (session.Builds is not { } builds || session.Terrain is not { } ground || me.Frame != 0 || me.Swimming || me.Climbing)
            return;
        Vector3 look = -camera.Basis.Z, from = camera.Position + look * skip;
        _ray.From = from;
        _ray.To = from + look * (BuildingMap.Reach + 1.5f);
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(_ray);
        NVector3 eyes = me.Position + new NVector3(0, 1.5f, 0);
        if (hit.Count > 0 && solid.PieceOf(hit["rid"].AsRid()) is > 0 and var id && builds.Find(id) is var (building, piece))
        {
            float distance = building.BoxesOf(piece).Min(b => b.DistanceTo(eyes));
            _piece = distance <= BuildingMap.Reach ? id : 0;
            _near = distance <= UseReach;
        }
        ushort? carried = me.Burden == Burden.Shoulder ? session.Shoulder : null;
        if (carried != _carried)
            (_carried, _turns) = (carried, 0);
        if (carried is { } item && session.Data.PieceOf(session.Data.Items[item]) is { } kind)
            Preview(kind, hit.Count > 0 ? hit["position"].AsVector3() - look * 0.3f : from + look * 4.5f, hit.Count > 0, yaw, eyes, builds, ground);
        else if (_piece != 0 && me.Burden == Burden.None)
            Prompt = (MyBed + Condition(builds.Find(_piece)!.Value.Piece.Kind.Item.Name.ToLowerInvariant(), session.InHand?.Tool == ToolKind.Hammer)).TrimEnd('\n');
    }

    /// <summary>How worn the piece is that the player looks at, and what they can do about it.</summary>
    private string Condition(string name, bool hammer)
    {
        // The server ignores anyone who asks more often than ten times a second.
        if (session.Data.Wear != null && Time.GetTicksMsec() - _askedAt is var ago && ago > (_asked != _piece ? 150u : 1000u))
        {
            session.Inspect(_piece);
            (_asked, _askedAt) = (_piece, Time.GetTicksMsec());
        }
        var known = session.Condition is { } c && c.Piece == _piece ? c : default;
        string worn = $"{known.Worn * 100f:0}% worn", down = $"X: take down the {name}";
        if (!hammer)
            return known.Worn > 0.5f && known.Mine && _near ? $"The {name} is {worn}. It can be repaired with a hammer" : "";
        if (known.Piece == _piece && !known.Mine)
            return $"The {name} belongs to someone else" + (session.Data.Raiding != null ? ". An axe, a pick or fire powder can break it" : "");
        if (known.Cost is not { Count: > 0 } cost)
            return known.Worn >= WearRules.Least ? $"{down} ({worn})" : down;
        string takes = string.Join(" and ", cost.Select(n => $"{n.Count} {n.Kind.Name.ToLowerInvariant()}{(n.Count > 1 ? n.Kind.Name.EndsWith("ch") ? "es" : "s" : "")}"));
        _mends = cost.All(n => session.Pack.CountOf(n.Kind.Index) >= n.Count);
        return $"{(_mends ? $"Click: repair it with {takes}" : $"Repairing it takes {takes}")} ({worn})   {down}";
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

    private void Preview(PieceKind kind, Vector3 at, bool hit, float yaw, NVector3 eyes, BuildingMap builds, TerrainMap ground)
    {
        string name = kind.Item.Name.ToLowerInvariant();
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
        if (builds.Snap(kind, aim, yaw, _turns, ground) is not { } site || !builds.TryOpen(site, out var building))
        {
            Prompt = kind.Shape == PieceShape.Foundation ? "" : $"Look at where the {name} should go. It needs something to hold it up";
            return;
        }
        _site = site;
        var middle = building.MiddleOf(kind.Shape, site.At);
        Problem = BuildingMap.Check(building, kind, site.At, ground, out bool shallow);
        if (Problem == BuildProblem.None && builds.OverlapsAnother(building, kind.Shape, site.At, shallow))
            Problem = BuildProblem.Taken;
        if (Problem == BuildProblem.None)
            Problem = NVector3.Distance(middle, eyes) > BuildingMap.Reach ? BuildProblem.TooFar : NearStart(middle);
        var (place, turn) = building.PoseOf(kind.Shape, site.At);
        // Slightly larger, so that it isn't lost inside whatever it touches.
        var pose = new Transform3D(new Basis(new Quaternion(turn.X, turn.Y, turn.Z, turn.W)).Scaled(Vector3.One * 1.01f), place.ToGodot());
        Show(BuildingField.MeshOf(kind.Shape, kind.Material, false, shallow), pose, name, PieceForm.Turns(kind.Shape) || site is { Building: 0, AtCellar: false } ? "   R: turn it" : "");
    }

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
        if (!Placing)
            return false;
        if (_hatch is { } at)
            session.PlaceHatch(at);
        else if (_site is { } site)
            session.Place(site);
        return true;
    }

    public void Use() => session.UsePiece(_piece);

    /// <summary>Takes down the piece the player looks at. Returns whether there is one.</summary>
    public bool TakeDown()
    {
        if (_piece != 0)
            session.TakeDown(_piece);
        return _piece != 0;
    }
}
