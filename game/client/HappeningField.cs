using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>What goes on for everyone nearby: a light over each place that can be seen from far away, a star while it falls, and what the screen says of it.</summary>
public partial class HappeningField(ClientSession session, Hud hud, Atmosphere atmosphere) : Node3D
{
    private sealed record View(Node3D Node, StandardMaterial3D Light, Node3D? Star);

    private const float High = 240f;
    /// <summary>Where a star comes from, seen from where it lands, and for how long it can be seen falling.</summary>
    private static readonly Vector3 From = new(-380f, 900f, -240f);
    private const float SeenFalling = 45f;

    private readonly Dictionary<uint, View> _views = [];
    private double _tick;

    public HappeningField() : this(null!, null!, null!) { }

    public override void _Ready()
    {
        session.HappeningBegan += OnBegan;
        session.HappeningEnded += OnEnded;
    }

    public override void _ExitTree()
    {
        session.HappeningBegan -= OnBegan;
        session.HappeningEnded -= OnEnded;
    }

    private static string NameOf(CreatureKind animal) => animal switch { CreatureKind.Toad => "giant toad", CreatureKind.Lizard => "ember lizard", _ => animal.ToString().ToLowerInvariant() };

    private void OnBegan(Happening what) => hud.Say(what.Kind switch
    {
        HappeningKind.Star => "A star is falling. Whoever opens it first gets what is inside",
        HappeningKind.Beast => $"A huge {NameOf(what.Animal)} was seen near here. Whoever kills it gets what it guards",
        _ => "Robbers rest near here with what they stole. Whoever beats them can take it",
    }, 9f);

    private void OnEnded(Happening what, HappeningEnd end) => hud.Say((what.Kind, end) switch
    {
        (HappeningKind.Star, HappeningEnd.Won) => "The star is yours",
        (HappeningKind.Star, HappeningEnd.TakenByOthers) => "Someone else got to the star first",
        (HappeningKind.Star, _) => "The light of the star has gone out",
        (HappeningKind.Beast, HappeningEnd.Won) => $"The huge {NameOf(what.Animal)} is dead",
        (HappeningKind.Beast, HappeningEnd.TakenByOthers) => $"Someone else killed the huge {NameOf(what.Animal)}",
        (HappeningKind.Beast, _) => $"The huge {NameOf(what.Animal)} has moved on",
        (_, HappeningEnd.Won) => "What the robbers stole is yours",
        (_, HappeningEnd.TakenByOthers) => "Someone else beat the robbers",
        _ => "The robbers have moved on",
    }, 7f);

    /// <summary>What goes on, how far away, and how long there is still time. One line each.</summary>
    /// <param name="where">Says how far a place is, and which way.</param>
    public string Reminder(Func<System.Numerics.Vector2, string> where) => string.Join('\n', session.Happenings.Select(h =>
    {
        bool falls = h.Kind == HappeningKind.Star && _tick < h.Lands;
        int seconds = Mathf.Max(0, (int)(((falls ? h.Lands : h.Ends) - _tick) * SimConfig.TickDelta));
        string what = h.Kind switch { HappeningKind.Star => falls ? "Falling star" : "Fallen star", HappeningKind.Beast => $"Huge {NameOf(h.Animal)}", _ => "Robbers" };
        return $"{what}, {where(h.At)}, {(falls ? $"lands in {seconds} s" : seconds >= 60 ? $"{(seconds + 30) / 60} min left" : $"{seconds} s left")}";
    }));

    private static Color ColorOf(HappeningKind kind) => kind switch { HappeningKind.Star => new Color(0.6f, 0.85f, 1f), HappeningKind.Beast => new Color(1f, 0.55f, 0.25f), _ => new Color(0.95f, 0.25f, 0.3f) };

    private View Create(Happening what)
    {
        var color = ColorOf(what.Kind);
        float ground = session.Terrain!.StandingHeightAt(what.At.X, what.At.Y);
        var node = new Node3D { Position = new Vector3(what.At.X, float.IsFinite(ground) ? ground : 0f, what.At.Y) };
        // Brightest at the bottom, and nothing at the top
        var fade = new GradientTexture2D { Gradient = new Gradient { Colors = [Colors.Transparent, Colors.White], Offsets = [0f, 1f] }, FillFrom = Vector2.Zero, FillTo = new Vector2(0f, 1f), Width = 4, Height = 64 };
        var light = new StandardMaterial3D
        {
            AlbedoColor = color, AlbedoTexture = fade, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, BlendMode = BaseMaterial3D.BlendModeEnum.Add,
            DisableFog = true, CullMode = BaseMaterial3D.CullModeEnum.Disabled, DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
        };
        node.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 1.6f, BottomRadius = 1.6f, Height = High, RadialSegments = 16, Rings = 1, CapTop = false, CapBottom = false }, MaterialOverride = light, Position = new Vector3(0f, High / 2f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
        Node3D? star = null;
        if (what.Kind == HappeningKind.Star && _tick < what.Lands)
        {
            node.AddChild(star = new Node3D());
            star.AddChild(new MeshInstance3D
            {
                Mesh = new SphereMesh { Radius = 3f, Height = 6f, RadialSegments = 12, Rings = 6 }, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.9f, 0.97f, 1f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, DisableFog = true },
            });
            star.AddChild(new OmniLight3D { LightColor = color, OmniRange = 60f, LightEnergy = 4f });
            // Its tail points back to where it came from.
            var tail = new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0f, BottomRadius = 2.4f, Height = 110f, RadialSegments = 10, Rings = 1, CapBottom = false }, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, MaterialOverride = light,
                Position = From.Normalized() * 55f, Quaternion = new Quaternion(Vector3.Up, From.Normalized()),
            };
            star.AddChild(tail);
        }
        AddChild(node);
        return new View(node, light, star);
    }

    /// <param name="tick">Now, on the server.</param>
    /// <param name="eye">Where the player looks from.</param>
    public void Draw(double tick, Vector3 eye)
    {
        _tick = tick;
        if (session.Terrain == null)
            return;
        foreach (uint id in _views.Keys.Where(id => session.Happenings.All(h => h.Id != id)).ToList())
        {
            _views.Remove(id, out var gone);
            gone!.Node.QueueFree();
        }
        foreach (var what in session.Happenings)
        {
            if (!_views.TryGetValue(what.Id, out var view))
                _views[what.Id] = view = Create(what);
            float left = (float)(what.Lands - tick) * SimConfig.TickDelta;
            if (view.Star != null)
            {
                view.Star.Visible = left > 0f;
                // Slow while it is far up, then faster.
                float up = Mathf.Clamp(left / SeenFalling, 0f, 1f);
                view.Star.Position = From * Mathf.Sqrt(up) * (0.35f + 0.65f * up);
            }
            // It must not blind anyone who stands in it, and is easier to see at night than by day.
            float far = new Vector2(eye.X - what.At.X, eye.Z - what.At.Y).Length();
            float strength = Mathf.SmoothStep(4f, 45f, far) * (0.4f + 0.06f * Mathf.Sin((float)(tick * 0.06 % Mathf.Tau))) * Mathf.Lerp(0.55f, 1f, Mathf.Clamp(atmosphere.Brightness.Y, 0f, 1f));
            view.Light.AlbedoColor = ColorOf(what.Kind) with { A = left > 0f ? Mathf.Max(0.25f, strength) : strength };
        }
    }
}
