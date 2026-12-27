using System;
using System.Collections.Generic;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>
/// Remembers how far away everything in the picture was, as a pyramid of ever larger squares, so that the grass of the next picture
/// (see <see cref="Sward"/>) can leave out what stands behind a hill, a wall or other grass.
/// </summary>
public partial class Veil : CompositorEffect
{
    /// <summary>Points of the picture in the smallest square, and as many levels as sward_pick.glsl has room for.</summary>
    private const int Finest = 4;
    public const int Levels = 14;

    private readonly RenderingDevice? _device;
    private Vector2I _size;
    private Rid _shader, _pipe, _point;

    /// <summary>The one that sees what the player sees.</summary>
    public static Veil? Current { get; private set; }

    // Only for the thread that draws:
    /// <summary>How many meters away the furthest thing in each square is.</summary>
    public Rid Pyramid { get; private set; }
    /// <summary>Where each level starts, its width and height, and beside the first how many there are.</summary>
    public int[] At { get; private set; } = new int[Levels * 4];
    /// <summary>How the picture was seen, and from where.</summary>
    public Projection Clip { get; private set; } = Projection.Identity;
    public Vector3 Eye { get; private set; }
    /// <summary>What share of the picture a meter takes up from a meter away.</summary>
    public Vector2 Lens { get; private set; } = Vector2.One;
    public bool Ready { get; private set; }

    public Veil()
    {
        EffectCallbackType = EffectCallbackTypeEnum.PostOpaque;
        AccessResolvedDepth = true;
        _device = RenderingServer.GetRenderingDevice();
        Current = this;
    }

    private void Resize(RenderingDevice device, Vector2I to)
    {
        if (!_shader.IsValid)
        {
            _shader = device.ShaderCreateFromSpirV(GD.Load<RDShaderFile>("res://gpu/sward_veil.glsl").GetSpirV());
            _pipe = device.ComputePipelineCreate(_shader);
            _point = device.SamplerCreate(new RDSamplerState());
        }
        _size = to;
        var at = new List<int>();
        int wide = (to.X + Finest - 1) / Finest, high = (to.Y + Finest - 1) / Finest, total = 0;
        while (true)
        {
            at.AddRange([total, wide, high, 0]);
            total += wide * high;
            if (Math.Max(wide, high) == 1 || at.Count == Levels * 4)
                break;
            (wide, high) = ((wide + 1) / 2, (high + 1) / 2);
        }
        at[3] = at.Count / 4;
        while (at.Count < Levels * 4)
            at.Add(0);
        At = [.. at];
        if (Pyramid.IsValid)
            device.FreeRid(Pyramid);
        Pyramid = device.StorageBufferCreate((uint)total * 4);
    }

    public override void _RenderCallback(int effectCallbackType, RenderData renderData)
    {
        if (_device is not { } device || renderData.GetRenderSceneBuffers() is not RenderSceneBuffersRD buffers || renderData.GetRenderSceneData() is not { } scene || buffers.GetInternalSize().X < 16)
            return;
        if (buffers.GetInternalSize() != _size)
            Resize(device, buffers.GetInternalSize());
        var shape = scene.GetCamProjection();
        var camera = scene.GetCamTransform();
        Clip = shape * new Projection(camera.AffineInverse());
        Eye = camera.Origin;
        Lens = new Vector2(shape.X.X, shape.Y.Y) * 0.5f;
        Ready = true;
        var set = UniformSetCacheRD.GetCache(_shader, 0, [Sward.Bind(RenderingDevice.UniformType.SamplerWithTexture, 0, _point, buffers.GetDepthTexture()), Sward.Bind(RenderingDevice.UniformType.StorageBuffer, 1, Pyramid)]);
        long list = device.ComputeListBegin();
        device.ComputeListBindComputePipeline(list, _pipe);
        device.ComputeListBindUniformSet(list, set, 0);
        for (int i = 0; i < At[3]; i++)
        {
            int k = i * 4;
            var step = new byte[48];
            Span<int> whole = i == 0 ? [0, _size.X, _size.Y, 0, At[k], At[k + 1], At[k + 2], 0] : [At[k - 4], At[k - 3], At[k - 2], 1, At[k], At[k + 1], At[k + 2], 0];
            Buffer.BlockCopy(whole.ToArray(), 0, step, 0, 32);
            Buffer.BlockCopy(new[] { shape.W.Z, shape.Z.Z }, 0, step, 32, 8);
            device.ComputeListSetPushConstant(list, step, (uint)step.Length);
            device.ComputeListDispatch(list, (uint)(At[k + 1] + 7) / 8, (uint)(At[k + 2] + 7) / 8, 1);
            device.ComputeListAddBarrier(list);
        }
        device.ComputeListEnd();
    }

    /// <summary>Gives back what it had on the graphics card. It sees nothing from then on.</summary>
    public void End()
    {
        if (Current == this)
            Current = null;
        Enabled = false;
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            Ready = false;
            foreach (var id in new[] { Pyramid, _shader, _point })
                if (id.IsValid)
                    _device?.FreeRid(id);
            (Pyramid, _shader, _point, _size) = (default, default, default, default);
        }));
    }
}
