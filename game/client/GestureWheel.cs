using System;
using System.Collections.Generic;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>A ring of all that can be said without words. It is there while a key is held: the mouse chooses, and letting go does it.</summary>
public sealed partial class GestureWheel : Control
{
    private const float Inner = 92f, Outer = 206f, Gap = 0.022f;
    /// <summary>How far the mouse must go from the middle to choose something, and how far it counts at most.</summary>
    private const float Chooses = 22f, Most = 60f;

    private static readonly Dictionary<Gesture, string> Shapes = new()
    {
        [Gesture.Wave] = "<circle cx='12' cy='6' r='2.600'/><path d='M12 9.500v7M12 11l5-2.500 1.500-5.500M12 11l-4.500 4.500M12 16.500L9.500 22M12 16.500l2.500 5.500M20.500 2.500c1 1 1.400 2 1.400 3.400'/>",
        [Gesture.Cheer] = "<circle cx='12' cy='6.500' r='2.600'/><path d='M12 10v6.500M12 11.500L6.500 8 5 2.500M12 11.500L17.500 8 19 2.500M12 16.500L9 22M12 16.500l3 5.500'/>",
        [Gesture.Dance] = "<circle cx='13.500' cy='5' r='2.600'/><path d='M13 8.500l-1.500 7M12.700 10.500l5.300 1 3-4M12.700 10.500l-5 .500L5 7M11.500 15.500l4.500 2-1 5M11.500 15.500L8 18.500l-3.500 0'/>",
        [Gesture.Clap] = "<circle cx='9' cy='5.500' r='2.600'/><path d='M9 9v7.500M9 10.500l4 3 4-2.500M9 11.500l3.500 4 4.500-2.500M9 16.500L7 22M9 16.500l3 5.500M19 8.500l1.500-2M20 11.500l2.500-.500M19.500 14.500l2 1.500'/>",
        [Gesture.Sit] = "<circle cx='8' cy='6.500' r='2.600'/><path d='M8 10v8.500M8 12l3.500 4M8 18.500h7l6 0M3 21.500h18'/>",
        [Gesture.Kneel] = "<circle cx='11' cy='5' r='2.600'/><path d='M11 8.500L10 16M10.700 10.500l4 2.500 1.500-3M10 16l4.500 4.500M14.500 20.500H6M3 22.500h18'/>",
        [Gesture.Bow] = "<circle cx='18' cy='9.500' r='2.600'/><path d='M15 8.500C12 7.500 9.500 9 9 12.500M13 9l.500 5M9 12.500L8.500 22M9 12.500l2 9.500'/>",
        [Gesture.Point] = "<circle cx='8' cy='6' r='2.600'/><path d='M8 9.500v7M8 11h9M8 11l-3 4.500M8 16.500L6 22M8 16.500l2.500 5.500M19.500 8.500L22 11l-2.500 2.500'/>",
    };

    private static readonly Dictionary<Gesture, Texture2D> Pictures = [];

    private readonly float[] _glow = new float[Gestures.All.Count];
    private Vector2 _aim;
    private float _open;

    public bool Open { get; private set; }
    /// <summary>For checks: it stays although no key is held.</summary>
    public bool Stays { get; set; }

    public GestureWheel()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
        Visible = false;
    }

    public static string NameOf(Gesture gesture) => gesture switch { Gesture.Sit => "Sit down", _ => gesture.ToString() };

    /// <summary>What letting go would do. None in the middle.</summary>
    public Gesture Chosen => _aim.Length() < Chooses ? Gesture.None : Gestures.All[Mathf.PosMod(Mathf.RoundToInt((_aim.Angle() + Mathf.Pi / 2f) / Mathf.Tau * Gestures.All.Count), Gestures.All.Count)];

    public void Begin()
    {
        (Open, Visible, _aim) = (true, true, Vector2.Zero);
        Array.Clear(_glow);
        Sounds.Flat("ui-open", -6f);
    }

    /// <summary>Closes it. Returns what was chosen.</summary>
    public Gesture End()
    {
        Open = false;
        return Chosen;
    }

    /// <summary>The mouse moved this far.</summary>
    public void Move(Vector2 by)
    {
        var was = Chosen;
        _aim = (_aim + by).LimitLength(Most);
        if (Chosen != was && Chosen != Gesture.None)
            Sounds.Flat("ui-over", -4f);
    }

    public override void _Process(double delta)
    {
        if (!Visible)
            return;
        _open = Mathf.MoveToward(_open, Open ? 1f : 0f, (float)delta * 8f);
        for (int i = 0; i < _glow.Length; i++)
            _glow[i] = Mathf.MoveToward(_glow[i], Gestures.All[i] == Chosen ? 1f : 0f, (float)delta * 9f);
        if (_open <= 0f)
            Visible = false;
        QueueRedraw();
    }

    private static Texture2D Picture(Gesture gesture)
    {
        if (!Pictures.TryGetValue(gesture, out var picture))
            Pictures[gesture] = picture = Skin.Drawn($"<g fill='none' stroke='#fff' stroke-width='2' stroke-linecap='round' stroke-linejoin='round'>{Shapes[gesture]}</g>", 96);
        return picture;
    }

    public override void _Draw()
    {
        float shown = Mathf.SmoothStep(0f, 1f, _open), size = Mathf.Min(1f, Size.Y / 620f) * (0.92f + 0.08f * shown);
        var middle = Size / 2f;
        int count = Gestures.All.Count;
        const int steps = 14;
        Color Faded(Color color, float share = 1f) => color with { A = color.A * share * shown };
        for (int i = 0; i < count; i++)
        {
            float glow = Mathf.SmoothStep(0f, 1f, _glow[i]), at = -Mathf.Pi / 2f + i * Mathf.Tau / count, half = Mathf.Pi / count;
            float inner = Inner * size, outer = (Outer + 7f * glow) * size;
            var edge = new Vector2[steps * 2 + 3];
            for (int k = 0; k <= steps; k++)
            {
                float way = k * 2f / steps - 1f;
                // As wide a gap further out as further in
                edge[k] = middle + Vector2.FromAngle(at + way * (half - Gap * Inner / Outer)) * outer;
                edge[steps * 2 + 1 - k] = middle + Vector2.FromAngle(at + way * (half - Gap)) * inner;
            }
            edge[^1] = edge[0];
            DrawColoredPolygon(edge[..^1], Faded(new Color(0.035f, 0.034f, 0.03f, 0.62f).Lerp(new Color(0.06f, 0.16f, 0.2f, 0.8f), glow)));
            if (glow > 0f)
                for (int ring = 3; ring > 0; ring--)
                    DrawPolyline(edge, Faded(Skin.Hot, 0.13f * glow), 1f + ring * 4f, true);
            DrawPolyline(edge, Faded(Skin.Bright, Mathf.Lerp(0.26f, 0.95f, glow)), Mathf.Lerp(1f, 2f, glow), true);
            float wide = 54f * size * (1f + 0.1f * glow);
            var centre = middle + Vector2.FromAngle(at) * ((Inner + Outer) / 2f + 3f * glow) * size;
            DrawTextureRect(Picture(Gestures.All[i]), new Rect2(centre - new Vector2(wide, wide) / 2f, wide, wide), false, Faded(Skin.Bright, Mathf.Lerp(0.78f, 1f, glow)));
        }
        if (Chosen == Gesture.None)
            return;
        string name = NameOf(Chosen);
        int letters = (int)(26 * size);
        float long1 = Skin.Title.GetStringSize(name, HorizontalAlignment.Left, -1, letters).X;
        var from = middle + new Vector2(-long1 / 2f, letters * 0.35f);
        DrawStringOutline(Skin.Title, from, name, HorizontalAlignment.Left, -1, letters, 6, Faded(Skin.Ink, 0.6f));
        DrawString(Skin.Title, from, name, HorizontalAlignment.Left, -1, letters, Faded(Skin.Bright));
    }
}
