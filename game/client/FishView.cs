using System;
using System.Collections.Generic;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>Draws the fishing lines of everyone nearby, and lets the player cast and reel in their own.</summary>
public partial class FishView(ClientSession session, ICollisionWorld solid) : Node3D
{
    private static readonly Material Red = Art.Arts.Stuff("canvas", new Color(1.1f, 0.2f, 0.15f), 0.4f);
    private static readonly Material Thread = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(0.95f, 0.95f, 0.9f) };

    private sealed class View
    {
        public required MeshInstance3D Float, Line;
        public required ImmediateMesh Shape;
    }

    private readonly Dictionary<uint, View> _views = [];
    private readonly List<uint> _gone = [];
    private NVector3? _aim;
    private bool _rod;

    public FishView() : this(null!, null!) { }

    /// <summary>What a click would do, or nothing.</summary>
    public string Prompt { get; private set; } = "";

    /// <summary>Casts or reels in. Returns false if a click means something else.</summary>
    public bool Click()
    {
        if (session.Line.State != LineState.None)
            session.Reel();
        else if (_aim is { } at)
            session.Cast(at.X, at.Z);
        else
            return false;
        return true;
    }

    /// <summary>Works out where the player would cast to. Call once per frame.</summary>
    /// <param name="skip">How far from the camera to begin, which is where the player's head is.</param>
    public void Aim(Camera3D camera, float skip)
    {
        (Prompt, _aim) = ("", null);
        _rod = session.InHand?.Tool == ToolKind.Rod && Fishing.CanFish(session.Predicted) && session.Terrain != null && session.Data.Fishing != null;
        if (!_rod)
            return;
        if (session.Line.State != LineState.None)
        {
            Prompt = session.Line.State == LineState.Bite ? "Something bites! Click to pull it out" : "Wait until something bites. Click: pull the line in";
            return;
        }
        NVector3 from = camera.Position.ToShared(), look = (-camera.Basis.Z).ToShared();
        var land = session.Terrain!.Land;
        for (float d = skip; d < skip + Fishing.Reach + 6f; d += 0.2f)
        {
            var p = from + look * d;
            if (p.Y > land.WaterAt(p.X, p.Z, out _))
                continue;
            if (float.IsNaN(land.WaterAt(p.X, p.Z, out _)))
            {
                if (p.Y < session.Terrain.HeightAt(p.X, p.Z))
                    break;
                continue;
            }
            _aim = Fishing.FloatAt(session.Terrain, session.Predicted, p.X, p.Z, solid);
            break;
        }
        Prompt = _aim != null ? "Click: cast your line" : "Look at deep enough water close by to cast your line";
    }

    /// <param name="tip">Where the end of someone's rod is, given their id.</param>
    public void Draw(double tick, Func<uint, Vector3?> tip)
    {
        Show(session.LocalId, session.Line, tick, tip);
        foreach (var (id, other) in session.Entities)
            Show(id, other.Line, tick, tip);
        _gone.Clear();
        foreach (uint id in _views.Keys)
            if (id != session.LocalId && !session.Entities.ContainsKey(id))
                _gone.Add(id);
        foreach (uint id in _gone)
            Remove(id);
    }

    private void Remove(uint id)
    {
        if (!_views.Remove(id, out var view))
            return;
        view.Float.QueueFree();
        view.Line.QueueFree();
    }

    private void Show(uint id, in FishingLine line, double tick, Func<uint, Vector3?> tip)
    {
        if (line.State == LineState.None || tip(id) is not { } from)
        {
            Remove(id);
            return;
        }
        if (!_views.TryGetValue(id, out var view))
        {
            var shape = new ImmediateMesh();
            _views[id] = view = new View
            {
                Float = new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.1f, Height = 0.24f, RadialSegments = 10, Rings = 6 }, MaterialOverride = Red },
                Line = new MeshInstance3D { Mesh = shape, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off },
                Shape = shape,
            };
            AddChild(view.Float);
            Scenery.Ripples.Hit(line.Float.ToGodot(), 1.5f, 0.15f);
            AddChild(view.Line);
        }
        // Rocks on the waves, and is jerked under when something bites.
        float time = (float)(tick / 30.0), dip = line.State == LineState.Bite ? -0.16f + 0.1f * Mathf.Sin(time * 26f) : 0.03f * Mathf.Sin(time * 2.2f + id);
        var at = line.Float.ToGodot() + new Vector3(0, dip, 0);
        view.Float.Position = at;
        // Only its lower half is in the water.
        Scenery.Ripples.Touch(view.Float.GetInstanceId(), at + new Vector3(0f, -0.1f, 0f), 0.2f, 0.12f, (float)GetProcessDeltaTime(), alive: true);
        if (line.State == LineState.Bite && time % 0.35f < (float)GetProcessDeltaTime())
            Scenery.Ripples.Hit(at, 1.5f, 0.2f);
        view.Shape.ClearSurfaces();
        view.Shape.SurfaceBegin(Mesh.PrimitiveType.LineStrip, Thread);
        float sag = line.State == LineState.Bite ? 0f : 0.5f;
        for (int i = 0; i <= 12; i++)
        {
            float k = i / 12f;
            view.Shape.SurfaceAddVertex(from.Lerp(at, k) - new Vector3(0, sag * 4f * k * (1f - k), 0));
        }
        view.Shape.SurfaceEnd();
    }
}
