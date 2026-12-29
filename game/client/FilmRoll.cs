using System.Threading.Tasks;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Keeps what is on the screen as numbered pictures, for making a film of how something looks while it is played.</summary>
public sealed class FilmRoll(string folder)
{
    public const int PerSecond = 20;

    private double _since;
    private int _last = -1;

    /// <summary>Takes the next picture once it is time for that. If one is late, the numbers in between are missing.</summary>
    public void Take(Viewport of, double delta)
    {
        _since += delta;
        int number = (int)(_since * PerSecond);
        if (number == _last)
            return;
        _last = number;
        var image = of.GetTexture().GetImage();
        Task.Run(() =>
        {
            if (image.GetWidth() > 1280)
                image.Resize(1280, 1280 * image.GetHeight() / image.GetWidth(), Image.Interpolation.Bilinear);
            image.SaveJpg($"{folder}/{number:00000}.jpg", 0.9f);
        });
    }
}
