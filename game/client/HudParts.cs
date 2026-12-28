using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>
/// Words over the world on a plate that is as large as they need. Keys that they begin with, such as in "E: open the door", are drawn as keys. It hangs
/// from the place where it is put, comes and goes softly, and long texts go on in a new line.
/// </summary>
public sealed partial class Sign : Control
{
    private readonly record struct Piece(string Text, bool Key, float Width);

    private const float CapPad = 8f, KeyGap = 8f, PartGap = 22f;
    private static readonly StyleBoxFlat CapLook = Skin.CapBox();

    private readonly List<(List<(Piece Piece, float X)> Parts, float Width)> _lines = [];
    private string _text = "", _drawn = "";
    private float _alpha;

    public int FontSize { get; init; } = 18;
    public Font? Font { get; init; }
    public Color Color { get; init; } = Colors.White;
    /// <summary>Null for words without a plate.</summary>
    public StyleBoxFlat? Plate { get; init; } = Skin.Plate();
    /// <summary>The place is at the left with 0, in the middle with 0.5, and at the right with 1.</summary>
    public float Side { get; init; } = 0.5f;
    /// <summary>Grows up from its place and not down.</summary>
    public bool Up { get; init; }
    public float Widest { get; init; } = 900f;
    /// <summary>Every key begins a line, and what it does is said in as few words as will do.</summary>
    public bool Brief { get; init; }

    /// <summary>With an empty text it goes away.</summary>
    public string Text
    {
        get => _text;
        set
        {
            if (_text == value)
                return;
            _text = value;
            // The old one is still seen while it goes.
            if (value == "")
                return;
            _drawn = value;
            Arrange();
            QueueRedraw();
        }
    }

    public Sign() => MouseFilter = MouseFilterEnum.Ignore;

    private Font Letters => Font ?? Skin.Text;

    /// <summary>The names of all keys that hints begin with.</summary>
    private static readonly Regex Named = new(@"(?:(?<=^|\s))(Right click|Left click|Click|Left of 1|Space|Tab|Ctrl|Shift|Alt|Enter|Backspace|CapsLock|Up|Down|Left|Right|F\d{1,2}|[A-Z0-9]|[^\w\s]): ", RegexOptions.Compiled);

    /// <summary>What there is to draw in a line: keys, and the words between them.</summary>
    public static IEnumerable<(string Text, bool Key)> Split(string line)
    {
        int at = 0;
        foreach (Match match in Named.Matches(line))
        {
            if (line[at..match.Index].TrimEnd().TrimEnd('.', ',') is { Length: > 0 } before)
                yield return (before, false);
            yield return (match.Groups[1].Value, true);
            at = match.Index + match.Length;
        }
        if (line[at..].Trim() is { Length: > 0 } rest)
            yield return (rest, false);
    }

    private static readonly Regex Articles = new(@"\b(?:the|an|a) ", RegexOptions.Compiled);

    /// <summary>"let go of the helm" becomes "Let go of helm". Longer sentences only begin with a capital.</summary>
    public static string Shorten(string what)
    {
        if (what.Split(' ').Length <= 5)
            what = Articles.Replace(what, "");
        return what.Length == 0 ? "" : char.ToUpperInvariant(what[0]) + what[1..];
    }

    private void Arrange()
    {
        _lines.Clear();
        float Wide(string text) => Letters.GetStringSize(text, HorizontalAlignment.Left, -1, FontSize).X;
        float space = Wide(" ");
        foreach (string line in _drawn.Split('\n'))
        {
            var parts = new List<(Piece, float)>();
            float x = 0f, end = 0f;
            bool afterKey = false;
            void Break()
            {
                _lines.Add((parts, end));
                (parts, x, end) = ([], 0f, 0f);
            }
            foreach (var (said, key) in Split(line))
            {
                string text = Brief && afterKey && !key ? Shorten(said) : said;
                if (Brief && key && parts.Count > 0)
                    Break();
                if (key)
                {
                    float wide = MathF.Max(Wide(text) + 2f * CapPad, FontSize * 1.5f);
                    if (parts.Count > 0)
                        x = end + PartGap;
                    if (x > 0f && x + wide > Widest)
                        Break();
                    parts.Add((new Piece(text, true, wide), x));
                    end = x + wide;
                    x = end + KeyGap;
                    afterKey = true;
                    continue;
                }
                // As many words as there is room for are drawn at once.
                string now = "";
                if (!afterKey && parts.Count > 0)
                    x = end + space;
                afterKey = false;
                foreach (string word in text.Split(' '))
                {
                    string more = now == "" ? word : now + " " + word;
                    if (x + Wide(more) > Widest && (now != "" || parts.Count > 0))
                    {
                        if (now != "")
                        {
                            parts.Add((new Piece(now, false, Wide(now)), x));
                            end = x + Wide(now);
                        }
                        Break();
                        more = word;
                    }
                    now = more;
                }
                parts.Add((new Piece(now, false, Wide(now)), x));
                end = x + Wide(now);
            }
            Break();
        }
    }

    public override void _Process(double delta)
    {
        float want = _text == "" ? 0f : 1f;
        if (_alpha == want)
            return;
        _alpha = Mathf.MoveToward(_alpha, want, (float)delta * 7f);
        SelfModulate = Colors.White with { A = _alpha };
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_alpha <= 0f || _lines.Count == 0)
            return;
        float row = FontSize * 1.62f, padX = Plate == null ? 0f : FontSize * 0.85f, padY = Plate == null ? 0f : FontSize * 0.36f;
        float wide = _lines.Max(l => l.Width) + 2f * padX, tall = _lines.Count * row + 2f * padY;
        float shift = (1f - _alpha) * 10f;
        var at = new Vector2(-wide * Side, Up ? -tall + shift : -shift).Round();
        DrawSetTransform(at);
        if (Plate != null)
            DrawStyleBox(Plate, new Rect2(0f, 0f, wide, tall));
        float rise = Letters.GetAscent(FontSize), fall = Letters.GetDescent(FontSize);
        for (int i = 0; i < _lines.Count; i++)
        {
            float left = padX + (wide - 2f * padX - _lines[i].Width) * Side, top = padY + i * row, baseline = MathF.Round(top + (row + rise - fall) / 2f);
            foreach (var (piece, x) in _lines[i].Parts)
            {
                var from = new Vector2(MathF.Round(left + x), baseline);
                if (piece.Key)
                {
                    DrawStyleBox(CapLook, new Rect2(from.X, MathF.Round(top + row * 0.06f), piece.Width, MathF.Round(row * 0.88f)));
                    float word = Letters.GetStringSize(piece.Text, HorizontalAlignment.Left, -1, FontSize - 2).X;
                    DrawString(Letters, new Vector2(MathF.Round(from.X + (piece.Width - word) / 2f), baseline - 2f), piece.Text, HorizontalAlignment.Left, -1, FontSize - 2, Skin.Ink);
                    continue;
                }
                if (Plate == null)
                    DrawStringOutline(Letters, from, piece.Text, HorizontalAlignment.Left, -1, FontSize, 8, Skin.Ink with { A = 0.55f });
                DrawString(Letters, from, piece.Text, HorizontalAlignment.Left, -1, FontSize, Color);
            }
        }
    }
}

/// <summary>A small picture or a word, and a bar that shows how full something is. What was lost just now stays white for a moment.</summary>
public sealed partial class Gauge : Control
{
    private readonly string _icon;
    private readonly float _wide, _tall, _lead;
    private readonly StyleBoxFlat _back = Skin.Bar(new Color(0.02f, 0.02f, 0.018f, 0.62f)), _fill = Skin.Bar(Colors.White), _late = Skin.Bar(new Color(1f, 1f, 1f, 0.85f));
    private float _share = 1f, _seen = -1f, _lost = 1f, _hold, _length = 1f;
    private bool _warn;
    private string _number = "";
    private Color _color;

    public Gauge() : this("heart") { }

    /// <param name="icon">One of those that <see cref="Skin.Icon"/> knows.</param>
    public Gauge(string icon, float wide = 180f, float tall = 14f)
    {
        (_icon, _wide, _tall) = (icon, wide, tall);
        _lead = 34f;
        MouseFilter = MouseFilterEnum.Ignore;
        CustomMinimumSize = new Vector2(_lead + wide, MathF.Max(tall + 6f, 22f));
    }

    /// <param name="most">Longer than usual if this is above 1.</param>
    /// <param name="number">Written on the bar.</param>
    public void Show(float share, Color color, bool warn, float most = 1f, string number = "")
    {
        share = Math.Clamp(share, 0f, 1f);
        if (share == _share && color == _color && warn == _warn && most == _length && number == _number)
            return;
        if (share < _share)
            _hold = 0.45f;
        if (most != _length)
            CustomMinimumSize = CustomMinimumSize with { X = _lead + _wide * most };
        (_share, _color, _warn, _length, _number) = (share, color, warn, most, number);
        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        float was = _seen, before = _lost, step = (float)delta;
        _seen = _seen < 0f ? _share : Mathf.Lerp(_seen, _share, 1f - MathF.Exp(-14f * step));
        if (MathF.Abs(_seen - _share) < 0.002f)
            _seen = _share;
        if (_lost <= _seen)
            _lost = _seen;
        else if ((_hold -= step) <= 0f)
            _lost = Mathf.MoveToward(_lost, _seen, step * 0.8f);
        if (was != _seen || before != _lost || _warn)
            QueueRedraw();
    }

    public override void _Draw()
    {
        float middle = Size.Y / 2f, wide = _wide * _length;
        // Pulses while something needs attention.
        float beat = _warn ? 0.5f + 0.5f * MathF.Sin(Time.GetTicksMsec() / 1000f * 6f) : 0f;
        var bright = _color.Lerp(Colors.White, beat * 0.45f);
        float size = MathF.Round(_tall * 0.5f + 15f + beat * 2f);
        // Always from one large picture, so that a beat needs no new one
        DrawTextureRect(Skin.Icon(_icon, 48), new Rect2(MathF.Round((_lead - 8f - size) / 2f) + 1f, middle - size / 2f + 1.5f, size, size), false, Skin.Ink with { A = 0.6f });
        DrawTextureRect(Skin.Icon(_icon, 48), new Rect2(MathF.Round((_lead - 8f - size) / 2f), middle - size / 2f, size, size), false, _warn ? bright : Colors.White);
        var at = new Rect2(_lead, middle - _tall / 2f, wide, _tall);
        DrawStyleBox(_back, at.Grow(2f));
        void Part(StyleBoxFlat look, float share)
        {
            if (share * wide >= 3f)
                DrawStyleBox(look, at with { Size = new Vector2(share * wide, _tall) });
        }
        if (_lost > _seen + 0.003f)
            Part(_late, _lost);
        _fill.BgColor = bright;
        Part(_fill, MathF.Max(0f, _seen));
        if (_number != "")
        {
            var ends = new Vector2(at.End.X - 8f - Skin.Text.GetStringSize(_number, HorizontalAlignment.Left, -1, 13).X, middle + 5f);
            DrawStringOutline(Skin.Text, ends, _number, HorizontalAlignment.Left, -1, 13, 4, Skin.Ink with { A = 0.6f });
            DrawString(Skin.Text, ends, _number, HorizontalAlignment.Left, -1, 13, Colors.White);
        }
    }
}

/// <summary>A piece of a ring around the middle of the screen, on the side from which a blow came.</summary>
public sealed partial class HurtArc : Control
{
    public HurtArc() => MouseFilter = MouseFilterEnum.Ignore;

    public override void _Draw()
    {
        // Thick in its middle, and pointed at its ends
        const int steps = 24;
        const float reach = 0.42f, radius = 190f;
        var outside = new Vector2[steps + 1];
        var inside = new Vector2[steps + 1];
        for (int i = 0; i <= steps; i++)
        {
            float t = i / (float)steps * 2f - 1f, thick = 13f * (1f - t * t) + 0.5f;
            var way = Vector2.Up.Rotated(t * reach);
            (outside[i], inside[i]) = (way * (radius + thick), way * radius);
        }
        DrawColoredPolygon([.. outside, .. inside.Reverse()], Skin.Bad);
    }
}

/// <summary>Health as a row of hearts, each in quarters.</summary>
public sealed partial class Hearts : Control
{
    /// <summary>How much health one heart is.</summary>
    private const float Each = 10f;
    private const int InRow = 15;
    private const float Step = 30f, Tall = 27f;
    private static Texture2D[]? _quarters;
    private float _health = -1f, _most = 100f, _shown, _flash;
    private bool _warn;

    public Hearts() => MouseFilter = MouseFilterEnum.Ignore;

    /// <summary>A heart of which so many quarters are left.</summary>
    private static Texture2D Quarter(int left)
    {
        if (_quarters == null)
        {
            _quarters = new Texture2D[5];
            for (int q = 0; q <= 4; q++)
            {
                var image = Skin.Icon("heart", 64).GetImage();
                int half = image.GetWidth() / 2;
                // Goes clockwise from the upper right
                foreach (var (at, from) in new[] { (new Vector2I(half, 0), 4), (new Vector2I(half, half), 3), (new Vector2I(0, half), 2), (new Vector2I(0, 0), 1) })
                    if (q < from)
                        image.FillRect(new Rect2I(at, half, half), Colors.Transparent);
                image.GenerateMipmaps();
                _quarters[q] = ImageTexture.CreateFromImage(image);
            }
        }
        return _quarters[left];
    }

    public void Show(float health, float most, bool warn)
    {
        if (health == _health && most == _most && warn == _warn)
            return;
        if (_health >= 0f && health < _health - 0.5f)
            (_flash, _shown) = (1f, MathF.Max(_shown, _health));
        (_health, _most, _warn) = (health, most, warn);
        int count = Mathf.CeilToInt(most / Each);
        CustomMinimumSize = new Vector2(Math.Min(count, InRow) * Step, MathF.Ceiling(count / (float)InRow) * Step);
        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        if (_flash > 0f)
            _flash -= (float)delta * 1.6f;
        else
            _shown = _health;
        if (_flash > 0f || _warn)
            QueueRedraw();
    }

    public override void _Draw()
    {
        TextureFilter = TextureFilterEnum.LinearWithMipmaps;
        int count = Mathf.CeilToInt(_most / Each), last = Mathf.CeilToInt(_health / Each) - 1;
        for (int i = 0; i < count; i++)
        {
            var middle = new Vector2((i % InRow + 0.5f) * Step, (i / InRow + 0.5f) * Step);
            // The last one beats while something is wrong.
            float size = Tall * (_warn && i == last ? 1f + 0.13f * MathF.Max(0f, MathF.Sin(Time.GetTicksMsec() / 1000f * 7f)) : 1f);
            void Heart(Texture2D what, float wide, Color color) => DrawTextureRect(what, new Rect2(middle - new Vector2(wide, wide) / 2f, wide, wide), false, color);
            int Left(float health) => Math.Clamp(Mathf.CeilToInt((health - i * Each) / Each * 4f), 0, 4);
            Heart(Quarter(4), size + 5f, new Color(0f, 0f, 0f, 0.55f));
            Heart(Quarter(4), size, new Color(0.22f, 0.20f, 0.19f, 0.75f));
            if (_flash > 0f && Left(_shown) is > 0 and var before)
                Heart(Quarter(before), size, Colors.White with { A = MathF.Min(1f, _flash * 1.4f) });
            if (Left(_health) is > 0 and var now)
                Heart(Quarter(now), size, new Color(1f, 0.20f, 0.17f));
        }
    }
}

/// <summary>A ring that empties clockwise: food, water, stamina or another need, with its picture inside.</summary>
public sealed partial class Wheel : Control
{
    private readonly string _icon;
    private readonly float _radius, _thick;
    private float _share = 1f, _most = 1f;
    private Color _color = Colors.White;
    private bool _warn;

    public Wheel() : this("stamina", 16f, 4f) { }

    /// <param name="icon">What is drawn inside, or "".</param>
    public Wheel(string icon, float radius, float thick)
    {
        (_icon, _radius, _thick) = (icon, radius, thick);
        MouseFilter = MouseFilterEnum.Ignore;
        CustomMinimumSize = new Vector2(2f, 2f) * (radius + thick / 2f + 2f);
    }

    /// <param name="share">Of what is usual. More than 1 goes on in a second ring around it.</param>
    /// <param name="most">How much of that there can be.</param>
    public void Show(float share, float most, Color color, bool warn)
    {
        if (share == _share && most == _most && color == _color && warn == _warn)
            return;
        (_share, _most, _color, _warn) = (share, most, color, warn);
        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        if (_warn && IsVisibleInTree())
            QueueRedraw();
    }

    public override void _Draw()
    {
        var middle = CustomMinimumSize / 2f;
        void Ring(float radius, float thick, float from, float share, Color color)
        {
            if (share > 0.004f)
                DrawArc(middle, radius, -Mathf.Pi / 2f + from * Mathf.Tau, -Mathf.Pi / 2f + (from + share) * Mathf.Tau, 48, color, thick, true);
        }
        float beat = _warn ? 0.5f + 0.5f * MathF.Sin(Time.GetTicksMsec() / 1000f * 9f) : 0f;
        var color = _color.Lerp(Colors.White, beat * 0.5f);
        if (_icon != "")
            DrawCircle(middle, _radius, new Color(0f, 0f, 0f, 0.5f), antialiased: true);
        Ring(_radius, _thick + 4f, 0f, 1f, new Color(0f, 0f, 0f, 0.45f));
        Ring(_radius, _thick, 0f, 1f, new Color(0.16f, 0.16f, 0.14f, 0.6f));
        // What is gone is gone clockwise, so that the end of the rest moves like the hand of a clock.
        float inner = Math.Clamp(_share, 0f, 1f);
        Ring(_radius, _thick, 1f - inner, inner, color);
        if (_most > 1.01f)
        {
            float wide = _radius + _thick + 2f, there = Math.Clamp(_most - 1f, 0f, 1f), rest = Math.Clamp(_share - 1f, 0f, 1f);
            Ring(wide, _thick * 0.6f + 3f, 0f, there, new Color(0f, 0f, 0f, 0.45f));
            Ring(wide, _thick * 0.6f, there - rest, rest, color);
        }
        if (_icon == "")
            return;
        float size = _radius * 1.15f;
        DrawTextureRect(Skin.Icon(_icon, 48), new Rect2(middle - new Vector2(size, size) / 2f, size, size), false, _warn ? color : Skin.Bright);
    }
}

/// <summary>Shows with a needle how warm it feels, from blue on the left to red on the right.</summary>
public sealed partial class WarmthDial : Control
{
    private const float Radius = 30f, Reach = 2.2f;
    private float _feels, _seen = float.NaN;

    public WarmthDial()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        CustomMinimumSize = new Vector2(76f, 76f);
    }

    /// <summary>From -1 for freezing to 1 for scorching.</summary>
    public float Feels { set => _feels = Math.Clamp(value, -1f, 1f); }

    public override void _Process(double delta)
    {
        float was = _seen;
        _seen = float.IsNaN(_seen) ? _feels : Mathf.Lerp(_seen, _feels, 1f - MathF.Exp(-4f * (float)delta));
        if (MathF.Abs(_seen - _feels) < 0.002f)
            _seen = _feels;
        if (was != _seen)
            QueueRedraw();
    }

    public override void _Draw()
    {
        var middle = CustomMinimumSize / 2f;
        DrawCircle(middle, Radius + 7f, new Color(0f, 0f, 0f, 0.5f), antialiased: true);
        DrawArc(middle, Radius + 7f, 0f, Mathf.Tau, 64, Skin.Bright with { A = 0.35f }, 1.2f, true);
        const int parts = 24;
        for (int i = 0; i < parts; i++)
        {
            float t = (i + 0.5f) / parts * 2f - 1f;
            var color = new Color(0.80f, 0.82f, 0.76f, 0.5f).Lerp(t < 0f ? new Color(0.30f, 0.70f, 1f) : new Color(1f, 0.30f, 0.16f), Math.Clamp((MathF.Abs(t) - 0.2f) * 1.7f, 0f, 1f));
            float from = -Mathf.Pi / 2f + (t - 0.85f / parts) * Reach, to = -Mathf.Pi / 2f + (t + 0.85f / parts) * Reach;
            DrawArc(middle, Radius, from, to, 4, color, 6f, true);
        }
        float seen = float.IsNaN(_seen) ? 0f : _seen;
        var way = Vector2.Up.Rotated(seen * Reach);
        var side = way.Orthogonal() * 3.2f;
        DrawColoredPolygon([middle + way * (Radius - 6f), middle + side, middle - way * 5f, middle - side], Skin.Bright);
        DrawCircle(middle, 3.6f, Skin.Bright, antialiased: true);
    }
}
