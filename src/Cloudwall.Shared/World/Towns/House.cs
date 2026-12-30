using System.Numerics;

namespace Cloudwall.Shared.World.Towns;

/// <summary>
/// Raises one house the way modellers do it with Houdini or Blender: first plain volumes, then floors, then what each stretch of wall is,
/// such as a window or a door, then the roof, and what is inside last. People can walk into every room and up every flight of stairs.
/// </summary>
public static partial class House
{
    /// <summary>From one floor to the next, how thick floors are, how much the lowest is above the ground, and how far walls reach into it.</summary>
    public const float Storey = 3f, Board = 0.2f, Sill = 0.08f, Deep = 0.7f;
    public const float DoorWide = 1.3f, DoorTall = 2.25f;
    /// <summary>How far a flight of stairs goes, and how wide it is.</summary>
    private const float Run = 3.4f, StairWide = 1.15f;
    private const float Thick = 0.3f;

    /// <summary>What a rule becomes with a seed: how large it is, before anything is built.</summary>
    /// <param name="Across">Its gable faces the street, so what was wide is now deep.</param>
    public sealed record Plan(HouseRule Rule, float Wide, float Deep, int Floors, Top Top, float WingWide, float WingDeep, bool Chimney, bool Jetty, bool Porch, bool Across, bool Mirror)
    {
        /// <summary>Half of the ground that it takes up, with its wing and chimney on both sides, as seen from the street.</summary>
        public Vector2 Half
        {
            get
            {
                float wide = Wide / 2f + MathF.Max(WingWide, Chimney ? 0.8f : 0.1f) + (Jetty ? 0.3f : 0f), deep = Deep / 2f + (Jetty ? 0.45f : 0.2f);
                return Across ? new Vector2(deep, wide) : new Vector2(wide, deep + (Porch ? 1.1f : 0f));
            }
        }
    }

    public static Plan Draw(HouseRule rule, Style style, ref Dice dice)
    {
        bool Often(float chance, ref Dice dice) => dice.Between(0f, 1f) < chance;
        float Round(float v) => MathF.Round(v * 4f) / 4f;
        float wide = Round(dice.Between(rule.Wide.Least, rule.Wide.Most)), deep = Round(dice.Between(rule.Deep.Least, rule.Deep.Most));
        int floors = rule.Floors.Least + dice.Next(rule.Floors.Most - rule.Floors.Least + 1);
        var top = rule.Tops is { } tops ? tops[dice.Next(tops.Length)] : style.FlatRoofs && dice.Next(4) != 0 && rule.Use != Use.Chapel ? Top.Flat : dice.Next(5) == 0 && rule.Use is not (Use.Chapel or Use.Stable) ? Top.Hip : (rule.Use, dice.Next(6)) switch
        {
            (Use.Stable, < 3) or (Use.Home or Use.Tavern or Use.Bakery, 0) => Top.Gambrel, (Use.Home or Use.Tavern or Use.Store or Use.Hall or Use.Study, 1 or 2) when style.Wall is Stuff.Stone or Stuff.Plaster && !style.Framed || rule.Stone => Top.Stepped, _ => Top.Gable,
        };
        bool across = Often(rule.Across, ref dice), wing = Often(rule.Wing, ref dice) && !across;
        bool chimney = Often(rule.Chimney, ref dice), jetty = Often(rule.Jetty, ref dice), porch = Often(rule.Porch, ref dice);
        return new Plan(rule, MathF.Max(wide, floors > 1 || top >= Top.Flat ? 6.2f : 0f), deep, floors, top, wing ? Round(dice.Between(3.2f, 4.6f)) : 0f, Round(MathF.Min(deep - 0.8f, dice.Between(3.6f, 5f))),
            chimney, jetty && floors > 1 && top <= Top.Hip, porch && !across, across, dice.Next(2) == 0 && !across);
    }

    /// <summary>What is taken up on one floor, so that nothing is put there twice.</summary>
    private sealed class Room(float x0, float x1, float z0, float z1, float y, float tall)
    {
        /// <summary>Where a wall has neither a window nor a door, and which way it looks.</summary>
        public readonly List<(float X, float Z, float Yaw)> Blank = [];
        /// <summary>Where a wall has a window.</summary>
        public readonly List<(float X, float Z)> Panes = [];
        public readonly float X0 = x0, X1 = x1, Z0 = z0, Z1 = z1, Y = y, Tall = tall;
        private readonly List<(float X0, float X1, float Z0, float Z1)> _taken = [];
        public void Take(float x0, float x1, float z0, float z1) => _taken.Add((x0, x1, z0, z1));
        public bool Free(float x0, float x1, float z0, float z1) => x0 >= X0 && x1 <= X1 && z0 >= Z0 && z1 <= Z1 && !_taken.Exists(t => x0 < t.X1 && x1 > t.X0 && z0 < t.Z1 && z1 > t.Z0);
    }

    /// <summary>How tall it is without its roof.</summary>
    public static float Tall(Plan plan) => Sill + plan.Floors * Storey;

    /// <param name="spare">Whether there must be more room between furniture, because someone has to get past it to the next stairs.</param>
    public static void Build(Mason site, Plan plan, Style style, bool spare = false)
    {
        if (plan.Rule.Stone)
            style = style.InStone;
        // From here on the long side is always along X, and the street is at +Z or, if it stands across, at +X.
        var m = plan.Across ? site.Within(0f, 0f, 0f, -MathF.PI / 2f) : site;
        var its = site.Its;
        its.Tall = Tall(plan) + (plan.Top <= Top.Stepped ? 1.5f : 0.5f);
        its.Half = plan.Half;
        float w = plan.Wide / 2f, d = plan.Deep / 2f;
        // The wing is where the stairs don't end, and the chimney on the other side.
        float side = plan.Mirror ? -1f : 1f;
        m.Box(0f, -Deep, 0f, plan.Wide + 0.2f, Deep + Sill, plan.Deep + 0.2f, Stuff.Stone, style.Rock);

        var rooms = new List<Room>();
        for (int floor = 0; floor < plan.Floors; floor++)
        {
            float y = Sill + floor * Storey, out1 = plan.Jetty && floor > 0 ? 0.35f : 0f, ww = w + out1, dd = d + out1;
            var room = new Room(-ww + Thick, ww - Thick, -dd + Thick, dd - Thick, y, Storey - Board);
            rooms.Add(room);
            bool stone = style.Wall == Stuff.Plaster && floor == 0 && plan.Floors > 1 && its.Dice.Next(3) == 0;
            if (its.Rich)
                Edges(m, plan, floor, ww, dd, y, stone ? style with { Wall = Stuff.Stone, Framed = false } : style);
            var walls = stone ? style with { Wall = Stuff.Stone, WallTint = style.Rock, Framed = false } : style;
            // In front, on the right, behind and on the left, as seen from the street
            for (int face = 0; face < 4; face++)
            {
                bool longs = face % 2 == 0;
                float half = longs ? ww : dd - Thick;
                float aside = (longs ? dd : ww) - Thick / 2f;
                var wall = m.Within(face switch { 1 => aside, 3 => -aside, _ => 0f }, 0f, face switch { 0 => aside, 2 => -aside, _ => 0f }, face * MathF.PI / 2f);
                bool wing = plan.WingWide > 0f && floor == 0 && (face == 1 && side > 0f || face == 3 && side < 0f);
                bool door = floor == 0 && face == (plan.Across ? 1 : 0);
                // Doors keep out of the way of the stairs, which are along the back.
                float at = longs ? 0f : (wing || door) ? (face == 1 ? -0.45f : 0.45f) : 0f;
                float blind = plan.Chimney && (face == 3 && side > 0f || face == 1 && side < 0f) ? 1.1f : 0f;
                Face(wall, half * 2f, y, walls, its, plan.Rule, wing || door ? at : null, door, blind);
                if (its.Rich && MathF.SinCos(face * MathF.PI / 2f) is var (s1, c1))
                {
                    foreach (float x in _panes ?? [])
                        room.Panes.Add((s1 * (aside - Thick / 2f) + c1 * x, c1 * (aside - Thick / 2f) - s1 * x));
                    foreach (float x in _plain ?? [])
                        room.Blank.Add((s1 * (aside - Thick / 2f) + c1 * x, c1 * (aside - Thick / 2f) - s1 * x, face * MathF.PI / 2f + MathF.PI));
                }
                if (wing || door)
                {
                    // In front of a door there is always room.
                    var (sin, cos) = MathF.SinCos(face * MathF.PI / 2f);
                    float mx = sin * aside + cos * at, mz = cos * aside - sin * at;
                    room.Take(mx - (longs ? 0.9f : 1.5f), mx + (longs ? 0.9f : 1.5f), mz - (longs ? 1.5f : 0.9f), mz + (longs ? 1.5f : 0.9f));
                }
            }
        }

        // Boards instead of bare stone below, where people live
        if (its.Rich && !m.Decays && plan.Rule.Use is Use.Home or Use.Tavern or Use.Hall or Use.Study or Use.Library or Use.Bakery)
            m.Box(0f, Sill - 0.05f, 0f, 2f * (w - Thick) + 0.02f, 0.065f, 2f * (d - Thick) + 0.02f, Stuff.Planks, style.Wood * 0.9f, solid: false);
        // Floors, with stairs that take turns between the back and the front, so that none ends where the next begins.
        bool roofed = plan.Top <= Top.Hip;
        for (int floor = 0; floor < plan.Floors; floor++)
        {
            bool top = floor == plan.Floors - 1;
            if (top && roofed)
                break;
            float out1 = plan.Jetty ? 0.35f : 0f, y = Sill + (floor + 1) * Storey;
            var room = rooms[floor];
            bool back = floor % 2 == 0;
            float x0 = side > 0f ? room.X0 + 0.95f : room.X1 - 0.95f - Run, z0 = back ? room.Z0 : room.Z1 - StairWide;
            var (stuff, tint) = style.Wall is Stuff.Stone or Stuff.Adobe && top ? (style.Wall, style.WallTint) : (Stuff.Planks, style.Wood);
            Floor(m, w + out1, d + out1, y, x0, z0, stuff, tint, side);
            Stairs(m, x0, z0, y - Storey, side, style);
            if (!m.Decays)
                m.Yard.Levels.Add((m.Place(new Vector3(0f, y, 0f)), MathF.Min(w, d)));
            room.Take(x0 - (side > 0f ? 0.95f : 0.1f), x0 + Run + (side > 0f ? 0.1f : 0.95f), z0 - (back ? 0f : 0.15f), z0 + StairWide + (back ? 0.15f : 0f));
            // And the way to its first step
            float foot = side > 0f ? room.X0 : room.X1;
            room.Take(MathF.Min(foot, foot + side * 1.7f), MathF.Max(foot, foot + side * 1.7f), back ? z0 : z0 - 1.1f, z0 + StairWide + (back ? 1.1f : 0f));
            if (!top)
                rooms[floor + 1].Take(x0 - 0.9f, x0 + Run + 0.9f, z0 - 0.9f, z0 + StairWide + 0.9f);
        }

        float reach = plan.Jetty ? 0.35f : 0f, eaves = Sill + plan.Floors * Storey - (roofed ? Board : 0f);
        Roof(m, plan.Top, w + reach, d + reach, eaves, style, its);
        if (its.Rich && plan.Top is Top.Gable or Top.Stepped && !m.Decays)
            Rafters(m, w + reach, d + reach, eaves, style);
        if (plan.WingWide > 0f)
            Wing(m, plan, style, side, rooms);
        if (plan.Chimney)
            Chimney(m, plan, style, side, eaves, rooms[0]);
        if (plan.Porch)
            Porch(m, plan, style);
        if (!m.Decays && plan is { Floors: > 1, Jetty: false, Porch: false, Rule.Use: not (Use.Stable or Use.Store or Use.Barracks or Use.Chapel) } && its.Dice.Next(3) == 0)
            m.Show(Kit.Balcony, style, 0f, Sill + Storey, d).Box(0f, Sill + Storey - 0.16f, d + 0.45f, 2.4f, 0.16f, 0.9f, Stuff.Planks, style.Wood);
        if (!m.Decays && plan.Top is Top.Gable or Top.Stepped && w > 2.9f && style.Pitch > 0.7f && plan.Rule.Use is not (Use.Stable or Use.Chapel) && its.Dice.Next(5) < 2)
        {
            // Windows in the roof, as large as fits below its ridge
            float size = MathF.Min(1f, (d + reach) / 3.3f), out1 = (d + reach) * 0.68f;
            for (int s = -1; s <= 1; s += 2)
                for (int back = 0; back < 2; back++)
                    m.Show(Kit.Dormer, style, s * w * 0.48f, eaves + ((d + reach) - out1) * style.Pitch - 0.05f, back == 0 ? out1 : -out1, back * MathF.PI, new Vector3(size, size, size * 1.3f));
        }
        for (int floor = 0; floor < plan.Floors; floor++)
            Furnish(m, rooms[floor], plan.Rule.Use, floor, style, its, chest: floor == plan.Floors - 1, spare);
        if (plan.Rule.Use == Use.Chapel)
            m.Box(side * -(w - 1f), eaves, 0f, 1.6f, 4.2f, 1.6f, style.Wall, style.WallTint);
        if (plan.Rule.Use == Use.Tavern && !plan.Across)
        {
            m = m.Show(Kit.Sign, style, 1.6f, 2.62f, d + 0.12f);
            m.Box(1.6f, 2.5f, d + 0.75f, 0.1f, 0.1f, 1.1f, Stuff.Timber, style.Wood, solid: false);
            m.Box(1.6f, 1.75f, d + 0.8f, 0.07f, 0.65f, 0.8f, Stuff.Planks, style.Accent, solid: false);
        }
    }

    /// <summary>One stretch of wall between two corners: divides it into equal parts and decides what each of them is.</summary>
    /// <param name="wall">Whoever works on it, with X along it and Z outward.</param>
    /// <param name="door">Where an opening to walk through is, or null.</param>
    /// <param name="leaf">Whether that has a door in it.</param>
    /// <param name="blind">This far from its middle there are no windows.</param>
    private static void Face(Mason wall, float length, float y, Style style, Mason.Job its, HouseRule rule, float? door, bool leaf, float blind)
    {
        const float wide = 0.95f, low = 1f, high = 2.05f;
        const float tall = Storey - Board;
        var gaps = new List<Mason.Gap>();
        bool barn = rule.Use == Use.Stable && leaf;
        float doorWide = barn ? 2f : DoorWide;
        if (door is { } at)
            gaps.Add(new Mason.Gap(at, doorWide, 0f, DoorTall));
        int bays = Math.Max(1, (int)((length - 0.5f) / 1.9f));
        var plain = new List<float>();
        for (int i = 0; i < bays; i++)
        {
            float middle = ((i + 0.5f) / bays - 0.5f) * (length - 0.5f);
            if (door is { } way && MathF.Abs(middle - way) < (doorWide + wide) / 2f + 0.35f || MathF.Abs(middle) < blind)
                continue;
            if (its.Dice.Between(0f, 1f) < rule.Windows)
            {
                bool slit = style.Wall == Stuff.Stone && rule.Use is Use.Barracks or Use.Hall && its.Dice.Next(3) == 0;
                gaps.Add(new Mason.Gap(middle, slit ? 0.4f : wide, slit ? 0.8f : low, high));
            }
            else
                plain.Add(middle);
        }
        wall.Wall(length, y, tall, Thick, style.Wall, style.WallTint, gaps, glazed: true);
        _plain = its.Rich ? plain : null;
        _panes = its.Rich ? [.. gaps.Where(g => g.From > 0f).Select(g => g.At)] : null;
        // Frames, sills and shutters
        const float face = Thick / 2f;
        foreach (var gap in gaps)
        {
            float bottom = y + gap.From, head = y + gap.To, half = gap.Wide / 2f;
            bool isDoor = gap.From == 0f;
            var (frame, tint) = style.Wall is Stuff.Stone or Stuff.Adobe && !isDoor ? (Stuff.Stone, style.Rock * 1.12f) : (Stuff.Timber, style.Wood);
            // A model has all of it, except for the glass of a narrow gap.
            bool stony = frame == Stuff.Stone, narrow = gap.Wide < 0.5f;
            var fit = isDoor ? new Vector3(gap.Wide / DoorWide, 1f, 1f) : narrow ? new Vector3(gap.Wide / 0.4f, (gap.To - gap.From) / 0.8f, 1f) : new Vector3(gap.Wide / 0.95f, (gap.To - gap.From) / 1.05f, 1f);
            var trim = wall.Show(isDoor ? stony ? Kit.DoorStone : Kit.DoorWood : narrow ? Kit.Slit : stony ? Kit.WindowStone : Kit.WindowWood, style, gap.At, bottom, 0f, size: fit);
            trim.Box(gap.At, head, 0f, gap.Wide + 0.3f, 0.14f, Thick + 0.14f, frame, tint, solid: false);
            for (int s = -1; s <= 1; s += 2)
                trim.Box(gap.At + s * (half + 0.05f), bottom, 0f, 0.12f, gap.To - gap.From, Thick + 0.1f, frame, tint, solid: false);
            if (isDoor)
            {
                if (leaf)
                    // Open, against the wall inside
                    for (int s = barn ? -1 : 1; s <= 1; s += 2)
                    {
                        float deep = barn ? 0.95f : DoorWide - 0.06f, off = -face - (barn ? 0.48f : DoorWide / 2f);
                        wall.Show(Kit.Leaf, style, gap.At + s * (half + 0.03f), y + 0.04f, off, size: new Vector3(1f, 1f, deep / 1.24f)).Box(gap.At + s * (half + 0.03f), y + 0.04f, off, 0.07f, DoorTall - 0.1f, deep, Stuff.Planks, style.Accent, solid: false);
                    }
                continue;
            }
            trim.Box(gap.At, bottom - 0.1f, 0.05f, gap.Wide + 0.3f, 0.1f, Thick + 0.2f, frame, tint, solid: false);
            if (!wall.Decays)
                (narrow ? wall : trim).Box(gap.At, bottom, -0.04f, gap.Wide, gap.To - gap.From, 0.03f, Stuff.Glass, new Vector3(0.55f, 0.8f, 1f), solid: false);
            if (narrow)
                continue;
            trim.Box(gap.At, bottom, 0f, 0.05f, gap.To - gap.From, 0.05f, Stuff.Timber, style.Wood, solid: false, fine: true);
            trim.Box(gap.At, bottom + 0.5f, 0f, gap.Wide, 0.05f, 0.05f, Stuff.Timber, style.Wood, solid: false, fine: true);
            if (!wall.Decays && rule.Use is not (Use.Chapel or Use.Stable) && its.Dice.Between(0f, 1f) < style.Blooms)
                wall.Show(Kit.FlowerBox, style, gap.At, bottom - 0.32f, face, size: new Vector3(1.05f, 1f, 1f));
            if (rule.Use != Use.Chapel && its.Dice.Next(4) != 0 && !wall.Decays && !stony)
                for (int s = -1; s <= 1; s += 2)
                    wall.Show(Kit.Shutter, style, gap.At + s * (half + 0.29f), bottom, face + 0.03f, size: new Vector3(0.82f, (gap.To - gap.From) / 1.05f, 1f)).Box(gap.At + s * (half + 0.33f), bottom, face + 0.04f, 0.42f, gap.To - gap.From, 0.06f, Stuff.Planks, style.Accent, solid: false);
        }
        if (its.Rich && !wall.Decays && rule.Use is not (Use.Stable or Use.Store or Use.Smithy))
            Lining(wall, length, y, gaps, style, rule.Use);
        if (its.Rich && y < 1f && !wall.Decays)
            Foot(wall, length, door is { } gate ? (gate, doorWide) : null, blind, gaps, plain, style);
        if (y < 1f && !wall.Decays)
            foreach (float x in plain)
                if (its.Dice.Between(0f, 1f) < style.Vines && !(its.Rich && blind > 0f))
                    wall.Show(Kit.Ivy, style, x, 0f, face + 0.02f, size: new Vector3(its.Dice.Between(0.8f, 1.2f), its.Dice.Between(0.8f, 1.35f), 1f));
        if (!style.Framed)
            return;
        // Timber shows at the corners, along both edges and between the bays, with a brace where nothing else is.
        const float show = face + 0.03f;
        foreach (float edge in (ReadOnlySpan<float>)[0f, tall - 0.2f])
            foreach (var (a, b) in door != null && edge == 0f ? [(-length / 2f, door.Value - doorWide / 2f), (door.Value + doorWide / 2f, length / 2f)] : new[] { (-length / 2f, length / 2f) })
                wall.Box((a + b) / 2f, y + edge, show - 0.03f, b - a, 0.2f, 0.1f, Stuff.Timber, style.Wood, solid: false);
        for (int i = 0; i <= bays; i++)
            if (((float)i / bays - 0.5f) * (length - 0.18f) is var x && !(door is { } free && MathF.Abs(x - free) < doorWide / 2f + 0.15f))
                wall.Box(x, y + 0.2f, show - 0.03f, 0.18f, tall - 0.4f, 0.1f, Stuff.Timber, style.Wood, solid: false);
        foreach (float x in plain)
            wall.Brace(new Vector3(x, y + tall / 2f, show), MathF.Min(2.6f, length / bays * 1.15f), 0.16f, 0.06f, (its.Dice.Next(2) * 2 - 1) * 0.95f, Stuff.Timber, style.Wood);
    }

    /// <summary>A floor with a hole above the stairs that lead to it.</summary>
    private static void Floor(Mason m, float w, float d, float y, float x0, float z0, Stuff stuff, Vector3 tint, float side)
    {
        // Where they begin there is headroom enough.
        float a = side > 0f ? x0 + 0.7f : x0, b = side > 0f ? x0 + Run : x0 + Run - 0.7f, z1 = z0 + StairWide;
        m.Fill(-w, w, y - Board, y, -d, z0, stuff, tint);
        m.Fill(-w, w, y - Board, y, z1, d, stuff, tint);
        m.Fill(-w, a, y - Board, y, z0, z1, stuff, tint);
        m.Fill(b, w, y - Board, y, z0, z1, stuff, tint);
    }

    /// <summary>A flight of stairs along X. People walk on an even slope below the steps.</summary>
    private static void Stairs(Mason m, float x0, float z0, float y, float side, Style style)
    {
        const int steps = 10;
        for (int i = 0; i < steps; i++)
        {
            float x = side > 0f ? x0 + (i + 0.5f) * Run / steps : x0 + Run - (i + 0.5f) * Run / steps;
            m.Box(x, y + (i + 1) * Storey / steps - 0.22f, z0 + StairWide / 2f, Run / steps + 0.03f, 0.16f, StairWide - 0.04f, Stuff.Planks, style.Wood, solid: false, fine: true);
        }
        float angle = MathF.Atan2(Storey, Run), length = MathF.Sqrt(Storey * Storey + Run * Run);
        if (m.Its.Rich && !m.Decays)
            Strings(m.Within(x0 + Run / 2f, y, z0 + StairWide / 2f, -side * MathF.PI / 2f), Run, StairWide, style, 0);
        // The slope goes down toward its own +Z, which is where it begins.
        var ramp = m.Within(x0 + Run / 2f, y, z0 + StairWide / 2f, -side * MathF.PI / 2f);
        ramp.Slope(new Vector3(0f, Storey / 2f, 0f) - new Vector3(0f, MathF.Cos(angle), MathF.Sin(angle)) * 0.1f, StairWide, 0.2f, length, angle, Stuff.Planks, style.Wood, drawn: false);
    }

    /// <summary>How high the ridge is above the eaves.</summary>
    private static float Rise(Top top, float d, float pitch) => top switch { Top.Gambrel => d * 1.16f * pitch, Top.Flat or Top.Battlements => 0f, _ => d * pitch };

    private static void Roof(Mason m, Top top, float w, float d, float y, Style style, Mason.Job its, float left = 0.35f, float right = 0.35f)
    {
        switch (top)
        {
            case Top.Stepped:
            {
                const int steps = 4;
                Roof(m, Top.Gable, w, d, y, style, its, -0.1f, -0.1f);
                float rise = d * style.Pitch, each = (rise + 0.15f) / steps;
                for (int s = -1; s <= 1; s += 2)
                    for (int i = 0; i < steps; i++)
                    {
                        float wide = 2f * d * (1f - (float)i / steps) + 0.25f;
                        m.Box(s * (w - Thick / 2f), y + i * each, 0f, Thick + 0.08f, each + 0.35f, wide, style.Wall, style.WallTint);
                        for (int q = -1; q <= 1; q += 2)
                            m.Box(s * (w - Thick / 2f), y + (i + 1) * each + 0.35f, q * (wide / 2f - d / steps / 2f), Thick + 0.2f, 0.09f, MathF.Min(wide, d / steps + 0.2f), Stuff.Carved, style.Rock, solid: false);
                    }
                break;
            }
            case Top.Gambrel:
            {
                // From the eaves up to the bend, and from there to the ridge
                const float over = 0.35f, thick = 0.18f, bend = 0.62f;
                float high = d * 0.85f * style.Pitch, rise = Rise(top, d, style.Pitch), wide = 2f * w + left + right, middle = (right - left) / 2f;
                foreach (var (z1, y1, z0, y0) in (ReadOnlySpan<(float, float, float, float)>)[(d * bend, high, d, 0f), (0f, rise, d * bend, high)])
                {
                    float angle = MathF.Atan2(y1 - y0, z0 - z1), sin = MathF.Sin(angle), cos = MathF.Cos(angle), length = MathF.Sqrt((y1 - y0) * (y1 - y0) + (z0 - z1) * (z0 - z1)) + over;
                    for (int s = -1; s <= 1; s += 2)
                    {
                        // It reaches past its lower end.
                        Vector3 at = new(middle, y + y1 - sin * length / 2f + cos * thick / 2f, s * (z1 + cos * length / 2f + sin * thick / 2f));
                        m.Slope(at, wide, thick, length, s * angle, style.Roof, style.RoofTint);
                        for (int e = -1; e <= 1; e += 2)
                            m.Slope(at with { X = e * w } - new Vector3(0f, cos, s * sin) * 0.24f, 0.14f, 0.34f, length, s * angle, Stuff.Timber, style.Wood, solid: false);
                    }
                }
                m.Box(middle, y + rise, 0f, wide + 0.04f, 0.24f, 0.36f, Stuff.Timber, style.Wood, solid: false);
                for (int s = -1; s <= 1; s += 2)
                {
                    const int steps = 5;
                    for (int i = 0; i < steps; i++)
                        m.Box(s * (w - Thick / 2f), y + high * i / steps, 0f, Thick, high / steps, 2f * d * (1f - (1f - bend) * (i + 1f) / steps), style.Wall, style.WallTint);
                    m.Gable(s * (w - Thick / 2f), y + high, 0f, 2f * d * bend, rise - high, Thick, style.Wall, style.WallTint, s * MathF.PI / 2f);
                }
                break;
            }
            case Top.Gable:
            {
                const float over = 0.45f;
                float thick = style.Roof == Stuff.Thatch ? 0.34f : 0.18f, angle = MathF.Atan(style.Pitch), rise = d * style.Pitch, length = (d + over) / MathF.Cos(angle);
                float wide = 2f * w + left + right, middle = (right - left) / 2f;
                for (int s = -1; s <= 1; s += 2)
                    m.Slope(new Vector3(middle, y + rise + MathF.Cos(angle) * thick / 2f - MathF.Sin(angle) * length / 2f, s * (MathF.Cos(angle) * length / 2f + MathF.Sin(angle) * thick / 2f)), wide, thick, length, s * angle, style.Roof, style.RoofTint);
                m.Box(middle, y + rise - 0.02f, 0f, wide + 0.04f, thick + 0.12f, 0.36f, style.Roof == Stuff.Thatch ? Stuff.Thatch : Stuff.Timber, style.Roof == Stuff.Thatch ? style.RoofTint * 0.85f : style.Wood, solid: false);
                foreach (int s in (ReadOnlySpan<int>)[-1, 1])
                    m.Gable(s * (w - Thick / 2f), y, 0f, 2f * d, rise, Thick, style.Wall, style.WallTint, s * MathF.PI / 2f);
                // Beams that hold it together
                for (float x = -w + 1.6f; x < w - 1f && !m.Decays; x += 2.2f)
                    m.Box(x, y - 0.05f, 0f, 0.18f, 0.2f, 2f * d - Thick, Stuff.Timber, style.Wood, solid: false, fine: true);
                break;
            }
            case Top.Hip:
                m.Box(0f, y, 0f, 2f * w, 0.15f, 2f * d, Stuff.Planks, style.Wood);
                m.Hip(y + 0.15f, 2f * w + 0.8f, d * style.Pitch * 1.15f, 2f * d + 0.8f, style.Roof, style.RoofTint);
                break;
            default:
            {
                // People can stand on these, so there is a wall around them.
                bool battle = top == Top.Battlements;
                float high = battle ? 0.7f : 0.5f;
                for (int face = 0; face < 4; face++)
                {
                    bool longs = face % 2 == 0;
                    float half = longs ? w : d - 0.3f, aside = (longs ? d : w) - 0.15f;
                    var wall = m.Within(face switch { 1 => aside, 3 => -aside, _ => 0f }, 0f, face switch { 0 => aside, 2 => -aside, _ => 0f }, face * MathF.PI / 2f);
                    wall.Box(0f, y, 0f, half * 2f, high, 0.3f, style.Wall, style.WallTint);
                    if (battle)
                        Merlons(wall, half * 2f, y + high, 0.3f, style);
                }
                if (!battle)
                    // The ends of the beams
                    for (float x = -w + 0.5f; x < w; x += 1.2f)
                        m.Box(x, y - 0.55f, d + 0.12f, 0.16f, 0.16f, 0.3f, Stuff.Timber, style.Wood, solid: false);
                break;
            }
        }
    }

    /// <summary>The teeth on top of a wall.</summary>
    public static void Merlons(Mason wall, float length, float y, float thick, Style style)
    {
        int count = Math.Max(2, (int)MathF.Round(length / 1.7f));
        for (int i = 0; i < count; i++)
            wall.Show(Kit.Merlon, style, ((i + 0.5f) / count - 0.5f) * length, y, 0f, size: new Vector3(1f, 1f, thick / 0.3f)).Box(((i + 0.5f) / count - 0.5f) * length, y, 0f, 0.85f, 0.75f, thick, style.Wall, style.WallTint);
    }

    /// <summary>A lower part beside it, with one more room.</summary>
    private static void Wing(Mason house, Plan plan, Style style, float side, List<Room> rooms)
    {
        float w = plan.WingWide / 2f, d = plan.WingDeep / 2f, z = Math.Min(0.45f, plan.Deep / 2f - d - 0.1f);
        // Its front is turned so that its right side is always the one away from the house.
        float x = side * (plan.Wide / 2f + w);
        var m = house.Within(x, 0f, z);
        m.Box(side * -0.05f, -Deep, 0f, plan.WingWide - 0.12f, Deep + Sill, plan.WingDeep + 0.2f, Stuff.Stone, style.Rock);
        var room = new Room(side > 0f ? -w : -w + Thick, side > 0f ? w - Thick : w, -d + Thick, d - Thick, Sill, Storey - Board);
        for (int face = 0; face < 4; face++)
        {
            if (face == (side > 0f ? 3 : 1))
                continue;
            bool longs = face % 2 == 0;
            float half = longs ? w : d - Thick, aside = (longs ? d : w) - Thick / 2f;
            var wall = m.Within(face switch { 1 => aside, 3 => -aside, _ => 0f }, 0f, face switch { 0 => aside, 2 => -aside, _ => 0f }, face * MathF.PI / 2f);
            Face(wall, half * 2f, Sill, style, house.Its, plan.Rule, null, false, 0f);
        }
        bool flat = plan.Top is Top.Flat or Top.Battlements;
        if (flat)
            m.Box(0f, Sill + Storey - Board, 0f, plan.WingWide, Board, plan.WingDeep, style.Wall, style.WallTint);
        else
            Roof(m, Top.Gable, w, d, Sill + Storey - Board, style with { Pitch = style.Pitch * 0.8f }, house.Its, side > 0f ? -0.02f : 0.35f, side > 0f ? 0.35f : -0.02f);
        room.Take(side > 0f ? -w : w - 1.6f, side > 0f ? -w + 1.6f : w, -d, d);
        Furnish(m, room, plan.Rule.Use == Use.Tavern ? Use.Store : plan.Rule.Use, 1, style, house.Its, chest: false);
    }

    private static void Chimney(Mason m, Plan plan, Style style, float side, float eaves, Room room)
    {
        float w = plan.Wide / 2f, x = -side * (w + 0.28f + (plan.Jetty ? 0.35f : 0f));
        float top = eaves + Rise(plan.Top, plan.Deep / 2f, style.Pitch) + 0.9f;
        m.Box(x, -Deep, 0f, 0.7f, Deep + eaves - 0.6f, 1.5f, Stuff.Stone, style.Rock);
        m.Box(x, eaves - 0.6f, 0f, 0.65f, top - eaves + 0.6f, 0.9f, Stuff.Stone, style.Rock);
        m.Show(Kit.ChimneyTop, style, x, top).Box(x, top, 0f, 0.8f, 0.18f, 1.05f, Stuff.Stone, style.Rock * 0.85f, solid: false);
        // The hearth is on the inside.
        float inner = -side * (w - Thick);
        if (m.Decays || !room.Free(MathF.Min(inner, inner + side * 0.55f) , MathF.Max(inner, inner + side * 0.55f), -0.9f, 0.9f))
            return;
        m = m.Show(Kit.Hearth, style, inner, Sill, 0f, side * MathF.PI / 2f, fine: true);
        for (int s = -1; s <= 1; s += 2)
            m.Box(inner + side * 0.25f, Sill, s * 0.7f, 0.5f, 1.1f, 0.3f, Stuff.Stone, style.Rock);
        m.Box(inner + side * 0.25f, Sill + 1.1f, 0f, 0.55f, 0.3f, 1.8f, Stuff.Stone, style.Rock);
        m.Box(inner + side * 0.22f, Sill, 0f, 0.35f, 0.16f, 0.9f, Stuff.Glow, solid: false, fine: true);
        room.Take(MathF.Min(inner, inner + side * 1.3f), MathF.Max(inner, inner + side * 1.3f), -1f, 1f);
    }

    /// <summary>A roof over the door, on two posts.</summary>
    private static void Porch(Mason m, Plan plan, Style style)
    {
        float z = plan.Deep / 2f, wide = MathF.Min(plan.Wide - 0.6f, plan.Rule.Use == Use.Smithy ? 9f : 3.2f), angle = 0.3f, length = 1.5f;
        m.Slope(new Vector3(0f, 2.62f, z + 0.72f), wide, 0.12f, length, angle, style.Roof, style.RoofTint);
        for (int s = -1; s <= 1; s += 2)
            m.Show(Kit.PorchPost, style, s * (wide / 2f - 0.15f), 0f, z + 1.25f).Box(s * (wide / 2f - 0.15f), -0.2f, z + 1.25f, 0.16f, 2.6f, 0.16f, Stuff.Timber, style.Wood);
    }

    // --- What is inside ---------------------------------------------------------------------------

    private static void Furnish(Mason m, Room room, Use use, int floor, Style style, Mason.Job its, bool chest, bool spare = false)
    {
        // Against one of the four walls, wherever there is room. In front stays free as well.
        void Against(float wide, float deep, Action<Mason> build, float before = 0.5f, bool tall = false)
        {
            if (spare)
                before = MathF.Max(before, its.Rich ? 0.8f : 1f);
            for (int tries = 0; tries < (its.Rich ? 60 : 10); tries++)
            {
                int face = its.Dice.Next(4);
                bool longs = face % 2 == 0;
                float length = longs ? room.X1 - room.X0 : room.Z1 - room.Z0;
                float at = its.Dice.Between(0f, 1f), off = MathF.Round((at - 0.5f) * MathF.Max(0f, length - wide - 0.1f) * 8f) / 8f;
                float mx = (room.X0 + room.X1) / 2f, mz = (room.Z0 + room.Z1) / 2f;
                var (cx, cz) = face switch { 0 => (mx + off, room.Z0 + deep / 2f), 1 => (room.X0 + deep / 2f, mz + off), 2 => (mx + off, room.Z1 - deep / 2f), _ => (room.X1 - deep / 2f, mz + off) };
                var (hx, hz) = longs ? (wide / 2f, deep / 2f) : (deep / 2f, wide / 2f);
                var (bx, bz) = face switch { 0 => (0f, before), 1 => (before, 0f), 2 => (0f, -before), _ => (-before, 0f) };
                if (!room.Free(cx - hx + MathF.Min(0f, bx) + 0.01f, cx + hx + MathF.Max(0f, bx) - 0.01f, cz - hz + MathF.Min(0f, bz) + 0.01f, cz + hz + MathF.Max(0f, bz) - 0.01f))
                    continue;
                // Nobody puts a cupboard before a window.
                if (tall && its.Rich && room.Panes.Exists(p => MathF.Abs(p.X - cx) < hx + (longs ? 0.42f : 0.2f) && MathF.Abs(p.Z - cz) < hz + (longs ? 0.2f : 0.42f)))
                    continue;
                room.Take(cx - hx + MathF.Min(0f, bx), cx + hx + MathF.Max(0f, bx), cz - hz + MathF.Min(0f, bz), cz + hz + MathF.Max(0f, bz));
                // Its back is at -Z.
                build(m.Within(cx, room.Y, cz, face * MathF.PI / 2f));
                return;
            }
        }
        if (chest && !m.Decays || chest && floor == 0)
            Against(1.2f, 0.75f, at => m.Yard.Nooks.Add(new ChestSpot(at.Place(Vector3.Zero), at.Facing)), 0.9f);
        if (m.Decays)
            return;
        var (wood, accent) = (style.Wood, style.Accent);
        void Bed() => Against(1.05f, 2.1f, at =>
        {
            at = at.Show(Kit.Bed, style, fine: true);
            at.Box(0f, 0f, 0f, 1f, 0.4f, 2f, Stuff.Planks, wood, fine: true);
            at.Box(0f, 0.4f, 0.15f, 0.9f, 0.14f, 1.6f, Stuff.Canvas, accent, solid: false, fine: true);
            at.Box(0f, 0.4f, -0.8f, 0.7f, 0.18f, 0.35f, Stuff.Canvas, solid: false, fine: true);
        });
        void Table() => Against(1.7f, 1.7f, at =>
        {
            at = at.Show(Kit.Table, style, fine: true);
            at.Box(0f, 0.7f, 0f, 1.5f, 0.1f, 0.8f, Stuff.Planks, wood, fine: true);
            at.Box(0f, 0f, 0f, 1.1f, 0.7f, 0.12f, Stuff.Timber, wood, fine: true);
            for (int s = -1; s <= 1; s += 2)
                at.Box(0f, 0f, s * 0.68f, 1.3f, 0.42f, 0.28f, Stuff.Planks, wood, solid: false, fine: true);
            at.Drum(0.3f, 0.8f, 0.1f, 0.14f, 0.2f, Stuff.Tiles, solid: false, fine: true);
        }, 0.3f);
        void Shelf() => Against(1.3f, 0.45f, at =>
        {
            at = at.Show(its.Rich ? ShelfFor(use, ref its.Dice) : Kit.Shelf, style, fine: true);
            for (int s = -1; s <= 1; s += 2)
                at.Box(s * 0.6f, 0f, 0f, 0.08f, 1.9f, 0.4f, Stuff.Planks, wood, solid: false, fine: true);
            for (int i = 0; i < 4; i++)
                at.Box(0f, 0.15f + i * 0.55f, 0f, 1.15f, 0.06f, 0.4f, Stuff.Planks, wood, solid: false, fine: true);
            for (int i = 0; i < 6; i++)
                at.Box(-0.42f + i % 3 * 0.4f, 0.76f + i / 3 * 0.55f, 0f, 0.2f, 0.16f + 0.04f * (i * 5 % 4), 0.2f, i % 2 == 0 ? Stuff.Tiles : Stuff.Canvas, i % 2 == 0 ? Vector3.One : accent, solid: false, fine: true);
            at.Box(0f, 0f, 0f, 1.28f, 1.9f, 0.4f, Stuff.Planks, drawn: false);
        }, tall: true);
        void Barrels(int count) => Against(0.75f * count, 0.75f, at =>
        {
            for (int i = 0; i < count; i++)
                Goods.Barrel(at, (i - (count - 1) / 2f) * 0.75f, 0f, style);
        });
        void Crates() => Against(1.5f, 0.85f, at => Goods.Crates(at, style, its.Dice.Next(2) == 0));
        void Rug()
        {
            float x = (room.X0 + room.X1) / 2f, z = (room.Z0 + room.Z1) / 2f;
            float wide = MathF.Min(2.6f, room.X1 - room.X0 - 1f), deep = MathF.Min(1.6f, room.Z1 - room.Z0 - 1f);
            float y = room.Y + (its.Rich ? 0.012f : 0f);
            m.Show(its.Rich ? Rugs[its.Dice.Next(Rugs.Length)] : Kit.Rug, style, x, y, z, size: new Vector3(wide / 2.6f, 1f, deep / 1.6f), fine: true).Box(x, y, z, wide, 0.03f, deep, Stuff.Canvas, accent, solid: false, fine: true);
        }
        void Globe() => Against(0.7f, 0.7f, at => at.Show(Kit.Globe, style, fine: true).Box(0f, 0f, 0f, 0.55f, 1.2f, 0.55f, Stuff.Planks, wood, fine: true));
        void Wardrobe() => Against(1.3f, 0.6f, at => at.Show(Kit.Wardrobe, style, fine: true).Box(0f, 0f, 0f, 1.2f, 2f, 0.52f, Stuff.Planks, wood, fine: true), 0.7f, tall: true);
        if (its.Rich)
        {
            Settle(m, room, use, floor, style, its, (wide, deep, build, before) => Against(wide, deep, build, before), Bed, Table, Shelf, Barrels, Crates, Rug, Globe, Wardrobe);
            Fill(room, use, floor, style, its, (kit, before, tall) => Against(TownPlan.Props[kit].Half.X * 2f, TownPlan.Props[kit].Half.Y * 2f, at => TownPlan.Set(at, kit, style, fine: true), before, tall));
            return;
        }
        switch (use)
        {
            case Use.Library:
                Rug();
                Table();
                Globe();
                for (int i = 0; i < 7; i++)
                    Shelf();
                break;
            case Use.Bakery when floor == 0:
                Against(1.9f, 1.2f, at => at.Within(0f, 0f, -0.6f).Show(Kit.Oven, style, fine: true).Box(0f, 0f, 0.55f, 1.8f, 1.7f, 1.1f, Stuff.Stone, style.Rock, fine: true), 0.8f);
                Table();
                Barrels(2);
                Shelf();
                break;
            case Use.Study:
                Rug();
                Table();
                Shelf();
                Shelf();
                Globe();
                if (floor > 0)
                    Bed();
                break;
            case Use.Tavern when floor == 0:
                Barrels(3);
                for (int i = 0; i < 3; i++)
                    Table();
                Shelf();
                break;
            case Use.Store:
                Crates();
                Barrels(2);
                Crates();
                Shelf();
                break;
            case Use.Smithy:
                Against(1f, 0.8f, at =>
                {
                    at = at.Show(Kit.Anvil, style, fine: true);
                    at.Box(0f, 0f, 0f, 0.4f, 0.55f, 0.4f, Stuff.Timber, wood);
                    at.Box(0f, 0.55f, 0f, 0.9f, 0.25f, 0.35f, Stuff.Iron);
                }, 0.7f);
                Shelf();
                Crates();
                break;
            case Use.Stable:
                for (int i = 0; i < 3; i++)
                    Against(1.6f, 1.2f, at => at.Show(Kit.Bale, style, fine: true).Box(0f, 0f, 0f, 1.5f, 0.9f, 1.1f, Stuff.Straw));
                Barrels(1);
                break;
            case Use.Barracks:
                for (int i = 0; i < (floor == 0 ? 3 : 4); i++)
                    Bed();
                Shelf();
                Table();
                break;
            case Use.Chapel:
                float end = room.X0 + 1f;
                if (room.Free(end - 0.5f, end + 0.5f, -1.1f, 1.1f))
                {
                    m.Show(Kit.Altar, style, end, room.Y, fine: true).Box(end, room.Y, 0f, 0.9f, 1f, 2f, Stuff.Carved, fine: true);
                    room.Take(end - 0.6f, end + 1.2f, -1.2f, 1.2f);
                }
                for (float x = room.X0 + 3f; x < room.X1 - 2.4f; x += 1.3f)
                    for (int s = -1; s <= 1; s += 2)
                        if (room.Free(x - 0.2f, x + 0.2f, MathF.Min(s * 0.8f, s * 2.3f), MathF.Max(s * 0.8f, s * 2.3f)))
                            m.Show(Kit.Pew, style, x, room.Y, s * 1.55f, fine: true).Box(x, room.Y, s * 1.55f, 0.35f, 0.42f, 1.4f, Stuff.Planks, wood, fine: true);
                break;
            case Use.Hall:
                Rug();
                Table();
                if (floor == 0)
                    Table();
                else
                    Bed();
                Shelf();
                Shelf();
                break;
            default:
                Rug();
                if (floor == 0)
                {
                    Table();
                    Shelf();
                    Barrels(1);
                }
                else
                    Shelf();
                Bed();
                if (floor > 0)
                    Bed();
                if (its.Dice.Next(2) == 0)
                    Wardrobe();
                break;
        }
    }
}
