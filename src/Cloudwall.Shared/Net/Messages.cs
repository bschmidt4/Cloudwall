using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Shared.Net;

public enum MessageType : byte
{
    // Client to server
    Hello = 1,
    Input = 2,
    Dig = 3,
    PlaceCellar = 4,
    /// <summary>Offer to exchange names with someone, or accept their offer.</summary>
    Greet = 5,
    /// <summary>Jump to a place. Refused unless the server allows test shortcuts.</summary>
    Teleport = 6,
    /// <summary>Drop a loose log nearby. Refused unless the server allows test shortcuts.</summary>
    DropLog = 7,
    /// <summary>Move things between two slots of the pack.</summary>
    MoveItem = 8,
    DropItem = 9,
    PickUp = 10,
    /// <summary>Create items. Refused unless the server allows test shortcuts.</summary>
    GiveItem = 11,
    /// <summary>Choose which slot of the pack is in hand.</summary>
    Hold = 12,
    /// <summary>Pick up a branch or stone that has always lain there.</summary>
    Gather = 13,
    /// <summary>Take a log or something else large onto the shoulder.</summary>
    Lift = 14,
    /// <summary>Let go of whatever is on the shoulder, or of the cart.</summary>
    PutDown = 15,
    /// <summary>Take hold of a cart's shafts.</summary>
    Pull = 16,
    /// <summary>Put what is on the shoulder into a cart.</summary>
    LoadCart = 17,
    /// <summary>Take something out of a cart onto the shoulder.</summary>
    UnloadCart = 18,
    /// <summary>Create a cart. Refused unless the server allows test shortcuts.</summary>
    MakeCart = 19,
    /// <summary>Start making something.</summary>
    Craft = 20,
    /// <summary>Start repairing something in the pack.</summary>
    Repair = 21,
    StopMaking = 22,
    /// <summary>Build what is on the shoulder.</summary>
    Place = 23,
    TakeDown = 24,
    /// <summary>Open or close a door, or open a chest.</summary>
    UsePiece = 25,
    MoveInChest = 26,
    CloseChest = 27,
    /// <summary>Choose whether someone may build here and open doors.</summary>
    Allow = 28,
    /// <summary>Take a workbench onto the shoulder, or a campfire apart.</summary>
    TakeBench = 29,
    /// <summary>Drink from water nearby.</summary>
    Drink = 30,
    /// <summary>Move the time of day on. Refused unless the server allows test shortcuts.</summary>
    SkipTime = 31,
    /// <summary>Eat something from the pack.</summary>
    Eat = 32,
    /// <summary>Put wood from the pack on a fire.</summary>
    AddFuel = 33,
    /// <summary>Put a pot, or something into the pot, on a fire, or take something off.</summary>
    Cook = 34,
    /// <summary>Throw out a fishing line.</summary>
    Cast = 35,
    /// <summary>Pull the fishing line in.</summary>
    Reel = 36,
    /// <summary>Put something from the pack in the ground.</summary>
    Plant = 37,
    /// <summary>Harvest what someone planted, or pull it up early.</summary>
    Harvest = 38,
    /// <summary>Change the weather around the player. Refused unless the server allows test shortcuts.</summary>
    ChangeSky = 39,
    /// <summary>Repair a built piece with the hammer in hand.</summary>
    Mend = 40,
    /// <summary>Ask how worn a built piece is.</summary>
    Inspect = 41,
    /// <summary>Go through the pockets of someone who is asleep.</summary>
    Rob = 42,
    /// <summary>Puts an animal in front of the player. Refused unless the server allows test shortcuts.</summary>
    Summon = 43,
    /// <summary>Touch a stone of an island's puzzle, or read a tablet.</summary>
    Touch = 44,
    /// <summary>Take in an essence from a slot of the pack.</summary>
    Absorb = 45,
    /// <summary>A piece of what the player says. May be lost.</summary>
    Voice = 46,
    /// <summary>Not hear someone any more, or hear them again.</summary>
    Mute = 47,
    /// <summary>Found, join or leave a clan, or say who else may be in it.</summary>
    Clan = 48,
    /// <summary>Set down a charge from a slot of the pack and light it.</summary>
    SetCharge = 49,
    /// <summary>Load the gun in hand.</summary>
    LoadGun = 50,
    /// <summary>Load a cannon, or fire it.</summary>
    UseCannon = 51,

    /// <summary>Get on a tame horse or into a boat.</summary>
    Mount = 52,
    /// <summary>Get into a boat that someone rows.</summary>
    Board = 53,
    /// <summary>Feed the food in hand to an animal.</summary>
    Feed = 54,
    /// <summary>Talk to a trader.</summary>
    Talk = 55,
    /// <summary>Get hold of a wild animal that flies past.</summary>
    Grab = 57,
    /// <summary>Tie up the ship that they steer, or untie it.</summary>
    TieShip = 58,
    /// <summary>Load a cannon that is built on a ship, or fire it.</summary>
    UseShipCannon = 59,
    /// <summary>Answers a challenge: that they know the password, and that the key is theirs.</summary>
    Prove = 60,
    /// <summary>Something that only admins may do: an <see cref="AdminWish"/>, a name, a text, and a number of hours.</summary>
    Admin = 61,
    /// <summary>Fly freely through everything: whether to, and where they are. Refused unless the server allows test shortcuts.</summary>
    Soar = 62,
    /// <summary>Something that is not part of playing: a <see cref="TellKind"/>, and what goes with that.</summary>
    Tell = 63,

    // Server to client
    Welcome = 64,
    EntitiesEnter = 65,
    EntitiesLeave = 66,
    Snapshot = 67,
    Frames = 68,
    Hit = 69,
    Ground = 70,
    Cellars = 71,
    /// <summary>Someone offers to exchange names.</summary>
    Greeting = 72,
    /// <summary>Both agreed, so here is their name.</summary>
    Met = 73,
    Died = 74,
    ObjectsEnter = 75,
    ObjectsLeave = 76,
    /// <summary>Where moving objects are now. May be lost.</summary>
    ObjectsMove = 77,
    /// <summary>Objects that stopped, and exactly where.</summary>
    ObjectsRest = 78,
    /// <summary>The items and rules this server uses. Comes before Welcome.</summary>
    GameData = 79,
    /// <summary>Everything in the player's own pack.</summary>
    Pack = 80,
    /// <summary>Which trees, boulders, finds and plants are gone from some tiles.</summary>
    PropsGone = 81,
    /// <summary>Someone hit a tree, boulder, trunk or log with the right tool.</summary>
    Struck = 82,
    /// <summary>What someone nearby, or the player, has in their hand on their shoulder, head and body.</summary>
    Held = 83,
    /// <summary>The player's own tool wore out.</summary>
    ToolBroke = 84,
    /// <summary>What is in a cart now.</summary>
    Cargo = 85,
    /// <summary>What the player is making now, or why that stopped.</summary>
    Making = 86,
    /// <summary>Every kind of item the player has ever held, and every dish they have cooked.</summary>
    Known = 87,
    /// <summary>A building that came into range, or more of its pieces.</summary>
    BuildingEnter = 88,
    BuildingLeave = 89,
    PieceBuilt = 90,
    PiecesGone = 91,
    /// <summary>A door was opened or closed.</summary>
    PieceOpen = 92,
    /// <summary>Why something could not be built, taken down or used.</summary>
    Refused = 93,
    /// <summary>What is in the chest the player has open, or that it closed.</summary>
    Chest = 94,
    /// <summary>Everyone the player has met, and who of them may build.</summary>
    People = 95,
    /// <summary>What time of day it was at some tick.</summary>
    DayTime = 96,
    /// <summary>The player's own health and needs.</summary>
    Vitals = 97,
    /// <summary>How long a fire will burn now.</summary>
    Fire = 98,
    /// <summary>Animals that came into range, and what each is doing.</summary>
    CreaturesEnter = 99,
    /// <summary>Animals that are out of range, or one that was killed.</summary>
    CreaturesLeave = 100,
    /// <summary>An animal nearby goes somewhere else, or stops.</summary>
    CreatureGo = 101,
    /// <summary>Someone hit an animal.</summary>
    CreatureHurt = 102,
    /// <summary>A blow that everyone near can see: a <see cref="BlowNews"/>.</summary>
    Blow = 190,
    /// <summary>What someone nearby, or the player, does with their fishing line.</summary>
    Fishing = 103,
    /// <summary>The player pulled something out of the water.</summary>
    Caught = 104,
    /// <summary>What grows in some places now, or that nothing does any more.</summary>
    Crops = 105,
    /// <summary>Tiles whose crops the player will hear nothing more about.</summary>
    CropsLeave = 106,
    /// <summary>What the sky over each region is changing from and to, and since when.</summary>
    Skies = 107,
    /// <summary>How worn a built piece is, and what it takes to repair it.</summary>
    Condition = 108,
    /// <summary>What was dug around a cellar, and how much stone is left in the walls there.</summary>
    Rock = 109,
    /// <summary>The player was hurt: by what, how much, and from which direction.</summary>
    Hurt = 110,
    /// <summary>Someone shot an arrow: its id, who did it and with which of their inputs, and its flight.</summary>
    ArrowFlies = 111,
    /// <summary>When an arrow in the air ended, and how.</summary>
    ArrowEnds = 112,
    /// <summary>Which bed the player wakes up in, or 0 for none, and for how many more seconds it can't be used.</summary>
    Bed = 113,
    /// <summary>What became of the player while they were away.</summary>
    Slept = 114,
    /// <summary>What was picked on an island.</summary>
    IslandGone = 115,
    /// <summary>How the stones of an island's puzzle stand.</summary>
    IslandPuzzle = 116,
    /// <summary>What the player read on a tablet.</summary>
    Tablet = 117,
    /// <summary>How many essences of each kind the player has taken in.</summary>
    Powers = 118,
    /// <summary>Pieces of what people nearby say. May be lost.</summary>
    Heard = 119,
    /// <summary>Whether the player hears someone.</summary>
    Muted = 120,
    /// <summary>Which clan the player is in, and who else.</summary>
    ClanIs = 121,
    /// <summary>Someone asks the player to join their clan.</summary>
    Invited = 122,
    /// <summary>Why something about a clan didn't work.</summary>
    ClanRefused = 123,
    /// <summary>Something built was damaged: by whom or 0 for a blast, how worn it is now, and whether it is tougher because its owners are away.</summary>
    PieceStruck = 124,
    /// <summary>Someone lit a charge: where, and how many ticks until it goes off.</summary>
    ChargeSet = 125,
    /// <summary>A charge went off.</summary>
    Blast = 126,
    /// <summary>A gun or cannon was fired somewhere. Says nothing about who did.</summary>
    Shot = 127,
    /// <summary>Someone nearby used a staff.</summary>
    SpellCast = 128,
    /// <summary>A ward stands somewhere, and for how long.</summary>
    WardRaised = 129,
    /// <summary>How much a ward can still take, or 0 once it is gone before its time.</summary>
    WardStruck = 130,
    /// <summary>Lightning or a glowing rock is about to come down: which, where and at which tick.</summary>
    Strike = 131,
    /// <summary>An animal ate out of the player's hand: which, how often so far, and how often it takes.</summary>
    Fed = 132,
    /// <summary>What the player was promised coins for.</summary>
    Jobs = 134,
    /// <summary>How a deal went, or why there was none, and for how many coins.</summary>
    Dealt = 135,
    /// <summary>What goes on near someone. See <see cref="Items.Happening"/>.</summary>
    Happenings = 136,
    /// <summary>One of those is over, and how.</summary>
    HappeningOver = 137,
    /// <summary>Where the hook of someone's rope holds on, or that it doesn't any more.</summary>
    Rope = 138,
    /// <summary>What fire or water the player carries in their hands, and until when.</summary>
    Carries = 139,
    /// <summary>What only whoever stands on a plate of an island is told.</summary>
    Whisper = 140,
    /// <summary>All the wild animals that fly. See <see cref="Sim.WildFlyer"/>.</summary>
    Flyers = 141,
    /// <summary>What happened between the player and one of them: a <see cref="Sim.FlyerNews"/>, which one, and a number.</summary>
    FlyerNews = 142,
    /// <summary>A ship is near enough to be seen: its number, that of its building, whether it is the player's, what it does, and its pieces.</summary>
    ShipEnter = 143,
    /// <summary>The player no longer hears of a ship, because it is far away or no more.</summary>
    ShipLeave = 144,
    /// <summary>What ships are about to do, each with its number, up to the end. Sent more than once, because any may be lost. See <see cref="Sim.ShipLeg"/>.</summary>
    ShipLegs = 145,
    /// <summary>How a ship is doing: its number, and a <see cref="Sim.ShipState"/>.</summary>
    ShipState = 146,
    /// <summary>Who may build on a ship has changed: its number, and whether the player may.</summary>
    ShipIsMine = 147,
    /// <summary>Where the ships of the player and their clan are. See <see cref="Sim.ShipSpot"/>.</summary>
    ShipSpots = 148,
    /// <summary>What sky pirates do that concerns the player: a <see cref="Sim.PirateNews"/>, and the number of their ship, or 0.</summary>
    PirateNews = 149,
    /// <summary>Something new to prove oneself with. Has a salt too if there is a password.</summary>
    Challenge = 150,
    /// <summary>What the window of an admin shows. See <see cref="Net.AdminSight"/>.</summary>
    AdminSight = 151,
    /// <summary>A line of text for this player alone, such as why something did not happen.</summary>
    Notice = 152,
    /// <summary>Something that an admin tells everyone.</summary>
    Announcement = 153,
    /// <summary>Whom the player watches unseen now, and their name. 0 for nobody.</summary>
    Watching = 154,
    /// <summary>Whether the player flies freely now. For testing only.</summary>
    Soaring = 155,
    /// <summary>Every place where a tool went into a tree, boulder, trunk or log. None if it is whole again.</summary>
    Scars = 156,
    /// <summary>Squares of grass that caught fire, or that rain put out. See <see cref="Sim.Wildfire"/>.</summary>
    Fires = 157,
    /// <summary>An arrow flew through flames and burns from now on.</summary>
    ArrowLit = 158,
    /// <summary>The world is full: which place in line they have, and how many wait.</summary>
    InQueue = 159,
    /// <summary>A bolt with a rope, or what became of it. See <see cref="Sim.ShipRope"/>.</summary>
    ShipRope = 160,
    /// <summary>A tame flying animal goes somewhere by itself. See <see cref="Sim.TameFlight"/>.</summary>
    TameFlight = 161,
    /// <summary>One of the player's charms did something: its place on the belt.</summary>
    CharmWoke = 162,
    /// <summary>What someone's power does at a place: which deed, whose, where, how far it reaches, when it begins and how long it stays.</summary>
    DeedSeen = 163,
    /// <summary>One of those ended early.</summary>
    DeedOver = 164,
    /// <summary>Learn what a strange fruit teaches, without eating one. Refused unless the server allows test shortcuts.</summary>
    LearnGift = 170,
    /// <summary>Use the thing in this slot that decides by luck.</summary>
    TryLuck = 172,
    /// <summary>What luck did: whose, with what, where, which number came, what that brings, and how long it takes until it shows.</summary>
    LuckSeen = 173,
    /// <summary>For how many seconds the luck of the player still rests. 0 if nobody tempts it here.</summary>
    LuckRests = 174,
    /// <summary>The land rises: its number, from which tick on, how high a bridge is, and either where, how far around and how high, or that this was all, or what rises in one piece. See <see cref="LandNews"/>.</summary>
    LandRises = 175,
    /// <summary>What there is to say about a legendary power that someone just used, see <see cref="LegendNote"/>.</summary>
    LegendSays = 176,
    /// <summary>Whoever is at the helm wakes the figurehead of the ship.</summary>
    WakeFigure = 177,
    /// <summary>A figurehead does something: on which ship, what, how strongly, where that ends, for how many seconds, and how long it then rests. With no seconds at all, it only rests.</summary>
    FigureWoke = 178,
    /// <summary>To the server: what someone does at the stand of a trader. See <see cref="Items.ShopAct"/>.</summary>
    AtShop = 179,
    /// <summary>What a trader on the road has laid out, and what they do with it. See <see cref="Items.ShopView"/>.</summary>
    Shop = 180,
    /// <summary>Where a gun of an island points: the island, which one, two angles, and whether it fires right now. See <see cref="World.Towns.GunSpot"/>.</summary>
    GunAims = 165,

    // Client to server again
    /// <summary>Colors something found with a dye: the slots of the dye and of the clothes, which dye it is, and whether it goes on the ribbon.</summary>
    Dye = 171,
    /// <summary>Wave, bow, sit down and so on: a <see cref="Sim.Gesture"/>, or none to end one.</summary>
    Gesture = 181,

    // And server to client
    /// <summary>Someone does one of those, or stopped: who, and what. The player is only told about their own when something ended it.</summary>
    Gestured = 182,
    /// <summary>Stick a rocket from a slot of the pack into the ground and light it.</summary>
    LightRocket = 183,
    /// <summary>Someone did that: which item, where, how many ticks until it flies up, and what decides how it bursts.</summary>
    RocketLit = 184,
    /// <summary>Play a note on the flute in hand, or 0 to stop. See Flute.</summary>
    PlayNote = 185,
    /// <summary>Someone plays a note on their flute, or 0 if they stopped: who, and which. The player is only told about their own when something ended it.</summary>
    NotePlayed = 186,
    /// <summary>Form snowballs out of the snow underfoot. See Snowball.</summary>
    FormSnow = 187,
    /// <summary>Someone else does so: who.</summary>
    SnowFormed = 188,
    /// <summary>Set up what is in hand where it is then used, such as a workbench, or make it right there out of what is in the pack.</summary>
    StandUp = 189,
}

/// <summary>Why a legendary power did nothing here, or what it did.</summary>
public enum LegendNote : byte { TooFar, Busy, NoIsland, Falling, HeldAlready, Holds }

public enum LandNews : byte { Rises, Ends, Block }

/// <summary>Someone hit something with the right tool.</summary>
/// <param name="Prop">The tree or boulder, or null if it was something else.</param>
/// <param name="Rock">The block of rock beside which cellar, or null if it was something else.</param>
/// <param name="Progress">0 to 1. At 1 it falls or breaks.</param>
/// <param name="Cut">Where it went in, or null if that can't be seen.</param>
/// <param name="Notch">The direction from its middle where the next hit counts for more, or null if there is none.</param>
public readonly record struct StruckInfo(uint By, PropId? Prop, uint Object, float Progress, float? Notch, bool OnNotch, (uint Cellar, RockCell Cell)? Rock = null, Scar? Cut = null)
{
    public void Write(PacketWriter w)
    {
        w.VarUInt(By);
        w.Byte((byte)((Prop != null ? 1 : 0) | (Notch != null ? 2 : 0) | (OnNotch ? 4 : 0) | (Rock != null ? 8 : 0) | (Cut != null ? 16 : 0)));
        if (Prop is { } prop)
            prop.Write(w);
        else if (Rock is var (cellar, cell))
        {
            w.VarUInt(cellar);
            w.Byte((byte)cell.X);
            w.Byte((byte)cell.Z);
        }
        else
            w.VarUInt(Object);
        w.Byte((byte)(Math.Clamp(Progress, 0f, 1f) * 255f));
        if (Notch is { } notch)
            w.Single(notch);
        Cut?.Write(w);
    }

    public static StruckInfo Read(ref PacketReader r)
    {
        uint by = r.VarUInt();
        byte flags = r.Byte();
        PropId? prop = (flags & 1) != 0 ? PropId.Read(ref r) : null;
        (uint, RockCell)? rock = (flags & 8) != 0 ? (r.VarUInt(), new RockCell((sbyte)r.Byte(), (sbyte)r.Byte())) : null;
        uint item = prop == null && rock == null ? r.VarUInt() : 0;
        return new StruckInfo(by, prop, item, r.Byte() / 255f, (flags & 2) != 0 ? r.Single() : null, (flags & 4) != 0, rock, (flags & 16) != 0 ? Scar.Read(ref r) : null);
    }
}

/// <summary>A blow as anyone near sees it. Either of both is a player or a creature, and the other number is 0.</summary>
/// <param name="Strike">What it came with, or null for fists, tools, claws and teeth.</param>
public readonly record struct BlowNews(uint By, uint ByCreature, uint Target, uint TargetCreature, BlowResult Result, Strike? Strike)
{
    public void Write(PacketWriter w)
    {
        w.VarUInt(By);
        w.VarUInt(ByCreature);
        w.VarUInt(Target);
        w.VarUInt(TargetCreature);
        w.Byte((byte)Result);
        w.Byte(Strike is { } strike ? (byte)strike : byte.MaxValue);
    }

    public static BlowNews Read(ref PacketReader r) =>
        new(r.VarUInt(), r.VarUInt(), r.VarUInt(), r.VarUInt(), (BlowResult)r.Byte(), r.Byte() is <= (byte)Sim.Strike.Leap and var strike ? (Strike)strike : null);
}

public enum DeathCause : byte { Void, Drowned, Starved, Thirst, Cold, Heat, Slain, Fell, Crushed, Poison, Boar, Wolf, Bear, Scorpion, Crawler, Lost, Blast, Cat, Toad, Lizard, Lightning, Rock, Sand, Ash, Guard, Bandit, Burnt, Warrior, Stone, Mimic }
