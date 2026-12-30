using System.Numerics;

namespace Cloudwall.Shared.World.Towns;

/// <summary>What newer houses have more of: stones at their corners, rafters below the eaves, and rooms in which someone lives.</summary>
public static partial class House
{
    /// <summary>The places without a window of the wall that was built last, for whoever built it.</summary>
    [ThreadStatic] private static List<float>? _plain;
    /// <summary>And those with one.</summary>
    [ThreadStatic] private static List<float>? _panes;

    private static readonly Kit[] Rugs = [Kit.Rug, Kit.RugRound, Kit.RugStripes, Kit.RugFlowers];

    /// <summary>What stands on a shelf, which depends on who has it.</summary>
    private static Kit ShelfFor(Use use, ref Dice dice) => use switch
    {
        Use.Library or Use.Study => dice.Next(5) == 0 ? Kit.Shelf : Kit.ShelfBooks,
        Use.Tavern or Use.Bakery => dice.Next(3) == 0 ? Kit.ShelfGoods : Kit.ShelfPlates,
        Use.Store or Use.Smithy or Use.Stable or Use.Barracks => Kit.ShelfGoods,
        _ => dice.Next(4) switch { 0 => Kit.Shelf, 1 => Kit.ShelfBooks, 2 => Kit.ShelfGoods, _ => Kit.ShelfPlates },
    };

    /// <summary>Small things along the walls of a large room, until it no longer looks as if someone had just moved in.</summary>
    private static void Fill(Room room, Use use, int floor, Style style, Mason.Job its, Action<Kit, float, bool> put)
    {
        Kit[] small = use switch
        {
            Use.Store => [Kit.Sacks, Kit.Pails, Kit.Barrow],
            Use.Stable => [Kit.Pails, Kit.Sacks, Kit.Trough],
            Use.Smithy or Use.Barracks => [Kit.Pails, Kit.Bench, Kit.Sacks],
            Use.Chapel => [Kit.Potted, Kit.Potted],
            Use.Tavern or Use.Bakery => [Kit.Bench, Kit.Potted, Kit.Sacks],
            _ => [Kit.Armchair, Kit.Potted, Kit.Bench, Kit.Drawers, Kit.Armchair],
        };
        float size = (room.X1 - room.X0) * (room.Z1 - room.Z0);
        int first = its.Dice.Next(small.Length);
        for (int i = 0; i < Math.Clamp((int)((size - 14f) / 7f), 0, 6); i++)
            put(small[(first + i) % small.Length], 0.55f, small[(first + i) % small.Length] == Kit.Drawers);
    }

    /// <summary>Stones at the corners of one floor, a course of them above it, and beams that carry what reaches out over the street.</summary>
    private static void Edges(Mason m, Plan plan, int floor, float w, float d, float y, Style style)
    {
        if (m.Decays)
            return;
        bool timber = style.Framed || style.Wall is Stuff.Planks;
        if (!timber)
        {
            var tint = style.Wall == Stuff.Stone ? style.Rock * 1.12f : style.Rock * 0.95f;
            const int many = 6;
            for (int i = 0; i < many; i++)
                for (int k = 0; k < 4; k++)
                    if ((k % 2 * 2 - 1, k / 2 * 2 - 1) is var (sx, sz) && (i % 2 == 0 ? (0.56f, 0.34f) : (0.34f, 0.56f)) is var (wide, deep))
                        m.Box(sx * (w + 0.05f - wide / 2f), y + i * Storey / many, sz * (d + 0.05f - deep / 2f), wide, Storey / many - 0.03f, deep, Stuff.Carved, tint * (i * 3 % 4 == 0 ? 0.93f : 1f), solid: false);
        }
        if (floor > 0 && !plan.Jetty && !timber)
            for (int s = -1; s <= 1; s += 2)
            {
                m.Box(0f, y - 0.14f, s * (d + 0.03f), 2f * w + 0.14f, 0.16f, 0.12f, Stuff.Carved, style.Rock, solid: false);
                m.Box(s * (w + 0.03f), y - 0.14f, 0f, 0.12f, 0.16f, 2f * d, Stuff.Carved, style.Rock, solid: false);
            }
        if (floor == 1 && plan.Jetty)
            // The ends of the beams that it lies on
            for (int s = -1; s <= 1; s += 2)
                for (float x = -w + 0.6f; x <= w - 0.5f; x += (2f * w - 1.2f) / MathF.Max(2f, MathF.Round(w)))
                    m.Box(x, y - 0.42f, s * (d - 0.16f), 0.16f, 0.24f, 0.36f, Stuff.Timber, style.Wood, solid: false);
    }

    /// <summary>The ends of the rafters, which show below the eaves.</summary>
    private static void Rafters(Mason m, float w, float d, float y, Style style)
    {
        float angle = MathF.Atan(style.Pitch), each = 2f * w / MathF.Round(2f * w / 0.85f);
        for (float x = -w + each / 2f; x < w; x += each)
            for (int s = -1; s <= 1; s += 2)
                m.Slope(new Vector3(x, y - 0.17f * style.Pitch - 0.09f, s * (d + 0.17f)), 0.1f, 0.13f, 0.5f, s * angle, Stuff.Timber, style.Wood * 0.9f, solid: false);
    }

    /// <summary>A course of stones along the foot of a wall, and what is known of the ground before it.</summary>
    private static void Foot(Mason wall, float length, (float At, float Wide)? door, float blind, List<Mason.Gap> gaps, List<float> plain, Style style)
    {
        const float face = Thick / 2f;
        foreach (var (a, b) in door is { } way ? [(-length / 2f, way.At - way.Wide / 2f - 0.16f), (way.At + way.Wide / 2f + 0.16f, length / 2f)] : new[] { (-length / 2f, length / 2f) })
            if (b - a > 0.2f)
                wall.Box((a + b) / 2f, 0f, face + 0.02f, b - a, 0.44f, 0.12f, Stuff.Stone, style.Rock * 0.94f, solid: false);
        void Side(float x, bool window)
        {
            float room = length / 2f - MathF.Abs(x) + 0.15f;
            if (door is { } at)
                room = MathF.Min(room, MathF.Abs(x - at.At) - at.Wide / 2f - 0.2f);
            if (blind > 0f)
                room = MathF.Min(room, MathF.Abs(x) - 0.78f);
            wall.Yard.Sides.Add((wall.Place(new Vector3(x, 0f, face)), wall.Facing, room, window));
        }
        foreach (var gap in gaps)
            if (gap.From > 0f)
                Side(gap.At, true);
        foreach (float x in plain)
            Side(x, false);
    }

    /// <summary>The boards on both sides of a flight of stairs that carry its steps, and a rail. The stairs go down toward +Z.</summary>
    /// <param name="open">On which side the rail is, or 0 for none.</param>
    internal static void Strings(Mason m, float run, float wide, Style style, int open)
    {
        if (m.Decays)
            return;
        float angle = MathF.Atan2(Storey, run), length = MathF.Sqrt(Storey * Storey + run * run) - 0.2f;
        for (int s = -1; s <= 1; s += 2)
            m.Slope(new Vector3(s * (wide / 2f - 0.05f), Storey / 2f - 0.14f, 0f), 0.08f, 0.3f, length, angle, Stuff.Timber, style.Wood * 0.9f, solid: false, fine: true);
        if (open == 0)
            return;
        m.Slope(new Vector3(open * (wide / 2f - 0.04f), Storey / 2f + 0.85f, 0f), 0.07f, 0.08f, length, angle, Stuff.Timber, style.Wood, solid: false, fine: true);
        for (int i = 0; i < 4; i++)
            if ((i + 0.5f) / 4f is var t)
                m.Box(open * (wide / 2f - 0.04f), Storey * (1f - t) - 0.05f, (t - 0.5f) * run, 0.06f, 0.9f, 0.06f, Stuff.Timber, style.Wood, solid: false, fine: true);
    }

    /// <summary>Plaster on the inside of a wall, with boards along its foot and a rail above them.</summary>
    private static void Lining(Mason wall, float length, float y, List<Mason.Gap> gaps, Style style, Use use)
    {
        const float inside = -Thick / 2f - 0.011f, tall = Storey - Board;
        // Light, and a little of the color of the house
        var tint = Vector3.Lerp(new Vector3(1.12f, 1.05f, 0.92f), style.Accent, 0.12f);
        float boards = use is Use.Tavern or Use.Hall or Use.Library or Use.Study ? 0.95f : 0.16f;
        float from = -length / 2f;
        void Fill(float a, float b, float y0, float y1)
        {
            if (b - a < 0.02f)
                return;
            float split = MathF.Min(y1, boards);
            if (split > y0)
                wall.Fill(a, b, y + y0, y + split, inside - 0.012f, inside + 0.01f, Stuff.Planks, style.Wood, solid: false, fine: true);
            if (y1 > split)
                wall.Fill(a, b, y + MathF.Max(split, y0), y + y1, inside - 0.004f, inside + 0.01f, Stuff.Plaster, tint, solid: false, fine: true);
            if (split > y0 && split == boards)
                wall.Fill(a, b, y + boards, y + boards + 0.05f, inside - 0.03f, inside + 0.01f, Stuff.Timber, style.Wood, solid: false, fine: true);
        }
        foreach (var gap in gaps.OrderBy(g => g.At))
        {
            float a = gap.At - gap.Wide / 2f, b = gap.At + gap.Wide / 2f;
            Fill(from, a, 0f, tall);
            Fill(a, b, 0f, gap.From);
            Fill(a, b, gap.To, tall);
            from = b;
        }
        Fill(from, length / 2f, 0f, tall);
    }

    /// <summary>
    /// Furnishes a room for whoever lives there. What matters most comes first, because whatever finds no room is left out. Each home belongs to
    /// someone: a weaver, a family with a baby, someone who writes.
    /// </summary>
    private static void Settle(Mason m, Room room, Use use, int floor, Style style, Mason.Job its, Action<float, float, Action<Mason>, float> against, Action bed, Action table, Action shelf, Action<int> barrels, Action crates, Action rug, Action globe, Action wardrobe)
    {
        void Put(Kit kit, float before = 0.7f, float off = 0f)
        {
            var half = TownPlan.Props[kit].Half;
            against(half.X * 2f, half.Y * 2f, at => TownPlan.Set(at.Within(0f, 0f, off), kit, style, fine: true), before);
        }
        // With room to walk around it
        bool Middle(Kit kit, float around = 0.65f)
        {
            var half = TownPlan.Props[kit].Half;
            for (int i = 0; i < 12; i++)
            {
                float x = float.Lerp(room.X0 + half.X, room.X1 - half.X, its.Dice.Between(0.2f, 0.8f)), z = float.Lerp(room.Z0 + half.Y, room.Z1 - half.Y, its.Dice.Between(0.2f, 0.8f));
                if (!room.Free(x - half.X - around, x + half.X + around, z - half.Y - around, z + half.Y + around))
                    continue;
                room.Take(x - half.X, x + half.X, z - half.Y, z + half.Y);
                TownPlan.Set(m.Within(x, room.Y, z, its.Dice.Between(0f, MathF.Tau)), kit, style, fine: true);
                return true;
            }
            return false;
        }
        // Goods that were put down in the middle, as there was no room left at the walls: crates back to back, with sacks or barrels at their ends
        void Heap()
        {
            for (int i = 0; i < 14; i++)
            {
                bool turned = its.Dice.Next(2) == 0;
                var (hx, hz) = turned ? (0.8f, 1.35f) : (1.35f, 0.8f);
                float x = float.Lerp(room.X0 + hx, room.X1 - hx, its.Dice.Between(0.1f, 0.9f)), z = float.Lerp(room.Z0 + hz, room.Z1 - hz, its.Dice.Between(0.1f, 0.9f));
                if (!room.Free(x - hx - 0.7f, x + hx + 0.7f, z - hz - 0.7f, z + hz + 0.7f))
                    continue;
                room.Take(x - hx, x + hx, z - hz, z + hz);
                var at = m.Within(x, room.Y, z, turned ? MathF.PI / 2f : 0f);
                Goods.Crates(at.Within(-0.45f, 0f, -0.38f), style, its.Dice.Next(3) > 0);
                Goods.Crates(at.Within(-0.45f, 0f, 0.38f, MathF.PI), style, its.Dice.Next(2) == 0);
                if (its.Dice.Next(2) == 0)
                    TownPlan.Set(at.Within(0.85f, 0f, 0f, MathF.PI / 2f), Kit.Sacks, style, fine: true);
                else
                    for (int s = -1; s <= 1; s += 2)
                        Goods.Barrel(at, 0.8f, s * 0.36f, style);
                return;
            }
        }
        void Desk() => Put(Kit.Desk, 0.6f, -0.28f);
        void Loom() => Put(Kit.Loom, 0.6f, -0.35f);
        void Light()
        {
            float x = (room.X0 + room.X1) / 2f, z = (room.Z0 + room.Z1) / 2f;
            if (room.Free(x - 0.5f, x + 0.5f, z - 0.3f, z + 0.3f) || use is Use.Tavern or Use.Hall)
                m.Show(Kit.Chandelier, style, x, room.Y + room.Tall, z, fine: true);
        }
        void Pictures(int many)
        {
            foreach (var (x, z, yaw) in room.Blank)
            {
                var (sin, cos) = MathF.SinCos(yaw);
                // Not behind something tall, or a flight of stairs
                if (many == 0 || !room.Free(MathF.Min(x + sin * 0.05f, x + sin * 0.3f) - 0.2f * MathF.Abs(cos), MathF.Max(x + sin * 0.05f, x + sin * 0.3f) + 0.2f * MathF.Abs(cos), MathF.Min(z + cos * 0.05f, z + cos * 0.3f) - 0.2f * MathF.Abs(sin), MathF.Max(z + cos * 0.05f, z + cos * 0.3f) + 0.2f * MathF.Abs(sin)))
                    continue;
                m.Show(Kit.Painting, style, x + sin * 0.03f, room.Y + 1.62f, z + cos * 0.03f, yaw, fine: true);
                many--;
            }
        }
        switch (use)
        {
            case Use.Library:
                Desk();
                rug();
                globe();
                for (int i = 0; i < 7; i++)
                    shelf();
                Pictures(1);
                Light();
                break;
            case Use.Study:
                Desk();
                rug();
                shelf();
                shelf();
                if (floor > 0)
                {
                    bed();
                    Put(Kit.Drawers);
                }
                else
                    globe();
                Pictures(2);
                break;
            case Use.Bakery when floor == 0:
                against(1.9f, 1.2f, at => at.Within(0f, 0f, -0.6f).Show(Kit.Oven, style, fine: true).Box(0f, 0f, 0.55f, 1.8f, 1.7f, 1.1f, Stuff.Stone, style.Rock, fine: true), 0.8f);
                Put(Kit.Sacks);
                table();
                shelf();
                Put(Kit.Pails, 0.4f);
                break;
            case Use.Tavern when floor == 0:
                Put(Kit.Stove);
                Middle(Kit.Dining);
                Middle(Kit.Dining, 0.45f);
                barrels(3);
                table();
                shelf();
                Pictures(2);
                Light();
                break;
            case Use.Tavern:
                // Rooms for guests
                bed();
                bed();
                Put(Kit.Tub);
                bed();
                Put(Kit.Drawers);
                Pictures(1);
                break;
            case Use.Store:
                Put(Kit.Sacks);
                crates();
                barrels(2);
                shelf();
                Put(Kit.Ladder, 0.4f, 0.1f);
                Heap();
                Heap();
                crates();
                Put(Kit.Sacks);
                shelf();
                shelf();
                break;
            case Use.Smithy:
                against(1f, 0.8f, at =>
                {
                    at = at.Show(Kit.Anvil, style, fine: true);
                    at.Box(0f, 0f, 0f, 0.4f, 0.55f, 0.4f, Stuff.Timber, style.Wood);
                    at.Box(0f, 0.55f, 0f, 0.9f, 0.25f, 0.35f, Stuff.Iron);
                }, 0.7f);
                Put(Kit.Armory);
                Put(Kit.Grindstone);
                Put(Kit.Pails, 0.4f);
                shelf();
                break;
            case Use.Stable:
                for (int i = 0; i < 2; i++)
                    against(1.6f, 1.2f, at => at.Show(Kit.Bale, style, fine: true).Box(0f, 0f, 0f, 1.5f, 0.9f, 1.1f, Stuff.Straw), 0.6f);
                Put(Kit.Trough);
                Put(Kit.Barrow);
                Put(Kit.Sacks);
                Put(Kit.Pails, 0.4f);
                break;
            case Use.Barracks:
                Put(Kit.Armory);
                for (int i = 0; i < 3; i++)
                    bed();
                if (floor == 0)
                    table();
                shelf();
                break;
            case Use.Chapel:
                Benches(m, room, style);
                Light();
                break;
            case Use.Hall:
                rug();
                if (floor == 0)
                {
                    Middle(Kit.Dining);
                    Put(Kit.Armory);
                    shelf();
                    table();
                    Put(Kit.Drawers);
                }
                else
                {
                    bed();
                    Desk();
                    wardrobe();
                    Put(floor % 2 == 1 ? Kit.Tub : Kit.Cradle);
                    Put(Kit.Drawers);
                    shelf();
                }
                Pictures(3);
                Light();
                break;
            default:
                int who = its.Dice.Next(5);
                if (floor == 0)
                {
                    Put(Kit.Stove);
                    if (!Middle(Kit.Dining))
                        table();
                    rug();
                    if (its.Tall < Storey + 2f)
                        // All of it in one room
                        bed();
                    if (who == 0)
                        Loom();
                    shelf();
                    Put(Kit.Pails, 0.3f);
                }
                else
                {
                    rug();
                    bed();
                    if (who == 1)
                        Put(Kit.Cradle, 0.5f);
                    else if (who == 2)
                        Desk();
                    else
                        bed();
                    Put(Kit.Drawers);
                    wardrobe();
                    if (who > 2)
                        Put(Kit.Tub);
                }
                Pictures(2);
                break;
        }
    }

    /// <summary>An altar at the end of a chapel, and benches before it.</summary>
    private static void Benches(Mason m, Room room, Style style)
    {
        float end = room.X0 + 1f;
        if (room.Free(end - 0.5f, end + 0.5f, -1.1f, 1.1f))
        {
            m.Show(Kit.Altar, style, end, room.Y, fine: true).Box(end, room.Y, 0f, 0.9f, 1f, 2f, Stuff.Carved, fine: true);
            room.Take(end - 0.6f, end + 1.2f, -1.2f, 1.2f);
        }
        for (float x = room.X0 + 3f; x < room.X1 - 2.4f; x += 1.3f)
            for (int s = -1; s <= 1; s += 2)
                if (room.Free(x - 0.2f, x + 0.2f, MathF.Min(s * 0.8f, s * 2.3f), MathF.Max(s * 0.8f, s * 2.3f)))
                    m.Show(Kit.Pew, style, x, room.Y, s * 1.55f, fine: true).Box(x, room.Y, s * 1.55f, 0.35f, 0.42f, 1.4f, Stuff.Planks, style.Wood, fine: true);
    }
}
