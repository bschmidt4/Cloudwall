using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>
/// Waves around whoever and whatever moves in water, rings where something falls in, and drops that fly up. The waves are worked out on the
/// graphics card in a window around the viewer (gpu/ripples.glsl), and water.gdshader lifts the water by them. Only for show: the server
/// knows nothing about it. Where the card can't do that, only the drops are left.
/// </summary>
public partial class Ripples : Node3D
{
    /// <summary>Points along the window, as in ripples.glsl, and meters between them.</summary>
    private const int Across = 512;
    private const float Fine = 0.125f;
    /// <summary>Half of how wide the window is.</summary>
    public const float Reach = Across * Fine / 2f;
    /// <summary>How fast waves run, in m/s, and how many steps they take in a second.</summary>
    private const float Runs = 2.6f, Step = 1f / 120f;
    private const int Most = 48, Bursts = 20;
    /// <summary>How far away drops can still be seen.</summary>
    private const float Seen = 120f;
    /// <summary>What falls in faster than this many m/s makes a splash.</summary>
    private const float Hard = 1.6f;

    public static bool Can { get; } = RenderingServer.GetRenderingDevice() != null;

    /// <summary>How hard it rains around the viewer, 0 to 1.</summary>
    public static float Rain;

    private struct Touched { public Vector4 At, Does; }

    private sealed class Swimmer
    {
        public Vector3 Was;
        public bool In;
        public float Unseen, Idle, Walked;
    }

    private static Ripples? _here;

    private readonly LandMap _land = null!;
    private readonly RenderingDevice? _device = Can ? RenderingServer.GetRenderingDevice() : null;
    private readonly Dictionary<ulong, Swimmer> _swimmers = [];
    private readonly List<Touched> _touched = [];
    private readonly CpuParticles3D[] _bursts = new CpuParticles3D[Bursts];
    private readonly Texture2Drd _picture = new();
    private readonly Rid[] _waves = new Rid[2];
    private Rid _shader, _pipe, _list;
    private Vector2I _corner;
    private Vector3 _eye;
    private float _owed;
    private int _number, _nextBurst;
    private double _calm;

    /// <summary>For tests and measuring: how many splashes there have been.</summary>
    public static int Splashes { get; private set; }

    public Ripples() { }

    public Ripples(LandMap land) => _land = land;

    public override void _EnterTree()
    {
        _here = this;
        for (int i = 0; i < Bursts; i++)
        {
            AddChild(_bursts[i] = new CpuParticles3D
            {
                OneShot = true, Emitting = false, Explosiveness = 0.92f, Direction = Vector3.Up, Gravity = new Vector3(0f, -9.8f, 0f), ScaleAmountMin = 0.35f, ScaleAmountMax = 1.3f,
                EmissionShape = CpuParticles3D.EmissionShapeEnum.Sphere, Mesh = Drop, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
        }
        if (_device is not { } device)
            return;
        _shader = device.ShaderCreateFromSpirV(GD.Load<RDShaderFile>("res://gpu/ripples.glsl").GetSpirV());
        _pipe = device.ComputePipelineCreate(_shader);
        _list = device.StorageBufferCreate((uint)(Most * Marshal.SizeOf<Touched>()));
        for (int i = 0; i < 2; i++)
        {
            _waves[i] = device.TextureCreate(new RDTextureFormat
            {
                Width = Across, Height = Across, Format = RenderingDevice.DataFormat.R16G16B16A16Sfloat,
                UsageBits = RenderingDevice.TextureUsageBits.SamplingBit | RenderingDevice.TextureUsageBits.StorageBit | RenderingDevice.TextureUsageBits.CanCopyToBit,
            }, new RDTextureView());
            device.TextureClear(_waves[i], default, 0, 1, 0, 1);
        }
        _picture.TextureRdRid = _waves[0];
        RenderingServer.GlobalShaderParameterSet("ripples", _picture);
    }

    public override void _ExitTree()
    {
        if (_here == this)
            _here = null;
        RenderingServer.GlobalShaderParameterSet("ripples_where", Vector4.Zero);
        if (_device is not { } device)
            return;
        RenderingServer.GlobalShaderParameterSet("ripples", default);
        _picture.TextureRdRid = default;
        foreach (var id in new[] { _shader, _list, _waves[0], _waves[1] })
            device.FreeRid(id);
    }

    private static readonly QuadMesh Drop = new()
    {
        Size = new Vector2(0.075f, 0.10f),
        Material = new StandardMaterial3D
        {
            AlbedoTexture = new GradientTexture2D
            {
                Width = 32, Height = 32, Fill = GradientTexture2D.FillEnum.Radial, FillFrom = new Vector2(0.5f, 0.5f), FillTo = new Vector2(1f, 0.5f),
                Gradient = new Gradient { Offsets = [0f, 0.7f, 0.95f], Colors = [Colors.White, new Color(0.75f, 0.92f, 1f, 0.9f), new Color(0.6f, 0.85f, 1f, 0f)] },
            },
            AlbedoColor = new Color(0.92f, 0.98f, 1f, 0.95f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, SpecularMode = BaseMaterial3D.SpecularModeEnum.Disabled,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles, BillboardKeepScale = true, VertexColorUseAsAlbedo = true,
        },
    };

    // --- What happens in the water ----------------------------------------------------------------

    /// <summary>Something is here in this picture. Has to be told in every picture, so that it is known how it moves.</summary>
    /// <param name="who">Tells it apart from others.</param>
    /// <param name="at">The middle of its lowest part.</param>
    /// <param name="tall">How far up from there it reaches.</param>
    /// <param name="wide">Its radius.</param>
    /// <param name="alive">Whether it moves a little even when it stays where it is.</param>
    /// <param name="throws">Whether it throws up drops when it is fast. They would fall into a boat.</param>
    public static void Touch(ulong who, Vector3 at, float tall, float wide, float delta, bool alive = false, bool throws = true) => _here?.Feel(who, at, tall, wide, delta, alive, throws);

    /// <summary>A boat is here in this picture, and no water comes in.</summary>
    /// <param name="along">Which way it is longer.</param>
    /// <param name="half">Half of how wide and long it is where the water reaches it. Both ends are pointed.</param>
    public static void Keep(Vector3 at, Vector3 along, Vector2 half)
    {
        if (_here is not { } here || here._land.WaterAt(at.X, at.Z, out _) is not (> float.MinValue))
            return;
        var way = new Vector2(along.X, along.Z).Normalized();
        if (here._touched.Count < Most && here.Off(at) < Reach)
            here._touched.Add(new Touched { At = new Vector4(at.X / Fine, at.Z / Fine, half.X / Fine, 0f), Does = new Vector4(way.X, way.Y, half.Y / Fine, 1f) });
    }

    /// <summary>Something hits the water here, if there is any.</summary>
    /// <param name="hard">About as much as something as large as a person at so many m/s.</param>
    /// <param name="deep">How far below the surface it may be and still count.</param>
    public static void Hit(Vector3 at, float hard, float wide = 0.4f, float deep = 0.6f)
    {
        if (_here is { } here && here._land.WaterAt(at.X, at.Z, out _) is var surface && at.Y < surface + 0.3f && at.Y > surface - deep)
            here.Splash(at with { Y = surface }, hard, wide);
    }

    /// <summary>Something thin flies this way. Makes a splash where it goes through the surface.</summary>
    /// <returns>Whether it does.</returns>
    public static bool Pierce(Vector3 from, Vector3 to, float hard, float wide)
    {
        if (_here is not { } here || here._land.WaterAt(to.X, to.Z, out _) is not (var surface and > float.MinValue) || from.Y < surface || to.Y > surface)
            return false;
        here.Splash(from.Lerp(to, (from.Y - surface) / MathF.Max(from.Y - to.Y, 0.001f)) with { Y = surface }, hard, wide);
        return true;
    }

    private void Feel(ulong who, Vector3 at, float tall, float wide, float delta, bool alive, bool throws)
    {
        if (delta <= 0f)
            return;
        bool known = _swimmers.TryGetValue(who, out var its);
        // New here, or put somewhere else
        if (known && its!.Was.DistanceTo(at) > 4f)
            known = false;
        if (!known)
            _swimmers[who] = its = new Swimmer { Was = at, Idle = who % 10 * 0.1f };
        var was = its!.Was;
        (its.Was, its.Unseen) = (at, 0f);
        float surface = _land.WaterAt(at.X, at.Z, out var flow);
        // NaN where there is no water
        bool in_ = at.Y < surface && at.Y + tall > surface - 0.5f;
        var moved = (at - was) / delta;
        if (known && in_ != its.In && MathF.Abs(moved.Y) > Hard && at.Y + tall > surface - 1.5f)
            Splash(at with { Y = surface }, (in_ ? 1f : 0.5f) * MathF.Abs(moved.Y) * MathF.Min(wide / 0.35f, 2.5f), wide);
        its.In = in_;
        if (!in_ || !known || Off(at) > Reach)
            return;
        // Less so with only the feet in it, or with all of it below
        float share = Mathf.Clamp((surface - at.Y) / 0.5f, 0.15f, 1f) * Mathf.Clamp((at.Y + tall - surface) / 0.5f + 1f, 0f, 1f);
        var way = new Vector2(moved.X - flow.X, moved.Z - flow.Z);
        float speed = MathF.Min(way.Length(), 9f);
        if (speed > 0.25f || MathF.Abs(moved.Y) > 0.15f)
        {
            var push = way.LimitLength(9f) * (0.8f * share * delta);
            Put(at, wide * 1.25f, push, Mathf.Clamp(-moved.Y, -3f, 3f) * 0.4f * share * delta, Mathf.Clamp((speed - 1.2f) * 1.6f, 0f, 6f) * share * delta * MathF.Min(0.35f / wide, 1f));
            its.Walked += speed * delta;
            // Feet that run through shallow water throw some of it up.
            if (its.Walked > 1.1f)
            {
                its.Walked = 0f;
                if (speed > 2.6f && throws)
                    Throw(new Vector3(at.X, surface, at.Z), (int)(4f + speed * 1.5f), 0.7f + speed * 0.22f, wide * 0.6f, new Vector3(moved.X, 0f, moved.Z) * 0.12f);
            }
            return;
        }
        if (!alive || (its.Idle += delta) < 1.1f)
            return;
        its.Idle = 0f;
        Put(at, wide * 0.9f, Vector2.Zero, 0.06f, 0f);
    }

    private float Off(Vector3 at) => MathF.Max(MathF.Abs(at.X - _eye.X), MathF.Abs(at.Z - _eye.Z));

    private void Put(Vector3 at, float wide, Vector2 push, float dent, float foam)
    {
        if (_touched.Count < Most && Off(at) < Reach)
            _touched.Add(new Touched { At = new Vector4(at.X / Fine, at.Z / Fine, MathF.Max(wide / Fine, 1.3f), foam), Does = new Vector4(push.X, push.Y, dent, 0f) });
    }

    private void Splash(Vector3 at, float hard, float wide)
    {
        if (at.DistanceTo(_eye) > Seen)
            return;
        Splashes++;
        Put(at, wide * (1.2f + MathF.Min(hard, 14f) * 0.09f), Vector2.Zero, MathF.Min(0.08f + hard * 0.055f, 0.68f), MathF.Min(hard * 0.16f, 1f));
        // A ring that flies outward, and a thinner column in the middle
        Throw(at, (int)Mathf.Clamp(8f + hard * 9f, 8f, 120f), Mathf.Clamp(1f + hard * 0.36f, 1.2f, 7f), wide * 0.9f, default);
        if (hard > 5f)
            Throw(at, (int)(hard * 4f), Mathf.Clamp(1f + hard * 0.55f, 1.2f, 10f), wide * 0.35f, default, 12f);
    }

    private void Throw(Vector3 at, int drops, float fast, float wide, Vector3 along, float spread = 38f)
    {
        if (at.DistanceTo(_eye) > Seen)
            return;
        var burst = _bursts[_nextBurst = (_nextBurst + 1) % Bursts];
        // Below the surface again after so long
        (burst.Amount, burst.Lifetime) = (drops, fast * 2f / 9.8f + 0.12f);
        (burst.InitialVelocityMin, burst.InitialVelocityMax, burst.EmissionSphereRadius) = (fast * 0.45f, fast * 1.1f, wide);
        burst.Direction = (Vector3.Up + along).Normalized();
        burst.Spread = spread;
        burst.GlobalPosition = at;
        burst.Restart();
    }

    // --- For each picture -------------------------------------------------------------------------

    public override void _Process(double delta)
    {
        if (GetViewport().GetCamera3D() is not { } camera)
            return;
        _eye = camera.GlobalPosition;
        foreach (var (who, its) in _swimmers.ToList())
            if ((its.Unseen += (float)delta) > 1f)
                _swimmers.Remove(who);
        if (_device is not { } device)
        {
            _touched.Clear();
            return;
        }
        // Nothing to work out where the water has been still for a while.
        _calm = _touched.Count > 0 || Rain > 0.01f ? 0.0 : _calm + delta;
        if (_calm > 14.0)
        {
            _owed = 0f;
            RenderingServer.GlobalShaderParameterSet("ripples_where", Vector4.Zero);
            return;
        }
        // Always two at once, from the first picture to the second and back. After a long pause some are left out.
        _owed = MathF.Min(_owed + (float)delta, Step * 8f);
        if (_owed < Step * 2f)
            return;
        // Squares of rain drops stay where they are.
        var corner = new Vector2I(Mathf.FloorToInt(_eye.X / Fine), Mathf.FloorToInt(_eye.Z / Fine)) - new Vector2I(Across / 2, Across / 2);
        var touched = CollectionsMarshal.AsSpan(_touched);
        if (touched.Length > 0)
            device.BufferUpdate(_list, 0, (uint)(touched.Length * Marshal.SizeOf<Touched>()), MemoryMarshal.AsBytes(touched));
        int count = touched.Length;
        long list = device.ComputeListBegin();
        device.ComputeListBindComputePipeline(list, _pipe);
        for (int i = 0; _owed >= Step * 2f || i % 2 == 1; i++)
        {
            if (i % 2 == 0)
                _owed -= Step * 2f;
            var set = UniformSetCacheRD.GetCache(_shader, 0,
            [
                Sward.Bind(RenderingDevice.UniformType.Image, 0, _waves[i % 2]), Sward.Bind(RenderingDevice.UniformType.Image, 1, _waves[1 - i % 2]), Sward.Bind(RenderingDevice.UniformType.StorageBuffer, 2, _list),
            ]);
            device.ComputeListBindUniformSet(list, set, 0);
            var was = i == 0 ? _corner : corner;
            byte[] push =
            [
                .. MemoryMarshal.AsBytes<int>([corner.X, corner.Y, was.X, was.Y, count, _number++]),
                .. MemoryMarshal.AsBytes<float>([Rain, Runs * Runs * Step * Step / (Fine * Fine), Step]),
                .. MemoryMarshal.AsBytes<int>([i == 0 ? 1 : 0, 0, 0]),
            ];
            device.ComputeListSetPushConstant(list, push, (uint)push.Length);
            device.ComputeListDispatch(list, Across / 8, Across / 8, 1);
            device.ComputeListAddBarrier(list);
        }
        device.ComputeListEnd();
        _touched.Clear();
        _corner = corner;
        RenderingServer.GlobalShaderParameterSet("ripples_where", new Vector4((corner.X + Across / 2) * Fine, (corner.Y + Across / 2) * Fine, Reach, 0f));
    }
}
