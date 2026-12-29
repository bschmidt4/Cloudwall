using System.Numerics;

namespace Cloudwall.Shared.World.Towns;

/// <summary>Round and many-sided towers with rooms above each other: those of castles, mills and huts.</summary>
public static class Tower
{
    private const float Thick = 0.45f, Run = 3.2f, StairWide = 1.15f, StairNear = 0.5f;
    /// <summary>With less than this from the middle to a side there is no room for stairs inside.</summary>
    public const float LeastForStairs = 3.3f;

    /// <summary>An opening to walk through.</summary>
    /// <param name="Side">Which side, going around from +Z toward +X.</param>
    public readonly record struct Way(int Side, int Floor);

    /// <param name="reach">How far each side is from the middle.</param>
    /// <param name="slimmer">How much less that is with each floor.</param>
    /// <param name="stairs">Whether people can go up. The floors must be wide enough for that.</param>
    /// <param name="pointed">Whether it has a roof, instead of battlements.</param>
    public static void Build(Mason m, int sides, float reach, int floors, IReadOnlyList<Way> ways, Style style, bool stairs, bool pointed, float slimmer = 0f, bool chest = false, bool lone = true)
    {
        var its = m.Its;
        if (lone)
            (its.Tall, its.Half) = (House.Sill + floors * House.Storey + 1f, new Vector2(reach));
        stairs &= reach - slimmer * (floors - 1) >= LeastForStairs;
        for (int floor = 0; floor < floors; floor++)
        {
            float r = reach - slimmer * floor, y = House.Sill + floor * House.Storey, half = r * MathF.Tan(MathF.PI / sides), tall = House.Storey;
            for (int side = 0; side < sides; side++)
            {
                float a = side * MathF.Tau / sides;
                (float sin, float cos) = MathF.SinCos(a);
                var wall = m.Within(sin * (r - Thick / 2f), 0f, cos * (r - Thick / 2f), a);
                bool way = ways.Contains(new Way(side, floor));
                var gaps = new List<Mason.Gap>();
                if (way)
                    gaps.Add(new Mason.Gap(0f, House.DoorWide, 0f, House.DoorTall));
                else if (half > 0.8f && its.Dice.Next(floor == 0 ? 6 : 3) == 0)
                    gaps.Add(new Mason.Gap(0f, 0.35f, 0.9f, 2.1f));
                wall.Wall(half * 2f, y - (floor == 0 ? House.Deep : 0f), tall + (floor == 0 ? House.Deep : 0f), Thick, style.Wall, style.WallTint,
                    floor > 0 ? gaps : [.. gaps.Select(g => g with { From = g.From + House.Deep, To = g.To + House.Deep })]);
                if (!way && gaps.Count > 0 && !wall.Decays)
                    wall.Show(Kit.Slit, style, 0f, y + 0.9f, 0f, size: new Vector3(0.9f, 1.5f, 1.15f));
                if (way)
                    wall.Show(Kit.DoorStone, style, 0f, y, 0f, size: new Vector3(1f, 1f, 1.15f)).Box(0f, y + House.DoorTall, 0f, House.DoorWide + 0.3f, 0.16f, Thick + 0.14f, Stuff.Stone, style.Rock * 1.15f, solid: false);
            }
            // The floor of this storey, with a hole above the stairs that lead here
            Disc(m, sides, r, y, floor == 0 || !stairs ? 0 : floor % 2 == 1 ? -1 : 1, floor == 0 ? House.Deep : House.Board, floor == 0 ? Stuff.Stone : Stuff.Planks, floor == 0 ? style.Rock : style.Wood);
            bool up = stairs && (floor < floors - 1 || !pointed);
            if (its.Rich && stairs && !m.Decays)
                Furnish(m, r, y, floor, up, side => ways.Contains(new Way(side, floor)), sides, style);
            if (!up)
                continue;
            Climb(m, y, floor % 2 == 0 ? -1 : 1, style);
            if (!m.Decays)
                m.Yard.Levels.Add((m.Place(new Vector3(0f, y + House.Storey, 0f)), r - Thick));
        }
        float top = House.Sill + floors * House.Storey, last = reach - slimmer * (floors - 1);
        if (chest)
            // Opposite of where the stairs arrive, or on the ground if they are no longer there
            m.Yard.Nooks.Add(new ChestSpot(m.Place(new Vector3(-(last - Thick - 0.4f), m.Decays ? House.Sill : top - House.Storey, 0f)), m.Facing + MathF.PI / 2f));
        float eaves = (last + 0.35f) / 2.32f;
        if (!m.Decays && style.Wall != Stuff.Planks)
            m.Show(Kit.Cornice, style, 0f, top - (pointed ? 0.6f : 0.95f), 0f, size: new Vector3(eaves, 1f, eaves));
        if (pointed)
        {
            Disc(m, sides, last, top, 0, House.Board, Stuff.Planks, style.Wood);
            if (style.Crown == Kit.Beacon)
            {
                float broad = (last + 0.2f) / 1.65f;
                m.Show(Kit.Beacon, style, 0f, top, 0f, size: new Vector3(broad, 1.4f, broad)).Drum(0f, top, 0f, (last + 0.2f) * 2f, 6f, Stuff.Carved, style.Rock);
                m.Yard.Fires.Add((m.Place(new Vector3(0f, top + 3f, 0f)), 45f));
                return;
            }
            if (style.Crown is Kit.Cap or Kit.IceDome)
            {
                float broad = (last + 0.45f) / 4f;
                m.Show(style.Crown, style, 0f, top - 0.1f, 0f, size: new Vector3(broad)).Drum(0f, top, 0f, (last + 0.4f) * 2f, last * 0.95f, style.Roof, style.RoofTint, cone: true);
                return;
            }
            m.Show(style.Crown, style, 0f, top, 0f, size: new Vector3((last + 0.55f) / 4f, last * (1.1f + style.Pitch) / 8f, (last + 0.55f) / 4f)).Drum(0f, top, 0f, (last + 0.55f) * 2f, last * (1.1f + style.Pitch), style.Roof, style.RoofTint, cone: true);
            Goods.Flag(m, 0f, top + last * (1.1f + style.Pitch), 0f, style);
            return;
        }
        Disc(m, sides, last, top, stairs ? floors % 2 == 1 ? -1 : 1 : 0, House.Board, style.Wall, style.WallTint);
        float wide = (last + 0.25f) * MathF.Tan(MathF.PI / sides) * 2f;
        for (int side = 0; side < sides; side++)
        {
            float a = side * MathF.Tau / sides;
            var wall = m.Within(MathF.Sin(a) * (last + 0.05f), 0f, MathF.Cos(a) * (last + 0.05f), a);
            wall.Box(0f, top - 0.35f, 0f, wide, 1f, 0.4f, style.Wall, style.WallTint);
            for (int s = -1; s <= 1; s += 2)
                wall.Show(Kit.Merlon, style, s * wide / 4f, top + 0.65f, 0f, size: new Vector3(wide * 0.28f / 0.85f, 0.93f, 1.33f)).Box(s * wide / 4f, top + 0.65f, 0f, wide * 0.28f, 0.7f, 0.4f, style.Wall, style.WallTint);
        }
    }

    /// <summary>Things for whoever keeps watch or studies there, against the walls beside the stairs.</summary>
    private static void Furnish(Mason m, float reach, float y, int floor, bool up, Func<int, bool> open, int sides, Style style)
    {
        for (int s = -1; s <= 1; s += 2)
        {
            if (open(s > 0 ? 0 : sides / 2))
                continue;
            // Where no flight of stairs ends or begins there is room for a bed.
            bool stairs = floor > 0 && (floor % 2 == 1 ? -1 : 1) == s || up && (floor % 2 == 0 ? -1 : 1) == s;
            var kit = !stairs ? Kit.Bed : m.Its.Dice.Next(5) switch { 0 => Kit.Drawers, 1 => Kit.Armory, 2 => Kit.Bench, _ => Kit.Shelf };
            float deep = kit switch { Kit.Bed => 0.53f, Kit.Shelf => 0.23f, _ => TownPlan.Props[kit].Half.Y }, z = s * (reach - Thick - deep - 0.03f);
            var at = m.Within(0f, y, z, s > 0 ? MathF.PI : 0f);
            switch (kit)
            {
                case Kit.Bed: at.Within(0f, 0f, 0f, MathF.PI / 2f).Show(Kit.Bed, style, fine: true).Box(0f, 0f, 0f, 1f, 0.45f, 2f, Stuff.Planks, fine: true); break;
                case Kit.Shelf: at.Show(Kit.Shelf, style, fine: true).Box(0f, 0f, 0f, 1.28f, 1.9f, 0.4f, Stuff.Planks, fine: true); break;
                default: TownPlan.Set(at, kit, style, fine: true); break;
            }
        }
        for (int s = -1; s <= 1; s += 2)
        {
            // On that half where no stairs are, things stand in the corners as well.
            if (floor > 0 && (floor % 2 == 1 ? -1 : 1) == s || up && (floor % 2 == 0 ? -1 : 1) == s)
                continue;
            for (int k = 1; k < sides; k++)
            {
                (float sin, float cos) = MathF.SinCos(k * MathF.Tau / sides);
                if (cos * s is < 0.4f or > 0.95f || open(k))
                    continue;
                var kit = m.Its.Dice.Next(6) switch { 0 or 1 => Kit.Potted, 2 => Kit.Sacks, 3 => Kit.Pails, 4 => Kit.Armchair, _ => Kit.Barrel };
                float far = reach - Thick - (kit == Kit.Barrel ? 0.36f : TownPlan.Props[kit].Half.Y) - 0.04f;
                var at = m.Within(sin * far, y, cos * far, k * MathF.Tau / sides + MathF.PI);
                if (kit == Kit.Barrel)
                    Goods.Barrel(at, 0f, 0f, style);
                else
                    TownPlan.Set(at, kit, style, fine: true);
            }
            if (up)
                m.Show(Kit.RugRound, style, 0f, y + 0.012f, s * 0.9f, size: new Vector3(0.62f, 1f, 0.9f), fine: true);
        }
        if (!up)
            m.Show(Kit.Rug, style, 0f, y, 0f, size: new Vector3(0.7f, 1f, 0.6f), fine: true);
    }

    /// <summary>A round floor made of boards that lie side by side.</summary>
    /// <param name="hole">On which side stairs come up through it, or 0.</param>
    private static void Disc(Mason m, int sides, float reach, float y, int hole, float thick, Stuff stuff, Vector3 tint)
    {
        // Hidden in the walls
        reach -= 0.06f;
        var edges = new List<float> { 0f };
        foreach (float z in new[] { StairNear, StairNear + StairWide }.Where(z => z < reach - 0.4f))
            edges.Add(z);
        int more = (int)MathF.Ceiling((reach - edges[^1]) / 0.55f);
        for (float from = edges[^1], i = 1; i <= more; i++)
            edges.Add(from + (reach - from) * i / more);
        // How wide it is there
        float Half(float z)
        {
            float least = reach * 2f;
            for (int i = 0; i < sides; i++)
                if (MathF.Sin(i * MathF.Tau / sides) is > 0.01f and var sin)
                    least = MathF.Min(least, (reach - z * MathF.Cos(i * MathF.Tau / sides)) / sin);
            return least;
        }
        for (int s = -1; s <= 1; s += 2)
            for (int i = 1; i < edges.Count; i++)
            {
                float a = MathF.Min(s * edges[i - 1], s * edges[i]), b = MathF.Max(s * edges[i - 1], s * edges[i]), half = MathF.Min(Half(a), Half(b)) - 0.02f;
                if (hole == s && MathF.Abs(edges[i - 1] - StairNear) < 0.01f)
                {
                    m.Fill(-half, -Run / 2f + 0.6f, y - thick, y, a, b, stuff, tint);
                    m.Fill(Run / 2f, half, y - thick, y, a, b, stuff, tint);
                }
                else
                    m.Fill(-half, half, y - thick, y, a, b, stuff, tint);
            }
    }

    /// <summary>Stairs from one floor to the next, on one side of the middle.</summary>
    private static void Climb(Mason m, float y, int on, Style style)
    {
        const int steps = 10;
        float z = on * (StairNear + StairWide / 2f);
        for (int i = 0; i < steps; i++)
            m.Box(-Run / 2f + (i + 0.5f) * Run / steps, y + (i + 1) * House.Storey / steps - 0.22f, z, Run / steps + 0.03f, 0.16f, StairWide - 0.04f, Stuff.Planks, style.Wood, solid: false, fine: true);
        float angle = MathF.Atan2(House.Storey, Run), length = MathF.Sqrt(House.Storey * House.Storey + Run * Run);
        if (m.Its.Rich)
            House.Strings(m.Within(0f, y, z, -MathF.PI / 2f), Run, StairWide, style, -on);
        m.Within(0f, y, z, -MathF.PI / 2f).Slope(new Vector3(0f, House.Storey / 2f, 0f) - new Vector3(0f, MathF.Cos(angle), MathF.Sin(angle)) * 0.1f, StairWide, 0.2f, length, angle, Stuff.Planks, drawn: false);
    }

    /// <summary>A windmill: a tower that gets slimmer, and sails that the client turns.</summary>
    public static void Mill(Mason m, Style style)
    {
        float reach = m.Its.Dice.Between(4f, 4.6f);
        int floors = 3 + m.Its.Dice.Next(2);
        Build(m, 8, reach, floors, [new Way(0, 0)], style, stairs: true, pointed: true, slimmer: 0.2f, chest: true);
        if (m.Decays)
            return;
        float high = House.Sill + floors * House.Storey - 0.3f, front = reach - 0.2f * (floors - 1);
        m.Box(0f, high - 0.15f, front + 0.4f, 0.35f, 0.35f, 1.2f, Stuff.Timber, style.Wood, solid: false);
        m.Yard.Sails.Add((m.Place(new Vector3(0f, high, front + 0.95f)), m.Facing, MathF.Min(6.8f, high - 1.8f), style.Accent));
    }
}
