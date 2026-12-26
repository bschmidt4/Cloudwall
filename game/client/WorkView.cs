using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>Shows what the tool in hand would work on, how far along that is, where the notch is, and flying chips.</summary>
public partial class WorkView(ClientSession session) : Node3D
{
    /// <summary>The same as the server's.</summary>
    private const float Reach = 2.2f;
    private const float NotchHeight = 1.1f;
    private static readonly Color Wood = new(0.78f, 0.6f, 0.38f), Stone = new(0.62f, 0.64f, 0.67f);

    /// <summary>News of hits further away than this may not arrive, so what was known is forgotten. The server sends it up to 60 m.</summary>
    private const float KnownRange = 45f;

    private readonly Dictionary<(PropId? Prop, uint Object, (uint, RockCell)? Rock), (StruckInfo Struck, double Time)> _progress = [];
    private readonly MeshInstance3D _notch = new()
    {
        Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        Mesh = new SphereMesh { Radius = 0.11f, Height = 0.22f, RadialSegments = 12, Rings = 6 },
        MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(1f, 0.55f, 0.1f) },
    };
    private double _time, _nextForget;

    public WorkView() : this(null!) { }

    /// <summary>What a click would do right now, or nothing.</summary>
    public string Prompt { get; private set; } = "";
    /// <summary>Whether that is about the rock around a tunnel.</summary>
    public bool AtRock { get; private set; }

    public override void _Ready()
    {
        AddChild(_notch);
        session.Struck += OnStruck;
    }

    public override void _ExitTree() => session.Struck -= OnStruck;

    private void OnStruck(StruckInfo struck)
    {
        var key = (struck.Prop, struck.Object, struck.Rock);
        if (struck.Progress < 1f)
            _progress[key] = (struck, _time);
        else
            _progress.Remove(key);
        if (struck.Rock is var (cellar, cell))
        {
            if (WhereIs(struck.By) is { } digger && session.Terrain!.Cellars.FirstOrDefault(c => c.Id == cellar) is { Id: > 0 } room)
            {
                // Where the way from whoever dug to the middle of the block meets its side
                var to = Tunnels.MiddleOf(room, cell) - digger;
                float far = MathF.Max(MathF.Abs(to.X), MathF.Abs(to.Z));
                Chips((digger + to * Math.Clamp((far - Tunnels.Size / 2f - 0.1f) / MathF.Max(far, 0.1f), 0f, 1f)).ToGodot() with { Y = digger.Y + 1.1f }, Stone, 14);
            }
        }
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

    /// <summary>Also finds one that this very hit took away.</summary>
    private Prop? FindProp(PropId id)
    {
        foreach (var p in session.Terrain!.Flora.InTile(id.Tile))
            if (p.Index == id.Index)
                return p;
        return null;
    }

    private NVector3? WhereIs(uint player) => player == session.LocalId ? session.Predicted.Position
        : session.Entities.TryGetValue(player, out var other) ? other.Sample(double.MaxValue).Position : null;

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
            Mesh = new BoxMesh { Size = new Vector3(0.07f, 0.03f, 0.05f), Material = new StandardMaterial3D { AlbedoColor = color } },
        };
        AddChild(chips);
        chips.Finished += chips.QueueFree;
    }

    /// <summary>Works out what is in front of the player, the same way the server does.</summary>
    public void Aim(in MoveState me, float yaw)
    {
        (Prompt, AtRock) = ("", false);
        _notch.Visible = false;
        if (session.Terrain is not { } ground || session.Data.Gathering == null || me.Frame != 0 || me.Swimming || me.Climbing || me.Burden != Burden.None)
            return;
        var forward = new NVector3(-MathF.Sin(yaw), 0, -MathF.Cos(yaw));
        var prop = ground.Flora.InFront(me.Position, forward, Reach);
        RemoteObject? item = null;
        float nearest = Reach;
        foreach (var o in session.Objects.Values)
            if (o.Form.IsWood && NVector3.DistanceSquared(o.Latest.Position, me.Position) < 100f
                && o.Form.InFront(o.Latest, me.Position, forward) is { } distance && distance < nearest)
                (item, nearest) = (o, distance);

        var tool = session.InHand?.Tool ?? ToolKind.None;
        if (session.Data.Tunnels != null && (tool == ToolKind.Pick || item == null) && ground.RockInFront(me.Position, forward, Reach) is var (cellar, cell, _, away) && !(item != null && away > nearest))
        {
            AtRock = true;
            Prompt = ground.RockAt(cellar.Id, cell)?.Left is { } left
                ? left == 0 ? "This vein is used up. It fills again over a few days"
                    : $"{(tool == ToolKind.Pick ? "Left click: mine stone" : "You need a pick in hand to mine this stone")} ({left * 100 / RockState.Full}% left)"
                : tool != ToolKind.Pick ? "You need a pick in hand to dig into the rock"
                : (cell.IsStairs ? "Left click: dig stairs down into the rock" : "Left click: dig further into the rock") + Percent((null, 0, (cellar.Id, cell)));
            return;
        }
        if (item != null && !(prop?.Distance < nearest))
        {
            if (!item.Resting)
                return;
            bool trunk = item.Kind == ObjectKind.Trunk;
            Prompt = tool == ToolKind.Axe ? $"Left click: cut into {(trunk ? "logs" : "planks")}{Percent((null, item.Id, null))}"
                : trunk ? "You need an axe in hand to cut this trunk" : session.InHand?.Bow != null ? "You need an axe in hand to cut this log" : "Left click: roll the log. An axe cuts it into planks";
        }
        else if (prop is var (id, target, _))
        {
            if (tool != (target.IsTree ? ToolKind.Axe : ToolKind.Pick))
            {
                Prompt = target.IsTree ? "You need an axe in hand to fell this tree" : "You need a pick in hand to break this boulder";
                return;
            }
            Prompt = (target.IsTree ? "Left click: fell the tree" : "Left click: break the boulder") + Percent((id, 0, null));
            if (_progress.TryGetValue((id, 0, null), out var known) && known.Struck.Notch is { } side)
            {
                _notch.Visible = true;
                _notch.Position = OnSurface(target, side);
                _notch.Scale = Vector3.One * (1f + 0.2f * MathF.Sin((float)_time * 8f));
            }
        }
    }

    private string Percent((PropId?, uint, (uint, RockCell)?) key) => _progress.TryGetValue(key, out var known) ? $" ({known.Struck.Progress * 100f:0}%)" : "";

    public override void _Process(double delta)
    {
        _time += delta;
        if (_time < _nextForget)
            return;
        _nextForget = _time + 0.5;
        foreach (var (key, known) in _progress)
        {
            var at = key.Rock is var (cellar, cell) ? session.Terrain!.Cellars.FirstOrDefault(c => c.Id == cellar) is { Id: > 0 } room ? Tunnels.MiddleOf(room, cell) : null
                : key.Prop is { } id ? FindProp(id)?.Position : session.Objects.GetValueOrDefault(key.Object)?.Latest.Position;
            if (at is not { } place || NVector3.Distance(place, session.Predicted.Position) > KnownRange || _time - known.Time > GatherRules.ForgetMinutes * 60)
                _progress.Remove(key);
        }
    }
}
