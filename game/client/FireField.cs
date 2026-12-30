using System;
using System.Collections.Generic;
using Cloudwall.Shared.Sim;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>
/// Grass that burns: flames, embers, smoke and light over it. The black ground and the missing blades are drawn by ground.gdshader and
/// sward.gdshader, which look it up in a picture of the squares around the viewer that is kept here.
/// </summary>
public partial class FireField(Wildfire fires, bool paints = true, bool lasts = false) : Node3D
{
    /// <summary>How many squares the picture is wide. It repeats itself, so that it never has to be moved.</summary>
    private const int Wide = 128;
    private const float FlamesSeen = 150f, SmokeSeen = 220f, EmbersSeen = 45f;
    private const int Lights = 8;
    /// <summary>Fires that never go out have had time to grow.</summary>
    private float Large => lasts ? 2.3f : 1f;
    private const double PaintEvery = 0.1;

    private readonly MultiMeshInstance3D _flames = Flames.Many(Flames.Kind.Flame), _embers = Flames.Many(Flames.Kind.Ember), _smoke = Flames.Many(Flames.Kind.Smoke);
    private readonly OmniLight3D[] _lights = new OmniLight3D[Lights];
    /// <summary>Air that rises above the flames, one beside each light.</summary>
    private readonly CpuParticles3D[] _rising = new CpuParticles3D[Lights];
    private const float RisingSeen = 110f;
    private readonly byte[] _dots = new byte[Wide * Wide * 2];
    private readonly HashSet<int> _painted = [];
    private Image? _image;
    private ImageTexture? _picture;
    private double _wait;
    private bool _clean;

    public FireField() : this(null!) { }

    /// <summary>For fires on an island, which has no black ground and moves: the number of the tick, and how hard the wind blows.</summary>
    public static Func<(double Tick, float Wind)> Now { get; set; } = () => (0.0, 0.2f);

    public override void _Process(double delta)
    {
        if (!paints && GetViewport().GetCamera3D() is { } camera && ToLocal(camera.GlobalPosition) is var eye && Now() is var (tick, wind))
            Draw(tick, eye, wind);
    }

    public override void _Ready()
    {
        foreach (var many in new[] { _smoke, _flames, _embers })
        {
            many.Multimesh.InstanceCount = 0;
            AddChild(many);
        }
        for (int i = 0; i < Lights; i++)
            AddChild(_lights[i] = new OmniLight3D { LightColor = Flames.Light, OmniRange = 13f, OmniAttenuation = 1f, LightSpecular = 0f, Visible = false });
        for (int i = 0; i < Lights; i++)
        {
            AddChild(_rising[i] = Flames.Rising(2.6f, 26, 5f, rides: !paints));
            _rising[i].Emitting = false;
        }
        if (!paints)
            return;
        _image = Image.CreateFromData(Wide, Wide, false, Image.Format.Rg8, _dots);
        _picture = ImageTexture.CreateFromImage(_image);
        RenderingServer.GlobalShaderParameterSet("burnt", _picture);
        RenderingServer.GlobalShaderParameterSet("burnt_from", new Vector4(0f, 0f, 0f, 0f));
    }

    public override void _ExitTree()
    {
        if (paints)
            RenderingServer.GlobalShaderParameterSet("burnt_from", new Vector4(0f, 0f, 0f, 0f));
    }

    private static float Chance(int x, int z, int which)
    {
        uint h = (uint)(x * 73856093 ^ z * 19349663 ^ which * 83492791);
        h = (h ^ (h >> 13)) * 1274126177u;
        return ((h ^ (h >> 16)) & 0xFFFF) / 65535f;
    }

    /// <param name="tick">The moment that the world is shown at.</param>
    /// <param name="wind">How hard it blows, from 0 to 1.</param>
    public void Draw(double tick, Vector3 eye, float wind)
    {
        var squares = fires.Squares;
        if (squares.Count == 0 && _clean)
            return;
        // A moment goes by between two pictures of the ground, but the flames grow with each.
        bool paint = paints && ((_wait -= GetProcessDeltaTime()) <= 0.0 || Struck(tick));
        _drawn = tick;
        if (paint)
        {
            _wait = PaintEvery;
            foreach (int dot in _painted)
                _dots[dot * 2] = _dots[dot * 2 + 1] = 0;
            _painted.Clear();
        }
        var lean = new Vector2(SkyWind.X, SkyWind.Y) * (0.12f + 0.5f * wind);
        var (flames, embers, smoke) = (new List<(Transform3D, Color)>(), new List<(Transform3D, Color)>(), new List<(Transform3D, Color)>());
        var near = new List<(float Away, Vector3 At, float Strong)>();
        foreach (var ((x, z), blaze) in squares)
        {
            var middle = Wildfire.MiddleOf((x, z));
            var at = new Vector3(middle.X, blaze.Ground, middle.Y);
            float away = new Vector2(at.X - eye.X, at.Z - eye.Z).Length();
            float burning = Wildfire.Burning(blaze, tick);
            if (paint && away < Wide * Wildfire.Size / 2f - Wildfire.Size && Wildfire.Charred(blaze, tick) is > 0f and var charred)
            {
                int dot = (z & (Wide - 1)) * Wide + (x & (Wide - 1));
                _dots[dot * 2] = (byte)(charred * 255f);
                _dots[dot * 2 + 1] = (byte)(burning * 255f);
                _painted.Add(dot);
            }
            if (burning <= 0f || away > SmokeSeen)
                continue;
            // Where lightning strikes the flames shoot up at once, and higher than they burn after that.
            float age = (float)(tick - blaze.From), shoots = blaze.Sudden ? 1f + 1.1f * Mathf.Exp(-age / 9f) : 1f;
            // Fewer and larger ones far away
            int many = away < 25f ? 12 : away < 50f ? 7 : away < 90f ? 4 : 2;
            for (int i = 0; i < many && away < FlamesSeen; i++)
            {
                // Mostly low ones, and a tall one here and there
                float luck = Chance(x, z, i), tall = (0.3f + 0.75f * luck * luck) * Large * shoots * (many switch { 12 => 1f, 7 => 1.15f, 4 => 1.4f, _ => 1.8f });
                // They huddle in threes, the way tufts burn, with the largest in the middle.
                int tuft = i / 3;
                float huddle = i % 3 == 0 ? 0f : 0.34f;
                tall *= i % 3 == 0 ? 1.15f : 0.75f;
                var foot = at + new Vector3((Chance(x, z, tuft + 100) - 0.5f) * 1.9f + (Chance(x, z, i + 10) - 0.5f) * 2f * huddle, 0f, (Chance(x, z, tuft + 120) - 0.5f) * 1.9f + (Chance(x, z, i + 20) - 0.5f) * 2f * huddle);
                // It burns highest where it has just arrived. Behind that one flame after the other dies.
                float lives = blaze.From + (blaze.Until - blaze.From) * (0.45f + 0.55f * Chance(x, z, i + 50));
                float strong = burning * Mathf.Clamp((float)(lives - tick) / 60f, 0f, 1f) * (blaze.Sudden ? 1f : Mathf.Clamp(age / 15f - tuft * 0.5f, 0f, 1f));
                if (strong <= 0.02f)
                    continue;
                flames.Add((new Transform3D(new Basis(new Vector3(tall * (0.55f + 0.75f * Chance(x, z, i + 60)), 0f, 0f), new Vector3(0f, tall, 0f), new Vector3(0f, 0f, 1f)), foot), new Color(Chance(x, z, i + 30), strong, lean.X, lean.Y)));
            }
            if (away < EmbersSeen)
                embers.Add((new Transform3D(Basis.Identity, at), new Color(Chance(x, z, 40), burning, lean.X, lean.Y)));
            if ((x * 3 + z & 3) == 0)
                smoke.Add((new Transform3D(Basis.Identity, at + new Vector3(0f, 1.2f, 0f)), new Color(Chance(x, z, 41), burning, lean.X * 1.4f, lean.Y * 1.4f)));
            near.Add((away, at, burning * shoots));
        }
        // What is further away has to be drawn first.
        flames.Sort((a, b) => eye.DistanceSquaredTo(b.Item1.Origin).CompareTo(eye.DistanceSquaredTo(a.Item1.Origin)));
        Fill(_flames, flames);
        Fill(_embers, embers);
        Fill(_smoke, smoke);
        Shine(near, tick);
        if (paint)
        {
            _image!.SetData(Wide, Wide, false, Image.Format.Rg8, _dots);
            _picture!.Update(_image);
            RenderingServer.GlobalShaderParameterSet("burnt_from", new Vector4(eye.X, eye.Z, Wide * Wildfire.Size / 2f - 6f, _painted.Count > 0 ? 1f : 0f));
            _clean = squares.Count == 0;
        }
    }

    private double _drawn;

    /// <summary>Whether lightning has set something on fire since the last picture. The ground can't wait for that.</summary>
    private bool Struck(double tick)
    {
        foreach (var blaze in fires.Squares.Values)
            if (blaze.Sudden && blaze.From >= _drawn && blaze.From < tick)
                return true;
        return false;
    }

    private static readonly Vector2 SkyWind = new(Shared.World.SkyState.WindWay.X, Shared.World.SkyState.WindWay.Y);

    /// <summary>What each crowd was last told, as the graphics card wants it: three rows of a transform and four numbers for each.</summary>
    private readonly Dictionary<MultiMeshInstance3D, float[]> _sent = [];

    private void Fill(MultiMeshInstance3D view, List<(Transform3D Place, Color Own)> all)
    {
        const int each = 16;
        var mesh = view.Multimesh;
        if (mesh.InstanceCount < all.Count)
            mesh.InstanceCount = all.Count * 2;
        if (all.Count > 0)
        {
            // All in one call, as there may be thousands.
            if (!_sent.TryGetValue(view, out var numbers) || numbers.Length != mesh.InstanceCount * each)
                _sent[view] = numbers = new float[mesh.InstanceCount * each];
            for (int i = 0; i < all.Count; i++)
            {
                var ((b, o), own) = ((all[i].Place.Basis, all[i].Place.Origin), all[i].Own);
                ReadOnlySpan<float> one = [b.X.X, b.Y.X, b.Z.X, o.X, b.X.Y, b.Y.Y, b.Z.Y, o.Y, b.X.Z, b.Y.Z, b.Z.Z, o.Z, own.R, own.G, own.B, own.A];
                one.CopyTo(numbers.AsSpan(i * each));
            }
            mesh.Buffer = numbers;
        }
        mesh.VisibleInstanceCount = all.Count;
        view.Visible = all.Count > 0;
    }

    /// <summary>A few lights for all of it: each over a square that is not too close to the others, nearest first.</summary>
    private void Shine(List<(float Away, Vector3 At, float Strong)> near, double tick)
    {
        near.Sort((a, b) => a.Away.CompareTo(b.Away));
        int used = 0;
        foreach (var (away, at, strong) in near)
        {
            if (used == Lights)
                break;
            bool close = false;
            for (int i = 0; i < used; i++)
                close |= _lights[i].Position.DistanceTo(at) < 7f;
            if (close)
                continue;
            var light = _lights[used++];
            light.Visible = true;
            light.Position = at + new Vector3(0f, 1.3f, 0f);
            // As high as it carries a glider
            var rising = _rising[used - 1];
            rising.Emitting = away < RisingSeen && fires.RisesTo(at.ToShared(), tick) is > 0f and var high && Climb(rising, at, high);
            light.LightEnergy = strong * (3f + 0.5f * MathF.Sin((float)(tick % 100000.0) * 0.55f + used * 2f));
        }
        for (int i = used; i < Lights; i++)
            _lights[i].Visible = _rising[i].Emitting = false;
    }

    private static bool Climb(CpuParticles3D rising, Vector3 at, float high)
    {
        if (rising.Position.DistanceSquaredTo(at) > 0.01f)
            rising.Position = at + new Vector3(0f, 0.6f, 0f);
        float speed = high * 0.8f / Flames.RisesFor;
        if (!Mathf.IsEqualApprox(rising.InitialVelocityMax, speed))
            (rising.InitialVelocityMin, rising.InitialVelocityMax) = (speed * 0.7f, speed);
        return true;
    }
}
