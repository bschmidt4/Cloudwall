using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Art;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>What the coat of a horse looks like. There are only such as real horses have, but no two numbers look the same.</summary>
public sealed class HorseCoat
{
    public string Name { get; private set; } = "";
    private Color _body, _points, _mane, _tail;
    /// <summary>What each of these means is written in coat.gdshader.</summary>
    private Vector4 _shades, _marks, _socks, _face;
    private Vector3 _reach = new(1.62f, 1f, 0f);
    /// <summary>Which pieces of hair it wears while it is wild, and once it belongs to someone who looks after it</summary>
    private string[] _wild = [], _groomed = [];

    private static Color C(string hex) => new(hex);

    /// <summary>How often there is each kind, and what it is like</summary>
    private static readonly (string Name, int Share, Action<HorseCoat, Func<float, float, float>> Make)[] Kinds =
    [
        ("bay", 6, (h, any) => h.Colors(Between("7a4526", "93552e", any), C("1f1917"), C("231b18")).Shades(any(0f, 0.35f), any(0f, 0.3f))),
        ("dark bay", 4, (h, any) => h.Colors(Between("46291c", "5a3522", any), C("191412"), C("1c1513")).Shades(any(0.2f, 0.6f), any(0f, 0.35f))),
        ("black", 5, (h, any) => h.Colors(Between("242124", "302a29", any), C("161416"), C("1c191b"))),
        ("chestnut", 6, (h, any) => h.Colors(Between("8a4524", "a35a30", any), C("7a3f24"), Between("7d4022", "96522c", any)).Legs(1.3f, 0.45f)),
        ("liver chestnut", 3, (h, any) => h.Colors(Between("4f2a1b", "643522", any), C("44251a"), Between("4a281b", "6b3b25", any)).Legs(1.3f, 0.5f)),
        ("flaxen chestnut", 4, (h, any) => h.Colors(Between("7c4124", "98552f", any), C("6f3c24"), Between("b58f5e", "cdb083", any)).Legs(1.3f, 0.4f)),
        ("palomino", 5, (h, any) => h.Colors(Between("b98545", "cfa364", any), C("b08a5c"), Between("dccba6", "e9dfc8", any)).Legs(1.2f, 0.3f).Shades(any(0f, 0.25f), any(0f, 0.4f))),
        ("buckskin", 5, (h, any) => h.Colors(Between("b08b58", "c9a873", any), C("241d1a"), C("292120")).Shades(any(0f, 0.4f), any(0f, 0.4f))),
        ("dun", 5, (h, any) => h.Colors(Between("a07c54", "b8946a", any), C("30251f"), C("352a24")).Shades(any(0f, 0.2f), any(0.1f, 0.4f), 1f)),
        ("red dun", 3, (h, any) => h.Colors(Between("b07a50", "c4936a", any), C("7a4228"), C("85492d")).Shades(0f, any(0.1f, 0.4f), 1f).Legs(1.5f, 0.7f)),
        ("grullo", 4, (h, any) => h.Colors(Between("77706a", "8c847b", any), C("262324"), C("2a2728")).Shades(any(0f, 0.25f), 0f, 1f)),
        ("dapple grey", 6, (h, any) => h.Colors(Between("77787c", "a2a2a2", any), C("46464b"), Between("4a4a50", "c9c7c2", any)).Dapples(any(0.6f, 1f)).Legs(1.7f, 0.75f)),
        ("light grey", 4, (h, any) => h.Colors(Between("c0bdb8", "dcd9d2", any), C("6f6967"), Between("bdb9b2", "e0ddd5", any)).Legs(1.0f, 0.45f).Dapples(any(0f, 0.18f))),
        ("flea-bitten grey", 3, (h, any) => h.Colors(Between("c6c1ba", "d8d3cb", any), C("726a67"), Between("a8a29b", "d6d1c8", any)).Legs(1.0f, 0.45f).Specks(any(0.4f, 0.9f))),
        ("blue roan", 3, (h, any) => h.Colors(C("2b282b"), C("1b191b"), C("211e20")).Shades(0f, 0f, 0f, any(0.55f, 0.85f)).Legs(1.8f, 1f)),
        ("bay roan", 3, (h, any) => h.Colors(Between("7a4526", "8b5030", any), C("1f1917"), C("231b18")).Shades(0f, 0f, 0f, any(0.5f, 0.8f)).Legs(1.8f, 1f)),
        ("strawberry roan", 3, (h, any) => h.Colors(Between("8a4524", "9c5630", any), C("7a3f24"), Between("7d4022", "96522c", any)).Shades(0f, 0f, 0f, any(0.5f, 0.8f)).Legs(1.5f, 0.6f)),
        ("silver dapple", 3, (h, any) => h.Colors(Between("4b352a", "5c4335", any), C("3a2b24"), Between("a89c88", "cbbfa9", any)).Dapples(any(0.3f, 0.6f)).Legs(1.4f, 0.7f)),
        ("cremello", 3, (h, any) => h.Colors(Between("d9c6a3", "e6d8bd", any), C("cda990"), Between("e4dac3", "efe9da", any)).Legs(0.6f, 0.4f)),
        ("bay pinto", 4, (h, any) => h.Colors(Between("74411f", "8a4f2c", any), C("1f1917"), C("231b18")).Patches(any(0.44f, 0.58f))),
        ("black pinto", 4, (h, any) => h.Colors(C("272325"), C("181517"), C("1c191b")).Patches(any(0.44f, 0.6f))),
        ("chestnut pinto", 4, (h, any) => h.Colors(Between("8a4524", "a35a30", any), C("7a3f24"), Between("7d4022", "a8703f", any)).Patches(any(0.44f, 0.58f)).Legs(1.3f, 0.4f)),
        ("palomino pinto", 2, (h, any) => h.Colors(Between("bd8b4c", "cfa364", any), C("b08a5c"), C("e2d5b6")).Patches(any(0.42f, 0.55f)).Legs(1.2f, 0.3f)),
        ("blanket appaloosa", 4, (h, any) => h.Colors(any(0f, 1f) < 0.5f ? C("5a3522") : C("2b2628"), C("1d1816"), C("221c1a")).Spotted(any(0.12f, 0.34f))),
        ("leopard appaloosa", 3, (h, any) => h.Colors(any(0f, 1f) < 0.5f ? C("5a3522") : C("2b2628"), C("4b4240"), C("6d625c")).Spotted(1f).Legs(1.0f, 0.5f)),
    ];

    private static Color Between(string from, string to, Func<float, float, float> any) => C(from).Lerp(C(to), any(0f, 1f));

    private HorseCoat Colors(Color body, Color points, Color hair) => Set(() => (_body, _points, _mane, _tail) = (body, points, hair, hair));
    private HorseCoat Shades(float back, float belly, float stripe = 0f, float roan = 0f) => Set(() => _shades = new(back, belly, stripe, roan));
    private HorseCoat Legs(float reach, float dark) => Set(() => (_reach.X, _reach.Y) = (reach, dark));
    private HorseCoat Dapples(float clear) => Set(() => _marks.X = clear);
    private HorseCoat Patches(float white) => Set(() => _marks.Y = white);
    private HorseCoat Spotted(float far) => Set(() => _marks.Z = far);
    private HorseCoat Specks(float many) => Set(() => _reach.Z = many);
    private HorseCoat Set(Action what)
    {
        what();
        return this;
    }

    private static readonly HorseCoat?[] Known = new HorseCoat?[Shared.Sim.MountShape.Coats];

    /// <summary>The same for everyone who sees this horse</summary>
    public static HorseCoat Of(int number) => Known[number & 255] ??= Make(number & 255);

    private static HorseCoat Make(int number)
    {
        var dice = new Dice((uint)number * 7919 + 13);
        float Any(float from, float to) => dice.Between(from, to);
        int left = dice.Next(Kinds.Sum(k => k.Share));
        var kind = Kinds.First(k => (left -= k.Share) < 0);
        // There were only four once, and horses that people have tamed since then keep what they had.
        if (number < 4)
            kind = Kinds.First(k => k.Name == (number switch { 0 => "bay", 1 => "buckskin", 2 => "black", _ => "light grey" }));
        var h = new HorseCoat { Name = kind.Name };
        h._marks.W = Any(0f, 90f);
        kind.Make(h, Any);
        // No two are quite as light.
        float light = Any(0.92f, 1.08f);
        (h._body, h._mane) = (h._body * light, h._mane * Any(0.92f, 1.08f));
        h._tail = h._mane * Any(0.88f, 1.02f);
        // Two in five have white on their faces, and each foot may be white as well, more often if the face is.
        bool pale = kind.Name is "light grey" or "flea-bitten grey" or "cremello" or "leopard appaloosa";
        float marked = Any(0f, 1f), side = Any(-1f, 1f);
        if (!pale && marked < 0.62f)
            h._face = marked switch
            {
                < 0.2f => new(Any(0.6f, 1.25f), 0f, 0f, side),
                < 0.3f => new(Any(0.7f, 1.2f), 0f, Any(0.6f, 1.1f), side),
                < 0.42f => new(Any(0.7f, 1f), Any(0.03f, 0.045f), 0f, side),
                < 0.56f => new(0.9f, Any(0.075f, 0.12f), Any(0.8f, 1.3f), side * 0.6f),
                _ => new(1.2f, Any(0.13f, 0.18f), 1.6f, side * 0.3f),
            };
        float Sock() => !pale && Any(0f, 1f) < (marked < 0.62f ? 0.42f : 0.14f) ? Any(0f, 1f) switch { < 0.4f => Any(0.32f, 0.45f), < 0.8f => Any(0.55f, 0.85f), _ => Any(1.0f, 1.25f) } : 0f;
        h._socks = new(Sock(), Sock(), Sock(), Sock());
        // Those that look like the first horses may have a mane that stands up by itself. All others need someone to cut or to plait it.
        float mane = Any(0f, 1f), care = Any(0f, 1f), tail = Any(0f, 1f), feet = Any(0f, 1f);
        string own = h._shades.Z > 0f && mane < 0.45f ? "mane-short" : mane < 0.62f ? "mane-loose" : "mane-side";
        List<string> rest = feet < 0.3f ? ["feathers"] : [];
        h._wild = [own, "tail-loose", .. rest];
        h._groomed = [care < 0.32f ? "mane-plaits" : care < 0.55f ? "mane-short" : own, tail < (care < 0.32f ? 0.7f : 0.25f) ? "tail-plait" : "tail-loose", .. rest];
        return h;
    }

    /// <param name="tame">Whether it belongs to someone.</param>
    public void Put(Puppet body, bool tame)
    {
        var worn = tame ? _groomed : _wild;
        foreach (var skin in body.Skins)
            skin.Visible = skin == body.Skins[0] || worn.Contains(skin.Name.ToString());
        body.Shade("body", _body);
        body.Shade("points", _points);
        body.Shade("mane", _mane);
        body.Shade("tail", _tail);
        body.Shade("shades", _shades);
        body.Shade("marks", _marks);
        body.Shade("socks", _socks);
        body.Shade("face", _face);
        body.Shade("reach", _reach);
    }
}
