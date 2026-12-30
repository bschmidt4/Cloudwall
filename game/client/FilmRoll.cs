using System.Threading.Tasks;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Keeps what is on the screen as numbered pictures, for making a film of how something looks while it is played.</summary>
public sealed class FilmRoll(string folder, int rate = FilmRoll.PerSecond, int width = 1280, float from = 0f, float to = float.MaxValue)
{
    public const int PerSecond = 20;

    /// <summary>Whether everything that was wanted is filmed.</summary>
    public bool Done => _since > to;
    private double _since;
    private int _last = -1;

    /// <summary>Takes the next picture once it is time for that. If one is late, the numbers in between are missing.</summary>
    public void Take(Viewport of, double delta)
    {
        _since += delta;
        int number = (int)(_since * rate);
        if (number == _last)
            return;
        _last = number;
        if (_since < from || _since > to)
            return;
        var image = of.GetTexture().GetImage();
        Task.Run(() =>
        {
            if (image.GetWidth() > width)
                image.Resize(width, width * image.GetHeight() / image.GetWidth(), Image.Interpolation.Bilinear);
            image.SaveJpg($"{folder}/{number:00000}.jpg", rate > PerSecond ? 0.95f : 0.9f);
        });
    }
}
