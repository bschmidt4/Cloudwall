using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>What grows on an island, around the camera and only once somebody is there.</summary>
public partial class IslandGrass(IslandShape shape) : Node3D
{
    private const int Patch = 12;
    private const float Range = 48f;

    private static readonly Mesh Tuft = GrassField.Tuft(1f);
    private static readonly Material Look1 = Look.Material("grass", ("pictures", Art.Arts.Stack("tufts")), ("far_fade", Range), ("rides", true));
    private readonly Dictionary<(int X, int Z), MultiMeshInstance3D> _patches = [];
    /// <summary>What grows on an island that is like no land, and in which colors. Whoever turns the blades off meanwhile gets pictures of grass instead.</summary>
    private (float Grows, (GrassField.Growth What, float Size, float Bright, float Share)[] Kinds)? Own => shape?.Nature is { } nature
        ? (nature.Below.Grows, [.. nature.Below.Kinds.Select(k => ((GrassField.Growth)k.What, k.Size, 1f, k.Share)), .. Sward.On || nature.Blades.Grows < 0.3f ? [] : new[] { (GrassField.Growth.Grass, 0.85f, 1f, 1f) }]) : null;
    private readonly Material _look = shape?.Nature is { } its ? Look.Material("grass", ("pictures", Art.Arts.Stack("tufts")), ("far_fade", Range), ("rides", true), ("dye", its.Grass.ToGodot() * 4f), ("petals", its.Petals.ToGodot()), ("gleam", shape.Landform is Landform.Hanging or Landform.Spores ? HangView.Gleam(shape) : Vector3.Zero), ("dyed", its.Strange ? 0.85f : 0.01f)) : Look1;

    public IslandGrass() : this(null!) { }

    private IslandSward? _blades;
    /// <summary>Whether the pictures of grass were made to stand among blades.</summary>
    private bool _among = Sward.On;

    private bool _settled;
    private Vector3 _settledAt;

    public override void _Process(double delta)
    {
        if (GetViewport().GetCamera3D() is not { } camera)
            return;
        var eye = GlobalTransform.AffineInverse() * camera.GlobalPosition;
        float near = new Vector2(eye.X, eye.Z).Length() - shape.Radius * 1.3f;
        if (_blades == null && Sward.Can && near < Sward.Reach && MathF.Abs(eye.Y) < Sward.Reach + 60f)
        {
            AddChild(_blades = new IslandSward(shape));
        }
        else if (_blades != null && (near > Sward.Reach + 40f || MathF.Abs(eye.Y) > Sward.Reach + 100f))
        {
            _blades.QueueFree();
            _blades = null;
        }
        // What grows on the rocks around it is there as long as somebody is close.
        if (shape is { Relic.Crags.Count: > 0, Landform: Landform.Islets or Landform.Hanging } && near < Range != (_tops != null))
        {
            _tops?.QueueFree();
            _tops = null;
            if (near < Range)
                AddChild(_tops = OnTops());
        }
        bool among = _among;
        _among = Sward.On;
        if (among != _among || MathF.Abs(eye.Y) > 120f || new Vector2(eye.X, eye.Z).Length() > shape.Radius * 1.3f + Range)
        {
            foreach (var old in _patches.Values)
                old.QueueFree();
            _patches.Clear();
            _settled = false;
            return;
        }
        // Once all is there it only has to look again after a few steps.
        if (_settled && eye.DistanceSquaredTo(_settledAt) < 4f)
            return;
        _settledAt = eye;
        float Away((int X, int Z) k) => new Vector2((k.X + 0.5f) * Patch - eye.X, (k.Z + 0.5f) * Patch - eye.Z).Length() - Patch * 0.71f;
        foreach (var key in _patches.Keys.Where(k => Away(k) > Range + Patch).ToList())
        {
            _patches.Remove(key, out var old);
            old!.QueueFree();
        }
        const int reach = (int)(Range / Patch) + 1;
        int cx = (int)MathF.Floor(eye.X / Patch), cz = (int)MathF.Floor(eye.Z / Patch);
        var due = (from x in Enumerable.Range(cx - reach, reach * 2 + 1)
                   from z in Enumerable.Range(cz - reach, reach * 2 + 1)
                   where !_patches.ContainsKey((x, z)) && Away((x, z)) < Range
                   orderby Away((x, z))
                   select (x, z)).ToList();
        _settled = due.Count == 0;
        if (_settled)
            return;
        using var turn = Pace.Take("flowers on islands", 2, this);
        foreach (var key in due)
        {
            if (turn.Over)
                break;
            var view = new MultiMeshInstance3D { MaterialOverride = _look, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Multimesh = Fill(key) };
            AddChild(view);
            _patches[key] = view;
        }
    }

    private Node3D? _tops;

    private Node3D OnTops()
    {
        var all = new Node3D();
        var kinds = Own;
        foreach (var crag in shape.Relic!.Crags)
        {
            // Its first point is in the middle of its top, which is level.
            var middle = crag.Points[0];
            float reach = crag.Points.Where(p => p.Y > middle.Y - 0.01f).Max(p => new Vector2(p.X - middle.X, p.Z - middle.Z).Length()) * 0.88f;
            var random = new Random((int)(middle.X * 64f) * 73856093 ^ (int)(middle.Z * 64f));
            var buffer = new List<float>();
            for (int i = (int)(reach * reach * 7f); i > 0; i--)
            {
                float turn = random.NextSingle() * MathF.Tau, far = MathF.Sqrt(random.NextSingle()) * reach;
                var at = middle.ToGodot() + new Vector3(MathF.Sin(turn), 0f, MathF.Cos(turn)) * far;
                if (shape.Walls.Any(w => MathF.Abs(w.Center.X - at.X) < 8f && w.Center.Y + w.Size.Y / 2f > at.Y + 0.15f && w.DistanceTo(new(at.X, at.Y + 0.4f, at.Z)) < 0.3f))
                    continue;
                if (kinds is { } own)
                    GrassField.Grow(buffer, (MathF.Max(0.5f, own.Grows), own.Kinds), random, at, Vector3.Up, 1f, 2.2f);
            }
            all.AddChild(new MultiMeshInstance3D { MaterialOverride = _look, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Multimesh = GrassField.Many(Tuft, buffer) });
        }
        return all;
    }

    private MultiMesh? Fill((int X, int Z) key)
    {
        const int count = (int)(Patch * Patch * 2.2f);
        var random = new Random(key.X * 73856093 ^ key.Z * 19349663);
        var buffer = new List<float>(count * 16);
        var kinds = Own;
        for (int i = 0; i < count; i++)
        {
            float x = (key.X + random.NextSingle()) * Patch, z = (key.Z + random.NextSingle()) * Patch;
            float y = shape.GroundAt(x, z), east = shape.GroundAt(x + 0.5f, z), south = shape.GroundAt(x, z + 0.5f);
            // Written this way it also leaves out where there is no ground.
            if (!(MathF.Abs(east - y) < 0.3f && MathF.Abs(south - y) < 0.3f))
                continue;
            if (!shape.Fertile(new(x, z), 0.25f) || shape.Town == null && shape.Walls.Any(w => new System.Numerics.Vector2(w.Center.X - x, w.Center.Z - z).Length() < MathF.Max(w.Size.X, w.Size.Z) * 0.5f + 0.4f && w.Center.Y - w.Size.Y / 2f < y + 0.5f))
                continue;
            if (kinds is { } own)
            {
                GrassField.Grow(buffer, own, random, new Vector3(x, y, z), new Vector3(y - east, 0.5f, y - south).Normalized(), shape.Biome == Biome.Mountains ? 0.4f : 1f, shape.Nature!.Full >= Fullness.Rich ? 2.2f : 1.3f);
                continue;
            }
            GrassField.Grow(buffer, GrassField.GrowthOf(shape.Biome), random, new Vector3(x, y, z), new Vector3(y - east, 0.5f, y - south).Normalized(), shape.Biome == Biome.Mountains ? 0.2f : 1f, shape.Biome == Biome.Canyon ? 4f : 1.8f);
        }
        return GrassField.Many(Tuft, buffer);
    }
}
