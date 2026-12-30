using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Godot;
using Instance = Godot.RDAccelerationStructureInstance;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>
/// Follows real rays through the world on the graphics card: shadows of the sun that are sharp where things touch and softer further away,
/// shade in corners and under trees, light that comes back from what lies beside, and mirrors in water. The colors stay those of the painted
/// world. The programs are gpu/rays_*.glsl, and <see cref="RayScene"/> tells what stands where. Only some cards can do it.
/// All of this runs on the main thread, because the project draws from there.
/// </summary>
public partial class Rays : CompositorEffect
{
    /// <summary>How many surfaces a mesh may have, how many meshes there may be, and how many things that stand somewhere.</summary>
    private const int Block = 8, Blocks = 6144, Most = 16000;
    private const int LeafSize = 256, LeafLayers = 48;
    private const int PartBytes = 48;
    public const byte Solid = 1, Water = 2;
    /// <summary>These rays need no table of programs for what they hit, but the engine wants a range that isn't nothing.</summary>
    private const long NoTable = 1L << 32;

    public enum Kind : uint { Plain, Land, Leaf, Glow }

    /// <summary>One surface of a mesh, until it is on the card.</summary>
    public sealed record Surface(Vector3[] Points, int[] Indices, Vector2[]? Uvs, Kind Kind, Color Tint, int Leaf = 0);

    /// <summary>One mesh on the card, in one look.</summary>
    public sealed class Shape
    {
        internal Surface[]? Surfaces;
        internal readonly List<Rid> Ids = [];
        internal Rid Tree;
        internal int Block = -1;
        /// <summary>How many things in the world have it, and when the last one went away.</summary>
        public int Users;
        public ulong Left;
        /// <summary>Whether it was forgotten, maybe before it ever got to the card.</summary>
        internal bool Gone;
        public byte Mask = Solid;
    }

    /// <summary>What the light is like: where it comes from, how much of it there is, and what fills the shade.</summary>
    public (Vector3 ToSun, Color Sun, Color Shade, Color Low, float Clouds) Light = (Vector3.Up, Colors.White, Colors.Gray, Colors.Gray, 0f);

    public static bool Can { get; } = RenderingServer.GetRenderingDevice() is { } device && device.HasFeature(RenderingDevice.Features.RayQuery) && device.HasFeature(RenderingDevice.Features.BufferDeviceAddress);

    private static bool _wanted = Can;

    /// <summary>Whether to do any of this.</summary>
    /// <summary>What a camera sees that films something apart from the world, on which the rays of the world must not leave their shadows.</summary>
    public const uint Studio = 0xFFFFF & ~(1u << 19);

    public static bool On
    {
        get => _wanted && Can;
        set => _wanted = value;
    }

    private readonly RenderingDevice _device = RenderingServer.GetRenderingDevice();
    private readonly Queue<Shape> _coming = [];
    private readonly List<Shape> _going = [];
    private readonly Stack<int> _free = new(Enumerable.Range(0, Blocks).Reverse());
    private readonly Dictionary<ulong, int> _leaves = [];
    private readonly Dictionary<string, Rid> _ids = [], _pictures = [];
    private readonly Texture2Drd _light = new(), _sun = new(), _mirror = new();
    private Vector2I _size;
    private int _frame;
    private Projection _last = Projection.Identity;
    private bool _forget = true, _ended, _stood, _told;

    /// <summary>For measuring: whether the engine's --gpu-profile tells about each step by itself.</summary>
    public static bool Marks { get; set; }

    /// <summary>For measuring: how many things there are.</summary>
    public int Things { get; private set; }

    public Rays()
    {
        EffectCallbackType = EffectCallbackTypeEnum.PreOpaque;
        NeedsNormalRoughness = true;
        AccessResolvedDepth = true;
    }

    // --- What there is --------------------------------------------------------------------------

    /// <summary>Takes a mesh. Returns null when there is no more room.</summary>
    public Shape? Take(Surface[] surfaces, byte mask)
    {
        if (surfaces.Length == 0 || _free.Count == 0)
            return null;
        var shape = new Shape { Surfaces = surfaces, Block = _free.Pop(), Mask = mask };
        _coming.Enqueue(shape);
        return shape;
    }

    /// <summary>Forgets a mesh that nothing in the world has any more.</summary>
    public void Drop(Shape shape)
    {
        shape.Gone = true;
        _going.Add(shape);
    }

    public static Instance Stand(Shape shape, Transform3D at) => new()
    {
        Transform = at, Mask = shape.Mask, HitSbtRange = NoTable, Id = (uint)(shape.Block * Block), Blas = shape.Tree,
        Flags = RenderingDevice.AccelerationStructureInstanceFlagBits.TriangleFacingCullDisableBit,
    };

    /// <summary>Whether a mesh is on the card.</summary>
    public static bool Ready(Shape shape) => shape.Tree.IsValid;

    /// <summary>A smaller version of a picture that comes with it, no smaller than asked for, in plain colors. Unpacking all of it would take long.</summary>
    public static Image Small(Image image, int atLeast)
    {
        int level = 0, wide = image.GetWidth(), high = image.GetHeight();
        while (level < image.GetMipmapCount() && Math.Min(wide, high) / 2 >= atLeast)
            (level, wide, high) = (level + 1, wide / 2, high / 2);
        if (level > 0)
        {
            var all = image.GetData();
            int from = (int)image.GetMipmapOffset(level), to = level < image.GetMipmapCount() ? (int)image.GetMipmapOffset(level + 1) : all.Length;
            image = Image.CreateFromData(wide, high, false, image.GetFormat(), all[from..to]);
        }
        if (image.IsCompressed())
            image.Decompress();
        image.Convert(Image.Format.Rgba8);
        return image;
    }

    /// <summary>Which layer has the holes of a picture of leaves.</summary>
    /// <param name="read">Its picture, if this is the first time.</param>
    public int LeafOf(ulong picture, Func<Image> read)
    {
        if (_leaves.TryGetValue(picture, out int layer))
            return layer;
        layer = _leaves.Count % LeafLayers;
        Start();
        var image = Small(read(), LeafSize);
        image.Resize(LeafSize, LeafSize, Image.Interpolation.Bilinear);
        var from = image.GetData();
        var holes = new byte[LeafSize * LeafSize];
        for (int i = 0; i < holes.Length; i++)
            holes[i] = from[i * 4 + 3];
        _device.TextureUpdate(_ids["leaf"], (uint)layer, holes);
        return _leaves[picture] = layer;
    }

    /// <summary>Puts everything where it stands now. All of the meshes have to be on the card.</summary>
    public void Build(Godot.Collections.Array<Instance> all)
    {
        if (_ended || all.Count == 0)
            return;
        Start();
        if (all.Count > Most)
            all.Resize(Most);
        if (Marks)
            _device.CaptureTimestamp("Rays: what stands where");
        _device.TlasBuild(_ids["scene"], all);
        if (Marks)
            _device.CaptureTimestamp("After what stands where");
        (Things, _stood) = (all.Count, true);
        // Nothing refers to these any more.
        foreach (var shape in _going)
        {
            if (shape.Tree.IsValid)
                _device.FreeRid(shape.Tree);
            foreach (var id in shape.Ids)
                _device.FreeRid(id);
            shape.Tree = default;
            _free.Push(shape.Block);
        }
        _going.Clear();
    }

    /// <summary>Whether there are meshes that are not on the card yet.</summary>
    public bool Waiting => _coming.Count > 0;

    /// <summary>Brings some of the new meshes onto the card. Returns whether there were any.</summary>
    /// <param name="turn">How long that may take.</param>
    public bool Send(Pace.Turn turn)
    {
        bool any = false;
        // The card has work to do for each of them as well.
        int corners = 120000;
        while (corners > 0 && !turn.Over && !_ended && _coming.TryDequeue(out var shape))
        {
            // Its place may belong to another by now.
            if (shape.Gone)
                continue;
            corners -= shape.Surfaces!.Sum(s => s.Points.Length) + 500;
            Send(shape);
            any = true;
        }
        return any;
    }

    private void Send(Shape shape)
    {
        Start();
        const RenderingDevice.BufferCreationBits bits = RenderingDevice.BufferCreationBits.DeviceAddressBit | RenderingDevice.BufferCreationBits.AccelerationStructureBuildInputReadOnlyBit | RenderingDevice.BufferCreationBits.AsStorageBit;
        var geometry = new Godot.Collections.Array<RDAccelerationStructureGeometry>();
        var table = new byte[PartBytes * shape.Surfaces!.Length];
        for (int i = 0; i < shape.Surfaces.Length; i++)
        {
            var its = shape.Surfaces[i];
            var points = MemoryMarshal.AsBytes<Vector3>(its.Points);
            var corners = _device.VertexBufferCreate((uint)points.Length, points, bits);
            var indices = _device.IndexBufferCreate((uint)its.Indices.Length, RenderingDevice.IndexBufferFormat.Uint32, MemoryMarshal.AsBytes<int>(its.Indices), false, bits);
            shape.Ids.AddRange([corners, indices]);
            var part = table.AsSpan(i * PartBytes);
            MemoryMarshal.Write(part, _device.BufferGetDeviceAddress(corners));
            MemoryMarshal.Write(part[8..], _device.BufferGetDeviceAddress(indices));
            if (its is { Kind: Kind.Leaf, Uvs: { } uvs })
            {
                var bytes = MemoryMarshal.AsBytes<Vector2>(uvs);
                var id = _device.StorageBufferCreate((uint)bytes.Length, bytes, default, RenderingDevice.BufferCreationBits.DeviceAddressBit);
                shape.Ids.Add(id);
                MemoryMarshal.Write(part[16..], _device.BufferGetDeviceAddress(id));
            }
            MemoryMarshal.Write(part[24..], (uint)its.Kind);
            MemoryMarshal.Write(part[28..], (uint)its.Leaf);
            MemoryMarshal.Write(part[32..], new Vector4(its.Tint.R, its.Tint.G, its.Tint.B, its.Tint.A));
            geometry.Add(new RDAccelerationStructureGeometry
            {
                Flags = its.Kind == Kind.Leaf ? default : RenderingDevice.AccelerationStructureGeometryFlagBits.OpaqueBit,
                VertexBuffer = corners, VertexStride = 12, VertexFormat = RenderingDevice.DataFormat.R32G32B32Sfloat, VertexCount = (uint)its.Points.Length,
                IndexBuffer = indices, IndexCount = (uint)its.Indices.Length,
            });
        }
        _device.BufferUpdate(_ids["parts"], (uint)(shape.Block * Block * PartBytes), (uint)table.Length, table);
        shape.Tree = _device.BlasCreate(geometry, RenderingDevice.AccelerationStructureFlagBits.PreferFastTraceBit);
        _device.BlasBuild(shape.Tree);
        shape.Surfaces = null;
    }

    // --- For each picture -----------------------------------------------------------------------

    private void Start()
    {
        if (_ids.Count > 0)
            return;
        foreach (string name in new[] { "trace", "settle", "smooth" })
        {
            _ids[name] = _device.ShaderCreateFromSpirV(GD.Load<RDShaderFile>($"res://gpu/rays_{name}.glsl").GetSpirV());
            _ids[name + "_pipe"] = _device.ComputePipelineCreate(_ids[name]);
        }
        _ids["parts"] = _device.StorageBufferCreate(Blocks * Block * PartBytes);
        _ids["scene"] = _device.TlasCreate(Most, RenderingDevice.AccelerationStructureFlagBits.PreferFastTraceBit);
        _ids["frame"] = _device.UniformBufferCreate(FrameBytes);
        _ids["point"] = _device.SamplerCreate(new RDSamplerState());
        _ids["soft"] = _device.SamplerCreate(new RDSamplerState { MagFilter = RenderingDevice.SamplerFilter.Linear, MinFilter = RenderingDevice.SamplerFilter.Linear });
        var format = new RDTextureFormat
        {
            TextureType = RenderingDevice.TextureType.Type2DArray, Width = LeafSize, Height = LeafSize, ArrayLayers = LeafLayers, Format = RenderingDevice.DataFormat.R8Unorm,
            UsageBits = RenderingDevice.TextureUsageBits.SamplingBit | RenderingDevice.TextureUsageBits.CanUpdateBit,
        };
        _ids["leaf"] = _device.TextureCreate(format, new RDTextureView(), []);
    }

    private const int FrameBytes = 64 * 3 + 16 * 9;
    private static readonly string[] Halves = ["light", "sun", "shape", "light0", "sun0", "light1", "sun1", "light2", "sun2", "light3", "sun3", "mirror"], Wholes = ["light_out", "sun_out"];

    private void Resize(Vector2I to)
    {
        var old = _pictures.Values.ToList();
        (_size, _forget) = (to, true);
        foreach (string name in Halves.Concat(Wholes))
        {
            bool half = Halves.Contains(name);
            _pictures[name] = _device.TextureCreate(new RDTextureFormat
            {
                Width = (uint)(half ? (to.X + 1) / 2 : to.X), Height = (uint)(half ? (to.Y + 1) / 2 : to.Y), Format = RenderingDevice.DataFormat.R16G16B16A16Sfloat,
                UsageBits = RenderingDevice.TextureUsageBits.SamplingBit | RenderingDevice.TextureUsageBits.StorageBit,
            }, new RDTextureView());
        }
        if (old.Count == 0)
            Swap();
        else
            // Everything in the world is bound to the old ones, and is about to be drawn with them. Without them it would be missing from this picture.
            Callable.From(() =>
            {
                if (!_ended)
                    Swap();
                foreach (var id in old)
                    _device.FreeRid(id);
            }).CallDeferred();

        void Swap() => (_light.TextureRdRid, _sun.TextureRdRid, _mirror.TextureRdRid) = (_pictures["light_out"], _pictures["sun_out"], _pictures["mirror"]);
    }

    public override void _RenderCallback(int effectCallbackType, RenderData renderData)
    {
        if (_ended || !_stood || renderData.GetRenderSceneBuffers() is not RenderSceneBuffersRD buffers || renderData.GetRenderSceneData() is not { } scene || buffers.GetInternalSize().X < 16)
            return;
        if (LandColors.Picture is not { } land)
            return;
        Start();
        if (buffers.GetInternalSize() != _size)
            Resize(buffers.GetInternalSize());
        // The one with a single value for each point
        var depth = buffers.GetDepthTexture(false);
        var normals = buffers.GetTexture("forward_clustered", "normal_roughness");
        _frame++;
        var camera = scene.GetCamTransform();
        var shape = scene.GetCamProjection();
        var clip = shape * new Projection(camera.AffineInverse());
        var half = new Vector2I((_size.X + 1) / 2, (_size.Y + 1) / 2);
        var numbers = new List<float>(FrameBytes / 4);
        foreach (var m in new[] { clip.Inverse(), clip, _last })
            Add(numbers, m);
        _last = clip;
        var (to, sun, shade, low, clouds) = Light;
        numbers.AddRange([
            camera.Origin.X, camera.Origin.Y, camera.Origin.Z, _frame % 1024, 0f, 0f, 0f, _forget ? 1f : 0f, to.X, to.Y, to.Z, 0.011f, sun.R, sun.G, sun.B, 0f, shade.R, shade.G, shade.B, 0f,
            low.R, low.G, low.B, 0f, (float)(Time.GetTicksMsec() / 1000.0 % 3600.0), clouds, LandColors.Span, 0f, _size.X, _size.Y, half.X, half.Y, 0f, MathF.Abs(shape.Y.Y) * half.Y * 0.5f, 0f, 0f]);
        _forget = false;
        _device.BufferUpdate(_ids["frame"], 0, FrameBytes, MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(numbers)));
        var turn = new List<float>();
        Add(turn, new Projection(new Transform3D(camera.Basis, Vector3.Zero)));

        const RenderingDevice.UniformType read = RenderingDevice.UniformType.SamplerWithTexture;
        RDUniform Read(string name, int at) => Sward.Bind(read, at, _ids["point"], _pictures[name]);
        RDUniform Seen(Rid picture, int at) => Sward.Bind(read, at, _ids["point"], picture);
        RDUniform Write(string name, int at) => Sward.Bind(RenderingDevice.UniformType.Image, at, _pictures[name]);
        Pass("trace", half, turn, null, Sward.Bind(RenderingDevice.UniformType.AccelerationStructure, 1, _ids["scene"]), Sward.Bind(RenderingDevice.UniformType.StorageBuffer, 2, _ids["parts"]),
            Seen(depth, 3), Seen(normals, 4), Sward.Bind(read, 5, _ids["soft"], _ids["leaf"]), Sward.Bind(read, 6, _ids["soft"], RenderingServer.TextureGetRdTexture(land.GetRid())),
            Write("light", 7), Write("sun", 8), Write("shape", 9), Write("mirror", 10));
        int now = _frame % 2;
        Pass("settle", half, null, null, Read("light", 1), Read("sun", 2), Read("shape", 3), Read("light" + (1 - now), 4), Read("sun" + (1 - now), 5), Seen(depth, 6), Write("light" + now, 7), Write("sun" + now, 8));
        string from = now.ToString();
        for (int i = 0; i < 3; i++)
        {
            string next = (2 + i % 2).ToString();
            Pass("smooth", half, turn, [1 << i, 0, 0, 0], Read("light" + from, 1), Read("sun" + from, 2), Read("shape", 3), Seen(depth, 4), Seen(normals, 5), Write("light" + next, 6), Write("sun" + next, 7));
            from = next;
        }
        Pass("smooth", _size, turn, [1, 1, 0, 0], Read("light" + from, 1), Read("sun" + from, 2), Read("shape", 3), Seen(depth, 4), Seen(normals, 5), Write("light_out", 6), Write("sun_out", 7));
        if (Marks)
            _device.CaptureTimestamp("After rays");
        if (_told)
            return;
        // Now there is something to show.
        _told = true;
        RenderingServer.GlobalShaderParameterSet("ray_light", _light);
        RenderingServer.GlobalShaderParameterSet("ray_sun", _sun);
        RenderingServer.GlobalShaderParameterSet("ray_mirror", _mirror);
        RenderingServer.GlobalShaderParameterSet("rays_on", 1f);
    }

    private static void Add(List<float> to, Projection m)
    {
        for (int c = 0; c < 4; c++)
            for (int r = 0; r < 4; r++)
                to.Add(m[c][r]);
    }

    private void Pass(string name, Vector2I over, List<float>? turn, int[]? step, params RDUniform[] with)
    {
        var uniforms = new Godot.Collections.Array<RDUniform>(with.Prepend(Sward.Bind(RenderingDevice.UniformType.UniformBuffer, 0, _ids["frame"])));
        if (Marks)
            _device.CaptureTimestamp($"Rays: {name}");
        long list = _device.ComputeListBegin();
        _device.ComputeListBindComputePipeline(list, _ids[name + "_pipe"]);
        _device.ComputeListBindUniformSet(list, UniformSetCacheRD.GetCache(_ids[name], 0, uniforms), 0);
        if (turn != null)
        {
            byte[] push = [.. MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(turn)), .. MemoryMarshal.AsBytes<int>(step ?? [])];
            _device.ComputeListSetPushConstant(list, push, (uint)push.Length);
        }
        _device.ComputeListDispatch(list, (uint)(over.X + 7) / 8, (uint)(over.Y + 7) / 8, 1);
        _device.ComputeListEnd();
    }

    /// <summary>Gives back everything on the card. Nothing more is shown from then on.</summary>
    /// <param name="shapes">All that were taken and not dropped.</param>
    public void End(IEnumerable<Shape> shapes)
    {
        if (_ended)
            return;
        (_ended, Enabled) = (true, false);
        RenderingServer.GlobalShaderParameterSet("rays_on", 0f);
        foreach (string name in new[] { "ray_light", "ray_sun", "ray_mirror" })
            RenderingServer.GlobalShaderParameterSet(name, default);
        (_light.TextureRdRid, _sun.TextureRdRid, _mirror.TextureRdRid) = (default, default, default);
        foreach (var id in _pictures.Values)
            _device.FreeRid(id);
        if (_ids.TryGetValue("scene", out var scene))
            _device.FreeRid(scene);
        foreach (var shape in shapes.Concat(_going))
        {
            if (shape.Tree.IsValid)
                _device.FreeRid(shape.Tree);
            foreach (var id in shape.Ids)
                _device.FreeRid(id);
            shape.Ids.Clear();
            shape.Tree = default;
        }
        foreach (var (name, id) in _ids)
            if (name != "scene" && !name.EndsWith("_pipe"))
                _device.FreeRid(id);
    }
}
