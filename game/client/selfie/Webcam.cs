using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FlashCap;

namespace Cloudwall.Game.Client.Selfie;

/// <summary>A camera that shows what it sees now. What it sees stays in memory until the next picture.</summary>
public interface IWebcam : IDisposable
{
    string Name { get; }
    /// <summary>What it saw last, once. Null if there is nothing new.</summary>
    Photo? Take();
}

/// <summary>A webcam of this computer. Godot itself can't use them on Windows yet.</summary>
public sealed class Webcam : IWebcam
{
    private CaptureDevice? _device;
    private volatile byte[]? _last;
    private bool _gone;

    public string Name { get; }

    private Webcam(string name) => Name = name;

    private static readonly PixelFormats[] Known = [PixelFormats.JPEG, PixelFormats.YUYV, PixelFormats.UYVY, PixelFormats.NV12, PixelFormats.RGB24, PixelFormats.RGB32];

    /// <summary>All there are, by name.</summary>
    public static IReadOnlyList<string> All() => [.. Find().Select(d => d.Name)];

    private static List<CaptureDeviceDescriptor> Find() => [.. new CaptureDevices().EnumerateDescriptors().Where(d => d.Characteristics.Any(c => Known.Contains(c.PixelFormat)))];

    /// <summary>Turns one on, which shows on its little light. Throws if another program uses it or if Windows doesn't allow it.</summary>
    public static async Task<Webcam> Open(int which)
    {
        var found = Find();
        if (which < 0 || which >= found.Count)
            throw new IOException("There is no such camera");
        // About as large as is useful for a face, and not slower than it has to be
        var how = found[which].Characteristics.Where(c => Known.Contains(c.PixelFormat)).OrderBy(c => Math.Abs(c.Height - 720) + (c.Width < 640 ? 1000 : 0) + ((double)c.FramesPerSecond < 14 ? 500 : 0)).First();
        var cam = new Webcam(found[which].Name);
        cam._device = await found[which].OpenAsync(how, scope =>
        {
            // Whatever nobody took is replaced.
            if (!cam._gone)
                cam._last = scope.Buffer.CopyImage();
        });
        await cam._device.StartAsync();
        return cam;
    }

    public Photo? Take()
    {
        byte[]? last = System.Threading.Interlocked.Exchange(ref _last, null);
        return last == null ? null : Photo.Read(last);
    }

    public void Dispose()
    {
        _gone = true;
        _last = null;
        var device = _device;
        _device = null;
        if (device != null)
            // Turning it off can take a moment.
            Task.Run(async () =>
            {
                try
                {
                    await device.StopAsync();
                }
                catch (Exception)
                {
                    // It was pulled out.
                }
                await device.DisposeAsync();
            });
    }
}

/// <summary>Shows pictures from a folder instead of a camera, one after the other, for checks and for trying things out without one.</summary>
public sealed class PaperCam(string folder, float each) : IWebcam
{
    private readonly Photo[] _all = [.. Directory.GetFiles(folder).Where(f => f.EndsWith(".jpg", StringComparison.Ordinal)).Order().Select(Photo.Load).OfType<Photo>()];
    private readonly long _start = System.Diagnostics.Stopwatch.GetTimestamp();
    private long _last;

    public string Name => "Pictures";

    public Photo? Take()
    {
        if (_all.Length == 0 || System.Diagnostics.Stopwatch.GetElapsedTime(_last).TotalSeconds < 0.05)
            return null;
        _last = System.Diagnostics.Stopwatch.GetTimestamp();
        return _all[(int)(System.Diagnostics.Stopwatch.GetElapsedTime(_start).TotalSeconds / each) % _all.Length];
    }

    public void Dispose() { }
}
