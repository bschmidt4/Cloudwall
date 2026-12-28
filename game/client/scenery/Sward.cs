using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>
/// Blades of grass. The graphics card keeps a little about every meter of ground within reach (see <see cref="Soil"/>), and for each picture
/// chooses from it the tufts that stand in view and aren't hidden (gpu/sward_pick.glsl), into three lists that are drawn with fewer and fewer
/// corners to a blade (sward.gdshader). Nothing is counted, sorted or moved here. Where the card can't do that there are no blades, and
/// <see cref="GrassField"/> draws pictures of grass instead.
/// </summary>
public abstract partial class Sward : Node3D
{
    /// <summary>Squares along the ring of soil on the card, and the numbers in each.</summary>
    private const int Across = 16, Words = Soil.Bytes / 4;
    /// <summary>Meters between the middles that tufts take after.</summary>
    private const float Clump = 1.6f;
    /// <summary>Pieces of a blade: near, further away and far away.</summary>
    private static readonly int[] Pieces = [4, 2, 1];
    private const double BudgetMs = 1.5;

    private static float _density = 0.8f;
    private static int _alive;

    /// <summary>How much grass there is: 0 for none, 0.35 for a weak card, 1 for a strong one.</summary>
    public static float Density
    {
        get => _density;
        set
        {
            _density = Mathf.Clamp(value, 0f, 1.5f);
            Tell();
        }
    }

    /// <summary>Whether this graphics card can choose blades by itself.</summary>
    public static bool Can { get; } = RenderingServer.GetRenderingDevice() != null;
    /// <summary>Whether there are blades, so that nothing else has to stand for them.</summary>
    public static bool On => Can && _density > 0f;
    /// <summary>How many meters away the last blades stand.</summary>
    public static float Reach => MathF.Min(95f + 70f * _density, 185f);
    /// <summary>How many meters away grass begins to get thinner, and how many are between tufts until there.</summary>
    private static float Full => 3f + 4f * _density;
    private static float Step => 0.115f * MathF.Pow(MathF.Max(_density, 0.05f), -0.4f);

    private static readonly Lazy<NoiseTexture2D> Paint = new(() => new NoiseTexture2D
    {
        Width = 512, Height = 512, Seamless = true, GenerateMipmaps = true,
        Noise = new FastNoiseLite { NoiseType = FastNoiseLite.NoiseTypeEnum.SimplexSmooth, Frequency = 0.012f, FractalOctaves = 4, Seed = 5 },
    });

    private static void Tell() => RenderingServer.GlobalShaderParameterSet("blades_reach", On && _alive > 0 ? Reach : 0f);

    private readonly RenderingDevice? _device = Can ? RenderingServer.GetRenderingDevice() : null;
    private readonly MultiMeshInstance3D[] _lists = new MultiMeshInstance3D[3];
    private readonly ShaderMaterial _material = Look.Material("sward");
    private readonly Dictionary<(int X, int Z), bool> _laid = [];
    private readonly HashSet<(int X, int Z)> _stale = [];
    private readonly Soil _soil = new();
    /// <summary>How many tufts a list has room for.</summary>
    private int _most;
    private Vector3 _drift;
    private ulong _last;
    private bool _wild;

    /// <summary>What grows on a square of the ground.</summary>
    protected abstract void Fill(Soil soil, (int X, int Z) key);

    /// <summary>Whether there is any ground in a square.</summary>
    protected virtual bool Has((int X, int Z) key) => true;

    /// <summary>Looks at some ground again, because something there has changed.</summary>
    protected void Renew(float minX, float minZ, float maxX, float maxZ)
    {
        for (int z = Mathf.FloorToInt(minZ / Soil.Size); z <= Mathf.FloorToInt(maxZ / Soil.Size); z++)
            for (int x = Mathf.FloorToInt(minX / Soil.Size); x <= Mathf.FloorToInt(maxX / Soil.Size); x++)
                if (_laid.ContainsKey((x, z)))
                    _stale.Add((x, z));
    }

    /// <summary>Eight blades, each a strip of so many pieces that ends in a point. Its corners only say how far across and up they are, and of which blade.</summary>
    private static ArrayMesh Blades(int pieces)
    {
        var (points, uvs, which, indices) = (new List<Vector3>(), new List<Vector2>(), new List<Vector2>(), new List<int>());
        for (int b = 0; b < 8; b++)
        {
            int first = points.Count;
            for (int i = 0; i <= pieces * 2; i++)
            {
                bool end = i == pieces * 2;
                var uv = new Vector2(end ? 0f : i % 2 * 2f - 1f, end ? 1f : i / 2 / (float)pieces);
                uvs.Add(uv);
                which.Add(new Vector2(b, 0f));
                points.Add(new Vector3(uv.X * 0.01f, uv.Y, 0f));
                if (i > 1)
                    indices.AddRange(i % 2 == 0 ? [first + i - 2, first + i - 1, first + i] : [first + i - 1, first + i - 2, first + i]);
            }
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = points.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = uvs.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV2] = which.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = indices.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    private static readonly Lazy<ArrayMesh[]> Meshes = new(() => [.. Pieces.Select(Blades)]);

    public override void _EnterTree()
    {
        _alive++;
        RenderingServer.GlobalShaderParameterSet("paint", Paint.Value);
        Tell();
        if (_device != null)
            RenderingServer.FramePreDraw += Pick;
    }

    public override void _ExitTree()
    {
        _alive--;
        Tell();
        if (_device is not { } device)
            return;
        RenderingServer.FramePreDraw -= Pick;
        var card = _card;
        _card = null;
        if (card != null)
            RenderingServer.CallOnRenderThread(Callable.From(() => card.Free(device)));
    }

    public override void _Ready()
    {
        if (_device == null)
            return;
        // They choose for themselves what is in view.
        var everywhere = new Aabb(new Vector3(-9e3f, -9e3f, -9e3f), new Vector3(18e3f, 18e3f, 18e3f));
        for (int i = 0; i < 3; i++)
        {
            _lists[i] = new MultiMeshInstance3D
            {
                Multimesh = new MultiMesh(), MaterialOverride = _material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, CustomAabb = everywhere, TopLevel = true,
            };
            AddChild(_lists[i]);
            _lists[i].GlobalTransform = Transform3D.Identity;
        }
    }

    /// <summary>Makes room for as many tufts as there may be.</summary>
    private void Room()
    {
        int most = (int)(MathF.PI * Full * Full / (Step * Step) * 1.4f);
        if (most == _most)
            return;
        _most = most;
        for (int i = 0; i < 3; i++)
        {
            var id = _lists[i].Multimesh.GetRid();
            RenderingServer.MultimeshAllocateData(id, most, RenderingServer.MultimeshTransformFormat.Transform3D, false, false, true);
            RenderingServer.MultimeshSetMesh(id, Meshes.Value[i].GetRid());
            RenderingServer.MultimeshSetCustomAabb(id, _lists[i].CustomAabb);
        }
    }

    /// <summary>Tells the card about ground that came into reach or changed, the nearest first.</summary>
    /// <param name="eye">Where the viewer is, as seen from this ground.</param>
    protected void Lay(Vector3 eye)
    {
        if (_device is not { } device)
            return;
        bool on = On;
        foreach (var list in _lists)
            list.Visible = on;
        if (!on)
            return;
        Room();
        // Once all is there it only has to look again after a few steps.
        if (_settled == Reach && _stale.Count == _beyond && eye.DistanceSquaredTo(_settledAt) < 4f)
            return;
        const float half = Soil.Size / 2f;
        float Away((int X, int Z) k) => new Vector2(k.X * Soil.Size + half - eye.X, k.Z * Soil.Size + half - eye.Z).Length() - half * 1.42f;
        float reach = Reach + 8f;
        foreach (var gone in _laid.Keys.Where(k => Away(k) > reach + 24f).ToList())
        {
            _laid.Remove(gone);
            _stale.Remove(gone);
        }
        int cx = Mathf.FloorToInt(eye.X / Soil.Size), cz = Mathf.FloorToInt(eye.Z / Soil.Size), far = (int)(reach / Soil.Size) + 1;
        _due.Clear();
        for (int z = cz - far; z <= cz + far; z++)
            for (int x = cx - far; x <= cx + far; x++)
                if ((!_laid.ContainsKey((x, z)) || _stale.Contains((x, z))) && Away((x, z)) is var away && away < reach)
                    _due.Add((away, (x, z)));
        (_settled, _settledAt) = (_due.Count == 0 ? Reach : 0f, eye);
        // What is left of these is out of reach.
        _beyond = _stale.Count;
        if (_due.Count == 0)
            return;
        _due.Sort(static (a, b) => a.Away.CompareTo(b.Away));
        using var turn = Pace.Take("grass", BudgetMs, this);
        foreach (var (_, key) in _due)
        {
            if (turn.Over)
                break;
            _laid[key] = true;
            _stale.Remove(key);
            if (!Has(key))
                continue;
            Fill(_soil, key);
            var bytes = _soil.Pack();
            var card = _card ??= new Card();
            RenderingServer.CallOnRenderThread(Callable.From(() => card.Store(device, key, bytes)));
        }
    }

    /// <summary>For which reach everything around here was laid, or 0 as long as something is missing.</summary>
    private float _settled;
    private int _beyond;
    private Vector3 _settledAt;
    private readonly List<(float Away, (int X, int Z) Key)> _due = [];

    // --- For each picture -----------------------------------------------------------------------

    private Card? _card;

    private void Pick()
    {
        // Or the last ones that were chosen would stay.
        foreach (var list in _lists)
            list?.Visible = On;
        if (_card is not { } card || _most == 0 || !On || !IsVisibleInTree() || GetViewport().GetCamera3D() is not { } camera)
            return;
        var drift = GlobalPosition;
        _material.SetShaderParameter("adrift", drift);
        var eye = camera.GlobalPosition - drift;
        var about = new float[40];
        var planes = camera.GetFrustum();
        // All but the furthest one
        for (int i = 0; i < 5; i++)
        {
            var plane = planes[i == 0 ? 0 : i + 1];
            (about[i * 4], about[i * 4 + 1], about[i * 4 + 2], about[i * 4 + 3]) = (plane.Normal.X, plane.Normal.Y, plane.Normal.Z, plane.D - plane.Normal.Dot(drift));
        }
        // People, creatures and swaying blades move at up to 9 m/s or so.
        ulong now = Time.GetTicksUsec();
        float slack = Mathf.Clamp((now - _last) * 9e-6f, 0.05f, 0.35f);
        _last = now;
        var was = _wild ? _drift : drift;
        (_drift, _wild) = (drift, true);
        int homeX = Mathf.FloorToInt(eye.X / Clump), homeZ = Mathf.FloorToInt(eye.Z / Clump);
        float full = Full, step = Step, reach = Reach;
        float[] rest = [eye.X, eye.Y, eye.Z, reach, was.X, was.Y, was.Z, 1f, full, step, 9f, 36f, homeX * Clump, homeZ * Clump, Clump, slack];
        rest.CopyTo(about, 20);
        var grids = new List<byte[]>();
        for (int level = 0; ; level++)
        {
            float s = step * (1 << level);
            int n = Mathf.CeilToInt(full * (2 << level) / s) * 2 + 2, x = Mathf.FloorToInt(eye.X / s) - n / 2, z = Mathf.FloorToInt(eye.Z / s) - n / 2;
            var grid = new byte[32];
            MemoryMarshal.Cast<int, byte>([x, z]).CopyTo(grid);
            MemoryMarshal.Cast<float, byte>([x * s, z * s]).CopyTo(grid.AsSpan(8));
            MemoryMarshal.Cast<int, byte>([level, n, _most, 0]).CopyTo(grid.AsSpan(16));
            grids.Add(grid);
            if (full * (2 << level) >= reach)
                break;
        }
        var lists = _lists.Select(l => l.Multimesh.GetRid()).ToArray();
        var (veil, device, most) = (Veil.Current, _device!, _most);
        RenderingServer.CallOnRenderThread(Callable.From(() => card.Dispatch(device, about, homeX, homeZ, grids, lists, veil, most)));
    }

    /// <summary>Hands something to a program on the graphics card.</summary>
    internal static RDUniform Bind(RenderingDevice.UniformType type, int place, params Rid[] ids)
    {
        var uniform = new RDUniform { UniformType = type, Binding = place };
        foreach (var id in ids)
            uniform.AddId(id);
        return uniform;
    }

    /// <summary>What is on the graphics card. Only for the thread that draws.</summary>
    private sealed class Card
    {
        private const int FrameBytes = 64 + 16 * 11 + 16 * Veil.Levels;

        private Rid _pick, _tell, _pickPipe, _tellPipe, _soil, _frame, _tally, _nothing;

        private void Start(RenderingDevice device)
        {
            if (_soil.IsValid)
                return;
            _pick = device.ShaderCreateFromSpirV(GD.Load<RDShaderFile>("res://gpu/sward_pick.glsl").GetSpirV());
            _tell = device.ShaderCreateFromSpirV(GD.Load<RDShaderFile>("res://gpu/sward_tell.glsl").GetSpirV());
            (_pickPipe, _tellPipe) = (device.ComputePipelineCreate(_pick), device.ComputePipelineCreate(_tell));
            // No square has this number.
            var bare = new int[Across * Across * Words];
            for (int i = 0; i < Across * Across; i++)
                bare[i * Words] = 1 << 30;
            _soil = device.StorageBufferCreate((uint)bare.Length * 4, MemoryMarshal.AsBytes<int>(bare).ToArray());
            _frame = device.UniformBufferCreate(FrameBytes);
            _tally = device.StorageBufferCreate(32);
            _nothing = device.StorageBufferCreate(16);
        }

        public void Free(RenderingDevice device)
        {
            foreach (var id in new[] { _pick, _tell, _soil, _frame, _tally, _nothing })
                if (id.IsValid)
                    device.FreeRid(id);
        }

        public void Store(RenderingDevice device, (int X, int Z) key, byte[] bytes)
        {
            Start(device);
            device.BufferUpdate(_soil, (uint)((key.X & (Across - 1)) + (key.Z & (Across - 1)) * Across) * Words * 4, (uint)bytes.Length, bytes);
        }

        public void Dispatch(RenderingDevice device, float[] about, int homeX, int homeZ, List<byte[]> grids, Rid[] lists, Veil? veil, int most)
        {
            Start(device);
            var frame = new byte[FrameBytes];
            bool seen = veil is { Ready: true };
            if (seen)
            {
                var clip = veil!.Clip;
                var matrix = new float[16];
                for (int c = 0; c < 4; c++)
                    for (int r = 0; r < 4; r++)
                        matrix[c * 4 + r] = clip[c][r];
                Buffer.BlockCopy(matrix, 0, frame, 0, 64);
                float moved = (new Vector3(about[20] + about[24], about[21] + about[25], about[22] + about[26]) - veil.Eye).Length();
                // That would be a new place, not a step.
                if (moved > 3f)
                    about[27] = 0f;
                about[35] += MathF.Min(moved, 1f);
                (about[36], about[37]) = (MathF.Abs(veil.Lens.X), MathF.Abs(veil.Lens.Y));
                Buffer.BlockCopy(veil.At, 0, frame, 64 + 16 * 11, 16 * Veil.Levels);
            }
            else
            {
                about[27] = 0f;
            }
            Buffer.BlockCopy(about, 0, frame, 64, about.Length * 4);
            Buffer.BlockCopy(new[] { homeX, homeZ, 0, 0 }, 0, frame, 64 + about.Length * 4, 16);
            device.BufferUpdate(_frame, 0, FrameBytes, frame);
            device.BufferClear(_tally, 0, 32);
            const RenderingDevice.UniformType storage = RenderingDevice.UniformType.StorageBuffer;
            var picks = new Godot.Collections.Array<RDUniform>
                { Bind(RenderingDevice.UniformType.UniformBuffer, 0, _frame), Bind(storage, 1, _soil), Bind(storage, 2, seen ? veil!.Pyramid : _nothing), Bind(storage, 3, _tally) };
            var tells = new Godot.Collections.Array<RDUniform> { Bind(storage, 0, _tally) };
            for (int i = 0; i < 3; i++)
            {
                picks.Add(Bind(storage, 4 + i, RenderingServer.MultimeshGetBufferRdRid(lists[i])));
                tells.Add(Bind(storage, 1 + i, RenderingServer.MultimeshGetCommandBufferRdRid(lists[i])));
            }
            if (Rays.Marks)
                device.CaptureTimestamp("Grass: choose");
            long list = device.ComputeListBegin();
            device.ComputeListBindComputePipeline(list, _pickPipe);
            device.ComputeListBindUniformSet(list, UniformSetCacheRD.GetCache(_pick, 0, picks), 0);
            foreach (var grid in grids)
            {
                device.ComputeListSetPushConstant(list, grid, (uint)grid.Length);
                uint n = (uint)(BitConverter.ToInt32(grid, 20) + 7) / 8;
                device.ComputeListDispatch(list, n, n, 1);
            }
            device.ComputeListEnd();
            list = device.ComputeListBegin();
            device.ComputeListBindComputePipeline(list, _tellPipe);
            device.ComputeListBindUniformSet(list, UniformSetCacheRD.GetCache(_tell, 0, tells), 0);
            var count = new byte[16];
            BitConverter.TryWriteBytes(count, most);
            device.ComputeListSetPushConstant(list, count, 16);
            device.ComputeListDispatch(list, 1, 1, 1);
            device.ComputeListEnd();
        }

        /// <summary>How many tufts were chosen: near, further away and far away. The card has to wait for it.</summary>
        public int[] Tally(RenderingDevice device) => _tally.IsValid ? [.. MemoryMarshal.Cast<byte, int>(device.BufferGetData(_tally))[..3]] : [0, 0, 0];
    }

    /// <summary>For measuring only, because the graphics card has to wait for it.</summary>
    public int[] Tally() => _card?.Tally(_device!) ?? [0, 0, 0];
}
