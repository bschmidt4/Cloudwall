using System.Numerics;

namespace Cloudwall.Shared.World.Towns;

/// <summary>What the things from Blender take up that only newer kinds of places have: how much ground, and what of them is there to bump into.</summary>
public sealed partial class TownPlan
{
    /// <summary>How wide and how deep something is at its foot, and how tall.</summary>
    internal readonly record struct Lump(float X, float Y, float Z, float Wide, float Tall, float Deep, bool Round = false);

    private static Lump Round(float wide, float tall, float y = 0f) => new(0f, y, 0f, wide, tall, wide, true);

    internal static readonly Dictionary<Kit, (Vector2 Half, Lump[] Solid)> Props = new()
    {
        [Kit.Skiff] = (new(1.15f, 3.1f), [new(0f, 0f, 0f, 1.9f, 0.95f, 5.6f)]),
        [Kit.Crane] = (new(1.4f, 4.2f), [new(0f, -0.3f, 0f, 2.2f, 0.7f, 2.2f), new(0f, 0.4f, 0f, 0.8f, 5f, 0.8f), new(0f, 1.8f, 3.7f, 0.8f, 0.75f, 0.8f)]),
        [Kit.Headframe] = (new(1.9f), [new(0f, -0.3f, 0f, 3.2f, 2.8f, 3.2f), new(0f, 2.5f, 0f, 2f, 4f, 2f)]),
        [Kit.Minecart] = (new(0.65f, 0.95f), [new(0f, 0f, 0f, 1.05f, 1.3f, 1.6f)]),
        [Kit.Track] = (new(0.65f, 1.5f), []),
        [Kit.Ore] = (new(1.6f), [new(0f, -0.1f, 0f, 2.3f, 0.6f, 2.3f), new(0f, 0.5f, 0f, 1.3f, 0.5f, 1.3f)]),
        [Kit.Logs] = (new(2.25f, 1.8f), [new(0f, 0f, 0f, 4f, 0.6f, 3f), new(0f, 0.6f, 0f, 4f, 0.5f, 2.3f), new(0f, 1.1f, 0f, 4f, 0.5f, 1.7f)]),
        [Kit.Sawbench] = (new(2.15f, 1.5f), [new(0f, 0f, 0f, 4f, 0.94f, 1.3f), new(-0.9f, 0.94f, 0.35f, 2.8f, 0.52f, 0.54f)]),
        [Kit.Stump] = (new(0.6f), [new(0f, -0.2f, 0f, 0.72f, 0.7f, 0.72f)]),
        [Kit.Vines] = (new(1.5f, 0.35f), [new(0f, 0f, 0f, 3f, 1.8f, 0.3f)]),
        [Kit.Vat] = (new(1.5f, 2.05f), [new(0f, 0f, 0f, 2.5f, 2.9f, 3.4f)]),
        [Kit.Hive] = (new(0.65f), [new(0f, 0f, 0f, 0.95f, 1.4f, 0.95f)]),
        [Kit.Furnace] = (new(2.15f, 3.8f), [new(0f, -0.3f, 0f, 3.4f, 2.9f, 3.4f), new(0f, 2.6f, 0f, 2.5f, 1.8f, 2.5f), new(0f, 0f, 1.7f, 1.5f, 1.5f, 0.9f), new(0f, -0.1f, 2.9f, 0.86f, 0.32f, 1.7f)]),
        [Kit.Smokestack] = (new(1.25f), [new(0f, -0.3f, 0f, 2.2f, 2.2f, 2.2f), new(0f, 1.9f, 0f, 1.5f, 8.7f, 1.5f)]),
        [Kit.Bell] = (new(1.75f, 1.35f), [new(-1.3f, 0f, 0f, 0.3f, 3.4f, 1.5f), new(1.3f, 0f, 0f, 0.3f, 3.4f, 1.5f), new(0f, 1.6f, 0f, 1.4f, 1.6f, 1.4f), new(0f, 3.2f, 0f, 3.4f, 0.9f, 1.6f)]),
        [Kit.Carousel] = (new(3.85f), [Round(7.7f, 0.62f, -0.3f), Round(1.6f, 3.1f, 0.3f), Round(8.2f, 1f, 3.38f)]),
        [Kit.Wheel] = (new(4.95f, 1.6f), [new(0f, 0.35f, 0f, 1f, 0.5f, 0.9f), new(-2.2f, 0f, 0f, 0.7f, 2f, 2.7f), new(2.2f, 0f, 0f, 0.7f, 2f, 2.7f), new(0f, 1.4f, 0f, 3.6f, 0.8f, 2.4f), new(0f, 4.6f, 0f, 1f, 2f, 2.4f)]),
        [Kit.Cage] = (new(1.65f), [new(0f, -0.2f, 0f, 3f, 0.4f, 3f), new(0f, 0.2f, 1.42f, 3f, 2.3f, 0.12f), new(0f, 0.2f, -1.42f, 3f, 2.3f, 0.12f), new(1.42f, 0.2f, 0f, 0.12f, 2.3f, 3f), new(-1.42f, 0.2f, 0f, 0.12f, 2.3f, 3f), new(0f, 2.4f, 0f, 3.1f, 0.16f, 3.1f)]),
        [Kit.Watchtower] = (new(1.75f), [new(0f, -0.3f, 0f, 3f, 5.2f, 3f), new(0f, 6.5f, 0f, 3.4f, 0.9f, 3.2f)]),
        [Kit.Palisade] = (new(1f, 0.3f), [new(0f, -0.4f, 0f, 2.02f, 3.4f, 0.4f)]),
        [Kit.Catapult] = (new(1.35f, 2.45f), [new(0f, 0f, 0f, 2.2f, 1f, 3.6f), new(0f, 1f, 0.5f, 1.7f, 1.3f, 0.6f), new(0f, 1f, -1.6f, 0.7f, 1.2f, 1.4f)]),
        [Kit.Swords] = (new(1.1f, 0.8f), []),
        [Kit.Toadstool] = (new(1.15f, 1.1f), [new(0f, -0.1f, 0f, 0.34f, 1f, 0.34f), new(0f, 0.88f, 0f, 1.2f, 0.7f, 1.2f)]),
        [Kit.Ribs] = (new(3.7f, 1.4f), [new(-3.1f, -0.4f, 0f, 0.7f, 4.6f, 0.7f), new(3.1f, -0.4f, 0f, 0.7f, 4.6f, 0.7f), new(0f, 5.2f, 0f, 5.4f, 1f, 1f)]),
        [Kit.Skull] = (new(2f, 3.2f), [new(0f, 0f, -1.1f, 3f, 3f, 3.2f), new(0f, 0f, 1.5f, 1.9f, 2.1f, 3f)]),
        [Kit.Bone] = (new(1.65f, 0.5f), [new(0f, 0f, 0f, 2.9f, 0.34f, 0.4f)]),
        [Kit.Mug] = (new(1.5f, 1f), [Round(1.9f, 2f), new(1.15f, 0.4f, 0f, 0.6f, 1.3f, 0.3f)]),
        [Kit.Book] = (new(1.05f, 1.5f), [new(0f, 0f, 0f, 2f, 0.58f, 2.9f)]),
        [Kit.Candle] = (new(1.1f), [Round(2.2f, 0.2f), Round(0.9f, 2.1f, 0.2f)]),
        [Kit.Pawn] = (new(0.68f), [Round(1.4f, 0.3f), Round(0.85f, 1.4f, 0.3f)]),
        [Kit.Rook] = (new(0.68f), [Round(1.4f, 0.3f), Round(1f, 1.6f, 0.3f)]),
        [Kit.Knight] = (new(0.68f), [Round(1.4f, 0.3f), Round(0.95f, 1.7f, 0.3f)]),
        [Kit.Bishop] = (new(0.68f), [Round(1.4f, 0.3f), Round(0.8f, 2f, 0.3f)]),
        [Kit.Queen] = (new(0.68f), [Round(1.4f, 0.3f), Round(0.9f, 2.2f, 0.3f)]),
        [Kit.King] = (new(0.68f), [Round(1.4f, 0.3f), Round(0.95f, 2.4f, 0.3f)]),
        [Kit.Block] = (new(0.52f), [new(0f, 0f, 0f, 0.96f, 0.96f, 0.96f)]),
        [Kit.Ball] = (new(0.52f), [Round(1f, 0.95f)]),
        [Kit.Duck] = (new(0.55f, 1f), [new(0f, 0f, 0f, 0.8f, 1.05f, 1.6f), new(0f, 1.05f, 0.42f, 0.6f, 0.5f, 0.6f)]),
        [Kit.Mast] = (new(3.7f, 2.3f), [new(0f, -0.1f, 0f, 6.8f, 0.75f, 0.45f)]),
        [Kit.Bookcase] = (new(1.3f, 0.45f), [new(0f, 0f, 0f, 2.45f, 3.7f, 0.75f)]),
        [Kit.Torii] = (new(2.4f, 0.4f), [new(-1.72f, -0.3f, 0f, 0.55f, 4.6f, 0.55f), new(1.72f, -0.3f, 0f, 0.55f, 4.6f, 0.55f), new(0f, 3.35f, 0f, 4.8f, 1.7f, 0.4f)]),
        [Kit.StoneLamp] = (new(0.55f), [new(0f, -0.2f, 0f, 0.6f, 2.5f, 0.6f)]),
        [Kit.Nest] = (new(2.6f), [Round(4.7f, 0.9f)]),
        [Kit.Egg] = (new(0.55f), [Round(1f, 1.25f)]),
        [Kit.CandyCane] = (new(0.45f), [new(0f, -0.3f, 0f, 0.4f, 3f, 0.4f)]),
        [Kit.Lollipop] = (new(0.65f, 0.3f), [new(0f, -0.2f, 0f, 0.14f, 1.6f, 0.14f), new(0f, 1.35f, 0f, 1.2f, 1.2f, 0.2f)]),
        [Kit.Gumdrop] = (new(0.6f), [Round(1.1f, 0.85f)]),
        [Kit.Cauldron] = (new(1.15f), [Round(2.1f, 1.8f)]),
        [Kit.Flask] = (new(0.98f), [Round(1.95f, 1.8f), Round(0.75f, 0.85f, 1.8f)]),
        [Kit.Gear] = (new(1.55f, 0.35f), [new(0f, 0f, 0f, 2.3f, 3f, 0.4f)]),
        [Kit.Figure] = (new(0.5f), [new(0f, -0.1f, 0f, 0.6f, 1.9f, 0.5f)]),
        [Kit.Menhir] = (new(0.7f, 0.5f), [new(0f, -0.4f, 0f, 1.25f, 4.2f, 0.75f)]),
        [Kit.Crystal] = (new(0.65f), [new(0f, -0.2f, 0f, 0.9f, 1.5f, 0.9f)]),
        [Kit.Blocks] = (new(0.95f, 0.65f), [new(0f, 0f, 0f, 1.7f, 0.76f, 1.1f)]),
        [Kit.Barrel] = (new(0.36f), []),
        [Kit.Crate] = (new(0.78f, 0.38f), []),
        [Kit.Woodpile] = (new(1.05f, 0.5f), []),
        [Kit.Drywall] = (new(1f, 0.25f), [new(0f, -0.2f, 0f, 2f, 1.1f, 0.44f)]),
        [Kit.GardenGate] = (new(1f, 0.2f), [new(-0.82f, -0.2f, 0f, 0.2f, 2.3f, 0.2f), new(0.82f, -0.2f, 0f, 0.2f, 2.3f, 0.2f)]),
        [Kit.Bench] = (new(0.82f, 0.24f), [new(0f, -0.1f, 0.02f, 1.6f, 0.58f, 0.44f), new(0f, 0.48f, -0.19f, 1.6f, 0.46f, 0.1f)]),
        [Kit.Washline] = (new(2.3f, 0.3f), [new(-2.18f, -0.2f, 0f, 0.14f, 2.3f, 0.14f), new(2.18f, -0.2f, 0f, 0.14f, 2.3f, 0.14f)]),
        [Kit.Trough] = (new(0.9f, 0.36f), [new(0f, -0.1f, 0f, 1.74f, 0.65f, 0.62f)]),
        [Kit.Pails] = (new(0.45f, 0.35f), []),
        [Kit.Barrow] = (new(0.42f, 0.95f), [new(0f, 0f, 0f, 0.6f, 0.7f, 1.3f)]),
        [Kit.Sacks] = (new(0.55f, 0.45f), [new(0f, 0f, 0f, 0.95f, 0.5f, 0.7f)]),
        [Kit.Ladder] = (new(0.32f, 0.6f), []),
        [Kit.Trellis] = (new(0.7f, 0.12f), []),
        [Kit.Pots] = (new(0.6f, 0.24f), [new(0f, 0f, 0f, 1.1f, 0.34f, 0.32f)]),
        [Kit.Rainbarrel] = (new(0.4f, 0.4f), [Round(0.74f, 0.9f)]),
        [Kit.Cabbages] = (new(1.05f, 0.55f), [new(0f, -0.1f, 0f, 2.05f, 0.26f, 1.05f)]),
        [Kit.Pumpkins] = (new(0.6f, 0.5f), [new(0f, 0f, 0f, 0.85f, 0.28f, 0.5f)]),
        [Kit.Coop] = (new(1f, 1.3f), [new(0f, -0.1f, 0f, 1.42f, 1.7f, 1f)]),
        [Kit.Kennel] = (new(0.6f, 0.75f), [new(0f, 0f, 0f, 0.82f, 0.8f, 0.95f)]),
        [Kit.Grindstone] = (new(0.45f, 0.45f), [new(0f, 0f, 0f, 0.6f, 0.98f, 0.7f)]),
        [Kit.Easel] = (new(0.6f, 1.15f), [new(0f, 0f, 0f, 0.8f, 1.6f, 0.4f), new(0f, 0f, 0.95f, 0.36f, 0.46f, 0.36f)]),
        [Kit.Fishrack] = (new(1.15f, 0.5f), [new(0f, -0.1f, 0f, 2.1f, 1.8f, 0.5f)]),
        [Kit.Picnic] = (new(1.05f, 0.85f), []),
        [Kit.Cards] = (new(1.1f, 1f), [Round(1f, 0.83f)]),
        [Kit.Keel] = (new(1.95f, 2.95f), [new(0f, -0.1f, 0f, 1.9f, 0.9f, 4.9f), new(-1.7f, 0f, 0.3f, 0.32f, 0.28f, 3.2f)]),
        [Kit.Signpost] = (new(0.4f), [new(0f, -0.3f, 0f, 0.24f, 2.9f, 0.24f)]),
        [Kit.Target] = (new(0.65f, 0.5f), [new(0f, 0f, 0f, 1.15f, 1.7f, 0.35f)]),
        [Kit.Birdbath] = (new(0.48f), [Round(0.85f, 0.92f)]),
        [Kit.Dig] = (new(1.9f, 0.85f), [new(1.25f, 0f, -0.3f, 0.8f, 0.4f, 0.8f)]),
        [Kit.Teaparty] = (new(1.25f, 0.7f), [Round(1.1f, 0.65f), new(-0.92f, 0f, 0f, 0.44f, 0.95f, 0.44f), new(0.92f, 0f, 0f, 0.44f, 0.95f, 0.44f)]),
        [Kit.Kiln] = (new(1.75f, 0.95f), [Round(1.7f, 1.4f), new(1.45f, 0f, 0f, 0.5f, 0.75f, 1.7f)]),
        [Kit.Swing] = (new(1.25f, 0.85f), [new(-1f, -0.2f, 0f, 0.2f, 2.6f, 0.9f), new(1f, -0.2f, 0f, 0.2f, 2.6f, 0.9f)]),
        [Kit.Hopscotch] = (new(1.15f, 1.4f), []),
        [Kit.Shrub] = (new(0.48f), []),
        [Kit.Stove] = (new(0.9f, 0.36f), [new(0f, 0f, 0f, 1.72f, 0.9f, 0.68f)]),
        [Kit.Desk] = (new(0.67f, 0.62f), [new(0f, 0f, 0f, 1.3f, 0.78f, 0.65f)]),
        [Kit.Dining] = (new(1.05f, 1.05f), [Round(1.3f, 0.77f)]),
        [Kit.Drawers] = (new(0.55f, 0.27f), [new(0f, 0f, 0f, 1.05f, 0.92f, 0.5f)]),
        [Kit.Loom] = (new(0.95f, 0.76f), [new(0f, 0f, 0f, 1.4f, 1.4f, 0.85f)]),
        [Kit.Cradle] = (new(0.38f, 0.43f), [new(0f, 0f, 0f, 0.6f, 0.5f, 0.8f)]),
        [Kit.Tub] = (new(0.93f, 0.75f), [new(0f, 0f, 0f, 1.1f, 0.5f, 1.35f)]),
        [Kit.Potted] = (new(0.32f), [Round(0.42f, 0.5f)]),
        [Kit.Armchair] = (new(0.5f, 0.48f), [new(0f, 0f, 0f, 0.9f, 0.5f, 0.85f), new(0f, 0.5f, -0.36f, 0.9f, 0.55f, 0.16f)]),
        [Kit.Armory] = (new(0.86f, 0.22f), [new(0f, 0f, 0f, 1.62f, 1.4f, 0.36f)]),
        [Kit.Tombstone] = (new(0.45f, 0.25f), [new(0f, -0.2f, 0f, 0.75f, 1.35f, 0.25f)]),
    };

    private static Vector2 HalfOf(Kit kit) => Props[kit].Half;

    /// <summary>Puts one of them there. Time leaves them alone, because nothing but the model could show what they were.</summary>
    /// <returns>Whoever goes on from the same place.</returns>
    internal static Mason Set(Mason m, Kit kit, Style style, float size = 1f, bool fine = false)
    {
        m = Whole(m);
        var of = m.Show(kit, style, size: new Vector3(size), fine: fine);
        foreach (var (x, y, z, wide, tall, deep, round) in Props[kit].Solid)
            if (round)
                of.Drum(x * size, y * size, z * size, wide * size, tall * size, Stuff.Stone);
            else
                of.Box(x * size, y * size, z * size, wide * size, tall * size, deep * size, Stuff.Stone);
        return m;
    }

    /// <summary>Puts one at a place, if nothing is there yet.</summary>
    private bool TrySet(Kit kit, Vector2 at, float yaw, float size = 1f, float gap = 0.3f, Style? style = null)
    {
        var plot = new Plot(at, HalfOf(kit) * size, yaw);
        if (!Take(plot, gap))
            return false;
        Set(On(plot), kit, style ?? _style, size);
        return true;
    }

    /// <summary>Puts some of them anywhere, each as large as it likes.</summary>
    private void Strew(Kit kit, int many, float from = 0.2f, float to = 1f, float least = 1f, float most = 1f, float gap = 0.7f, Func<Vector2, float>? faces = null, Func<Style>? style = null)
    {
        for (; many > 0; many--)
        {
            float size = least == most ? least : _dice.Between(least, most);
            var its = style?.Invoke() ?? _style;
            // These lie on the ground as it is.
            _small = 3.4f;
            Scatter(HalfOf(kit) * size, gap, m => Set(m, kit, its, size), 14, from, to, faces);
            _small = _usual;
        }
    }
}
