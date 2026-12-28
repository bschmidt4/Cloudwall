using System;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.World;
using Godot;
using static Cloudwall.Game.Client.Art.Handmade;

namespace Cloudwall.Game.Client.Art;

/// <summary>
/// Everything that is found and is neither a blade nor a fruit. What is held like a tool lies along -Z with the hand at the origin and its edge
/// down. Shields face -Z, and small things are built around the origin.
/// </summary>
public static class Gear
{
    public static Mesh Build(in Find f) => f.Family switch
    {
        FindSort.Spear => Spear(f), FindSort.Club => Club(f), FindSort.Bow => Bow(f), FindSort.Shield => Shield(f), FindSort.Staff => Staff(f), FindSort.Charm => Charm(f), FindSort.Metal => Lump(f), FindSort.Engine => Engine(f), _ => Orb(f),
    };

    private const float Up = Mathf.Pi / 2f;

    private sealed class Maker(Find f)
    {
        public readonly Kit Kit = new();
        public readonly Material Body = Blades.Metal(f.Of.Color, f.Of.Glow * 0.45f), Trim = Blades.Metal(f.TrimColor, 0f), Wrap = Arts.Stuff("canvas", Blades.ColorOf(f.WrapColor), 0.3f),
            Wood = Arts.Stuff("bark-palm", new Color(0.95f, 0.8f, 0.66f), 0.5f), Inlay = Blades.Metal(f.TrimColor, f.Of.Strange ? 0.7f : 0f);

        /// <summary>A shape that was built upright, laid along -Z.</summary>
        public void Along(Mesh part, Material of, float z, Vector3? scale = null) => Kit.Add(part, of, new Vector3(0, 0, z), new Vector3(-90, 0, 0), scale);
        /// <summary>Something thin from one point to another.</summary>
        public void Between(Vector3 a, Vector3 b, float radius, Material of, float top = -1f, int sides = 6)
        {
            Vector3 way = b - a, up = way.Normalized(), aside = up.Cross(Mathf.Abs(up.X) > 0.9f ? Vector3.Up : Vector3.Right).Normalized();
            Kit.Add(Rod(radius, way.Length() * 1.02f, top, sides), of, new Transform3D(new Basis(aside, up, aside.Cross(up)), (a + b) / 2f));
        }
        /// <summary>A ring around -Z.</summary>
        public void Ring(float radius, float thick, Material of, Vector3 at, Vector3? degrees = null) =>
            Kit.Add(new TorusMesh { InnerRadius = radius - thick, OuterRadius = radius + thick, Rings = 14, RingSegments = 5 }, of, at, degrees ?? new Vector3(90, 0, 0));
        /// <summary>A pole with bands around it.</summary>
        public void Pole(float from, float to, float radius, Material of)
        {
            Along(Rod(radius, from - to), of, (from + to) / 2f);
            // Where the hand is
            Along(Rod(radius * 1.18f, 0.24f), Wrap, -0.02f);
            for (int i = 0, bands = 1 + f.Grip; i < bands; i++)
                Along(Rod(radius * 1.35f, 0.022f, sides: 8), Trim, Mathf.Lerp(-0.2f, to + 0.08f, (i + 0.5f) / bands));
            if (f.Pommel is 0 or 3)
                Kit.Add(Ball(radius * 1.7f), Trim, new Vector3(0, 0, from));
            else
                Along(Rod(radius * 1.5f, 0.12f, 0.003f, 5), f.Pommel == 4 ? Body : Trim, from + 0.05f, new Vector3(1, -1, 1));
        }
    }

    private static float Share(byte v) => v / 255f;

    // --- Spears ------------------------------------------------------------------------------

    private static Mesh Spear(in Find f)
    {
        var m = new Maker(f);
        // Held near the middle, so that not all of it sticks out in front
        float front = -(0.72f + (f.Reach - 2.9f) * 0.9f), wide = 0.8f + 0.5f * Share(f.Width), bend = Share(f.Bend);
        m.Pole(0.72f, front, 0.018f, m.Wood);
        m.Along(Rod(0.026f, 0.12f, 0.02f, 8), m.Trim, front - 0.02f);
        void Head(Vector3 at, float length, float half, Vector3 degrees = default) => m.Kit.Add(Leaf(length, half, 0.011f), m.Body, at, degrees);
        switch (f.Form)
        {
            case BladeForm.Trident:
                m.Between(new Vector3(0, -0.12f * wide, front - 0.06f), new Vector3(0, 0.12f * wide, front - 0.06f), 0.016f, m.Body);
                Head(new Vector3(0, 0, front - 0.06f), 0.34f, 0.028f);
                foreach (float side in (ReadOnlySpan<float>)[-1f, 1f])
                    Head(new Vector3(0, side * 0.12f * wide, front - 0.06f), 0.24f + 0.06f * bend, 0.024f, new Vector3(side * -6f * bend, 0, 0));
                break;
            case BladeForm.Glaive:
                // One edge that hangs down, and a small hook behind it
                m.Kit.Add(Leaf(0.42f, 0.055f * wide, 0.012f, bow: 0.1f + 0.1f * bend), m.Body, new Vector3(0, -0.01f, front - 0.05f));
                m.Between(new Vector3(0, 0.01f, front - 0.08f), new Vector3(0, 0.1f, front - 0.17f), 0.014f, m.Body, 0.002f, 4);
                break;
            case BladeForm.Barbed:
                Head(new Vector3(0, 0, front - 0.05f), 0.32f, 0.036f * wide);
                for (int i = 0; i < 3; i++)
                    foreach (float side in (ReadOnlySpan<float>)[-1f, 1f])
                        m.Between(new Vector3(0, side * 0.012f, front - 0.2f + 0.075f * i), new Vector3(0, side * (0.075f + 0.012f * i), front - 0.12f + 0.075f * i), 0.012f, m.Body, 0.001f, 4);
                break;
            default:
                Head(new Vector3(0, 0, front - 0.05f), 0.26f + 0.12f * bend, 0.04f * wide);
                // Wings that keep it from going too deep
                if (f.Guard % 2 == 0)
                    foreach (float side in (ReadOnlySpan<float>)[-1f, 1f])
                        m.Between(new Vector3(0, side * 0.01f, front - 0.03f), new Vector3(0, side * 0.09f, front - 0.08f), 0.012f, m.Trim, 0.003f, 4);
                break;
        }
        if (f.Ornament > 0)
            // A bit of cloth that hangs from it
            for (int i = 0; i < 2; i++)
                m.Kit.Add(Box(0.006f, 0.16f + 0.03f * f.Ornament, 0.05f), m.Wrap, new Vector3(0.012f * (i * 2 - 1), -0.1f, front + 0.06f + 0.04f * i), new Vector3(12 * i, 0, 8 * (i * 2 - 1)));
        Crown(m, f, front - 0.02f, 0.03f);
        return m.Kit.Done();
    }

    /// <summary>A flat blade from the origin along -Z with a ridge in its middle, its edges up and down.</summary>
    /// <param name="bow">How far its middle hangs down.</param>
    private static ArrayMesh Leaf(float length, float half, float thick, float bow = 0f) => Blades.Strip(9, t =>
    {
        float wide = t < 0.3f ? Mathf.Lerp(0.45f, 1f, t / 0.3f) : Mathf.Pow(Mathf.Max(0f, 1f - (t - 0.3f) / 0.7f), 0.8f);
        return (t, wide, wide * (bow > 0f ? 1.5f : 1f), -Mathf.Sin(t * Mathf.Pi) * bow * length * 0.6f + (bow > 0f ? t * t * bow * length : 0f));
    }, length, half, thick);

    /// <summary>A wonder can be told from far away by its splinters.</summary>
    private static void Crown(Maker m, in Find f, float z, float around)
    {
        if (f.Grade != FindGrade.Wonder)
            return;
        for (int i = 0; i < 4; i++)
        {
            var out_ = new Vector3(Mathf.Cos(i * Up + Up / 2f), Mathf.Sin(i * Up + Up / 2f), 0f);
            m.Between(out_ * around * 0.7f + new Vector3(0, 0, z), out_ * (around + 0.06f) + new Vector3(0, 0, z - 0.09f), 0.012f, m.Body, 0.001f, 4);
        }
    }

    // --- Clubs and axes ----------------------------------------------------------------------

    private static Mesh Club(in Find f)
    {
        var m = new Maker(f);
        float front = -(0.42f + (f.Reach - 1.95f) * 0.55f), big = 0.85f + 0.4f * Share(f.Width), bend = Share(f.Bend);
        m.Pole(f.Shape.Both ? 0.36f : 0.14f, front, 0.022f, f.Pommel == 4 ? m.Trim : m.Wood);
        switch (f.Form)
        {
            case BladeForm.Mace:
                m.Kit.Add(Ball(0.07f * big, sides: 10), m.Body, new Vector3(0, 0, front));
                int fins = 5 + f.Guard % 4;
                for (int i = 0; i < fins; i++)
                {
                    var turn = new Basis(Vector3.Back, i * Mathf.Tau / fins);
                    m.Kit.Add(Box(0.016f, 0.075f * big, 0.12f + 0.06f * bend), f.Ornament > 1 ? m.Trim : m.Body, new Transform3D(turn, turn * new Vector3(0, 0.07f * big, front)));
                }
                m.Along(Rod(0.03f, 0.09f, 0.002f, 5), m.Body, front - 0.08f * big);
                break;
            case BladeForm.Maul:
                // A block on its side, with bands
                m.Kit.Add(Box(0.13f * big, 0.3f * big, 0.14f * big), m.Body, new Vector3(0, 0, front));
                foreach (float side in (ReadOnlySpan<float>)[-1f, 1f])
                {
                    m.Kit.Add(Box(0.15f * big, 0.035f, 0.16f * big), m.Trim, new Vector3(0, side * 0.09f * big, front));
                    if (f.Guard % 2 == 0)
                        m.Kit.Add(Rod(0.075f * big, 0.07f, 0.04f * big, 4), m.Body, new Transform3D(new Basis(Vector3.Right, side > 0f ? 0f : Mathf.Pi) * new Basis(Vector3.Up, Up / 2f), new Vector3(0, side * 0.18f * big, front)));
                }
                break;
            case BladeForm.Spiked:
                m.Along(Rod(0.036f, 0.4f, 0.075f * big, 8), m.Body, front + 0.08f);
                for (int i = 0; i < 12; i++)
                {
                    float turn = i * 2.4f, z = front + 0.18f - 0.028f * i;
                    var way = new Vector3(Mathf.Cos(turn), Mathf.Sin(turn), 0);
                    m.Between(way * 0.04f + new Vector3(0, 0, z), way * (0.095f + 0.05f * big + 0.03f * bend) + new Vector3(0, 0, z - 0.02f), 0.017f, m.Trim, 0.001f, 4);
                }
                break;
            default:
                float half = 0.2f * big;
                foreach (float side in f.Form == BladeForm.TwinAxe ? (ReadOnlySpan<float>)[-1f, 1f] : [-1f])
                    m.Kit.Add(Fan(0.17f * big, half * 0.32f, half * (0.8f + 0.5f * bend), 0.014f, side), m.Body, new Vector3(0, 0, front + 0.04f));
                m.Kit.Add(Box(0.05f, 0.07f, 0.12f), m.Trim, new Vector3(0, 0, front + 0.04f));
                if (f.Form == BladeForm.Axe && f.Guard > 1)
                    // A spike at the back, or a hammer
                    if (f.Guard % 2 == 0)
                        m.Between(new Vector3(0, 0.03f, front + 0.04f), new Vector3(0, 0.15f * big, front + 0.07f), 0.024f, m.Body, 0.002f, 4);
                    else
                        m.Kit.Add(Box(0.055f, 0.08f, 0.075f), m.Body, new Vector3(0, 0.065f, front + 0.04f));
                if (f.Pommel % 2 == 0)
                    m.Along(Rod(0.022f, 0.12f, 0.001f, 4), m.Body, front - 0.08f);
                break;
        }
        if (f.Ornament > 0)
            m.Ring(0.04f, 0.01f, m.Inlay, new Vector3(0, 0, front + 0.19f));
        Crown(m, f, front + 0.13f, 0.03f);
        return m.Kit.Done();
    }

    /// <summary>The head of an axe: narrow at the shaft, and a round edge.</summary>
    private static ArrayMesh Fan(float deep, float root, float edge, float thick, float side)
    {
        var tool = Begin();
        const int steps = 8;
        // How far an edge point is out, and where along the shaft
        Vector3 Edge(int i)
        {
            float t = i / (float)steps * 2f - 1f;
            return new Vector3(0, side * (0.02f + deep * (1f - 0.28f * t * t)), -t * edge);
        }
        for (int s = -1; s <= 1; s += 2)
            for (int i = 0; i < steps; i++)
            {
                Vector3 inner(int k) => new(s * thick, side * 0.02f, -(k / (float)steps * 2f - 1f) * root);
                Quad(tool, inner(i), inner(i + 1), Edge(i + 1), Edge(i), new Vector3(s, 0, 0));
            }
        foreach (int end in (ReadOnlySpan<int>)[0, steps])
        {
            float z = end == 0 ? root : -root;
            Triangle(tool, new Vector3(-thick, side * 0.02f, z), new Vector3(thick, side * 0.02f, z), Edge(end), new Vector3(0, 0, z));
        }
        return Finish(tool);
    }

    // --- Bows --------------------------------------------------------------------------------

    /// <summary>Its ends are ahead and behind the hand, and the string is above, as an arm that aims points down.</summary>
    private static Mesh Bow(in Find find)
    {
        var f = find;
        var m = new Maker(f);
        float tall = 0.62f + 0.14f * Share(f.Length), thick = 0.015f + 0.008f * Share(f.Width), bend = 0.8f + 0.4f * Share(f.Bend);
        var form = f.Form;
        Vector3 At(float t)
        {
            float back = form switch
            {
                BladeForm.Longbow => 0.17f * t * t,
                // Away from the string first, and the tips curl away from it again
                BladeForm.Recurve => 0.24f * t * t - 0.3f * Mathf.Max(0f, t - 0.72f),
                BladeForm.Hornbow => -0.09f * Mathf.Sin(t * Mathf.Pi) + 0.17f * t * t,
                _ => -0.05f * Mathf.Sin(t * Mathf.Pi) + 0.2f * t * t,
            };
            return new Vector3(0, back * bend, -t * tall);
        }
        const int parts = 9;
        foreach (float side in (ReadOnlySpan<float>)[-1f, 1f])
        {
            Vector3 Side(Vector3 p) => new(p.X, p.Y, p.Z * side);
            for (int i = 0; i < parts; i++)
            {
                float t = i / (float)parts;
                m.Between(Side(At(t)), Side(At(t + 1f / parts)), Mathf.Lerp(thick * 1.25f, thick * 0.55f, t), form == BladeForm.Hornbow && i >= parts - 3 ? m.Trim : m.Body, Mathf.Lerp(thick * 1.25f, thick * 0.55f, t + 1f / parts));
            }
            if (form == BladeForm.Winged)
                // Feathers of metal along its back
                for (int i = 0; i < 4; i++)
                    m.Between(Side(At(0.2f + 0.17f * i)), Side(At(0.2f + 0.17f * i) + new Vector3(0, -0.13f + 0.018f * i, -0.13f)), 0.02f, m.Body, 0.002f, 4);
            for (int i = 0; i < 1 + f.Guard % 3; i++)
                m.Ring(thick * 1.25f, 0.005f, m.Trim, Side(At(0.24f + 0.13f * i)));
            if (f.Ornament > 1)
                m.Kit.Add(Ball(thick * 1.3f), m.Inlay, Side(At(0.97f)));
            if (f.Grade == FindGrade.Wonder)
                m.Between(Side(At(0.98f)), Side(At(0.98f) + new Vector3(0, -0.07f, -0.05f)), 0.012f, m.Body, 0.001f, 4);
            m.Between(Side(At(0.985f)), new Vector3(0, At(0.985f).Y, 0), 0.003f, m.Wrap, sides: 3);
        }
        m.Along(Rod(thick * 1.6f, 0.17f), m.Wrap, 0f);
        return m.Kit.Done();
    }

    // --- Shields -----------------------------------------------------------------------------

    private static Mesh Shield(in Find find)
    {
        var f = find;
        var m = new Maker(f);
        float size = 0.29f + 0.09f * Share(f.Width), tall = f.Form switch { BladeForm.Kite => 1.35f, BladeForm.Tower => 1.5f, _ => 1f } * (0.92f + 0.16f * Share(f.Length));
        var form = f.Form;
        const int around = 28;
        // Its outline
        Vector2 Rim(float turn)
        {
            float x = Mathf.Sin(turn), y = Mathf.Cos(turn);
            return form switch
            {
                BladeForm.Kite => new Vector2(x * (y > 0f ? 1f : 1f - 0.75f * y * y * y * y), y > 0f ? 0.72f * Mathf.Pow(y, 0.7f) : y * 1.15f) * size,
                BladeForm.Tower => new Vector2(Mathf.Sign(x) * Mathf.Pow(Mathf.Abs(x), 0.35f) * 0.82f, Mathf.Sign(y) * Mathf.Pow(Mathf.Abs(y), 0.35f) * 0.95f) * size,
                // Something is bitten out of its top
                BladeForm.Moon => new Vector2(x, y - 0.62f * Mathf.Pow(Mathf.Max(0f, y), 5f)) * size * 1.08f,
                _ => new Vector2(x, y) * size,
            } * new Vector2(1f, tall);
        }
        float deep = 0.05f + 0.05f * Share(f.Bend);
        Vector3 On(float turn, float out_, float lift = 0f) => Rim(turn) is var r ? new Vector3(r.X * out_, r.Y * out_, -deep * (1f - out_ * out_) - lift) : default;
        bool striped = f.Ornament is 1 or 3;
        var tools = new[] { Begin(), Begin() };
        float[] rings = [0f, 0.4f, 0.75f, 1f];
        for (int i = 0; i < around; i++)
        {
            float a = i * Mathf.Tau / around, b = (i + 1) * Mathf.Tau / around;
            var tool = tools[striped && i / (around / 4) % 2 == 1 ? 1 : 0];
            for (int k = 0; k + 1 < rings.Length; k++)
            {
                Quad(tool, On(a, rings[k]), On(b, rings[k]), On(b, rings[k + 1]), On(a, rings[k + 1]), Vector3.Forward);
                Quad(tools[0], On(a, rings[k], -0.018f), On(b, rings[k], -0.018f), On(b, rings[k + 1], -0.018f), On(a, rings[k + 1], -0.018f), Vector3.Back);
            }
            m.Between(On(a, 1f, -0.008f), On(b, 1f, -0.008f), 0.016f, m.Trim, sides: 5);
            if (f.Guard % 3 == 1 && i % 4 == 0)
                m.Kit.Add(Ball(0.018f, sides: 6), m.Trim, On(a, 0.86f, 0.004f));
        }
        m.Kit.Add(Finish(tools[0]), m.Body);
        if (striped)
            m.Kit.Add(Finish(tools[1]), m.Wrap);
        // What sticks out of its middle
        var middle = new Vector3(0, form == BladeForm.Moon ? -0.05f : 0f, -deep);
        switch (f.Pommel)
        {
            case 0 or 3: m.Kit.Add(Ball(0.075f, sides: 12), m.Trim, middle, scale: new Vector3(1, 1, 0.6f)); break;
            case 1: m.Along(Rod(0.07f, 0.05f, 0.05f, 6), m.Trim, middle.Z - 0.015f); break;
            default: m.Along(Rod(0.06f, 0.05f, 0.05f, 10), m.Trim, middle.Z - 0.01f); m.Along(Rod(0.045f, 0.13f, 0.002f, 6), m.Trim, middle.Z - 0.09f); break;
        }
        if (f.Ornament is 2 or 4)
            for (int i = 0; i < 4 + f.Ornament; i++)
            {
                float turn = i * Mathf.Tau / (4 + f.Ornament);
                m.Between(On(turn, 0.3f, 0.006f), On(turn, 0.84f, 0.006f), 0.012f, m.Inlay, 0.004f, 4);
            }
        if (f.Grade == FindGrade.Wonder)
            for (int i = 0; i < 5; i++)
                m.Between(On((i - 2) * 0.42f + Mathf.Pi, 0.98f), On((i - 2) * 0.42f + Mathf.Pi, 1.22f, 0.01f), 0.022f, m.Body, 0.001f, 4);
        return m.Kit.Done();
    }

    // --- Staffs ------------------------------------------------------------------------------

    /// <summary>The color tells what a staff or a ball does, however it was made.</summary>
    private static uint Tells(byte deed) => (Shared.Sim.Spell)deed switch
    {
        Shared.Sim.Spell.Bolt => 0xFF6A2A, Shared.Sim.Spell.Gust => 0x6CF0C8, Shared.Sim.Spell.Ward => 0x6C96FF, Shared.Sim.Spell.Blink => 0xFFE05A, Shared.Sim.Spell.Pull => 0xB05CFF, Shared.Sim.Spell.Quake => 0xC9935A, Shared.Sim.Spell.Leap => 0x9CE8FF, Shared.Sim.Spell.Mend => 0x6CF07A, _ => 0xF2EAD6,
    };

    private static Mesh Staff(in Find find)
    {
        var f = find;
        var m = new Maker(f);
        float front = -(0.82f + 0.16f * Share(f.Length)), bend = Share(f.Bend), big = 0.9f + 0.3f * Share(f.Width);
        m.Pole(0.7f, front, 0.022f, f.Pommel % 2 == 0 ? m.Wood : m.Body);
        m.Along(Rod(0.03f, 0.1f, 0.036f, 8), m.Trim, front);
        var stone = Blades.Metal(Tells(f.Deed), 0.8f);
        void Stone(Vector3 at, float radius) => m.Kit.Add(f.Guard % 2 == 0 ? Ball(radius, sides: 10) : Ball(radius * 1.1f, radius * 2.6f, 5), stone, at, new Vector3(-90, 0, 0));
        switch (f.Form)
        {
            case BladeForm.Crook:
                // Rolled up at its end, with the stone in the middle
                var last = new Vector3(0, 0, front - 0.03f);
                var hub = new Vector3(0, -0.11f * big, front - 0.13f);
                for (int i = 1; i <= 14; i++)
                {
                    float t = i / 14f, turn = Mathf.Lerp(0.1f, 4.4f + bend, t), r = Mathf.Lerp(0.125f, 0.075f, t) * big;
                    var next = hub + new Vector3(0, Mathf.Cos(turn) * r, -Mathf.Sin(turn) * r);
                    m.Between(last, next, Mathf.Lerp(0.024f, 0.011f, t), m.Body);
                    last = next;
                }
                Stone(hub, 0.042f * big);
                break;
            case BladeForm.Fork:
                foreach (float side in (ReadOnlySpan<float>)[-1f, 1f])
                {
                    Vector3 a = new(0, side * 0.015f, front - 0.04f), b = new(0, side * (0.11f + 0.04f * bend) * big, front - 0.15f), c = new(0, side * 0.075f * big, front - 0.31f);
                    m.Between(a, b, 0.024f, m.Body, 0.02f);
                    m.Between(b, c, 0.02f, m.Body, 0.002f);
                }
                Stone(new Vector3(0, 0, front - 0.16f), 0.055f * big);
                break;
            case BladeForm.Ringed:
                m.Ring(0.125f * big, 0.014f, m.Body, new Vector3(0, 0, front - 0.16f * big), new Vector3(0, 0, 90));
                m.Between(new Vector3(0, 0.12f * big, front - 0.16f * big), new Vector3(0, -0.12f * big, front - 0.16f * big), 0.006f, m.Trim);
                foreach (float side in (ReadOnlySpan<float>)[-1f, 1f])
                    // Smaller ones that hang from it
                    m.Ring(0.032f, 0.006f, m.Trim, new Vector3(0, side * 0.12f * big - 0.03f, front - 0.16f * big));
                Stone(new Vector3(0, 0, front - 0.16f * big), 0.05f * big);
                break;
            default:
                int bars = 4 + f.Guard % 3;
                for (int i = 0; i < bars; i++)
                {
                    var turn = new Basis(Vector3.Back, i * Mathf.Tau / bars);
                    Vector3 a = turn * new Vector3(0, 0.02f, front - 0.04f), b = turn * new Vector3(0, 0.095f * big, front - 0.15f), c = turn * new Vector3(0, 0.012f, front - 0.29f);
                    m.Between(a, b, 0.012f, m.Body);
                    m.Between(b, c, 0.012f, m.Body);
                }
                m.Along(Rod(0.02f, 0.09f, 0.001f, 5), m.Trim, front - 0.33f);
                Stone(new Vector3(0, 0, front - 0.15f), 0.058f * big);
                break;
        }
        if (f.Ornament > 0)
            for (int i = 0; i < 2; i++)
                m.Kit.Add(Box(0.005f, 0.1f + 0.03f * f.Ornament, 0.02f), m.Wrap, new Vector3(0.02f * (i * 2 - 1), -0.07f, front + 0.1f + 0.05f * i));
        Crown(m, f, front + 0.03f, 0.026f);
        return m.Kit.Done();
    }

    // --- Charms ------------------------------------------------------------------------------

    /// <summary>About as large as a hand, as something smaller could not be told apart. Hangs from a ring at its top.</summary>
    private static Mesh Charm(in Find f)
    {
        var m = new Maker(f);
        float wide = 0.85f + 0.35f * Share(f.Width), bend = Share(f.Bend);
        m.Ring(0.02f, 0.005f, m.Trim, new Vector3(0, 0.098f, 0), new Vector3(90, 0, 0));
        m.Kit.Add(Rod(0.02f, 0.025f, 0.013f, 8), m.Trim, new Vector3(0, 0.07f, 0));
        switch (f.Form)
        {
            case BladeForm.Fang:
                var last = new Vector3(0, 0.065f, 0);
                for (int i = 1; i <= 6; i++)
                {
                    float t = i / 6f;
                    var next = new Vector3((0.02f + 0.05f * bend) * Mathf.Sin(t * 2f), 0.065f - 0.17f * t, 0);
                    m.Between(last, next, 0.034f * wide * (1f - (i - 1) / 6f) + 0.002f, m.Body, 0.034f * wide * (1f - t) + 0.001f, 7);
                    last = next;
                }
                break;
            case BladeForm.Coin:
                m.Kit.Add(Rod(0.065f * wide, 0.016f, sides: 18), m.Body, new Vector3(0, -0.005f, 0), new Vector3(90, 0, 0));
                m.Ring(0.065f * wide, 0.007f, m.Trim, new Vector3(0, -0.005f, 0));
                for (int i = 0, rays = 3 + f.Guard; i < rays; i++)
                {
                    var way = new Vector3(Mathf.Sin(i * Mathf.Tau / rays), Mathf.Cos(i * Mathf.Tau / rays), 0) * 0.045f * wide;
                    m.Between(new Vector3(0, -0.005f, 0.004f) + way * 0.2f, new Vector3(0, -0.005f, 0.004f) + way, 0.009f, m.Inlay, 0.003f, 4);
                    m.Between(new Vector3(0, -0.005f, -0.004f) + way * 0.2f, new Vector3(0, -0.005f, -0.004f) + way, 0.009f, m.Inlay, 0.003f, 4);
                }
                break;
            case BladeForm.Bottle:
                m.Kit.Add(Ball(0.052f * wide, sides: 10), Blades.Metal(f.WrapColor, 0.6f), new Vector3(0, -0.03f, 0), scale: new Vector3(1f, 1f + 0.4f * bend, 1f));
                m.Kit.Add(Rod(0.024f, 0.045f, 0.017f, 8), m.Body, new Vector3(0, 0.04f, 0));
                for (int i = 0; i < 3; i++)
                    m.Kit.Add(new TorusMesh { InnerRadius = 0.05f * wide, OuterRadius = 0.058f * wide, Rings = 12, RingSegments = 4 }, m.Body, new Vector3(0, -0.03f, 0), new Vector3(90, 60 * i, 0), new Vector3(1f, 1f, 1f + 0.4f * bend));
                break;
            case BladeForm.Gear:
                int teeth = 7 + f.Guard;
                m.Ring(0.045f * wide, 0.013f, m.Body, new Vector3(0, -0.005f, 0));
                for (int i = 0; i < teeth; i++)
                {
                    var turn = new Basis(Vector3.Back, i * Mathf.Tau / teeth);
                    m.Kit.Add(Box(0.017f, 0.022f, 0.016f), m.Body, new Transform3D(turn, turn * new Vector3(0, 0.064f * wide, 0) + new Vector3(0, -0.005f, 0)));
                }
                for (int i = 0; i < 3; i++)
                    m.Kit.Add(Box(0.012f, 0.085f * wide, 0.01f), m.Trim, new Vector3(0, -0.005f, 0), new Vector3(0, 0, 60 * i));
                m.Kit.Add(Ball(0.018f), m.Inlay, new Vector3(0, -0.005f, 0));
                break;
            default:
                // A cord that goes over and under itself
                const int parts = 40;
                float loops = 2 + f.Guard % 3;
                Vector3 At(float t) => new Vector3(Mathf.Sin(t) + 1.7f * Mathf.Sin(loops * t), Mathf.Cos(t) - 1.7f * Mathf.Cos(loops * t), -1.1f * Mathf.Sin((loops + 1f) * t)) * 0.026f * wide + new Vector3(0, -0.012f, 0);
                for (int i = 0; i < parts; i++)
                    m.Between(At(i * Mathf.Tau / parts), At((i + 1) * Mathf.Tau / parts), 0.011f, i % 8 < 6 ? m.Body : m.Trim, sides: 5);
                break;
        }
        if (f.Grade == FindGrade.Wonder)
            foreach (float side in (ReadOnlySpan<float>)[-1f, 1f])
                m.Between(new Vector3(side * 0.02f, 0.07f, 0), new Vector3(side * 0.07f, 0.1f, 0), 0.011f, m.Body, 0.001f, 4);
        return m.Kit.Done();
    }

    // --- Metal -------------------------------------------------------------------------------

    private static Mesh Lump(in Find f)
    {
        var m = new Maker(f);
        if (f.Form == BladeForm.Ingot)
        {
            // Narrower at its top, as it comes out of its mold
            float along = 0.24f + 0.08f * Share(f.Length), wide = 0.08f + 0.03f * Share(f.Width);
            var tool = Begin();
            Vector3 P(int x, int y, int z) => new(x * wide / 2f * (y > 0 ? 0.68f : 1f), y * 0.035f, z * along / 2f * (y > 0 ? 0.86f : 1f));
            Quad(tool, P(-1, 1, -1), P(1, 1, -1), P(1, 1, 1), P(-1, 1, 1), Vector3.Up);
            Quad(tool, P(-1, -1, -1), P(1, -1, -1), P(1, -1, 1), P(-1, -1, 1), Vector3.Down);
            foreach (int s in (ReadOnlySpan<int>)[-1, 1])
            {
                Quad(tool, P(s, -1, -1), P(s, 1, -1), P(s, 1, 1), P(s, -1, 1), new Vector3(s, 0, 0));
                Quad(tool, P(-1, -1, s), P(-1, 1, s), P(1, 1, s), P(1, -1, s), new Vector3(0, 0, s));
            }
            m.Kit.Add(Finish(tool), m.Body);
            for (int i = 0; i <= f.Guard % 3; i++)
                m.Kit.Add(Box(wide * 0.3f, 0.006f, 0.03f), m.Trim, new Vector3(0, 0.036f, (i - f.Guard % 3 / 2f) * 0.06f), new Vector3(0, 45, 0));
            return m.Kit.Done();
        }
        // Rock that broke open, and it grows out of there
        var dice = new Dice((uint)(f.Length | f.Width << 8 | f.Bend << 16));
        var rock = Arts.Stuff("rock-grey", new Color(0.9f, 0.9f, 1f), 0.5f);
        m.Kit.Add(Ball(0.1f, 0.15f, 7), rock, new Vector3(0, -0.03f, 0));
        for (int i = 0; i < 9; i++)
        {
            float turn = i * 2.4f, lean = i == 0 ? 0f : 0.35f + 0.55f * dice.Between(0f, 1f), tall = dice.Between(0.09f, 0.17f) * (1.25f - 0.4f * lean);
            var way = new Vector3(Mathf.Sin(lean) * Mathf.Cos(turn), Mathf.Cos(lean), Mathf.Sin(lean) * Mathf.Sin(turn));
            Vector3 foot = way * 0.03f, neck = way * (0.03f + tall * 0.75f);
            float thick = dice.Between(0.017f, 0.03f);
            m.Between(foot, neck, thick, m.Body, thick * 0.85f, 6);
            m.Between(neck, way * (0.03f + tall), thick * 0.85f, m.Body, 0.001f, 6);
        }
        return m.Kit.Done();
    }

    // --- Engines -----------------------------------------------------------------------------

    /// <summary>Held by a handle below, with what comes out of it behind.</summary>
    private static Mesh Engine(in Find f)
    {
        var m = new Maker(f);
        float big = 0.85f + 0.3f * Share(f.Width), along = 0.3f + 0.12f * Share(f.Length);
        var heat = Blades.Metal(f.Form switch { BladeForm.Jet => 0xFF8A3Cu, BladeForm.Kicker => 0xFFE05Au, _ => 0x7CE4FFu }, 0.9f);
        // The hand is around this
        m.Along(Rod(0.02f, 0.18f), m.Wrap, 0f);
        foreach (float side in (ReadOnlySpan<float>)[-1f, 1f])
            m.Between(new Vector3(0, 0, side * 0.085f), new Vector3(0, -0.1f, side * 0.085f), 0.013f, m.Trim);
        float low = -0.1f - 0.075f * big;
        void Lies(Mesh part, Material of, float z) => m.Kit.Add(part, of, new Vector3(0, low, z), new Vector3(-90, 0, 0));
        switch (f.Form)
        {
            case BladeForm.Jet:
                Lies(Rod(0.075f * big, along, 0.06f * big, 12), m.Body, 0f);
                m.Kit.Add(Ball(0.06f * big, sides: 12), m.Trim, new Vector3(0, low, -along / 2f), scale: new Vector3(1, 1, 1.7f));
                // The nozzle, wide at its end
                Lies(Rod(0.095f * big, 0.12f, 0.05f * big, 12), m.Trim, along / 2f + 0.05f);
                Lies(Rod(0.075f * big, 0.01f, sides: 12), heat, along / 2f + 0.107f);
                for (int i = 0; i < 2 + f.Guard % 3; i++)
                    Lies(Rod(0.082f * big, 0.018f, sides: 12), i % 2 == 0 ? m.Trim : m.Inlay, -along * 0.3f + 0.06f * i);
                int fins = 2 + f.Ornament % 3;
                for (int i = 0; i < fins; i++)
                {
                    var turn = new Basis(Vector3.Back, Mathf.Pi + (i - (fins - 1) / 2f) * 1.1f);
                    m.Kit.Add(Blades.Strip(4, t => (t, 1f - t * 0.8f, 0.2f, 0f), 0.16f, 0.07f * big, 0.006f), m.Wrap, new Transform3D(turn * new Basis(Vector3.Up, Mathf.Pi), turn * new Vector3(0, 0.085f * big, 0) + new Vector3(0, low, along * 0.05f)));
                }
                break;
            case BladeForm.Kicker:
                // A drum with a spring behind it, and a plate that pushes off
                Lies(Rod(0.09f * big, along * 0.5f, sides: 8), m.Body, -along * 0.25f);
                Lies(Rod(0.1f * big, 0.03f, sides: 8), m.Trim, -along * 0.5f);
                Lies(Rod(0.1f * big, 0.03f, sides: 8), m.Trim, 0f);
                var last = new Vector3(0, low + 0.055f * big, 0.01f);
                for (int i = 1; i <= 36; i++)
                {
                    float turn = i * Mathf.Tau / 9f;
                    var next = new Vector3(Mathf.Sin(turn) * 0.055f * big, low + Mathf.Cos(turn) * 0.055f * big, 0.01f + 0.17f * i / 36f);
                    m.Between(last, next, 0.009f, m.Inlay, sides: 4);
                    last = next;
                }
                Lies(Rod(0.095f * big, 0.022f, sides: 10), heat, 0.19f);
                break;
            default:
                // Two rings with a bright core between them
                m.Kit.Add(Ball(0.065f * big, sides: 12), heat, new Vector3(0, low, 0));
                for (int i = 0; i < 2 + f.Guard % 2; i++)
                    m.Ring(0.1f * big + 0.022f * i, 0.011f, i % 2 == 0 ? m.Body : m.Trim, new Vector3(0, low, 0), new Vector3(90 + 58 * i, 38 * i, 0));
                foreach (float side in (ReadOnlySpan<float>)[-1f, 1f])
                    // Like a small rudder on each side
                    m.Kit.Add(Blades.Strip(5, t => (t, 1f - t * 0.8f, 0.5f * (1f - t), t * 0.05f), 0.2f, 0.05f * big, 0.007f), m.Body, new Transform3D(new Basis(Vector3.Up, side * Up), new Vector3(-side * 0.11f * big, low, 0)));
                break;
        }
        if (f.Grade == FindGrade.Wonder)
            foreach (float side in (ReadOnlySpan<float>)[-1f, 1f])
                m.Between(new Vector3(0, 0, side * 0.09f), new Vector3(0, 0.05f, side * 0.15f), 0.012f, m.Body, 0.001f, 4);
        return m.Kit.Done();
    }

    // --- Balls -------------------------------------------------------------------------------

    private static Mesh Orb(in Find f)
    {
        var m = new Maker(f);
        float r = 0.1f + 0.03f * Share(f.Width);
        var glow = Blades.Metal(Tells(f.Deed), f.Deed == 0 ? 0f : 0.8f);
        switch (f.Form)
        {
            case BladeForm.Smooth:
                m.Kit.Add(Ball(r, sides: 16), m.Wrap);
                // Straps around it, and what it does shows where they cross
                for (int i = 0; i < 2 + f.Guard % 2; i++)
                    m.Ring(r, 0.012f, m.Body, default, new Vector3(90, 60 * i, 0));
                foreach (float side in (ReadOnlySpan<float>)[-1f, 1f])
                    m.Kit.Add(Ball(r * 0.34f), glow, new Vector3(0, side * r * 0.86f, 0));
                break;
            case BladeForm.Studded:
                m.Kit.Add(Ball(r * 0.82f, sides: 12), glow);
                for (int i = 0; i < 26; i++)
                {
                    // Spread evenly
                    float y = 1f - 2f * (i + 0.5f) / 26f, flat = Mathf.Sqrt(1f - y * y), turn = i * 2.39996f;
                    var way = new Vector3(Mathf.Cos(turn) * flat, y, Mathf.Sin(turn) * flat);
                    m.Between(way * r * 0.7f, way * r * (1.25f + 0.25f * Share(f.Length)), 0.019f, i % 3 == 0 ? m.Trim : m.Body, 0.002f, 5);
                }
                break;
            case BladeForm.Hollow:
                m.Kit.Add(Ball(r * 0.45f, sides: 10), glow);
                for (int i = 0, bars = 5 + f.Guard % 3; i < bars; i++)
                    m.Ring(r * 1.05f, 0.008f, i % 2 == 0 ? m.Body : m.Trim, default, new Vector3(90, 180f * i / bars, 0));
                m.Ring(r * 1.05f, 0.011f, m.Trim, default, new Vector3(0, 0, 0));
                break;
            default:
                m.Kit.Add(new SphereMesh { Radius = r, Height = r * 1.9f, RadialSegments = 6, Rings = 3 }, m.Body);
                m.Kit.Add(new SphereMesh { Radius = r * 0.92f, Height = r * 2.1f, RadialSegments = 5, Rings = 2 }, m.Trim, degrees: new Vector3(35, 20, 50));
                m.Ring(r * 1.02f, 0.013f, glow, default, new Vector3(0, 0, 12));
                break;
        }
        return m.Kit.Done();
    }

    // --- Flat pieces -------------------------------------------------------------------------

    private static SurfaceTool Begin()
    {
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        return tool;
    }

    private static ArrayMesh Finish(SurfaceTool tool)
    {
        tool.Index();
        return tool.Commit();
    }

    /// <param name="outward">Roughly which way it faces.</param>
    private static void Triangle(SurfaceTool tool, Vector3 a, Vector3 b, Vector3 c, Vector3 outward)
    {
        var normal = (c - a).Cross(b - a);
        if (normal.LengthSquared() < 1e-14f)
            return;
        if (normal.Dot(outward) < 0f)
            (b, c, normal) = (c, b, -normal);
        foreach (var p in (ReadOnlySpan<Vector3>)[a, b, c])
        {
            tool.SetNormal(normal.Normalized());
            tool.SetUV(Vector2.Zero);
            tool.SetTangent(new Plane(1f, 0f, 0f, 1f));
            tool.AddVertex(p);
        }
    }

    private static void Quad(SurfaceTool tool, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward)
    {
        Triangle(tool, a, b, c, outward);
        Triangle(tool, a, c, d, outward);
    }
}
