using System.Numerics;

namespace Cloudwall.Shared.World.Towns;

/// <summary>
/// What was modelled in Blender, by art/kit/kit.py. Each of these is the name of one object there. Whatever has one size is one of these, and
/// what is never the same twice, such as walls, floors and roofs, is worked out around it.
/// </summary>
public enum Kit : byte
{
    None,
    Barrel, Crate, Well, Fountain, Statue, Stall, Fruit, Greens, Jars, Bolts, Haystack, Lamp, Tulip, Daisy, Pole, Banner, Flag, Lampost, Pennant, Gold, Coins, Barricade, Woodpile, Cart, Post, Rail, Scarecrow,
    Leaf, DoorWood, DoorStone, WindowWood, WindowStone, Slit, Shutter, Merlon, Spire, Cornice, Column, Arch, Portcullis, GateLeaf, ChimneyTop, PorchPost, Sign,
    Bed, Table, Shelf, Anvil, Bale, Altar, Pew, Rug, Hearth, Vane,
    TentTop, Campfire, Log, Wagon, Tombstone, Grave, Obelisk, Topiary, Topiary2, Gazebo, Telescope, Orrery, Globe, Dome, Onion, Dormer, FlowerBox, Balcony, Ivy, Oven, Wardrobe,
    Scaffold, Blocks, Spring, Menhir, Beacon, Pumpkin, Snowman, Crystal,
    Skiff, Crane, Headframe, Minecart, Track, Ore, Logs, Sawbench, Stump, Vines, Vat, Hive, Furnace, Smokestack, Bell, Carousel, Wheel, Cage, Watchtower, Palisade, Catapult, Swords, Cap, Toadstool, IceDome,
    Ribs, Skull, Bone, Mug, Book, Candle, Pawn, Rook, Knight, Bishop, Queen, King, Block, Ball, Duck, Hull, Mast, Bookcase, Torii, StoneLamp, Nest, Egg, CandyCane, Lollipop, Gumdrop, Cauldron, Flask, Gear, Clock, Figure,
    GunMount, GunBarrel, BolterMount, BolterArm, Shot, Quiver, Gabion,
    TradeRug, TradePack, TradeTent, TradeNote,
    StandTop, StandDrape, StandLegs, StandBoard, StandPole, StandPoleTop, StandBar, StandArm, StandCloth, StandRoll, StandEdge, StandValance, StandPlate, StandLantern, StandStrap, StandClothPlain, StandClothBands, StandRollPlain,
    Picket, Drywall, Hedgerow, GardenGate, Bench, Washline, Trough, Pails, Barrow, Sacks, Ladder, Trellis, Pots, Rainbarrel, Cabbages, Pumpkins, Coop, Kennel, Grindstone, Easel, Fishrack, Picnic, Cards, Keel, Signpost, Target, Birdbath, Dig, Teaparty, Kiln, Swing, Hopscotch, Shrub, Stove, Desk, Dining, Drawers, Loom, Cradle, Tub, Armory, Painting, Chandelier,
    RugRound, RugStripes, RugFlowers, ShelfBooks, ShelfPlates, ShelfGoods, Potted, Armchair,
}

/// <summary>Which color of a <see cref="Style"/> a part of a model gets. In Blender, a material is called by what it is made of and by one of these, such as "Planks.Wood".</summary>
public enum Paint : byte { White, Wood, Dark, Rock, Pale, Accent, Roof, Wall }

public static class Kits
{
    /// <summary>What a part of a model is made of and its color, for one house. Roofs and walls are of whatever that house has.</summary>
    public static (Stuff Stuff, Vector3 Tint) In(this Style style, Stuff stuff, Paint paint) => paint switch
    {
        Paint.Wood => (stuff, style.Wood), Paint.Dark => (stuff, style.Wood * 0.75f), // Smooth stone would be white in the sun.
        Paint.Rock => (stuff, stuff == Stuff.Plaster ? style.Rock * 0.72f : style.Rock), Paint.Pale => (stuff, Vector3.Lerp(style.Rock, Vector3.One, 0.35f)),
        Paint.Accent => (stuff, style.Accent), Paint.Roof => (style.Roof, style.RoofTint), Paint.Wall => (style.Wall, style.WallTint), _ => (stuff, Vector3.One),
    };
}
