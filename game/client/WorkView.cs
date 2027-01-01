using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>Shows what the tool in hand would work on, how far along that is, and flying chips.</summary>
public partial class WorkView(ClientSession session, Cuts? cuts = null, Func<uint, CellarView?>? cellars = null) : Node3D
{
    /// <summary>The same as the server's.</summary>
    private const float Reach = 2.2f;
    private const float NotchHeight = 1.1f;
    private static readonly Color Wood = new(0.78f, 0.6f, 0.38f), Stone = new(0.62f, 0.64f, 0.67f);

    /// <summary>News of hits further away than this may not arrive, so what was known is forgotten. The server sends it up to 60 m.</summary>
    private const float KnownRange = 45f;

    private readonly Dictionary<(PropId? Prop, uint Object, (uint, RockCell)? Rock), (StruckInfo Struck, double Time)> _progress = [];
    private Debris? _debris;
    private double _time, _nextForget, _nextAsk;
    /// <summary>What is known about pieces that the player had in front of them, or saw someone hit.</summary>
    private readonly Dictionary<uint, (bool? Mine, float Worn, bool Tough, double Time, double Asked)> _pieces = [];

    public WorkView() : this(null!) { }

    /// <summary>What a click would do right now, or nothing.</summary>
    public string Prompt { get; private set; } = "";
    /// <summary>Whether that is about the rock around a tunnel.</summary>
    public bool AtRock { get; private set; }
    /// <summary>Whether that is about something someone else built.</summary>
    public bool AtPiece { get; private set; }

    /// <summary>How far along that is, if anything is known to have been done to it.</summary>
    public WorkSeen? Seen { get; private set; }
    /// <summary>Raised when something gives way, with whether the player did it.</summary>
    public event Action<WorkSeen, bool>? Broke;

    public override void _Ready()
    {
        session.Struck += OnStruck;
        session.PieceStruck += OnPieceStruck;
        session.ConditionTold += OnTold;
    }

    public override void _ExitTree()
    {
        session.Struck -= OnStruck;
        session.PieceStruck -= OnPieceStruck;
        session.ConditionTold -= OnTold;
    }

    private void OnTold(uint id, float worn, bool mine) => _pieces[id] = (mine, worn, _pieces.GetValueOrDefault(id).Tough, _time, _time);

    private void OnPieceStruck(uint by, uint id, float worn, bool tough)
    {
        var before = _pieces.GetValueOrDefault(id);
        _pieces[id] = (before.Mine, worn, tough, _time, before.Asked);
        if (session.FindPiece(id) is not var (_, building, piece, ship))
            return;
        if (worn >= 0.995f)
            Broke?.Invoke(new WorkSeen(new WorkKey(Piece: id), LookOf(piece.Kind), 1f), by == session.LocalId);
        var on = ship?.PlacedAt(session.FrameNow, session.Frames) ?? default;
        var color = piece.Kind.Material == PieceMaterial.Stone ? Stone : Wood;
        if (by == 0)
            Chips(on.ToWorld(building.MiddleOf(piece)).ToGodot(), color, 24);
        else if (WhereIs(by) is { } feet && feet + new NVector3(0f, Drinking.EyeHeight - 0.2f, 0f) is var eyes)
            Chips(building.BoxesOf(piece).Select(b => on.ToWorld(b).Nearest(eyes)).MinBy(p => NVector3.DistanceSquared(p, eyes)).ToGodot(), color, 14);
    }

    private void OnStruck(StruckInfo struck)
    {
        var key = (struck.Prop, struck.Object, struck.Rock);
        if (struck.Progress < 1f)
            _progress[key] = (struck, _time);
        else
        {
            _progress.Remove(key);
            Broke?.Invoke(new WorkSeen(new WorkKey(struck.Prop, struck.Object, struck.Rock), struck.Rock != null || struck.Prop is { } gone && FindProp(gone) is { IsTree: false } ? CrackLook.Rock : CrackLook.Stump, 1f), struck.By == session.LocalId);
        }
        if (struck.Rock is var (cellar, cell))
        {
            if (WhereIs(struck.By) is { } digger && session.Terrain!.Cellars.FirstOrDefault(c => c.Id == cellar) is { Id: > 0 } room)
            {
                // Where the way from whoever dug to the middle of the block meets its side
                var to = Tunnels.MiddleOf(room, cell) - digger;
                var eyes = digger + new NVector3(0f, Drinking.EyeHeight - 0.2f, 0f);
                var aside = NVector3.Normalize(new NVector3(-to.Z, 0f, to.X));
                float Some(float most) => (Random.Shared.NextSingle() * 2f - 1f) * most;
                // Not twice in the same place
                if (cellars?.Invoke(cellar)?.Strike(eyes, (to with { Y = 0f }) + aside * Some(0.45f) + new NVector3(0f, Some(0.4f) - 0.25f, 0f)) is var (piece, at))
                {
                    Fly(piece, new Transform3D(Basis.Identity, at), (eyes.ToGodot() - at).Normalized() * 1.8f + Vector3.Up, digger.Y);
                    Chips(at, Stone, 14);
                    return;
                }
                float far = MathF.Max(MathF.Abs(to.X), MathF.Abs(to.Z));
                Chips((digger + to * Math.Clamp((far - Tunnels.Size / 2f - 0.1f) / MathF.Max(far, 0.1f), 0f, 1f)).ToGodot() with { Y = digger.Y + 1.1f }, Stone, 14);
            }
        }
        else if (struck.Cut != null && cuts != null && Break(struck, cuts))
            return;
        else if (struck.Prop is { } id && FindProp(id) is { } prop && WhereIs(struck.By) is { } from)
        {
            var side = NVector3.Normalize(new NVector3(from.X - prop.Position.X, 0.001f, from.Z - prop.Position.Z));
            Chips(OnSurface(prop, MathF.Atan2(side.X, side.Z)), prop.IsTree ? Wood : Stone, struck.OnNotch ? 22 : 10);
        }
        else if (struck.Prop == null && session.Objects.GetValueOrDefault(struck.Object) is { } item && WhereIs(struck.By) is { } feet)
        {
            // The part of the log in front of whoever hit it
            var along = NVector3.Transform(NVector3.UnitY, item.Latest.Rotation);
            float k = Math.Clamp(NVector3.Dot(feet - item.Latest.Position, along), -item.Form.HalfAxis, item.Form.HalfAxis);
            Chips((item.Latest.Position + along * k + new NVector3(0, item.Form.Radius, 0)).ToGodot(), Wood, 10);
        }
    }

    /// <summary>Lets what was cut out fly off, with chips around it.</summary>
    private bool Break(StruckInfo struck, Cuts cuts)
    {
        Transform3D stood;
        bool wood = true;
        IEnumerable<Chunk> pieces;
        if (struck.Prop is { } id)
        {
            if (FindProp(id) is not { } prop)
                return false;
            (stood, wood) = (PropField.PlaceOf(prop), prop.IsTree);
            var whole = PropField.WholeOf(session.Terrain!.Land, prop);
            cuts.Of(id, prop, whole);
            if (!wood && struck.Progress >= 1f)
            {
                // It crumbles where it is, rather than coming at whoever broke it.
                foreach (var part in cuts.Burst(id, prop, whole))
                    for (int i = 0; i < 3; i++)
                        Fly(part, stood, (stood * part.Middle - prop.Position.ToGodot()).Normalized() * (0.4f + i * 0.5f) + Vector3.Up * i * 0.8f);
                Chips(stood.Origin + Vector3.Up * prop.Scale * 0.5f, Stone, 40);
                return true;
            }
            pieces = cuts.LastOf(id, 0) is { } piece ? [piece] : [];
        }
        else if (session.Objects.GetValueOrDefault(struck.Object) is { Kind: ObjectKind.Trunk or ObjectKind.Log } item)
        {
            stood = item.Latest.ToGodot() * ObjectField.StoodOf(item);
            pieces = cuts.LastOf(null, item.Id) is { } piece ? [piece] : [];
        }
        else
            return false;
        bool any = false;
        foreach (var piece in pieces)
        {
            var at = stood * piece.Middle;
            // Back toward whoever hit it
            var back = WhereIs(struck.By) is { } feet ? (feet.ToGodot() + Vector3.Up - at).Normalized() : Vector3.Up;
            Fly(piece, stood, back * 1.6f + Vector3.Up * 2f);
            Chips(at, wood ? Wood : Stone, struck.OnNotch ? 22 : 12);
            any = true;
        }
        return any;
    }

    private void Fly(Chunk piece, Transform3D stood, Vector3 away, float? floor = null)
    {
        if (_debris == null)
            AddChild(_debris = new Debris(session.Terrain!));
        _debris.Throw(piece, stood, away, floor);
    }

    /// <summary>Also finds one that this very hit took away.</summary>
    private Prop? FindProp(PropId id)
    {
        foreach (var p in session.Terrain!.Flora.InTile(id.Tile))
            if (p.Index == id.Index)
                return p;
        return null;
    }

    private NVector3? WhereIs(uint player) => player == session.LocalId ? session.Here
        : session.Entities.TryGetValue(player, out var other) && other.Sample(double.MaxValue) is var there ? session.Frames.At(there.Frame, session.FrameNow).ToWorld(there.Position) : null;

    private static Vector3 OnSurface(in Prop prop, float side)
    {
        float up = prop.IsTree ? NotchHeight : MathF.Min(NotchHeight, prop.Scale * 0.6f);
        float away = prop.IsTree ? prop.Radius * 0.9f : MathF.Sqrt(prop.Radius * prop.Radius - up * up);
        return (prop.Position + new NVector3(MathF.Sin(side) * away, up, MathF.Cos(side) * away)).ToGodot();
    }

    private void Chips(Vector3 at, Color color, int count)
    {
        var chips = new CpuParticles3D
        {
            Position = at, OneShot = true, Emitting = true, Explosiveness = 1f, Amount = count, Lifetime = 0.7, Direction = Vector3.Up, Spread = 75f,
            InitialVelocityMin = 1.5f, InitialVelocityMax = 4f, Gravity = new Vector3(0, -14f, 0), ScaleAmountMin = 0.5f, ScaleAmountMax = 1.3f,
            Mesh = new BoxMesh { Size = new Vector3(0.07f, 0.03f, 0.05f), Material = Art.Arts.Stuff(color == Wood ? "planks" : "rock-grey", color * 1.6f, 0.3f) },
        };
        AddChild(chips);
        chips.Finished += chips.QueueFree;
    }

    /// <summary>Works out what is in front of the player, the same way the server does.</summary>
    public void Aim(in MoveState me, float yaw, float pitch)
    {
        (Prompt, AtRock, AtPiece, Seen) = ("", false, false, null);
        if (session.Terrain is not { } ground || session.Data.Gathering == null || me.Swimming || me.Climbing || me.Burden != Burden.None)
            return;
        var forward = new NVector3(-MathF.Sin(yaw), 0, -MathF.Cos(yaw));
        bool land = me.Frame == 0;
        var prop = land ? ground.Flora.InFront(me.Position, forward, Reach) : null;
        RemoteObject? item = null;
        float nearest = Reach;
        foreach (var o in session.Objects.Values)
            if (land && o.Form.IsWood && NVector3.DistanceSquared(o.Latest.Position, me.Position) < 100f
                && o.Form.InFront(o.Latest, me.Position, forward) is { } distance && distance < nearest)
                (item, nearest) = (o, distance);

        var tool = session.InHand?.Tool ?? ToolKind.None;
        if (session.InHand is { Breaks: > 0f } breaker && session.Data.Raiding is { } raiding && PieceInFront(yaw, pitch) is var (piece, far)
            && far <= MathF.Min(prop?.Distance ?? float.MaxValue, item != null ? nearest : float.MaxValue) && !IsMine(piece.Id))
        {
            AtPiece = true;
            var known = _pieces.GetValueOrDefault(piece.Id);
            string name = piece.Kind.Item.Name.ToLowerInvariant();
            if (known.Worn >= 0.01f && RaidRules.Harm(breaker, piece.Kind) > 0f)
                Seen = new WorkSeen(new WorkKey(Piece: piece.Id), LookOf(piece.Kind), known.Worn);
            Prompt = RaidRules.Harm(breaker, piece.Kind) <= 0f
                ? piece.Kind.Material == PieceMaterial.Stone ? $"Only a pick or fire powder breaks the {name}" : $"Only an axe or fire powder breaks the {name}"
                : $"Left click: break the {name}"
                    + (known.Tough ? $"\nIts owners are away, which makes it {raiding.AwayTimes:0.#} times tougher" : "");
            return;
        }
        if (!land)
            return;
        if (session.Data.Tunnels != null && (tool == ToolKind.Pick || item == null) && ground.RockInFront(me.Position, forward, Reach) is var (cellar, cell, _, away) && !(item != null && away > nearest))
        {
            AtRock = true;
            var vein = ground.RockAt(cellar.Id, cell)?.Left;
            Seen = vein is { } rest ? rest is 0 or >= RockState.Full ? null : new WorkSeen(new WorkKey(Rock: (cellar.Id, cell)), CrackLook.Rock, 1f - rest / (float)RockState.Full)
                : tool == ToolKind.Pick ? Done(new WorkKey(Rock: (cellar.Id, cell)), CrackLook.Rock) : null;
            Prompt = vein is { } left
                ? left == 0 ? "This vein is used up. It fills again over a few days"
                    : tool == ToolKind.Pick ? "Left click: mine stone" : "You need a pick in hand to mine this stone"
                : tool != ToolKind.Pick ? "You need a pick in hand to dig into the rock"
                : cell.IsStairs ? "Left click: dig stairs down into the rock" : "Left click: dig further into the rock";
            return;
        }
        if (item != null && !(prop?.Distance < nearest))
        {
            if (!item.Resting)
                return;
            bool trunk = item.Kind == ObjectKind.Trunk;
            Seen = tool == ToolKind.Axe ? Done(new WorkKey(Object: item.Id), CrackLook.Stump) : null;
            Prompt = tool == ToolKind.Axe ? $"Left click: cut into {(trunk ? "logs" : "planks")}"
                : trunk ? "You need an axe in hand to cut this trunk" : session.InHand is { Bow: not null } or { Loads: not null } or { Spell: not null } ? "You need an axe in hand to cut this log" : "Left click: roll the log. An axe cuts it into planks";
        }
        else if (prop is var (id, target, _))
        {
            if (tool != (target.IsTree ? ToolKind.Axe : ToolKind.Pick))
            {
                Prompt = target.IsTree ? "You need an axe in hand to fell this tree" : "You need a pick in hand to break this boulder";
                return;
            }
            Seen = Done(new WorkKey(id), target.IsTree ? CrackLook.Stump : CrackLook.Rock);
            Prompt = target.IsTree ? "Left click: fell the tree" : "Left click: break the boulder";
        }
    }

    /// <summary>The nearest thing that is built in front of them, on land or as a ship.</summary>
    private (Piece Piece, float Distance)? PieceInFront(float yaw, float pitch)
    {
        (Piece Piece, float Distance)? first = null;
        double tick = session.FrameNow;
        NVector3 eyes = session.Here + new NVector3(0f, Drinking.EyeHeight, 0f);
        foreach (var (map, ship) in session.Built)
            if ((ship?.PlacedAt(tick, session.Frames) ?? default) is var on && map.InFront(on.ToLocal(eyes), on.FacingIn(yaw), pitch) is var (_, piece, far) && !(far >= first?.Distance))
                first = (piece, far);
        return first;
    }

    /// <summary>Whether they may do as they like with it, in which case their blows do it no harm. Until the server has said so, it is taken to be theirs.</summary>
    private bool IsMine(uint piece)
    {
        var known = _pieces.GetValueOrDefault(piece);
        // Someone may join a clan or allow them, so it is asked again now and then.
        if ((known.Mine == null || _time - known.Asked > 5) && _time > _nextAsk)
        {
            _nextAsk = _time + 0.3;
            session.Inspect(piece);
        }
        return known.Mine ?? true;
    }

    private WorkSeen? Done(WorkKey key, CrackLook look) => _progress.TryGetValue((key.Prop, key.Object, key.Rock), out var known) ? new WorkSeen(key, look, known.Struck.Progress) : null;

    private static CrackLook LookOf(PieceKind kind) => kind.Material == PieceMaterial.Stone ? CrackLook.Block : CrackLook.Boards;

    public override void _Process(double delta)
    {
        _time += delta;
        if (_time < _nextForget)
            return;
        _nextForget = _time + 0.5;
        foreach (var (id, known) in _pieces)
            if (_time - known.Time > 60 || session.FindPiece(id) == null)
                _pieces.Remove(id);
        foreach (var (key, known) in _progress)
        {
            var at = key.Rock is var (cellar, cell) ? session.Terrain!.Cellars.FirstOrDefault(c => c.Id == cellar) is { Id: > 0 } room ? Tunnels.MiddleOf(room, cell) : null
                : key.Prop is { } id ? FindProp(id)?.Position : session.Objects.GetValueOrDefault(key.Object)?.Latest.Position;
            if (at is not { } place || NVector3.Distance(place, session.Here) > KnownRange || _time - known.Time > GatherRules.ForgetMinutes * 60)
                _progress.Remove(key);
        }
    }
}
