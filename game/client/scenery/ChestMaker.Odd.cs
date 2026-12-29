using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Art;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>Everything that isn't a box with a lid: cupboards, tombs, barrels, and what is not really a chest at all.</summary>
public sealed partial class ChestMaker
{
    // --- With doors and drawers -----------------------------------------------------------------

    /// <summary>A cupboard with two doors, or a small shrine with a roof on posts.</summary>
    private void Cabinet(bool shrine)
    {
        float w = _size.X * (shrine ? Between(0.7f, 0.85f) : Between(0.8f, 1f)), d = _size.Z * Between(0.78f, 0.92f), h = Between(0.86f, 1.02f), foot = shrine ? 0.13f : 0.07f;
        const float thick = 0.04f;
        var of = shrine && _look.Place != ChestPlace.Toy ? [_stone, _stone] : Chance(0.35f) ? [Plain(ColorOf(_cloth2), Finish.Timber)] : _boards;
        Material One() => of[_dice.Next(of.Length)];
        // Back, sides, bottom and top around a dark inside
        _body.Block(One(), new Vector3(0, (h + foot) / 2f, -d / 2f + thick / 2f), new Vector3(w, h - foot, thick));
        foreach (float x in new[] { -1f, 1f })
            _body.Block(One(), new Vector3(x * (w / 2f - thick / 2f), (h + foot) / 2f, 0), new Vector3(thick, h - foot, d));
        _body.Block(One(), new Vector3(0, foot + thick / 2f, 0), new Vector3(w, thick, d));
        _body.Block(shrine ? _stone2 : _beam, new Vector3(0, h, 0.005f), new Vector3(w + 0.05f, thick, d + 0.05f));
        Vector3 a = new(-w / 2f + thick, foot + thick, -d / 2f + thick + 0.002f), b = new(w / 2f - thick, h - thick / 2f, a.Z);
        _body.Four(_dark, a, new(b.X, a.Y, a.Z), b, new(a.X, b.Y, a.Z));
        foreach (float x in new[] { -1f, 1f })
        {
            float at = x * (b.X - 0.002f);
            var (p, q) = x > 0f ? (d / 2f - 0.01f, a.Z) : (a.Z, d / 2f - 0.01f);
            _body.Four(_dark, new(at, a.Y, p), new(at, b.Y, p), new(at, b.Y, q), new(at, a.Y, q));
        }
        _body.Block(_wood2, new Vector3(0, (h + foot) * 0.52f, -0.03f), new Vector3(w - 2f * thick, 0.02f, d - 0.12f), 0.004f);
        if (shrine)
        {
            _body.Block(_stone2, new Vector3(0, foot / 4f, 0.01f), new Vector3(w + 0.16f, foot / 2f, d + 0.12f), 0.012f);
            _body.Block(_stone, new Vector3(0, foot * 0.75f, 0.005f), new Vector3(w + 0.08f, foot / 2f, d + 0.06f), 0.012f);
            // A roof, and posts below it
            float eaves = w / 2f + 0.09f, tall = Between(0.16f, 0.28f), front = d / 2f + 0.08f;
            var roof = _grade > 1 ? _metal : Chance(0.5f) ? Plain(ColorOf(_cloth), Finish.Enamel) : _stone2;
            foreach (float x in new[] { -1f, 1f })
            {
                float long1 = new Vector2(eaves, tall).Length();
                _body.Block(roof, new Vector3(x * eaves / 2f, h + 0.02f + tall / 2f, 0), new Vector3(long1 + 0.02f, 0.035f, 2f * front), 0.008f, new Basis(Vector3.Back, -x * Mathf.Atan2(tall, eaves)));
                _body.Rod(_grade > 0 ? _metal : _stone2, new Vector3(x * (w / 2f + 0.02f), foot, d / 2f + 0.03f), new Vector3(x * (w / 2f + 0.02f), h, d / 2f + 0.03f), 0.028f, sides: 8);
            }
            foreach (float z in new[] { -d / 2f, d / 2f })
                if (z > 0f)
                    _body.Three(_stone, new(-eaves + 0.06f, h + 0.02f, z), new(eaves - 0.06f, h + 0.02f, z), new(0, h + tall, z));
                else
                    _body.Three(_stone, new(eaves - 0.06f, h + 0.02f, z), new(-eaves + 0.06f, h + 0.02f, z), new(0, h + tall, z));
            Jewel(_body, new Vector3(0, h + 0.02f + tall * 0.42f, d / 2f), 0.032f + 0.006f * _grade);
            _size = new Vector3(w, h + tall, d);
        }
        else
        {
            Feet(w, d, foot);
            if (Chance(0.6f))
                _body.Drawn(_beam, [new(d / 2f - 0.02f, h), new(d / 2f, h), new(d / 2f, h + 0.03f), new(d / 2f - 0.02f, h + 0.03f)], -w / 2f, w / 2f);
            if (_grade > 0)
                foreach (float x in new[] { -1f, 0f, 1f })
                    _body.Ball(_metal, new Vector3(x * w * 0.46f, h + 0.055f, d / 2f - 0.03f), new Vector3(0.026f, 0.04f, 0.026f), 8);
            _size = new Vector3(w, h, d);
        }
        float dw = w / 2f - 0.022f, dh = h - foot - 0.045f;
        foreach (float side in new[] { -1f, 1f })
        {
            // The hinge is at its outer edge.
            var door = new Joiner();
            float middle = -side * dw / 2f;
            int boards = 2 + _dice.Next(2);
            for (int i = 0; i < boards; i++)
                door.Block(One(), new Vector3(-side * dw * (i + 0.5f) / boards, dh / 2f, 0), new Vector3(dw / boards - 0.004f, dh, 0.03f));
            foreach (float y in new[] { 0.14f, 0.86f })
                door.Block(_metal, new Vector3(-side * dw * 0.38f, dh * y, 0.018f), new Vector3(dw * 0.76f, 0.035f, 0.012f), 0.004f);
            if (_grade > 0 || Chance(0.4f))
            {
                door.Block(_metal, new Vector3(middle, dh / 2f, 0.017f), new Vector3(dw * 0.56f, dh * 0.42f, 0.01f), 0.004f);
                door.Block(_cloth, new Vector3(middle, dh / 2f, 0.021f), new Vector3(dw * 0.48f, dh * 0.37f, 0.012f), 0.004f);
                if (_grade > 1)
                    Jewel(door, new Vector3(middle, dh / 2f, 0.026f), 0.028f);
            }
            door.Ball(_metal, new Vector3(-side * (dw - 0.045f), dh * 0.5f, 0.035f), Vector3.One * 0.022f, 8);
            Part(door, share => new Transform3D(new Basis(Vector3.Up, side * 1.95f * share), new Vector3(side * (w / 2f - 0.02f), foot + 0.022f, d / 2f + 0.004f)));
        }
        (_mouth, _room, _lean) = (new Vector3(0, (h + foot) * 0.5f, d / 2f - 0.05f), new Vector2(w * 0.8f, (h - foot) * 0.5f), 1.05f);
        // Of the left door, near its free edge
        (_left, _right) = (new Vector3(dw - 0.05f, dh * 0.5f, 0.05f), new Vector3(dw - 0.05f, dh * 0.72f, 0.05f));
    }

    private void Drawers()
    {
        float w = _size.X * Between(0.82f, 1f), d = _size.Z * Between(0.85f, 0.98f), h = Between(0.74f, 0.92f), foot = Between(0.05f, 0.1f);
        int rows = 2 + _dice.Next(2);
        bool painted = Chance(0.45f);
        Material[] of = painted ? [Plain(ColorOf(_cloth), Finish.Timber)] : _boards;
        foreach (float x in new[] { -1f, 1f })
            _body.Block(of[0], new Vector3(x * (w / 2f - 0.02f), (h + foot) / 2f, 0), new Vector3(0.04f, h - foot, d));
        _body.Block(of[0], new Vector3(0, (h + foot) / 2f, -d / 2f + 0.015f), new Vector3(w - 0.04f, h - foot, 0.03f));
        _body.Block(painted ? _wood3 : _beam, new Vector3(0, h + 0.012f, 0.008f), new Vector3(w + 0.05f, 0.04f, d + 0.05f), 0.012f);
        _body.Block(_dark, new Vector3(0, (h + foot) / 2f, -0.03f), new Vector3(w - 0.06f, h - foot - 0.03f, d - 0.1f), 0.002f);
        Feet(w, d, foot);
        float each = (h - foot) / rows;
        for (int i = 0; i <= rows; i++)
            _body.Block(of[0], new Vector3(0, Mathf.Clamp(foot + each * i, foot + 0.012f, h - 0.012f), d / 2f - 0.04f), new Vector3(w - 0.06f, 0.024f, 0.07f), 0.004f);
        for (int i = rows - 1; i >= 0; i--)
        {
            var one = new Joiner();
            float wide = w - 0.095f, high = each - 0.034f, deep = d - 0.12f;
            one.Block(painted ? Plain(ColorOf(_cloth2), Finish.Timber) : of[_dice.Next(of.Length)], new Vector3(0, high / 2f, 0), new Vector3(wide, high, 0.03f), 0.008f);
            foreach (float x in new[] { -1f, 1f })
                one.Block(_wood3, new Vector3(x * (wide / 2f - 0.012f), high * 0.42f, -deep / 2f), new Vector3(0.018f, high * 0.8f, deep), 0.003f);
            one.Block(_wood3, new Vector3(0, high * 0.42f, -deep + 0.01f), new Vector3(wide, high * 0.8f, 0.018f), 0.003f);
            one.Block(_dark, new Vector3(0, high * 0.2f, -deep / 2f), new Vector3(wide - 0.03f, 0.01f, deep - 0.02f), 0.002f);
            foreach (float x in rows == 3 && w < 0.88f ? new[] { 0f } : [-0.25f, 0.25f])
                if (_grade > 1)
                    Jewel(one, new Vector3(x * wide, high / 2f, 0.016f), 0.022f);
                else
                    one.Ball(_metal, new Vector3(x * wide, high / 2f, 0.035f), new Vector3(0.024f, 0.024f, 0.022f), 8);
            // The uppermost comes out furthest, and the others a little.
            float far = i == rows - 1 ? 0.34f : i == rows - 2 ? 0.13f : 0.03f, y = foot + each * i + 0.017f;
            Part(one, share => new Transform3D(Basis.Identity, new Vector3(0, y, d / 2f + 0.004f + far * share)));
        }
        _size = new Vector3(w, h, d);
        (_mouth, _room, _lean) = (new Vector3(0, h - 0.04f, d / 2f + 0.16f), new Vector2(w * 0.8f, 0.26f), 0.35f);
        (_left, _right) = (new Vector3(-w * 0.25f, each * 0.45f, 0.05f), new Vector3(w * 0.25f, each * 0.45f, 0.05f));
    }

    /// <summary>A travelling trunk that stands on its end and opens like a book.</summary>
    private void Steamer()
    {
        float w = _size.X * Between(0.6f, 0.72f), d = _size.Z * Between(0.9f, 1f), h = Between(0.92f, 1.06f), deep = d * 0.42f;
        Material skin = Chance(0.6f) ? Plain(ColorOf(_cloth), Finish.Leather) : Plain(new Color("7d5638"), Finish.Leather), trim = _grade > 0 ? _metal : Plain(new Color("6b4a35"), Finish.Leather);
        void Half(Joiner to, float from, float until, bool front)
        {
            float z = (from + until) / 2f, far = until - from, face = front ? until - 0.015f : from + 0.015f;
            to.Block(skin, new Vector3(0, h / 2f, face), new Vector3(w, h, 0.03f), 0.012f);
            foreach (float x in new[] { -1f, 1f })
                to.Block(skin, new Vector3(x * (w / 2f - 0.015f), h / 2f, z), new Vector3(0.03f, h, far), 0.01f);
            foreach (float y in new[] { 0.015f, h - 0.015f })
                to.Block(skin, new Vector3(0, y, z), new Vector3(w, 0.03f, far), 0.01f);
            to.Block(front ? _cloth2 : _dark, new Vector3(0, h / 2f, face + (front ? -0.03f : 0.03f)), new Vector3(w - 0.05f, h - 0.05f, 0.01f), 0.002f);
            foreach (float y in new[] { 0.2f, 0.8f })
            {
                to.Block(_beam, new Vector3(0, y * h, face + (front ? 0.02f : -0.02f)), new Vector3(w + 0.02f, 0.05f, 0.022f));
                foreach (float x in new[] { -1f, 1f })
                    to.Block(_beam, new Vector3(x * (w / 2f + 0.008f), y * h, z), new Vector3(0.022f, 0.05f, far), 0.004f);
            }
            foreach (float x in new[] { -1f, 1f })
                foreach (float y in new[] { 0.045f, h - 0.045f })
                    to.Block(trim, new Vector3(x * (w / 2f - 0.035f), y, face), new Vector3(0.1f, 0.1f, 0.045f), 0.014f);
        }
        Half(_body, -d / 2f, -d / 2f + d - deep, false);
        // A rod with clothes on it
        _body.Rod(_metal, new Vector3(-w / 2f + 0.03f, h * 0.86f, -0.02f), new Vector3(w / 2f - 0.03f, h * 0.86f, -0.02f), 0.01f);
        for (int i = 0; i < 4; i++)
            _body.Block(i % 2 == 0 ? _cloth : _cloth2, new Vector3((i - 1.5f) * w * 0.17f, h * 0.62f, -0.03f), new Vector3(0.045f, h * 0.42f, d * 0.26f), 0.014f);
        var lid = new Joiner();
        lid.At = new Transform3D(Basis.Identity, new Vector3(w / 2f, 0, 0));
        Half(lid, 0f, deep, true);
        Lock(lid, new Vector3(w / 2f - 0.05f, h * 0.5f, deep + 0.012f), 0.075f);
        if (_grade > 1)
            Lock(lid, new Vector3(0, h * 0.5f, deep + 0.012f), 0.13f);
        for (int i = 0; i < 3; i++)
            // Where it has been
            lid.Block(i % 2 == 0 ? _cloth2 : Plain(new Color("e8dcc0"), Finish.Cloth), new Vector3(Between(-0.3f, 0.12f) * w, Between(0.28f, 0.72f) * h, deep + 0.001f), new Vector3(Between(0.08f, 0.15f), Between(0.06f, 0.1f), 0.004f), 0.001f, new Basis(Vector3.Back, Between(-0.4f, 0.4f)));
        Part(lid, share => new Transform3D(new Basis(Vector3.Up, -1.9f * share), new Vector3(-w / 2f, 0f, d / 2f - deep + 0.002f)));
        _size = new Vector3(w, h, d);
        (_mouth, _room, _lean) = (new Vector3(0, h * 0.5f, 0.02f), new Vector2(w * 0.85f, h * 0.6f), 1.05f);
        (_left, _right) = (new Vector3(w - 0.03f, h * 0.42f, deep), new Vector3(w - 0.03f, h * 0.6f, deep));
    }

    // --- Of stone -------------------------------------------------------------------------------

    private void Tomb()
    {
        float w = _size.X * Between(0.92f, 1.04f), d = _size.Z * Between(0.88f, 1f), h = Between(0.5f, 0.6f);
        Material[] of = [_stone, _stone, _stone2];
        Walls(_body, w, h, d, 0.06f, of, true, thick: 0.07f);
        _body.Block(_stone2, new Vector3(0, 0.035f, 0), new Vector3(w + 0.07f, 0.07f, d + 0.07f), 0.014f);
        _body.Block(_stone2, new Vector3(0, h - 0.03f, d / 2f), new Vector3(w + 0.02f, 0.05f, 0.03f), 0.01f);
        // Columns or fields along the front
        int fields = 3 + _dice.Next(2);
        bool columns = Chance(0.5f);
        for (int i = 0; i < fields; i++)
        {
            float x = Mathf.Lerp(-0.5f, 0.5f, (i + 0.5f) / fields) * w * 0.92f, wide = w * 0.92f / fields;
            if (columns)
                _body.Rod(_stone, new Vector3(x + wide / 2f, 0.07f, d / 2f + 0.005f), new Vector3(x + wide / 2f, h - 0.05f, d / 2f + 0.005f), 0.03f, 0.024f, 8);
            if (_grade > 0 || !columns)
                _body.Block(_grade > 1 ? _metal : _stone2, new Vector3(x, h * 0.52f, d / 2f + 0.002f), new Vector3(wide * 0.62f, h * 0.5f, 0.018f), 0.007f);
            if (_grade > 1 && i % 2 == fields / 2 % 2)
                Jewel(_body, new Vector3(x, h * 0.52f, d / 2f + 0.012f), 0.032f);
            else if (_grade > 0)
                _body.Block(_grade > 1 ? _cloth : _stone, new Vector3(x, h * 0.52f, d / 2f + 0.012f), new Vector3(wide * 0.24f, wide * 0.24f, 0.014f), 0.005f, new Basis(Vector3.Back, Mathf.Pi / 4f));
        }
        var slab = new Joiner();
        float thick = Between(0.075f, 0.11f);
        slab.Block(_stone, new Vector3(0, thick / 2f, 0), new Vector3(w + 0.06f, thick, d + 0.06f), 0.018f);
        slab.Block(_stone2, new Vector3(0, thick + 0.012f, 0), new Vector3(w * 0.82f, 0.03f, d * 0.68f), 0.012f);
        if (_grade > 0)
        {
            // A sword, a sun or a ring lies on it.
            slab.Block(_metal, new Vector3(0, thick + 0.034f, 0), new Vector3(w * 0.56f, 0.014f, 0.045f), 0.006f);
            slab.Block(_metal, new Vector3(-w * 0.17f, thick + 0.036f, 0), new Vector3(0.035f, 0.016f, 0.19f), 0.006f);
        }
        if (_look.Place is ChestPlace.Jungle or ChestPlace.Crypt or ChestPlace.Forest)
            Dust(slab, w, d, thick + 0.02f, true);
        // It is pushed aside until it tips.
        Part(slab, share => Mathf.Clamp(share, 0f, 1.05f) is var k ? new Transform3D(new Basis(Vector3.Back, -0.36f * Mathf.SmoothStep(0.55f, 1f, k)), new Vector3(w * 0.52f * k, h - 0.02f * Mathf.SmoothStep(0.55f, 1f, k), 0)) : default);
        _size = new Vector3(w, h + thick, d);
        (_mouth, _room) = (new Vector3(-w * 0.1f, h, 0), new Vector2(w * 0.75f, d * 0.72f));
        (_left, _right) = (new Vector3(-w * 0.32f, thick / 2f, d / 2f + 0.04f), new Vector3(w * 0.1f, thick / 2f, d / 2f + 0.04f));
    }

    private void Coffin()
    {
        float w = _size.X * Between(1f, 1.08f), d = _size.Z * Between(0.82f, 0.94f), h = Between(0.38f, 0.5f), wide = Between(0.18f, 0.3f);
        bool stone = Chance(0.3f);
        var of = stone ? _stone : _wood2;
        // Six corners: narrow at the head, wide at the shoulders, narrow at the feet
        Vector3[] Ring(float y, float more) =>
            [new(-w / 2f - more, y, d * 0.28f + more), new(-w * wide - more * 0.4f, y, d / 2f + more), new(w / 2f + more, y, d * 0.24f + more), new(w / 2f + more, y, -d * 0.24f - more), new(-w * wide - more * 0.4f, y, -d / 2f - more), new(-w / 2f - more, y, -d * 0.28f - more)];
        _body.Loft(of, [Ring(0f, -0.03f), Ring(0.02f, -0.02f), Ring(h, 0f)], high: false);
        _body.Loft(_metal, [Ring(h - 0.05f, 0.002f), Ring(h - 0.05f, 0.012f), Ring(h, 0.012f)], false, false);
        // The edge, and a dark inside
        var (outer, inner) = (Ring(h, 0.012f), Ring(h, -0.035f));
        var floor = Ring(h * 0.4f, -0.04f);
        for (int i = 0; i < 6; i++)
        {
            int n = (i + 1) % 6;
            _body.Four(of, outer[i], outer[n], inner[n], inner[i]);
            _body.Four(_grade > 1 ? _cloth : _dark, inner[i], inner[n], floor[n], floor[i]);
        }
        _body.Lid(_dark, floor, false);
        var lid = new Joiner();
        float thick = 0.045f;
        lid.Loft(stone ? _stone2 : _wood, [Ring(0f, 0.02f), Ring(thick, 0.02f), Ring(thick + 0.035f, -0.05f)]);
        var mark = _grade > 0 ? _metal : stone ? _stone : _bone;
        lid.Block(mark, new Vector3(-w * 0.02f, thick + 0.042f, 0), new Vector3(w * 0.5f, 0.018f, 0.05f), 0.006f);
        lid.Block(mark, new Vector3(-w * 0.13f, thick + 0.042f, 0), new Vector3(0.05f, 0.018f, d * 0.42f), 0.006f);
        if (_grade > 1)
            Jewel(lid, new Vector3(-w * 0.13f, thick + 0.05f, 0), 0.032f, new Basis(Vector3.Right, -Mathf.Pi / 2f));
        for (int i = 0; i < 6; i++)
            lid.Ball(_metal, Ring(thick, -0.012f)[i], Vector3.One * 0.016f, 6);
        // It turns aside on one corner.
        Part(lid, share => new Transform3D(new Basis(Vector3.Up, 0.62f * share), new Vector3(w * 0.12f * share, h + 0.002f, -d * 0.42f * share)));
        _size = new Vector3(w, h + thick, d);
        (_mouth, _room) = (new Vector3(-w * 0.05f, h, 0.03f), new Vector2(w * 0.7f, d * 0.55f));
        (_left, _right) = (new Vector3(-w * 0.3f, thick / 2f, d * 0.42f), new Vector3(w * 0.05f, thick / 2f, d * 0.45f));
    }

    // --- Round ----------------------------------------------------------------------------------

    /// <summary>A round vessel with a wall, open at its top, and dark inside.</summary>
    private void Vessel(Material of, (float Far, float High)[] line, int sides, float wall, Func<float, float, float>? shape = null)
    {
        _body.Turned(of, line, sides, low: true, shape: shape);
        var (far, high) = line[^1];
        _body.Turned(of, [(far, high), (far - wall, high)], sides);
        _body.Turned(_dark, [(far - wall, high), (far - wall, high * 0.55f), (0.002f, high * 0.55f)], sides);
        (_mouth, _room) = (new Vector3(0, high, 0), new Vector2(1.5f, 1.5f) * (far - wall));
    }

    private void Hoop(Joiner to, Material of, float far, float y, float high, int sides, float thick = 0.012f) =>
        to.Turned(of, [(far - 0.004f, y - high / 2f), (far + thick, y - high / 2f), (far + thick, y + high / 2f), (far - 0.004f, y + high / 2f)], sides);

    private void Barrel()
    {
        float r = Between(0.29f, 0.345f), h = Between(0.72f, 0.92f), belly = Between(1.06f, 1.18f);
        const int staves = 14;
        float At(float y) => r * (1f + (belly - 1f) * (1f - Mathf.Pow(2f * y / h - 1f, 2f)));
        for (int i = 0; i < staves; i++)
        {
            float from = Mathf.Tau * i / staves + 0.012f, to = Mathf.Tau * (i + 1) / staves - 0.012f, off = Between(-0.004f, 0.004f);
            _body.Turned(_boards[_dice.Next(4)], [.. Enumerable.Range(0, 6).Select(k => (At(h * k / 5f) + off, h * k / 5f + (k == 5 ? off : 0f)))], 2, from: from, to: to);
        }
        _body.Turned(_dark, [(r - 0.01f, 0.001f), (At(h / 2f) - 0.014f, h / 2f), (r - 0.006f, h - 0.002f)], staves);
        _body.Turned(_wood3, [(r, h), (r - 0.032f, h), (r - 0.032f, h - 0.05f)], staves);
        _body.Turned(_dark, [(r - 0.033f, h - 0.03f), (r - 0.033f, h * 0.6f), (0.002f, h * 0.6f)], staves);
        foreach (float y in _grade > 0 ? new[] { 0.06f, 0.24f, 0.76f, 0.94f } : [0.1f, 0.3f, 0.7f, 0.9f])
            Hoop(_body, _metal, At(h * y), h * y, 0.045f, staves);
        if (_grade > 0 || Chance(0.4f))
            Lock(_body, new Vector3(0, h * 0.5f, At(h / 2f) + 0.004f), 0.08f + 0.02f * _grade);
        var lid = new Joiner { At = new Transform3D(Basis.Identity, new Vector3(0, 0, r)) };
        lid.Turned(_wood, [(r - 0.004f, 0f), (r - 0.004f, 0.03f)], staves, true, true);
        foreach (float x in new[] { -0.4f, 0f, 0.4f })
            lid.Block(_boards[_dice.Next(4)], new Vector3(x * r, 0.032f, 0), new Vector3(r * 0.39f, 0.012f, r * (x == 0f ? 1.9f : 1.7f)), 0.004f);
        lid.Block(_grade > 0 ? _metal : _beam, new Vector3(0, 0.048f, 0), new Vector3(r * 1.7f, 0.03f, 0.06f), 0.008f);
        Part(lid, Hinge(new Vector3(0, h, -r)));
        _size = new Vector3(2f * r * belly, h, 2f * r * belly);
        (_mouth, _room) = (new Vector3(0, h, 0), Vector2.One * r * 1.5f);
        (_left, _right) = (new Vector3(-0.14f, 0.02f, 2f * r - 0.02f), new Vector3(0.14f, 0.02f, 2f * r - 0.02f));
    }

    /// <summary>A small and precious one on a block of stone, or on a table with a cloth.</summary>
    private void Casket()
    {
        float w = Between(0.46f, 0.6f), d = w * Between(0.62f, 0.74f), h = Between(0.17f, 0.23f), tall = Between(0.1f, 0.17f), up = Between(0.5f, 0.6f);
        float bw = _size.X * Between(0.72f, 0.92f), bd = _size.Z * Between(0.78f, 0.96f);
        if (Chance(0.55f))
        {
            _body.Block(_stone2, new Vector3(0, 0.04f, 0), new Vector3(bw, 0.08f, bd), 0.014f);
            _body.Block(_stone, new Vector3(0, up / 2f, 0), new Vector3(bw * 0.84f, up - 0.12f, bd * 0.84f), 0.03f);
            _body.Block(_stone2, new Vector3(0, up - 0.04f, 0), new Vector3(bw * 0.96f, 0.08f, bd * 0.96f), 0.014f);
        }
        else
        {
            _body.Block(_beam, new Vector3(0, up - 0.02f, 0), new Vector3(bw, 0.04f, bd));
            foreach (float x in new[] { -1f, 1f })
                foreach (float z in new[] { -1f, 1f })
                    _body.Rod(_beam, new Vector3(x * (bw / 2f - 0.06f), 0, z * (bd / 2f - 0.06f)), new Vector3(x * (bw / 2f - 0.06f), up - 0.03f, z * (bd / 2f - 0.06f)), 0.026f, 0.034f, 8);
        }
        // A cloth hangs down in front, with fringes
        float cloth = bw * 0.62f, hangs = Between(0.16f, 0.3f), front = bd / 2f + 0.006f;
        _body.Block(_cloth, new Vector3(0, up + 0.006f, 0.002f), new Vector3(cloth, 0.014f, 2f * front), 0.004f);
        _body.Block(_cloth, new Vector3(0, up - hangs / 2f + 0.01f, front), new Vector3(cloth, hangs, 0.014f), 0.004f);
        _body.Block(_cloth2, new Vector3(0, up - hangs + 0.03f, front + 0.004f), new Vector3(cloth, 0.03f, 0.012f), 0.003f);
        for (int i = 0; i < 11; i++)
            _body.Rod(_cloth2, new Vector3(((i + 0.5f) / 11f - 0.5f) * cloth, up - hangs + 0.012f, front), new Vector3(((i + 0.5f) / 11f - 0.5f) * cloth, up - hangs - 0.03f, front), 0.007f, 0.004f, 4);
        var of = _grade > 1 ? _metal : Chance(0.5f) ? Plain(ColorOf(_cloth2), Finish.Enamel) : _wood;
        var edge = _grade > 1 ? Plain(ColorOf(_cloth2), Finish.Enamel) : _metal;
        _body.At = new Transform3D(Basis.Identity, new Vector3(0, up + 0.012f, 0));
        Walls(_body, w, h, d, 0.02f, [of], true, 0.06f, 0.022f);
        foreach (float x in new[] { -1f, 1f })
            foreach (float z in new[] { -1f, 1f })
                _body.Ball(_metal, new Vector3(x * w * 0.44f, 0.014f, z * d * 0.44f), Vector3.One * 0.024f, 8);
        _body.Block(edge, new Vector3(0, 0.035f, 0), new Vector3(w * 0.98f, 0.022f, d * 0.98f), 0.006f);
        for (int i = 0; i < 3 + 2 * _grade; i++)
            Jewel(_body, new Vector3(((i + 0.5f) / (3 + 2 * _grade) - 0.5f) * w * 0.9f, h * 0.55f, d / 2f - 0.002f), 0.016f);
        _body.At = Transform3D.Identity;
        // A round lid, lower toward its sides
        var lid = new Joiner { At = new Transform3D(Basis.Identity, new Vector3(0, 0, d / 2f)) };
        const int steps = 6;
        Vector3[] Ring(float share)
        {
            float wide = w / 2f * Mathf.Cos(share * Mathf.Pi / 2f * 0.72f), deep = d / 2f * Mathf.Cos(share * Mathf.Pi / 2f), y = tall * Mathf.Sin(share * Mathf.Pi / 2f) + 0.02f, cut = 0.02f * (1f - share);
            return [new(-wide, y, deep - cut), new(-wide + cut, y, deep), new(wide - cut, y, deep), new(wide, y, deep - cut), new(wide, y, -deep + cut), new(wide - cut, y, -deep), new(-wide + cut, y, -deep), new(-wide, y, -deep + cut)];
        }
        lid.Loft(of, [.. Enumerable.Range(0, steps + 1).Select(i => Ring(i / (float)steps * 0.98f))], low: false);
        lid.Lid(_grade > 1 ? _cloth : _dark, Ring(0f), true);
        lid.Block(edge, new Vector3(0, 0.012f, 0), new Vector3(w + 0.014f, 0.024f, d + 0.014f), 0.006f);
        lid.Block(_cloth, new Vector3(0, 0.004f, 0), new Vector3(w * 0.88f, 0.014f, d * 0.84f), 0.004f);
        lid.Rod(_metal, new Vector3(-w * 0.12f, tall + 0.02f, 0), new Vector3(w * 0.12f, tall + 0.02f, 0), 0.012f);
        Jewel(lid, new Vector3(0, tall + 0.018f, 0), 0.022f + 0.005f * _grade, new Basis(Vector3.Right, -Mathf.Pi / 2f));
        Lock(lid, new Vector3(0, -0.005f, d / 2f + 0.012f), 0.05f);
        Part(lid, Hinge(new Vector3(0, up + 0.012f + h, -d / 2f)));
        _size = new Vector3(bw, up + h + tall, bd);
        (_mouth, _room) = (new Vector3(0, up + h, 0), new Vector2(w * 0.85f, d * 0.8f));
        (_left, _right) = (new Vector3(-w * 0.3f, 0.02f, d + 0.01f), new Vector3(w * 0.3f, 0.02f, d + 0.01f));
    }

    private void Hamper()
    {
        float w = _size.X * Between(0.78f, 0.96f), d = _size.Z * Between(0.84f, 1f), h = Between(0.42f, 0.56f), flare = Between(0.05f, 0.18f), corner = Between(0.05f, 0.16f);
        Color straw = _look.Place switch { ChestPlace.Swamp => new("8d8a5a"), ChestPlace.Desert => new("d8b070"), ChestPlace.Snow => new("a8977c"), _ => new("c49a5a") };
        straw *= Between(0.85f, 1.12f);
        Material pale = Plain(straw with { A = 1f }, Finish.Cloth, 0.15f), dark = Plain((straw * 0.72f) with { A = 1f }, Finish.Cloth, 0.15f);
        // Woven: strands go around it in waves, over and under upright ones
        const int around = 40;
        Vector3 On(float part, float y, float more)
        {
            float t = part * Mathf.Tau, wide = (w / 2f + more) * (1f + flare * (y / h - 1f)), deep = (d / 2f + more) * (1f + flare * (y / h - 1f)), sharp = 0.35f + corner * 2f;
            float c = Mathf.Cos(t), s = Mathf.Sin(t);
            return new Vector3(Mathf.Sign(c) * Mathf.Pow(Mathf.Abs(c), sharp) * wide, y, Mathf.Sign(s) * Mathf.Pow(Mathf.Abs(s), sharp) * deep);
        }
        void Weave(Joiner to, float from, float until, Func<int, float, float, Vector3> at)
        {
            int rows = Math.Max(2, Mathf.RoundToInt((until - from) / 0.042f));
            for (int r = 0; r < rows; r++)
            {
                float y0 = Mathf.Lerp(from, until, r / (float)rows), y1 = Mathf.Lerp(from, until, (r + 1f) / rows);
                var rings = new Vector3[3][];
                for (int k = 0; k < 3; k++)
                    rings[k] = [.. Enumerable.Range(0, around).Select(i => at(i, Mathf.Lerp(y0, y1, k / 2f), (k == 1 ? 0.012f : -0.004f) * ((i + r) % 2 == 0 ? 1f : 0.35f))).Reverse()];
                to.Loft(r % 4 == 3 ? dark : pale, rings, r == 0, false);
            }
        }
        Weave(_body, 0f, h, (i, y, more) => On(i / (float)around, y, more));
        Vector3[] top = [.. Enumerable.Range(0, around).Select(i => On(i / (float)around, h, 0.004f)).Reverse()], inner = [.. Enumerable.Range(0, around).Select(i => On(i / (float)around, h, -0.03f)).Reverse()], low = [.. inner.Select(p => p with { Y = h * 0.45f })];
        for (int i = 0; i < around; i++)
        {
            int n = (i + 1) % around;
            _body.Rod(dark, top[i], top[n], 0.02f, sides: 5);
            _body.Four(_dark, inner[i], inner[n], low[n], low[i]);
        }
        _body.Lid(_dark, low, false);
        // A cloth hangs over the edge
        if (Chance(0.6f) || _grade > 0)
            for (int i = 0; i < 7; i++)
                _body.Block(i % 2 == 0 || _grade < 1 ? _cloth : _cloth2, new Vector3((i - 3) * w * 0.115f, h - 0.03f - 0.02f * (i % 2), d / 2f + 0.016f), new Vector3(w * 0.118f, 0.09f + 0.035f * (i % 2), 0.012f), 0.005f);
        var lid = new Joiner { At = new Transform3D(Basis.Identity, new Vector3(0, 0, d / 2f)) };
        float tall = Between(0.06f, 0.15f);
        Weave(lid, 0f, tall, (i, y, more) => On(i / (float)around, h, more + 0.012f - 0.14f * d * Mathf.Pow(y / tall, 2f)) with { Y = y });
        Vector3[] roof = [.. Enumerable.Range(0, around).Select(i => On(i / (float)around, h, 0.012f - 0.14f * d) with { Y = tall }).Reverse()];
        for (int r = 0; r < 4; r++)
        {
            float a = 1f - r / 4f, b = 1f - (r + 1f) / 4f;
            lid.Loft(r % 2 == 0 ? pale : dark, [[.. roof.Select(p => new Vector3(p.X * a, tall + 0.022f * (1f - a), p.Z * a))], [.. roof.Select(p => new Vector3(p.X * b * 0.999f, tall + 0.022f * (1f - b), p.Z * b))]], false, false);
        }
        lid.Lid(_dark, [.. Enumerable.Range(0, around).Select(i => On(i / (float)around, h, 0.0f)  with { Y = 0.004f }).Reverse()], true);
        lid.Cord(dark, 0.016f, new(-0.09f, tall + 0.01f, 0), new(-0.06f, tall + 0.07f, 0), new(0.06f, tall + 0.07f, 0), new(0.09f, tall + 0.01f, 0));
        foreach (float x in new[] { -0.26f, 0.26f })
        {
            // Straps with a buckle
            var strap = _grade > 0 ? _metal : Plain(new Color("6b4a35"), Finish.Leather);
            lid.Block(strap, new Vector3(x * w, -0.03f, d / 2f + 0.026f), new Vector3(0.045f, 0.16f, 0.014f), 0.004f);
            lid.Block(_metal, new Vector3(x * w, -0.07f, d / 2f + 0.034f), new Vector3(0.06f, 0.04f, 0.012f), 0.004f);
        }
        if (_grade > 1)
            Jewel(lid, new Vector3(0, 0.02f, d / 2f + 0.03f), 0.036f);
        Part(lid, Hinge(new Vector3(0, h + 0.012f, -d / 2f)));
        _size = new Vector3(w, h + tall, d);
        (_mouth, _room) = (new Vector3(0, h, 0), new Vector2(w * 0.82f, d * 0.76f));
        (_left, _right) = (new Vector3(-w * 0.26f, 0.0f, d + 0.04f), new Vector3(w * 0.26f, 0f, d + 0.04f));
    }

    private void Urn()
    {
        float r = Between(0.27f, 0.34f), h = Between(0.78f, 1.02f), neck = Between(0.5f, 0.68f), belly = Between(0.45f, 0.68f);
        var clay = _look.Place switch { ChestPlace.Noble or ChestPlace.Holy or ChestPlace.Town => Plain(ColorOf(_cloth).Lightened(0.15f), Finish.Enamel), ChestPlace.Crypt or ChestPlace.Snow => _stone, _ => Arts.Stuff("adobe", new Color(1f, 0.72f, 0.5f) * Between(0.75f, 1.05f), 0.8f) };
        float At(float t) => t < belly ? r * Mathf.Lerp(0.52f, 1f, Mathf.Sin(t / belly * Mathf.Pi / 2f)) : r * Mathf.Lerp(1f, neck, Mathf.SmoothStep(belly, 0.93f, t));
        (float, float)[] line = [(r * 0.6f, 0f), (r * 0.62f, 0.03f), .. Enumerable.Range(1, 10).Select(i => (At(i / 10f * 0.93f), h * i / 10f * 0.93f)), (r * neck * 1.18f, h * 0.965f), (r * neck * 1.2f, h)];
        Vessel(clay, line, 18, 0.035f);
        // Painted bands, with a pattern between two of them
        var paint = _grade > 1 ? _metal : Plain(ColorOf(_cloth2), Finish.Enamel);
        foreach (float t in new[] { belly - 0.16f, belly + 0.14f })
            Hoop(_body, paint, At(t) + 0.002f, h * t, 0.026f, 18, 0.004f);
        int marks = 9 + _dice.Next(5), kind = _dice.Next(3);
        for (int i = 0; i < marks; i++)
        {
            float angle = i * Mathf.Tau / marks;
            var turn = new Basis(Vector3.Up, angle);
            float far = At(belly) + 0.001f;
            if (kind == 0)
                _body.Block(paint, turn * new Vector3(0, h * (belly - 0.01f), far), new Vector3(0.05f, 0.05f, 0.012f), 0.004f, turn * new Basis(Vector3.Back, Mathf.Pi / 4f));
            else if (kind == 1)
                _body.Block(paint, turn * new Vector3(0, h * (belly - 0.01f), far), new Vector3(0.02f, 0.13f, 0.01f), 0.004f, turn * new Basis(Vector3.Back, i % 2 == 0 ? 0.55f : -0.55f));
            else
                _body.Ball(paint, turn * new Vector3(0, h * (belly - 0.01f + (i % 2 == 0 ? 0.03f : -0.03f)), far), new Vector3(0.024f, 0.024f, 0.008f), 8);
        }
        if (Chance(0.65f))
            foreach (float x in new[] { -1f, 1f })
                _body.Cord(clay, 0.022f, new(x * At(0.62f), h * 0.62f, 0), new(x * (r + 0.09f), h * 0.76f, 0), new(x * (r + 0.05f), h * 0.88f, 0), new(x * r * neck, h * 0.92f, 0));
        if (_grade > 1)
            Jewel(_body, new Vector3(0, h * (belly - 0.01f), At(belly) + 0.004f), 0.042f);
        var lid = new Joiner();
        float top = r * neck * 1.24f;
        lid.Turned(clay, [(top, 0f), (top * 1.02f, 0.02f), (top * 0.7f, 0.07f), (top * 0.2f, 0.09f), (0.026f, 0.1f), (0.045f, 0.13f), (0.03f, 0.16f), (0.002f, 0.17f)], 18, true);
        if (_grade > 0)
            Hoop(lid, _metal, top, 0.012f, 0.022f, 18, 0.008f);
        Part(lid, LiftedTo(new Vector3(0, h, 0), new Vector3(r + 0.22f, top * 0.93f + 0.01f, 0.05f), new Basis(Vector3.Back, -1.32f)));
        _size = new Vector3(2f * r, h, 2f * r);
        (_left, _right) = (new Vector3(-top, 0.02f, 0.03f), new Vector3(top, 0.02f, 0.03f));
    }

    private void Cauldron()
    {
        float r = Between(0.36f, 0.43f), up = Between(0.09f, 0.16f), h = up + r * Between(1.25f, 1.45f);
        var iron = _grade > 1 ? _metal : Plain(new Color("4a4a50") * Between(0.8f, 1.2f), Finish.Hammered);
        float high = h - up;
        (float, float)[] line = [.. Enumerable.Range(0, 9).Select(i => (Mathf.Max(0.02f, r * Mathf.Sin(Mathf.Pi * Mathf.Lerp(0.04f, 0.74f, i / 8f))), up + high * i / 8f)), (r * 0.86f, h + 0.02f)];
        Vessel(iron, line, 18, 0.03f);
        Hoop(_body, _metal, r * 0.8f, h + 0.01f, 0.045f, 18, 0.03f);
        for (int i = 0; i < 3; i++)
        {
            float angle = i * Mathf.Tau / 3f + Mathf.Pi / 2f;
            var out1 = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
            _body.Rod(iron, out1 * r * 0.78f, out1 * r * 0.6f + Vector3.Up * (up + 0.1f), 0.028f, 0.045f, 7);
            _body.Ball(iron, out1 * r * 0.79f + Vector3.Up * 0.02f, new Vector3(0.045f, 0.022f, 0.045f), 7);
        }
        foreach (float x in new[] { -1f, 1f })
        {
            _body.Ball(_metal, new Vector3(x * r * 0.96f, h - 0.09f, 0), Vector3.One * 0.04f, 8);
            _body.Cord(_metal, 0.013f, new(x * r * 0.98f, h - 0.09f, 0.05f), new(x * (r + 0.05f), h - 0.17f, 0.045f), new(x * (r + 0.05f), h - 0.19f, 0), new(x * (r + 0.05f), h - 0.17f, -0.045f), new(x * r * 0.98f, h - 0.09f, -0.05f));
        }
        if (_grade > 0)
            Lock(_body, new Vector3(0, up + high * 0.55f, r * 1f), 0.1f);
        var lid = new Joiner();
        float top = r * 0.84f;
        lid.Turned(Chance(0.5f) ? _wood2 : iron, [(top, 0f), (top, 0.03f), (top * 0.6f, 0.075f), (0.002f, 0.09f)], 18, true);
        lid.Cord(_metal, 0.016f, new(-0.08f, 0.075f, 0), new(-0.06f, 0.14f, 0), new(0.06f, 0.14f, 0), new(0.08f, 0.075f, 0));
        Part(lid, LiftedTo(new Vector3(0, h + 0.03f, 0), new Vector3(r + 0.2f, top * 0.95f, 0.03f), new Basis(Vector3.Back, -1.3f)));
        _size = new Vector3(2f * r, h, 2f * r);
        (_left, _right) = (new Vector3(-0.08f, 0.13f, 0.02f), new Vector3(0.08f, 0.13f, 0.02f));
    }

    private void Drum()
    {
        float r = Between(0.32f, 0.4f), h = Between(0.62f, 0.86f), waist = Between(0.78f, 1.12f);
        var paint = Plain(ColorOf(_cloth), Finish.Timber);
        float At(float t) => r * Mathf.Lerp(1f, waist, Mathf.Sin(t * Mathf.Pi));
        Vessel(Chance(0.55f) ? paint : _wood, [.. Enumerable.Range(0, 7).Select(i => (At(i / 6f), h * i / 6f))], 18, 0.03f);
        foreach (float t in new[] { 0.05f, 0.95f })
            Hoop(_body, _grade > 0 ? _metal : _cloth2, At(t), h * t, 0.055f, 18, 0.02f);
        // Ropes go up and down between both hoops
        var rope = Plain(new Color("e0cfa8"), Finish.Cloth);
        const int zigs = 12;
        for (int i = 0; i < zigs; i++)
        {
            Vector3 On(float k, float t) => new(Mathf.Sin(k * Mathf.Tau / zigs) * (At(t) + 0.014f), h * t, Mathf.Cos(k * Mathf.Tau / zigs) * (At(t) + 0.014f));
            _body.Cord(rope, 0.009f, On(i, 0.08f), On(i + 0.25f, 0.5f), On(i + 0.5f, 0.92f), On(i + 0.75f, 0.5f), On(i + 1f, 0.08f));
            if (_grade > 1 && i % 2 == 0)
                _body.Ball(_metal, On(i + 0.5f, 0.5f), Vector3.One * 0.026f, 8);
        }
        var lid = new Joiner();
        lid.Turned(Plain(new Color("e6d3ac"), Finish.Leather), [(r * 1.02f, 0f), (r * 1.02f, 0.025f), (r * 0.9f, 0.036f), (0.002f, 0.036f)], 18, true);
        Hoop(lid, _grade > 0 ? _metal : _cloth2, r * 1.015f, 0.014f, 0.04f, 18, 0.016f);
        lid.Turned(paint, [(r * 0.5f, 0.0365f), (r * 0.44f, 0.039f), (r * 0.38f, 0.0365f)], 18);
        if (_grade > 1)
            Jewel(lid, new Vector3(0, 0.036f, 0), 0.05f, new Basis(Vector3.Right, -Mathf.Pi / 2f));
        else
            lid.Turned(paint, [(r * 0.14f, 0.0365f), (r * 0.1f, 0.04f), (0.002f, 0.04f)], 12);
        Part(lid, LiftedTo(new Vector3(0, h, 0), new Vector3(r + 0.24f, r * 0.96f, 0.02f), new Basis(Vector3.Back, -1.27f)));
        _size = new Vector3(2f * r, h, 2f * r);
        (_left, _right) = (new Vector3(-r, 0.01f, 0.05f), new Vector3(r, 0.01f, 0.05f));
    }

    // --- Things that grew -----------------------------------------------------------------------

    private void Clam()
    {
        float r = _size.X * Between(0.48f, 0.54f), deep = _size.Z * Between(0.62f, 0.72f);
        var shell = Plain(_look.Place is ChestPlace.Strange or ChestPlace.Noble ? new Color("d8b8d8") : _dice.Next(3) switch { 0 => new Color("cfc3ac"), 1 => new Color("a9b8b8"), _ => new Color("c9a08c") }, Finish.Bone);
        var inside = Plain(new Color("e8b8b4"), Finish.Bone);
        int ribs = 6 + _dice.Next(4);
        // Its edge goes up and down where its ribs are, so that both halves fit into each other.
        float hinge = -deep * 0.55f;
        void Half(Joiner to, float high, bool upper)
        {
            const int across = 36, along = 7;
            Vector3 On(int i, int k, float thin)
            {
                float a = Mathf.Lerp(-2.55f, 2.55f, i / (float)across), t = k / (float)along, wave = Mathf.Cos(a / 2.55f * ribs * Mathf.Pi), far = Mathf.Lerp(0.05f, 1f, t) * (1f + 0.035f * wave * t);
                float bulge = Mathf.Max(0f, Mathf.Sin(Mathf.Pow(t, 0.62f) * Mathf.Pi * 0.995f)) * (1f + 0.09f * wave * t);
                var at = new Vector3(Mathf.Sin(a) * r * far, bulge * high * (1f - thin), (Mathf.Cos(a) + 0.83f) / 1.83f * (deep * 1.05f - hinge) * 0.72f * far);
                at.Y += wave * 0.022f * t * (upper ? -1f : 1f) * (upper ? -1f : 1f);
                return upper ? at : at with { Y = -at.Y + wave * 0.044f * t };
            }
            for (int i = 0; i < across; i++)
                for (int k = 0; k < along; k++)
                {
                    Vector3 a = On(i, k, 0f), b = On(i + 1, k, 0f), c = On(i + 1, k + 1, 0f), d = On(i, k + 1, 0f), a2 = On(i, k, 0.14f), b2 = On(i + 1, k, 0.14f), c2 = On(i + 1, k + 1, 0.14f), d2 = On(i, k + 1, 0.14f);
                    if (upper)
                    {
                        to.Four(shell, d, c, b, a);
                        to.Four(inside, a2, b2, c2, d2);
                    }
                    else
                    {
                        to.Four(shell, a, b, c, d);
                        to.Four(inside, d2, c2, b2, a2);
                    }
                }
        }
        float low = Between(0.24f, 0.3f), up = Between(0.22f, 0.32f), rest = low + 0.05f;
        _body.At = new Transform3D(Basis.Identity, new Vector3(0, rest, hinge));
        Half(_body, low, false);
        _body.At = Transform3D.Identity;
        // Rocks and weed that it sits in
        for (int i = 0; i < 9; i++)
        {
            float a = i * Mathf.Tau / 9f + Between(-0.2f, 0.2f);
            _body.Ball(_stone2, new Vector3(Mathf.Sin(a) * r * 0.72f, 0.03f, Mathf.Cos(a) * deep * 0.52f), new Vector3(Between(0.07f, 0.14f), Between(0.06f, 0.12f), Between(0.07f, 0.13f)), 6);
        }
        if (_grade > 0)
            for (int i = 0; i < 3 + _grade; i++)
                _body.Ball(inside, new Vector3(Between(-0.5f, 0.5f) * r, rest - 0.05f, Between(-0.05f, 0.4f) * deep), Vector3.One * Between(0.03f, 0.055f), 8);
        var lid = new Joiner();
        Half(lid, up, true);
        if (_grade > 1)
            for (int i = -2; i <= 2; i++)
                Jewel(lid, new Vector3(i * r * 0.2f, up * 0.95f, (deep - hinge) * 0.36f), 0.022f, new Basis(Vector3.Right, -1.2f));
        Part(lid, Hinge(new Vector3(0, rest, hinge), 1.3f));
        _size = new Vector3(2f * r, rest + up, 1.2f * deep);
        (_mouth, _room) = (new Vector3(0, rest, 0.02f), new Vector2(r * 1.4f, deep * 0.7f));
        (_left, _right) = (new Vector3(-r * 0.45f, 0.01f, (deep - hinge) * 0.72f), new Vector3(r * 0.45f, 0.01f, (deep - hinge) * 0.72f));
    }

    private void Trunklog()
    {
        float r = Between(0.27f, 0.33f), w = _size.X * Between(1f, 1.12f);
        string bark = _look.Place is ChestPlace.Jungle or ChestPlace.Desert ? "bark-palm" : "bark-oak";
        var skin = Arts.Stuff(bark, new Color(1.25f, 1.1f, 0.92f) * Between(0.85f, 1.2f), 0.8f, turned: true);
        var core = _wood3;
        // Lying along X. The lower part is hollow, and the upper one its lid. In its own space it stands upright.
        var lies = new Basis(new Vector3(0, 0, 1), new Vector3(-1, 0, 0), new Vector3(0, -1, 0));
        float cut = 0.5f;
        void Shell(Joiner to, float from, float until, Vector3 at)
        {
            to.At = new Transform3D(lies, at);
            Func<float, float, float> rough = (a, t) => 1f + 0.035f * Mathf.Sin(a * 5f + t * 3f) + 0.02f * Mathf.Sin(a * 11f);
            to.Turned(skin, [(r * 1.05f, -w / 2f), (r, -w * 0.3f), (r * 1.02f, w * 0.1f), (r * 1.06f, w / 2f)], 12, from: from, to: until, shape: rough);
            to.Turned(_dark, [(r * 0.74f, w / 2f), (r * 0.74f, -w / 2f)], 12, from: from, to: until);
            const int steps = 12;
            foreach (float end in new[] { -1f, 1f })
                for (int i = 0; i < steps; i++)
                {
                    Vector3 On(int k, float far) => Mathf.Lerp(from, until, k / (float)steps) is var a ? new Vector3(Mathf.Cos(a) * r * far * (far > 1f ? rough(a, end > 0f ? 1f : 0f) : 1f), end * w / 2f, -Mathf.Sin(a) * r * far) : default;
                    if (end > 0f)
                        to.Four(core, On(i, 0.74f), On(i, 1.055f), On(i + 1, 1.055f), On(i + 1, 0.74f));
                    else
                        to.Four(core, On(i, 1.055f), On(i, 0.74f), On(i + 1, 0.74f), On(i + 1, 1.055f));
                }
            // The cut along it
            foreach (float a in new[] { from, until })
            {
                Vector3 p = new(Mathf.Cos(a) * r * 1.03f, -w / 2f, -Mathf.Sin(a) * r * 1.03f), q = (p * 0.72f) with { Y = -w / 2f }, up = Vector3.Up * w;
                to.Four(core, p, p + up, q + up, q);
                to.Four(core, q, q + up, p + up, p);
            }
            to.At = Transform3D.Identity;
        }
        // Angles are measured from -Z here, going over the top; see how it lies.
        Shell(_body, Mathf.Pi - cut, Mathf.Tau + cut, new Vector3(0, r, 0));
        var lid = new Joiner();
        float high = r + Mathf.Sin(cut) * r, back = -Mathf.Cos(cut) * r;
        Shell(lid, cut, Mathf.Pi - cut, new Vector3(0, r - high, -back));
        for (int i = 0; i < 4 + _dice.Next(4); i++)
        {
            // Mushrooms, or snow
            float x = Between(-0.42f, 0.42f) * w, large = Between(0.035f, 0.07f);
            if (_look.Place == ChestPlace.Snow)
                lid.Ball(Plain(new Color("eef4f8"), Finish.Matte), new Vector3(x, r - high + r * 0.98f, -back + Between(-0.05f, 0.05f)), new Vector3(large * 2f, large * 0.5f, large * 1.6f), 8);
            else
            {
                var at = new Vector3(x, r - high + r * 0.94f, -back + Between(-0.08f, 0.08f));
                lid.Rod(_bone, at, at + new Vector3(0, large * 1.3f, 0), large * 0.28f, sides: 6);
                lid.TurnedAt(_cloth, at + new Vector3(0, large * 1.1f, 0), [(large, 0f), (large * 0.85f, large * 0.45f), (large * 0.4f, large * 0.75f), (0.002f, large * 0.8f)], 9);
            }
        }
        foreach (float x in new[] { -0.3f, 0.3f })
            if (_grade > 0)
                for (int i = 0; i < 8; i++)
                {
                    float a = Mathf.Lerp(cut, Mathf.Pi - cut, i / 8f), b = Mathf.Lerp(cut, Mathf.Pi - cut, (i + 1) / 8f);
                    Vector3 On(float angle) => new(x * w, r - high + Mathf.Sin(angle) * r * 1.06f, -back + Mathf.Cos(angle) * r * 1.06f);
                    lid.Rod(_metal, On(a), On(b), 0.022f, sides: 6);
                }
        if (_grade > 0)
            Lock(lid, new Vector3(0, 0f, -back - back + 0.03f), 0.08f);
        // A branch, and stones that keep it from rolling away
        _body.Rod(skin, new Vector3(-w * 0.34f, r * 0.9f, r * 0.7f), new Vector3(-w * 0.42f, r * 1.25f, r * 1.25f), 0.05f, 0.028f, 7);
        foreach (float x in new[] { -0.32f, 0.36f })
            _body.Ball(_stone2, new Vector3(x * w, 0.03f, r * 0.85f), new Vector3(0.1f, 0.075f, 0.08f), 6);
        Part(lid, Hinge(new Vector3(0, high, back), 1.5f));
        _size = new Vector3(w, 2f * r, 2f * r);
        (_mouth, _room) = (new Vector3(0, high, 0), new Vector2(w * 0.85f, r * 1.2f));
        (_left, _right) = (new Vector3(-w * 0.2f, 0.02f, -2f * back + 0.02f), new Vector3(w * 0.2f, 0.02f, -2f * back + 0.02f));
    }

    /// <summary>Leaves of a shell or bud around the middle, which lean outward as it opens.</summary>
    private void Petals(int many, float hinge, float far, float tall, Material of, Material inside, float out1, Func<float, float> wide, Func<float, float> bulge)
    {
        for (int n = 0; n < many; n++)
        {
            var one = new Joiner();
            float share = Mathf.Tau / many;
            const int steps = 8, across = 4;
            Vector3 On(int k, int i, float thin)
            {
                // Along a line from the hinge to the tip, in slices of a circle around the middle
                float t = k / (float)steps, a = (i / (float)across - 0.5f) * share * wide(t), r = bulge(t) * far * (1f - thin) * (many == 6 && n % 2 == 0 ? 1.035f : 1f);
                return new Vector3(Mathf.Sin(a) * r, t * tall, Mathf.Cos(a) * r - far);
            }
            for (int k = 0; k < steps; k++)
                for (int i = 0; i < across; i++)
                {
                    one.Four(of, On(k, i, 0f), On(k, i + 1, 0f), On(k + 1, i + 1, 0f), On(k + 1, i, 0f));
                    one.Four(inside, On(k + 1, i, 0.07f), On(k + 1, i + 1, 0.07f), On(k, i + 1, 0.07f), On(k, i, 0.07f));
                }
            var turn = new Basis(Vector3.Up, n * share);
            float late = n % 2 == 0 ? 0f : 0.12f;
            Part(one, s => new Transform3D(turn * new Basis(Vector3.Right, out1 * Mathf.Max(0f, s * (1f + late) - late)), turn * new Vector3(0, hinge, far)));
        }
    }

    private void Egg()
    {
        float r = Between(0.32f, 0.38f), h = Between(0.82f, 1.02f), cut = h * Between(0.4f, 0.48f), up = 0.07f;
        var shell = Plain(_look.Place switch { ChestPlace.Ash => new Color("7a4038"), ChestPlace.Snow => new Color("d6e4ec"), ChestPlace.Noble or ChestPlace.Holy => new Color("efe6cf"), ChestPlace.Toy => ColorOf(_cloth), _ => ColorOf(_cloth).Lightened(0.35f) }, _grade > 1 ? Finish.Enamel : Finish.Bone);
        var spots = _grade > 1 ? _metal : Plain(ColorOf(_cloth2), Finish.Enamel);
        float At(float y) => r * Mathf.Sqrt(Mathf.Max(0f, 1f - Mathf.Pow((y - h * 0.4f) / (y < h * 0.4f ? h * 0.42f : h * 0.6f), 2f)));
        _body.At = new Transform3D(Basis.Identity, new Vector3(0, up, 0));
        _body.Turned(shell, [.. Enumerable.Range(0, 8).Select(i => (Mathf.Max(0.03f, At(cut * i / 7f)), cut * i / 7f))], 20, true);
        _body.Turned(_dark, [(At(cut), cut), (At(cut) - 0.025f, cut), (At(cut) - 0.03f, cut * 0.5f), (0.002f, cut * 0.45f)], 20);
        for (int i = 0; i < 10; i++)
        {
            float a = Between(0f, Mathf.Tau), y = Between(0.12f, 0.85f) * cut, large = Between(0.02f, 0.05f);
            var turn = new Basis(Vector3.Up, a);
            _body.Ball(spots, turn * new Vector3(0, y, At(y) - 0.002f), new Vector3(large, large * 1.2f, 0.012f) , 8);
        }
        _body.At = Transform3D.Identity;
        if (_grade > 0)
            Hoop(_body, _metal, At(cut), up + cut - 0.012f, 0.03f, 20, 0.01f);
        // A nest
        for (int i = 0; i < 46; i++)
        {
            float a = Between(0f, Mathf.Tau), far = r * Between(0.85f, 1.22f), y = Between(0.02f, 0.13f);
            var at = new Vector3(Mathf.Sin(a) * far, y, Mathf.Cos(a) * far);
            var along = new Vector3(Mathf.Cos(a), Between(-0.25f, 0.25f), -Mathf.Sin(a)) * Between(0.1f, 0.2f);
            _body.Rod(i % 3 == 0 ? _wood3 : _wood2, at - along, at + along, 0.012f, 0.007f, 5);
        }
        int many = 5 + _dice.Next(2);
        Petals(many, up + cut, At(cut), h - cut, shell, Plain(new Color("f3dfd0"), Finish.Pearl), 1.35f, _ => 1.004f, t => At(cut + (h - cut) * Mathf.Min(t, 0.995f)) / At(cut));
        _size = new Vector3(2f * r, h + up, 2f * r);
        (_mouth, _room) = (new Vector3(0, up + cut, 0), Vector2.One * r * 1.3f);
        (_left, _right) = (new Vector3(-0.12f, 0.2f, 0f), new Vector3(0.12f, 0.2f, 0f));
    }

    private void Pod()
    {
        float r = Between(0.3f, 0.37f), low = Between(0.24f, 0.32f), tall = Between(0.5f, 0.66f);
        Color hue = ColorOf(_cloth).Lightened(0.12f);
        Material leaf = Plain(new Color("4f7d3c") * Between(0.8f, 1.2f), Finish.Leather), petal = Plain(hue, Finish.Cloth), inside = _grade > 1 ? Arts.Shining("canvas", hue.Lightened(0.35f), 0.5f) : Plain(hue.Lightened(0.35f), Finish.Cloth);
        _body.Turned(leaf, [(r * 0.45f, 0f), (r * 0.9f, low * 0.35f), (r, low * 0.8f), (r * 0.96f, low)], 18, true, shape: (a, _) => 1f + 0.03f * Mathf.Cos(a * 8f));
        _body.Turned(_dark, [(r * 0.96f, low), (r * 0.85f, low), (r * 0.8f, low * 0.6f), (0.002f, low * 0.55f)], 18);
        for (int i = 0; i < 7; i++)
        {
            // Broad leaves on the ground
            var turn = new Basis(Vector3.Up, i * Mathf.Tau / 7f + Between(-0.15f, 0.15f));
            float long1 = Between(0.24f, 0.36f), wide = Between(0.09f, 0.14f);
            Vector3 a = new(0, 0.05f, r * 0.6f), m = new(0, 0.13f, r * 0.6f + long1 * 0.5f), t = new(0, 0.015f, r * 0.6f + long1);
            foreach (float x in new[] { -1f, 1f })
            {
                Vector3 side = m + new Vector3(x * wide, -0.03f, 0);
                foreach (var (p, q, s) in x > 0f ? new[] { (a, side, m), (m, side, t) } : [(a, m, side), (m, t, side)])
                {
                    _body.Three(leaf, turn * p, turn * q, turn * s);
                    _body.Three(leaf, turn * p, turn * s, turn * q);
                }
            }
        }
        if (_grade > 0)
            for (int i = 0; i < 8; i++)
                _body.Ball(_grade > 1 ? _gem : _metal, new Basis(Vector3.Up, i * Mathf.Tau / 8f) * new Vector3(0, low * 0.8f, r * 1.02f), Vector3.One * 0.026f, 8);
        float twist = Between(0.8f, 1.05f);
        Petals(6, low, r * 0.95f, tall, petal, inside, 1.5f, t => 1.3f * (1f - 0.1f * t), t => Mathf.Max(0.02f, Mathf.Pow(Mathf.Cos(t * Mathf.Pi / 2f * 0.99f), 0.62f) * (1f + 0.35f * twist * t * (1f - t))));
        _size = new Vector3(2f * r, low + tall, 2f * r);
        (_mouth, _room) = (new Vector3(0, low, 0), Vector2.One * r * 1.2f);
        (_left, _right) = (new Vector3(-0.1f, 0.22f, 0.02f), new Vector3(0.1f, 0.22f, 0.02f));
    }

    /// <summary>A nut, a hive or a gourd, whose upper part swings back.</summary>
    private void Round()
    {
        var kind = _look.Shape;
        float r = Between(0.36f, 0.42f), h = kind switch { ChestShape.Hive => Between(0.82f, 0.98f), ChestShape.Gourd => Between(0.6f, 0.72f), _ => Between(0.68f, 0.78f) }, cut = h * (kind == ChestShape.Hive ? 0.5f : 0.6f);
        int ribs = 8 + _dice.Next(4);
        Material skin, second;
        Func<float, float, float>? shape = null;
        Func<float, float> at;
        switch (kind)
        {
            case ChestShape.Hive:
                (skin, second) = (Plain(new Color("d6a94e") * Between(0.88f, 1.08f), Finish.Cloth, 0.12f), Plain(new Color("a87a34"), Finish.Cloth, 0.12f));
                // Coils of straw
                at = y => r * Mathf.Pow(Mathf.Max(0f, 1f - Mathf.Pow(y / h, 2.4f)), 0.55f) + 0.012f * Mathf.Abs(Mathf.Sin(y / h * 11f * Mathf.Pi));
                break;
            case ChestShape.Gourd:
                (skin, second) = (Plain((_dice.Next(4) switch { 0 => new Color("c9c2a4"), 1 => new Color("5f7d45"), _ => new Color("d9782e") }) * Between(0.9f, 1.08f), Finish.Timber), Plain(new Color("6d6a34"), Finish.Leather));
                at = y => r * 1.04f * Mathf.Pow(Mathf.Max(0f, Mathf.Sin(Mathf.Pi * Mathf.Lerp(0.09f, 0.985f, y / h))), 0.6f);
                shape = (a, _) => 1f + 0.06f * Mathf.Pow(Mathf.Abs(Mathf.Cos(a * ribs / 2f)), 0.7f) - 0.03f;
                break;
            default:
                (skin, second) = (Arts.Stuff("bark-palm", new Color(1.15f, 0.88f, 0.62f) * Between(0.75f, 1.1f), 0.5f), Plain(new Color("5a4028"), Finish.Leather));
                at = y => r * Mathf.Pow(Mathf.Max(0f, Mathf.Sin(Mathf.Pi * Mathf.Lerp(0.07f, 0.985f, y / h))), 0.62f);
                shape = (a, t) => 1f + 0.022f * Mathf.Sin(a * 9f) + 0.012f * Mathf.Sin(a * 17f);
                break;
        }
        int rows = kind == ChestShape.Hive ? 24 : 9;
        _body.Turned(skin, [.. Enumerable.Range(0, rows + 1).Select(i => (Mathf.Max(0.03f, at(cut * i / rows)), cut * i / rows))], 28, true, shape: shape);
        float open = at(cut);
        var flesh = kind == ChestShape.Gourd ? Plain(new Color("f0b860"), Finish.Leather) : kind == ChestShape.Nut ? Plain(new Color("f0e6d0"), Finish.Bone) : second;
        _body.Turned(flesh, [(open, cut), (open - 0.05f, cut - 0.004f)], 28, shape: shape);
        _body.Turned(_dark, [(open - 0.05f, cut - 0.004f), (open - 0.06f, cut * 0.55f), (0.002f, cut * 0.5f)], 28);
        var lid = new Joiner { At = new Transform3D(Basis.Identity, new Vector3(0, 0, open)) };
        lid.Turned(skin, [.. Enumerable.Range(0, rows + 1).Select(i => (Mathf.Max(0.004f, at(Mathf.Lerp(cut, h, i / (float)rows))), Mathf.Lerp(0f, h - cut, i / (float)rows)))], 28, high: true, shape: shape);
        lid.Turned(flesh, [(0.002f, 0.03f), (open - 0.05f, 0.012f), (open, 0f)], 28, shape: shape);
        if (kind == ChestShape.Gourd)
        {
            lid.Rod(second, new Vector3(0, h - cut - 0.04f, 0), new Vector3(0.03f, h - cut + 0.07f, 0), 0.036f, 0.026f, 7);
            lid.Rod(second, new Vector3(0.03f, h - cut + 0.065f, 0), new Vector3(0.09f, h - cut + 0.11f, 0.02f), 0.026f, 0.02f, 7);
        }
        else if (kind == ChestShape.Nut)
            lid.Ball(second, new Vector3(0, h - cut - 0.01f, 0), new Vector3(0.09f, 0.035f, 0.09f), 10);
        else
        {
            _body.Ball(_dark, new Vector3(0, cut * 0.42f, at(cut * 0.42f) - 0.01f), new Vector3(0.075f, 0.055f, 0.03f), 10);
            for (int i = 0; i < 3; i++)
                // Honey runs down from its edge.
                _body.Ball(Plain(new Color("e8a020"), Finish.Amber), new Basis(Vector3.Up, Between(-1f, 1f)) * new Vector3(0, cut - Between(0.02f, 0.06f), open + 0.01f), new Vector3(0.022f, Between(0.04f, 0.09f), 0.016f), 7);
        }
        if (_grade > 0)
        {
            Hoop(_body, _metal, open * 1.02f, cut - 0.02f, 0.035f, 28, 0.014f);
            Hoop(lid, _metal, open * 1.02f, 0.02f, 0.03f, 28, 0.014f);
            Lock(lid, new Vector3(0, 0f, open + 0.035f), 0.085f);
        }
        Part(lid, Hinge(new Vector3(0, cut, -open), 1.65f));
        _size = new Vector3(2f * r, h, 2f * r);
        (_mouth, _room) = (new Vector3(0, cut, 0), Vector2.One * open * 1.4f);
        (_left, _right) = (new Vector3(-open * 0.4f, 0.02f, 1.94f * open), new Vector3(open * 0.4f, 0.02f, 1.94f * open));
    }

    private void Geode()
    {
        float r = Between(0.36f, 0.42f), deep = _size.Z * 0.52f, h = Between(0.68f, 0.84f);
        float turn = Between(0f, 6f), bumps = Between(0.07f, 0.13f);
        // Rough outside and flat where it broke, with a ring of light stone around a hollow full of crystals
        foreach (float side in new[] { -1f, 1f })
        {
            var half = side < 0f ? _body : new Joiner();
            const int around = 16, along = 5;
            Vector3 On(int i, int k)
            {
                float a = i * Mathf.Tau / around, t = k / (float)along * Mathf.Pi / 2f, rough = 1f + bumps * (Mathf.Sin(a * 3f + turn + k * 0.7f * side) + 0.6f * Mathf.Sin(a * 5f - turn * 2f)) * (k == 0 ? 0.6f : 1f);
                return new Vector3(side * Mathf.Sin(t) * r * rough, h / 2f + Mathf.Sin(a) * Mathf.Cos(t) * h / 2f * rough, Mathf.Cos(a) * Mathf.Cos(t) * deep * rough).Max(new Vector3(-9f, 0f, -9f));
            }
            for (int i = 0; i < around; i++)
            {
                for (int k = 0; k < along; k++)
                    if (side > 0f)
                        half.Four(_stone, On(i, k), On(i, k + 1), On(i + 1, k + 1), On(i + 1, k));
                    else
                        half.Four(_stone, On(i + 1, k), On(i + 1, k + 1), On(i, k + 1), On(i, k));
                Vector3 mid = new(0, h / 2f, 0), a = On(i, 0), b = On(i + 1, 0), a2 = mid.Lerp(a, 0.8f), b2 = mid.Lerp(b, 0.8f), a3 = mid.Lerp(a, 0.62f) + Vector3.Right * side * 0.12f, b3 = mid.Lerp(b, 0.62f) + Vector3.Right * side * 0.12f, back = mid + Vector3.Right * side * r * 0.62f;
                var pale = Plain(new Color("e8e0ee"), Finish.Pearl);
                if (side > 0f)
                {
                    half.Four(pale, a, b, b2, a2);
                    half.Four(_gem, a2, b2, b3, a3);
                    half.Three(_gem, a3, b3, back);
                }
                else
                {
                    half.Four(pale, a2, b2, b, a);
                    half.Four(_gem, a3, b3, b2, a2);
                    half.Three(_gem, back, b3, a3);
                }
                // Crystals grow toward its middle
                if (i % (4 - Math.Min(2, _grade)) == 0)
                    half.Rod(_gem, a2 + Vector3.Right * side * 0.05f, a2.Lerp(mid, Between(0.3f, 0.6f)) + Vector3.Right * side * Between(-0.02f, 0.05f), Between(0.028f, 0.05f), 0.006f, 5);
            }
            if (side > 0f)
                Part(half, share => new Transform3D(new Basis(Vector3.Up, 0.55f * share) * new Basis(Vector3.Back, -0.2f * share), new Vector3(0.24f * share, 0f, 0.04f * share)));
        }
        if (_grade > 0)
            foreach (float a in new[] { 0.4f, 1.6f, 2.7f })
                _body.Rod(_gem, new Vector3(-r * 0.5f * Mathf.Sin(a), h * 0.72f, deep * 0.6f * Mathf.Cos(a)), new Vector3(-r * 0.75f * Mathf.Sin(a), h * 1.05f, deep * 0.85f * Mathf.Cos(a)), 0.045f, 0.004f, 5);
        _size = new Vector3(2f * r, h, 2f * deep);
        (_mouth, _room) = (new Vector3(0.05f, h * 0.55f, 0.05f), new Vector2(0.35f, deep));
        (_left, _right) = (new Vector3(0.03f, h * 0.6f, deep * 0.9f), new Vector3(0.06f, h * 0.8f, deep * 0.6f));
    }

    // --- What is left of others -----------------------------------------------------------------

    /// <summary>The skull of some huge animal. Its jaw is full, and the rest of it is the lid.</summary>
    private void Skull()
    {
        float w = _size.X * Between(0.66f, 0.78f), d = _size.Z * 1.12f, low = 0.2f, h = Between(0.36f, 0.44f);
        var bone = Plain(_look.Place switch { ChestPlace.Ash => new Color("8a7a70"), ChestPlace.Swamp or ChestPlace.Jungle => new Color("c4c29a"), _ => new Color("e0d4b4") } * Between(0.9f, 1.05f), Finish.Bone);
        // The jaw: a bow of bone, open toward its back, with a floor of hide
        const int steps = 14;
        Vector3 Bow(int i, float far, float y) => Mathf.Lerp(-0.1f, Mathf.Pi + 0.1f, i / (float)steps) is var a ? new Vector3(Mathf.Cos(a) * w / 2f * far, y, -d * 0.36f + Mathf.Pow(Mathf.Max(0f, Mathf.Sin(a)), 0.72f) * d * 0.84f * far - (1f - Mathf.Max(0f, Mathf.Sin(a))) * d * 0.1f) : default;
        for (int i = 0; i < steps; i++)
        {
            Vector3 a = Bow(i, 1f, 0f), b = Bow(i + 1, 1f, 0f), up = new(0, low, 0), a2 = Bow(i, 0.8f, 0f), b2 = Bow(i + 1, 0.8f, 0f);
            _body.Four(bone, b, a, a + up, b + up);
            _body.Four(bone, a2, b2, b2 + up, a2 + up);
            _body.Four(bone, b + up, a + up, a2 + up, b2 + up);
            _body.Three(_dark, b2 + up * 0.55f, a2 + up * 0.55f, new Vector3(0, low * 0.5f, -d * 0.3f));
            if (i is > 0 and < steps - 1)
                _body.Rod(bone, (a + a2) / 2f + up * 0.9f, (a + a2) / 2f + up * (i is 4 or 10 ? 1.75f : 1.38f), 0.03f, 0.005f, 6);
        }
        _body.Block(bone, new Vector3(0, low / 2f, -d * 0.4f), new Vector3(w * 0.9f, low, 0.06f), 0.02f);
        var lid = new Joiner { At = new Transform3D(Basis.Identity, new Vector3(0, 0, d * 0.42f)) };
        // Brow, snout and the back of the head
        lid.Ball(bone, new Vector3(0, h * 0.56f, -d * 0.08f), new Vector3(w * 0.5f, h * 0.56f, d * 0.36f), 16, (a, t) => 1f + 0.05f * Mathf.Cos(a * 2f));
        lid.Ball(bone, new Vector3(0, h * 0.34f, d * 0.24f), new Vector3(w * 0.36f, h * 0.36f, d * 0.27f), 14);
        lid.Block(_dark, new Vector3(0, 0.012f, d * 0.05f), new Vector3(w * 0.5f, 0.02f, d * 0.62f), 0.008f);
        foreach (float x in new[] { -1f, 1f })
        {
            lid.Ball(_dark, new Vector3(x * w * 0.25f, h * 0.62f, d * 0.2f), new Vector3(0.085f, 0.07f, 0.06f), 10);
            if (_grade > 1)
                lid.Ball(_gem, new Vector3(x * w * 0.25f, h * 0.62f, d * 0.235f), Vector3.One * 0.042f, 8);
            lid.Ball(_dark, new Vector3(x * w * 0.075f, h * 0.46f, d * 0.475f), new Vector3(0.024f, 0.04f, 0.024f), 8);
            // What it hinges on
            lid.Rod(bone, new Vector3(x * w * 0.4f, 0f, 0f) - Vector3.Back * d * 0.42f, new Vector3(x * w * 0.34f, h * 0.4f, -d * 0.1f), 0.04f, 0.06f, 8);
            _body.Rod(bone, new Vector3(x * w * 0.42f, 0.06f, -d * 0.34f), new Vector3(x * w * 0.4f, low + 0.06f, -d * 0.42f), 0.055f, 0.04f, 8);
            _body.Ball(bone, new Vector3(x * w * 0.4f, low + 0.05f, -d * 0.42f), Vector3.One * 0.05f, 8);
            // Cheeks and brows
            lid.Rod(bone, new Vector3(x * w * 0.12f, h * 0.84f, d * 0.24f), new Vector3(x * w * 0.44f, h * 0.7f, d * 0.12f), 0.035f, 0.045f, 7);
            lid.Rod(bone, new Vector3(x * w * 0.32f, h * 0.24f, d * 0.3f), new Vector3(x * w * 0.47f, h * 0.36f, -d * 0.14f), 0.03f, 0.045f, 7);
        }
        for (int i = 2; i < steps - 1; i++)
        {
            var at = Bow(i, 0.86f, 0.03f) + new Vector3(0, 0, -d * 0.02f);
            lid.Rod(bone, at, at + new Vector3(0, i is 5 or 9 ? -0.13f : -0.055f, 0.005f), 0.027f, 0.004f, 6);
        }
        // Horns of one kind or another
        int horns = _dice.Next(3);
        foreach (float x in new[] { -1f, 1f })
        {
            Vector3 a = new(x * w * 0.36f, h * 0.86f, -d * 0.1f), b = a + (horns == 0 ? new Vector3(x * 0.16f, 0.06f, 0f) : new Vector3(x * 0.07f, 0.13f, -0.04f)), c = b + (horns == 0 ? new Vector3(x * 0.06f, 0.16f, 0.05f) : horns == 1 ? new Vector3(x * 0.03f, 0.14f, 0.06f) : new Vector3(x * 0.1f, 0.0f, 0.13f));
            var horn = _grade > 0 ? _metal : Plain(new Color("6a5a48"), Finish.Bone);
            lid.Rod(horn, a, b, 0.055f, 0.04f, 8);
            lid.Rod(horn, b, c, 0.04f, 0.006f, 8);
            if (_grade > 0)
                lid.Ball(_metal, a, Vector3.One * 0.066f, 10);
        }
        if (_grade > 1)
            Jewel(lid, new Vector3(0, h * 0.94f, d * 0.14f), 0.038f, new Basis(Vector3.Right, -0.75f));
        Part(lid, Hinge(new Vector3(0, low + 0.05f, -d * 0.42f), 0.95f));
        _size = new Vector3(w, low + h, d);
        (_mouth, _room) = (new Vector3(0, low, 0.03f), new Vector2(w * 0.7f, d * 0.55f));
        (_left, _right) = (new Vector3(-w * 0.26f, 0.05f, d * 0.8f), new Vector3(w * 0.26f, 0.05f, d * 0.8f));
    }

    /// <summary>A heap of bones, with a helmet and a broken shield of whoever wanted what was in there.</summary>
    private void Remains()
    {
        Vector3 half = _size * new Vector3(0.52f, 0.78f, 0.56f);
        var soil = Arts.Stuff("ground-soil", new Color(0.9f, 0.85f, 0.8f), 0.8f);
        _body.Ball(soil, new Vector3(0, 0f, 0), new Vector3(half.X * 1.06f, half.Y * 0.62f, half.Z * 1.08f), 14, (a, _) => 1f + 0.06f * Mathf.Sin(a * 5f));
        Vector3 On(float a, float far) => new(Mathf.Sin(a) * half.X * far, half.Y * 0.62f * Mathf.Sqrt(Mathf.Max(0f, 1f - far * far * 0.9f)), Mathf.Cos(a) * half.Z * far);
        for (int i = 0; i < 26; i++)
        {
            var at = On(Between(0f, Mathf.Tau), Between(0.1f, 0.95f));
            var way = new Vector3(Between(-1f, 1f), Between(-0.25f, 0.5f), Between(-1f, 1f)).Normalized() * Between(0.08f, 0.17f);
            _body.Rod(_bone, at - way, at + way, 0.018f, 0.016f, 6);
            foreach (var end in new[] { at - way, at + way })
                _body.Ball(_bone, end, Vector3.One * 0.028f, 6);
        }
        for (int i = 0; i < 3; i++)
        {
            var at = On(i * 2.1f + Between(0f, 1f), 0.55f) + new Vector3(0, 0.05f, 0);
            var turn = new Basis(Vector3.Up, Between(-0.8f, 0.8f)) * new Basis(Vector3.Right, Between(-0.4f, 0.3f));
            _body.Ball(_bone, at, new Vector3(0.085f, 0.09f, 0.1f), 10);
            _body.Block(_bone, at + turn * new Vector3(0, -0.07f, 0.045f), new Vector3(0.09f, 0.06f, 0.08f), 0.015f, turn);
            foreach (float x in new[] { -1f, 1f })
                _body.Ball(_dark, at + turn * new Vector3(x * 0.034f, 0f, 0.085f), new Vector3(0.024f, 0.026f, 0.02f), 7);
        }
        // Ribs that stick out of it
        for (int i = 0; i < 4; i++)
            foreach (float x in new[] { -1f, 1f })
                _body.Cord(_bone, 0.015f, new(-0.2f + i * 0.09f, half.Y * 0.4f, -0.08f), new(-0.2f + i * 0.09f, half.Y * 0.78f, -0.08f + x * 0.1f), new(-0.2f + i * 0.09f, half.Y * 0.98f, -0.08f + x * 0.055f));
        var steel = Plain(new Color("7a7d80"), Finish.Hammered);
        var helmet = On(0.9f, 0.62f) + new Vector3(0, 0.02f, 0);
        _body.TurnedAt(steel, helmet, [(0.125f, 0f), (0.12f, 0.06f), (0.085f, 0.13f), (0.002f, 0.165f)], 12);
        _body.TurnedAt(steel, helmet, [(0.15f, -0.006f), (0.125f, 0.012f)], 12);
        _body.Block(_wood, On(-1f, 0.7f) + new Vector3(0, 0.08f, 0), new Vector3(0.3f, 0.34f, 0.026f), 0.008f, new Basis(Vector3.Up, -0.8f) * new Basis(Vector3.Right, -0.7f));
        for (int i = 0; i < 9; i++)
            // It never cared for coins.
            _body.Ball(Plain(new Color("d8a93c"), Finish.Polished), On(Between(-0.9f, 0.9f), Between(0.85f, 1.12f)) with { Y = 0.02f }, new Vector3(0.026f, 0.007f, 0.026f), 8);
        (_mouth, _room) = (new Vector3(0, half.Y * 0.6f, 0), new Vector2(0.5f, 0.3f));
        (_left, _right) = (new Vector3(-0.2f, 0.3f, 0.3f), new Vector3(0.2f, 0.3f, 0.3f));
    }
}
