using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.World;

namespace Cloudwall.Game.Client.Selfie;

/// <summary>From where someone is seen in a photo.</summary>
public enum Angle { Front, Half, OtherHalf, Side }

/// <summary>The photos that a character is made from, one for each angle. They are only here, and gone with this.</summary>
public sealed class Album : IDisposable
{
    private Eyes? _eyes;
    private readonly Dictionary<Angle, Photo> _photos = [];
    private readonly Dictionary<Angle, Seen> _seen = [];
    private Side? _side;

    /// <summary>Smaller faces don't tell enough, in points of the photo.</summary>
    public const float Least = 90f;

    public Eyes Eyes => _eyes ??= new Eyes();

    public Photo? this[Angle angle] => _photos.GetValueOrDefault(angle);

    /// <summary>One where both eyes are seen is needed for everything else.</summary>
    public bool Enough => _seen.Count > 0;

    public static Angle Of(Seen seen) => MathF.Abs(seen.Aside) < 0.33f ? Angle.Front : seen.Aside > 0f ? Angle.Half : Angle.OtherHalf;

    /// <summary>Puts a photo where it belongs. Tells what is wrong with it if it can't be used.</summary>
    public string? Add(Photo photo, out Angle angle)
    {
        angle = Angle.Front;
        if (Eyes.Look(photo) is { } seen)
        {
            if (seen.Large < Least)
                return "The face is too small in it.";
            angle = Of(seen);
            Add(seen);
            return null;
        }
        if (Eyes.LookAside(photo) is not { } side)
            return "No face was found in it.";
        angle = Angle.Side;
        Add(side);
        return null;
    }

    public void Add(Seen seen) => (_photos[Of(seen)], _seen[Of(seen)]) = (seen.Photo, seen);

    public void Add(Side side) => (_photos[Angle.Side], _side) = (side.Photo, side);

    public void Remove(Angle angle)
    {
        _photos.Remove(angle);
        _seen.Remove(angle);
        if (angle == Angle.Side)
            _side = null;
    }

    /// <summary>The character that looks most like them. Takes a moment.</summary>
    /// <param name="start">What photos don't tell stays as it is there.</param>
    public Guise Make(Guise start) => FaceLook.Of(start, [.. _seen.OrderBy(s => s.Key).Select(s => s.Value)], _side == null ? [] : [_side], out _);

    public void Dispose()
    {
        _photos.Clear();
        _seen.Clear();
        _side = null;
        _eyes?.Dispose();
        _eyes = null;
    }
}
