using System.Numerics;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Shared.Net;

public sealed class RemoteEntity(uint id, string name, FrameTable? frames = null)
{
    private readonly List<(uint Tick, EntityPose Pose)> _samples = [];

    public uint Id { get; } = id;
    /// <summary>Empty for strangers. The server doesn't tell us who they are.</summary>
    public string Name { get; internal set; } = name;
    public Guise Guise { get; internal set; } = Guise.Plain(Figure.Man);
    /// <summary>What they have in their hand, or null for nothing.</summary>
    public ushort? Held { get; internal set; }
    /// <summary>What makes that different from others of its kind, for finds.</summary>
    public Find Find { get; internal set; }
    /// <summary>What makes the shield on their arm different.</summary>
    public Find Shield { get; internal set; }
    /// <summary>What makes the hat on their head different, if it was found.</summary>
    public Find Hat { get; internal set; }
    /// <summary>What a power of their own does to them right now, such as being stone, or none.</summary>
    public Spell Under { get; internal set; }
    /// <summary>The glider they would fly with, by the number of its kind, or null.</summary>
    public ushort? Wings { get; internal set; }
    /// <summary>What they carry on their shoulder, or null for nothing.</summary>
    public ushort? Shoulder { get; internal set; }
    /// <summary>What makes that different, for finds.</summary>
    public Find ShoulderFind { get; internal set; }
    /// <summary>What they wear, or null for nothing.</summary>
    public ushort? Head { get; internal set; }
    /// <summary>What they wear below the head.</summary>
    public Dress Dress { get; internal set; }
    public ushort? Arm { get; internal set; }
    /// <summary>The horse or boat they are on, or null.</summary>
    public Ridden? Rides { get; internal set; }
    /// <summary>Their fishing line.</summary>
    public FishingLine Line { get; internal set; }
    /// <summary>What they say without words right now.</summary>
    public Gesture Gesture { get; internal set; }
    /// <summary>Which note they play on their flute, or 0.</summary>
    public byte Note { get; internal set; }
    /// <summary>Which island the hook of their rope holds on to and where on it, or null without one.</summary>
    public (ushort Frame, Vector3 At)? Rope { get; internal set; }
    /// <summary>Whether the player doesn't want to hear them.</summary>
    public bool Muted { get; internal set; }
    /// <summary>Whether whoever this is has left, and only their body lies here.</summary>
    public Slumber Slumber { get; internal set; }

    internal void Add(uint tick, in EntityPose pose)
    {
        if (_samples.Count > 0 && tick <= _samples[^1].Tick)
            return;
        _samples.Add((tick, pose));
        if (_samples.Count > 24)
            _samples.RemoveAt(0);
    }

    /// <summary>
    /// News about people further away comes too rarely to be there in time, so until then they go on as before. Otherwise a
    /// horse at a gallop would stand still and leap ahead several times a second.
    /// </summary>
    private static EntityPose Onward(in (uint Tick, EntityPose Pose) before, in (uint Tick, EntityPose Pose) last, double tick)
    {
        float gap = last.Tick - before.Tick;
        Vector3 way = last.Pose.Position - before.Pose.Position;
        // After a second without any news they stand where they were last seen.
        if (gap > 10f || tick > last.Tick + SimConfig.TickRate || before.Pose.Frame != last.Pose.Frame || way.LengthSquared() > 20f * 20f)
            return last.Pose;
        return last.Pose with { Position = last.Pose.Position + way * (MathF.Min(gap, (float)(tick - last.Tick)) / gap) };
    }

    /// <summary>The pose at a moment slightly in the past, blended between the updates around it.</summary>
    public EntityPose Sample(double tick)
    {
        for (int i = _samples.Count - 1; i >= 0; i--)
        {
            var (t0, a) = _samples[i];
            if (t0 > tick)
                continue;
            if (i == _samples.Count - 1)
                return i == 0 ? a : Onward(_samples[i - 1], _samples[i], tick);
            var (t1, b) = _samples[i + 1];
            // Someone who glides to an island is measured from there halfway through.
            if (a.Frame != b.Frame)
            {
                Placed from = frames?.At(b.Frame, t1) ?? default, to = frames?.At(a.Frame, t1) ?? default;
                b = b with { Position = to.ToLocal(from.ToWorld(b.Position)), Facing = to.FacingIn(from.FacingOut(b.Facing)) };
            }
            // Don't draw someone streaking across the world when they jump somewhere else.
            if (Vector3.DistanceSquared(a.Position, b.Position) > 20f * 20f)
                return a;
            float k = (float)((tick - t0) / (t1 - t0));
            float turn = MathF.IEEERemainder(b.Facing - a.Facing, MathF.Tau);
            return a with { Position = Vector3.Lerp(a.Position, b.Position, k), Facing = a.Facing + turn * k };
        }
        return _samples[0].Pose;
    }
}

/// <summary>An animal nearby.</summary>
/// <param name="island">The shape of the island it lives on, or null.</param>
/// <param name="ships">Where to find the ship that it is on, if it is on one.</param>
public sealed class RemoteCreature(uint id, CreatureKind kind, uint cave, Leg leg, ushort frame = 0, IslandShape? island = null, float strength = 1f, FrameTable? ships = null, uint look = 0, uint number = 0)
{
    /// <summary>How many times as strong it is as others of its kind.</summary>
    public float Strength { get; } = strength;
    /// <summary>How many times as large it is as others of its kind. People of an island are as large as is usual there.</summary>
    public float Grown { get; } = island != null && World.Towns.Islanders.IsPerson(kind) ? island.People.SizeOf(kind, id) : ArrowFlight.Grown(strength);
    /// <summary>The island it lives on, if any.</summary>
    public IslandShape? Home => island;
    /// <summary>What people look like who belong with this one, or null for an animal. Ask for <see cref="Who"/>.</summary>
    public ILooks? Looks { get; } = look != 0 && kind is not (CreatureKind.Mimic or CreatureKind.Snapper) ? Caravan.Of(kind, look) : World.Towns.Islanders.IsPerson(kind) ? island?.People : null;
    public uint Who => look != 0 ? number : Id;
    /// <summary>What it seemed to be, for a mimic. See <see cref="ChestLook"/>.</summary>
    public ChestLook Chest { get; } = kind is CreatureKind.Mimic or CreatureKind.Snapper ? ChestLook.From(look) ?? default : default;
    public uint Id { get; } = id;
    public CreatureKind Kind { get; } = kind;
    /// <summary>The cave it lives in, or 0.</summary>
    public uint Cave { get; } = cave;
    /// <summary>The cloud island it lives on, or 0.</summary>
    public ushort Frame { get; } = frame;

    /// <summary>Where it is at a moment, measured from the island it lives on, if any.</summary>
    public Vector3 PositionAt(double tick, TerrainMap map)
    {
        var leg = Trail.LegAt(tick);
        var at = leg.At(tick);
        return new Vector3(at.X, (FrameTable.IsShip(Frame) ? OnDeck(leg, tick) : island != null ? island.GroundNear(at.X, at.Y, float.NaN) : Cave != 0 ? map.FloorOf(Cave) : map.StandingHeightAt(at.X, at.Y)) + leg.LiftAt(tick), at.Y);
    }
    public Trail Trail { get; } = new(leg);

    private float _deck;
    /// <summary>How high the deck is. While a part of it is gone or not known yet, as high as it was.</summary>
    private float OnDeck(in Leg leg, double tick)
    {
        foreach (var hull in ships?.Ship(Frame)?.Hull?.Buildings.Values ?? [])
            if (Decks.Follow(hull, leg, tick) is var height && !float.IsNaN(height))
                return _deck = height;
        return _deck;
    }
}

/// <summary>
/// The client's half of the conversation: joining, prediction, correction and smoothing.
/// Bots and the real game both use it, so load tests exercise the real thing.
/// </summary>
public sealed class ClientSession : IDisposable
{
    private const int InputRepeat = 4;
    private const int HistoryLimit = 128;
    /// <summary>Differences below this are rounding, not a wrong prediction.</summary>
    private const float CorrectionThreshold = 0.01f;

    private readonly ITransport _net;
    private readonly string _name;
    public string Name => _name;
    private readonly ICollisionWorld? _collision;
    private readonly Func<ulong, LandMap?>? _lands;
    private readonly PacketWriter _writer = new();
    private readonly Dictionary<uint, RemoteEntity> _entities = [];
    private readonly Dictionary<uint, RemoteObject> _objects = [];
    /// <summary>What the player did, how things were after that, and how far the ground had lifted them just before.</summary>
    private readonly List<(PlayerInput Input, MoveState After, float Lifted)> _history = [];
    private uint _sequence;
    private uint _latestSnapshot;
    private double _clockOffset;
    private bool _clockSet;

    public bool Joined { get; private set; }
    public string? DisconnectReason { get; private set; }
    public uint LocalId { get; private set; }
    public FrameTable Frames { get; } = new();
    /// <summary>The ground, once joined. Null on worlds without any.</summary>
    public TerrainMap? Terrain { get; private set; }
    public IReadOnlyDictionary<uint, RemoteEntity> Entities => _entities;
    public IReadOnlyDictionary<uint, RemoteObject> Objects => _objects;
    private readonly Dictionary<uint, RemoteCreature> _creatures = [];
    public IReadOnlyDictionary<uint, RemoteCreature> Creatures => _creatures;
    /// <summary>An animal is out of sight, or was killed if true.</summary>
    public event Action<uint, bool>? CreatureGone;
    /// <summary>An animal was hit, and whether its claws stopped most of that.</summary>
    public event Action<uint, bool>? CreatureHurt;
    /// <summary>A blow landed near here, or was stopped.</summary>
    public event Action<BlowNews>? BlowSeen;
    /// <summary>A gun of an island is aimed: the island, which one, its two angles, and whether it fires now.</summary>
    public event Action<ushort, int, float, float, bool>? GunAimed;
    private readonly List<RemoteArrow> _arrows = [];
    /// <summary>Arrows in the air, the player's own from the moment they let go.</summary>
    public IReadOnlyList<RemoteArrow> Arrows => _arrows;
    /// <summary>An arrow of anyone ended.</summary>
    public event Action<RemoteArrow>? ArrowEnded;
    /// <summary>Someone else forms snowballs.</summary>
    public event Action<uint>? SnowFormed;

    /// <summary>What people have planted nearby. Null on worlds without ground.</summary>
    public CropMap? Crops { get; private set; }
    /// <summary>What the local player says without words, since when, and when they can say something else, in seconds.</summary>
    private (Gesture Is, double Since) _gesture;
    private double _nextGesture;

    /// <summary>What the local player says without words right now. It begins at once, and ends as it does on the server.</summary>
    public Gesture Gesture => _gesture.Is;

    /// <summary>Begins a gesture, or ends one. Returns false if they can't do that now.</summary>
    public bool Say(Gesture gesture)
    {
        if (gesture != Gesture.None && (_now < _nextGesture || !Gestures.Allows(Predicted)) || gesture == Gesture.None && _gesture.Is == Gesture.None)
            return false;
        (_gesture, _nextGesture) = ((gesture, _now), _now + Gestures.RestTicks * SimConfig.TickDelta);
        _writer.Begin(MessageType.Gesture).Byte((byte)gesture);
        _net.Send(0, _writer.Span, Delivery.Reliable);
        return true;
    }

    /// <summary>Which note the local player plays on the flute in hand, or 0. See <see cref="Flute"/>.</summary>
    public byte Note { get; private set; }
    private byte _told;
    /// <summary>Whether they could play one now.</summary>
    public bool CanPlay => InHand is { Flute: true } && Flute.Allows(Predicted);

    /// <summary>Plays a note until the next one, or stops with 0.</summary>
    public void Play(byte note)
    {
        if (!CanPlay)
            note = 0;
        // The server may have ended an older one while a newer one was on its way.
        if (note == Note && note == _told)
            return;
        Note = _told = note;
        _writer.Begin(MessageType.PlayNote).Byte(note);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    private void KeepGesture()
    {
        if (_gesture.Is != Gesture.None && (!Gestures.Allows(Predicted) || _gesture.Is.Ticks() is > 0 and var ticks && _now - _gesture.Since >= ticks * SimConfig.TickDelta))
        {
            // The server may not even have begun with it.
            if (!Gestures.Allows(Predicted))
                Say(Gesture.None);
            _gesture = default;
        }
    }

    /// <summary>The local player's own fishing line.</summary>
    public FishingLine Line { get; private set; }
    /// <summary>The local player pulled something out of the water.</summary>
    public event Action<ItemKind>? Caught;

    /// <summary>The local player right now, ahead of what the server has confirmed.</summary>
    public MoveState Predicted;
    public MoveState Confirmed { get; private set; }

    /// <summary>Added to the drawn position after a correction, then faded out so nothing visibly snaps.</summary>
    public Vector3 VisualOffset { get; private set; }

    public long BytesReceived { get; private set; }
    public long SnapshotsReceived { get; private set; }
    public int Corrections { get; private set; }
    public float LargestCorrection { get; set; }
    /// <summary>What the last correction was about, for finding out why: the prediction, and what the server said.</summary>
    public (MoveState Mine, MoveState Theirs) LastCorrection { get; private set; }
    public int RoundTripMs => _net.RoundTripMs(0);

    /// <summary>Someone hit someone, one of them being this player: who, whom, and whether it killed them.</summary>
    public event Action<uint, uint, bool, BlowResult>? HitReceived;
    /// <summary>What hurt this player, how much, and where it came from, or null if it came from nowhere.</summary>
    public event Action<DeathCause, int, float?>? Hurt;
    public event Action<Cellar>? CellarAdded;
    /// <summary>Someone nearby offers to exchange names.</summary>
    public event Action<uint>? Greeted;
    /// <summary>Someone's name was learned: their id and name.</summary>
    public event Action<uint, string>? Met;
    /// <summary>What killed this player, and who, if it was someone they know.</summary>
    public event Action<DeathCause, string>? Died;
    /// <summary>Where they woke up after that.</summary>
    public Waking Woke { get; private set; }
    /// <summary>The bed the player wakes up in, or 0 for none, and in how many seconds that works again.</summary>
    public (uint Piece, double In) Bed => (_bed, Math.Max(0, _bedReady - _now));
    public event Action? BedChanged;
    /// <summary>What happened to them while they were away, and who did it, if it was someone they know.</summary>
    public event Action<Sleep>? Slept;
    private uint _bed;
    private double _bedReady;
    /// <summary>A loose object appeared, came to rest, or started moving.</summary>
    public event Action<RemoteObject>? ObjectChanged;
    public event Action<uint>? ObjectGone;

    /// <summary>The server lets players jump around for testing.</summary>
    public bool ShortcutsAllowed { get; private set; }
    /// <summary>Whether the player keeps order on this server.</summary>
    public bool IsAdmin { get; private set; }
    /// <summary>What an admin last heard about who is there, or null.</summary>
    public AdminSight? Sight { get; private set; }
    public event Action? SightChanged;
    /// <summary>Raised with a line of text for this player alone, and with what an admin tells everyone.</summary>
    public event Action<string>? Noticed, Announced;
    /// <summary>Whom an admin watches unseen, with their name, or 0. They are nowhere themselves meanwhile.</summary>
    public (uint Id, string Name) Watching { get; private set; }
    /// <summary>Whether the player flies freely through everything. For testing only.</summary>
    public bool Soaring { get; private set; }

    /// <summary>The server's items and rules.</summary>
    public GameData Data { get; private set; } = GameData.Empty;
    /// <summary>What the local player carries, as last confirmed by the server.</summary>
    public Pack Pack { get; private set; } = new(GameData.Empty);
    public event Action? PackChanged;
    /// <summary>The essences the player has taken in.</summary>
    public Powers Powers { get; private set; }
    private bool _powersKnown;
    public event Action? PowersChanged;
    /// <summary>The player just became better at something for good.</summary>
    public event Action<Power>? Strengthened;
    /// <summary>A strange fruit just taught them something.</summary>
    public event Action<Gift>? Learned;
    /// <summary>What their own power does, or null without one.</summary>
    public SpellKind? GiftKind => Data.Gifts is { } rules && Powers.Gift.Made ? Powers.Gift.KindBy(rules) : null;
    /// <summary>The slot of the pack that is in hand.</summary>
    public int Hand { get; private set; }
    public ItemKind? InHand => Pack.KindIn(Hand);
    /// <summary>What the local player carries on their shoulder, or null for nothing.</summary>
    public ushort? Shoulder { get; private set; }
    /// <summary>What makes that different, for finds.</summary>
    public Find ShoulderFind { get; private set; }
    /// <summary>All of it, or nothing.</summary>
    public ItemStack OnShoulder => Shoulder is { } item ? new ItemStack(item, 1, Find: ShoulderFind) : default;
    /// <summary>The horse or boat the local player is on, or null.</summary>
    public Ridden? Rides { get; private set; }
    /// <summary>What traders nearby have laid out, by trader.</summary>
    public IReadOnlyDictionary<uint, ShopView> Shops => _shops;
    private readonly Dictionary<uint, ShopView> _shops = [];
    /// <summary>Something is different there. Tells what it was before, or null if they only just stopped.</summary>
    public event Action<ShopView, ShopView?>? ShopChanged;
    /// <summary>What traders promised the local player coins for.</summary>
    public IReadOnlyList<Job> Jobs { get; private set; } = [];
    public event Action? JobsChanged;
    /// <summary>What goes on that this player has heard of.</summary>
    public IReadOnlyList<Happening> Happenings => _happenings;
    private readonly List<Happening> _happenings = [];
    public event Action<Happening>? HappeningBegan;
    public event Action<Happening, HappeningEnd>? HappeningEnded;
    /// <summary>How a deal went, and for how many coins.</summary>
    public event Action<TradeResult, int>? Dealt;
    /// <summary>An animal ate out of the local player's hand: which, how often so far, and how often it takes until it is tame.</summary>
    public event Action<uint, int, int>? Fed;
    /// <summary>The local player took hold of a cart, or let go of one: its id, or 0.</summary>
    public event Action<uint>? PullChanged;
    /// <summary>Someone nearby, or the local player, hit something with the right tool.</summary>
    public event Action<StruckInfo>? Struck;

    /// <summary>Where tools went into trees and boulders, and into trunks and logs by their number.</summary>
    private readonly Dictionary<(PropId? Prop, uint Object), List<Scar>> _scars = [];
    public IReadOnlyList<Scar> ScarsOf(PropId prop) => _scars.GetValueOrDefault((prop, 0u)) ?? [];
    public IReadOnlyList<Scar> ScarsOf(uint item) => _scars.GetValueOrDefault((null, item)) ?? [];
    /// <summary>Raised when those of a tree, a boulder or something loose changed.</summary>
    public event Action<PropId?, uint>? Scarred;

    private void SetScars(PropId? prop, uint item, List<Scar> scars)
    {
        if (scars.Count == 0)
            _scars.Remove((prop, item));
        else
            _scars[(prop, item)] = scars;
        Scarred?.Invoke(prop, item);
    }
    /// <summary>The local player's tool wore out.</summary>
    public event Action<ItemKind>? ToolBroke;

    /// <summary>What the local player is making, or null.</summary>
    public MakingInfo? Making { get; private set; }
    /// <summary>When the one in progress began, on the clock given to <see cref="Poll"/>.</summary>
    private double _makingSince;
    /// <summary>How far along it is, from 0 to 1.</summary>
    public float MakingProgress(double now) => Making is { } m ? (float)Math.Clamp((now - _makingSince) * SimConfig.TickRate / m.Ticks, 0, 1) : 0f;
    /// <summary>Making something began, went on or ended. Says why if it could not go on.</summary>
    public event Action<CraftProblem>? MakingChanged;
    /// <summary>What is on a fire changed, given the fire and what was on it before.</summary>
    public event Action<RemoteObject, PotView?>? PotChanged;
    private readonly HashSet<ushort> _known = [];
    /// <summary>Every kind of item the local player has ever held.</summary>
    public IReadOnlySet<ushort> Known => _known;
    /// <summary>Some recipes were revealed. The first time after joining, these are all of them.</summary>
    public event Action<IReadOnlyList<Recipe>>? Revealed;

    /// <summary>Buildings nearby, once joined. Null on worlds without ground.</summary>
    public BuildingMap? Builds { get; private set; }
    /// <summary>The chest that is open, or 0, and what is in it.</summary>
    public uint ChestId { get; private set; }
    public Pack? Chest { get; private set; }
    public event Action? ChestChanged;
    /// <summary>How many times the player closed a chest without an answer from the server yet.</summary>
    private int _closing;
    /// <summary>Everyone the local player has met, and whether they may build and open doors at their place.</summary>
    public IReadOnlyList<(string Name, bool Allowed)> People { get; private set; } = [];
    public event Action? PeopleChanged;
    /// <summary>Something could not be built, taken down or used.</summary>
    public event Action<BuildProblem>? BuildRefused;

    /// <summary>The last piece the player asked about: how worn it is, from 0 to 1, and what it takes to repair it. Nothing if it isn't worth it, or not theirs.</summary>
    public (uint Piece, float Worn, bool Mine, IReadOnlyList<(ItemKind Kind, int Count)> Cost)? Condition { get; private set; }

    /// <summary>The local player's health and needs, in whole numbers, or null on worlds without them.</summary>
    public Vitals? Vitals { get; private set; }
    /// <summary>What the weather feels like to them, and whether they are wet.</summary>
    public (float Feels, bool Wet) Weather { get; private set; }
    /// <summary>Whether sand or ash hurts them right now.</summary>
    public Trouble Trouble { get; private set; }
    private readonly Dictionary<Biome, RegionSky> _skies = [];
    /// <summary>What the sky over some region is like. Always clear over the void.</summary>
    /// <param name="tick">Such as from <see cref="ServerTick"/>.</param>
    public SkyState SkyOver(Biome biome, double tick) => _skies.TryGetValue(biome, out var sky) ? sky.At(tick) : default;
    /// <summary>What it is becoming, if it isn't already.</summary>
    public RegionSky? SkyTurning(Biome biome) => _skies.TryGetValue(biome, out var sky) ? sky : null;

    /// <summary>Seconds into the day at some tick.</summary>
    private (uint Tick, float Seconds)? _day;
    /// <summary>What time of day it is, or null on worlds without days. See <see cref="DayTime"/>.</summary>
    /// <param name="tick">Such as from <see cref="ServerTick"/>.</param>
    public float? DayTimeAt(double tick) => _day is { } d && Data.Living is { } rules
        ? DayTime.At(Math.Max(0, d.Seconds + (tick - d.Tick) * SimConfig.TickDelta), rules.DayMinutes) : null;

    /// <summary>What this player wants to look like, and once they are in, what they look like in this world, which is what they first came as.</summary>
    public Guise Guise { get; set; } = Guise.Plain(Figure.Man);
    /// <summary>Shows the server that the name is theirs. Null for checks that need none.</summary>
    public PlayerKey? Key { get; init; }
    /// <summary>Which place they have in line while the world is full, and how many wait. Both are 0 if it is not.</summary>
    public (int Place, int Of) Queue { get; private set; }
    public string Password { get; init; } = "";

    /// <param name="collision">Leave null to skip prediction, as most bots do.</param>
    /// <param name="land">Leave null to ignore the ground, as bots do.</param>
    /// <param name="lands">Instead of one land: finds the one that the server uses by its fingerprint.</param>
    public ClientSession(ITransport net, string name, ICollisionWorld? collision, LandMap? land = null, Func<ulong, LandMap?>? lands = null)
    {
        _lands = lands ?? (land == null ? null : id => land.Id == id ? land : null);
        _net = net;
        _name = name;
        _collision = collision;
        Frames.Hearths = RisesFrom;
        net.PeerConnected += _ => SendHello();
        net.PeerDisconnected += (_, reason) =>
        {
            Joined = false;
            DisconnectReason ??= reason;
        };
        net.PacketReceived += OnPacket;
    }

    /// <summary>How fast the air above campfires rises at a place.</summary>
    private float RisesFrom(Vector3 at, double tick)
    {
        float most = 0f;
        foreach (var o in Objects.Values)
            if (o.Kind == ObjectKind.Campfire && o.Resting && FireShape.LiftAt(o.Latest.Position, at) is var lift && lift > most && o.SecondsLeft(tick) > 0f
                && _collision?.WallBetween(o.Latest.Position + FireShape.Seen, at + FireShape.Seen) != true)
                most = lift;
        return most;
    }

    public void Dispose() => _net.Dispose();

    /// <param name="now">Any steadily increasing clock, in seconds.</param>
    public void Poll(double now)
    {
        _now = now;
        _net.Poll();
    }

    private double _now;

    /// <summary>The moment at which islands and ships are where the player is moved along with them.</summary>
    public double FrameNow => FrameTick(_now);
    /// <summary>Where the player stands in the world, on an island too.</summary>
    public Vector3 Here => Frames.At(Predicted.Frame, FrameTick(_now)).ToWorld(Predicted.Position);

    /// <summary>The island the player is on, or null on land.</summary>
    public IslandShape? Island => Frames.Get(Predicted.Frame) is { } frame ? IslandShape.Of(frame.ShapeSeed, frame.Radius) : null;

    private readonly Dictionary<ushort, GoneProps> _picked = [];
    /// <summary>What was picked on an island.</summary>
    public GoneProps PickedOn(ushort island) => _picked.GetValueOrDefault(island);
    /// <summary>Tablets have numbers from here on, and the stones of a puzzle those below.</summary>
    public const int FirstTablet = 64;
    /// <summary>How the stones of a puzzle stand: whether each glows, when it was touched (from 1), or which way it points.</summary>
    /// <param name="Wrong">They were touched in the wrong order, and will soon go dark.</param>
    /// <param name="Moves">How the balls got to where they are, if there are any.</param>
    public sealed record PuzzleState(byte[] Stones, bool Wrong, BallMove[] Moves);
    /// <summary>What fire or water the player carries in their hands, and until which tick.</summary>
    public (Element What, uint Until) Carries { get; private set; }
    /// <summary>What the plate says that the player stands on.</summary>
    public (ushort Island, Whisper Says, Rune Rune) Heeds { get; private set; }
    private readonly Dictionary<ushort, PuzzleState> _puzzles = [];
    private readonly Dictionary<ushort, Rune?[]> _clues = [];
    public PuzzleState? PuzzleOn(ushort island) => _puzzles.GetValueOrDefault(island);
    /// <summary>What the player knows about the order of the runes on an island, from tablets they read.</summary>
    public IReadOnlyList<Rune?>? CluesFor(ushort island) => _clues.GetValueOrDefault(island);
    public event Action<ushort>? PuzzleChanged, TabletRead;

    /// <param name="index">A stone, or a tablet plus <see cref="FirstTablet"/>.</param>
    public void Touch(ushort island, int index)
    {
        _writer.Begin(MessageType.Touch).UInt16(island);
        _writer.Byte((byte)index);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>Something was picked on this island.</summary>
    public event Action<ushort>? IslandPicked;

    /// <summary>Best estimate of the server's current tick, less the time messages take to get here.</summary>
    public double ServerTick(double now) => now * SimConfig.TickRate + _clockOffset;

    /// <summary>
    /// The server's tick in which it will play the player's latest input, and so the moment for which islands and ships are drawn. They move
    /// by a formula, so whoever steps on or off one does it in exactly the same place on the server.
    /// </summary>
    public double FrameTick(double now) => _adrift is { } gap ? ServerTick(now) + gap : _ahead is { } ahead ? (long)_sequence + ahead + (now - _stepped) * SimConfig.TickRate : ServerTick(now);

    /// <summary>
    /// The same moment for drawing. After a hiccup that one jumps by a whole tick, and everybody would see fast ships jump with it, so this one
    /// catches up little by little.
    /// </summary>
    public double DrawTick(double now) => FrameTick(now) + _lagBefore + (_lag - _lagBefore) * Math.Clamp(1.0 + (now - _stepped) * SimConfig.TickRate, 0.0, 1.0);

    private double _lag, _lagBefore;

    /// <summary>
    /// How far that moment is ahead of the server's clock while someone has no body. They make no inputs then to count it by, and without this
    /// islands and ships would stand still for them, and be somewhere else than on the server once they land.
    /// </summary>
    private double? _adrift;

    /// <summary>Counts by inputs again, from the very moment that was shown last.</summary>
    private void EndDrift(double now)
    {
        if (_adrift == null)
            return;
        double then = FrameTick(now), whole = Math.Round(then);
        _adrift = null;
        if (_ahead == null)
            return;
        // The next input is the one played then.
        _ahead = (long)whole - (_sequence + 1L);
        (_lag, _aheadTimes) = (then - whole, 0);
    }

    /// <summary>How far the server's ticks are ahead of the numbers of the inputs it plays in them. Always the same, except after a hiccup.</summary>
    private long? _ahead;
    private long _aheadSeen;
    private int _aheadTimes;
    /// <summary>When the latest input was made.</summary>
    private double _stepped;

    private void SetAhead(uint acknowledged, uint tick)
    {
        long seen = (long)tick - acknowledged;
        _aheadTimes = seen == _aheadSeen ? _aheadTimes + 1 : 1;
        _aheadSeen = seen;
        // One late packet changes it only for a moment.
        if (_ahead == null || _aheadTimes >= 4)
        {
            const double most = 5.0;
            _lag = _ahead is { } was && Math.Abs(_lag + was - seen) < most ? _lag + was - seen : 0.0;
            _ahead = seen;
        }
    }

    /// <summary>The moment other players are drawn at.</summary>
    public double ViewTick(double now) => Math.Max(0, ServerTick(now) - SimConfig.InterpolationTicks);

    /// <summary>The item that was in hand when the attack button went down, or -1 for none, for as long as it stays down.</summary>
    private int? _pressedFor;
    /// <summary>Whether something else was in hand since then.</summary>
    private bool _stale;

    /// <summary>Whether they just took a staff in hand or put it away, and the server's answer is still on its way.</summary>
    public bool Settling => (InHand?.Spell?.Does ?? Spell.None) != Predicted.Spell || (InHand?.Grapple ?? 0) != Predicted.Grapple || (InHand?.Engine?.Does ?? EngineDoes.None) != Predicted.Engine;

    /// <summary>Sends this tick's input and, if predicting, applies it immediately. Returns true if an attack started.</summary>
    public bool Tick(float moveX, float moveY, float yaw, Buttons buttons, double now, float pitch = 0f)
    {
        if (!Joined)
            return false;
        SendPicture();
        if (Watching.Id != 0 || Soaring)
        {
            if (_adrift == null)
            {
                _adrift = DrawTick(now) - ServerTick(now);
                (_lag, _lagBefore) = (0.0, 0.0);
            }
            _stepped = now;
            VisualOffset = Vector3.Zero;
            _history.Clear();
            _ = RaiseGround(ServerTick(now));
            FlyArrows(ViewTick(now));
            return false;
        }
        EndDrift(now);
        // Until the server has seen what is in hand now, a click would do what the last thing did, such as jumping far ahead.
        // A button that was already down before they took a staff in hand is no click for it either, however long it stays down.
        bool settling = _collision != null && Settling, held = (buttons & Buttons.Attack) != 0;
        if (!held)
            (_pressedFor, _stale) = (null, false);
        else
            _stale |= InHand?.Index != (_pressedFor ??= InHand?.Index ?? -1) && !(InHand == null && _pressedFor == -1);
        if (settling || _stale && InHand is { Spell: not null } or { Grapple: > 0 } or { Engine: not null })
            buttons &= ~Buttons.Attack;
        if (settling)
            buttons &= ~(Buttons.Thrust | Buttons.Overhead);
        // What they say is meant for whoever they look at.
        if (_gesture.Is is not (Gesture.None or Gesture.Sit or Gesture.Kneel or Gesture.Dance) && now - _gesture.Since < 0.6)
            buttons |= Buttons.Face;
        var input = PlayerInput.Create(++_sequence, moveX, moveY, yaw, buttons, pitch);
        _stepped = now;
        const double catchUp = 0.1;
        (_lagBefore, _lag) = (_lag, Math.Abs(_lag) <= catchUp ? 0.0 : _lag - Math.Sign(_lag) * catchUp);
        bool attacked = false;
        float lifted = 0f;
        if (_collision != null)
        {
            double then = FrameTick(now);
            lifted = RaiseGround(then);
            if (lifted > 0f)
                _lastLifted = _sequence;
            _collision.PlaceFrames(Frames, then);
            int drawn = Predicted.Windup;
            Vector3 stood = Frames.At(Predicted.Frame, then).ToWorld(Predicted.Position);
            attacked = Locomotion.Step(ref Predicted, input, _collision, Frames, then);
            Locomotion.KeepOffWood(ref Predicted, _collision, Rolling(then));
            if (God)
                Predicted.Refresh();
            KeepGesture();
            if (Note != 0 && !CanPlay)
                Play(0);
            if (attacked && Predicted.DrawTicks > 0 && InHand?.Bow is { } bow)
                Loose(input, bow, drawn, ViewTick(now), then);
            if (attacked && Predicted.Spell != Spell.None)
            {
                if (InHand?.Spell?.Bolt is { } bolt)
                    Loose(input, bolt, bolt.Ticks, ViewTick(now), then, ShotLook.Fire);
                SpellCast?.Invoke(LocalId, Predicted.Spell, stood, input.YawRadians, input.PitchRadians);
            }
            if (Predicted.Gifted)
            {
                if (GiftKind?.Bolt is { } own)
                    Loose(input, own, own.Ticks, ViewTick(now), then, ShotLook.Fire);
                SpellCast?.Invoke(LocalId, Predicted.Gift, stood, input.YawRadians, input.PitchRadians);
            }
            VisualOffset *= 0.8f;
        }
        _history.Add((input, Predicted, lifted));
        if (_history.Count > HistoryLimit)
            _history.RemoveAt(0);
        SendInputs(now);
        FlyArrows(ViewTick(now));
        return attacked;
    }

    /// <summary>Shows the player's own arrow at once. The server does exactly the same when it hears of it.</summary>
    private void Loose(in PlayerInput input, BowKind bow, int drawn, double view, double placed, ShotLook look = ShotLook.Arrow)
    {
        Placed on = Frames.At(Predicted.Frame, placed);
        Vector3 feet = on.ToWorld(Predicted.Position), from = ArrowFlight.Shoulder(feet, input.YawRadians, Predicted.Crouching);
        if (_collision!.Ray(ArrowFlight.Head(feet, Predicted.Crouching), from, out _))
            from = ArrowFlight.Head(feet, Predicted.Crouching);
        _arrows.Add(new RemoteArrow(LocalId, input.Sequence, ArrowFlight.Loose(view, from, input.YawRadians, input.PitchRadians, bow,
            bow.Gun ? 1f : ArrowFlight.Strength(drawn, bow.Ticks), on.VelocityAt(feet)), bow.Gun ? ShotLook.Ball : look) { Lead = placed - view });
        if (bow.Gun)
            Shot?.Invoke(from, false);
    }

    private void FlyArrows(double view)
    {
        const double unanswered = 1.5 * SimConfig.TickRate;
        for (int i = _arrows.Count - 1; i >= 0; i--)
        {
            var arrow = _arrows[i];
            double age = view - arrow.Flight.Birth;
            if (view >= arrow.EndsAt || age > ArrowFlight.MostTicks + unanswered || (arrow.Id == 0 && age > unanswered))
                _arrows.RemoveAt(i);
            else if (arrow.Owner == LocalId && _collision != null && arrow is { EndsAt: null, Touches: null })
                Feel(arrow, view);
        }
    }

    /// <summary>Guesses what one of the player's own arrows hits, so that it doesn't fly on through it until the server answers.</summary>
    private void Feel(RemoteArrow arrow, double view)
    {
        double before = arrow.Checked, after = Math.Min(view, before + 3);
        if (after <= before)
            return;
        arrow.Checked = after;
        Vector3 from = arrow.Flight.At(before), to = arrow.Flight.At(after);
        float? met = _collision!.Meets(from, to, Frames, before + arrow.Lead, after + arrow.Lead, out _);
        foreach (var other in _entities.Values)
        {
            Vector3 Feet(double tick) => other.Sample(tick) is var pose ? Frames.At(pose.Frame, tick + arrow.Lead).ToWorld(pose.Position) : default;
            // Arrows fly over whoever lies on the ground.
            bool lies = other.Slumber != Slumber.Awake || (MoveState.FromSeen(other.Sample(after).Flags) & MoveFlags.Down) != 0;
            var (radius, height) = ArrowFlight.SizeOf(new MoveState { Down = lies ? (byte)1 : (byte)0, Burden = other.Rides is not { } ridden ? Burden.None : ridden.Form.Kind switch { ObjectKind.Horse => Burden.Horse, ObjectKind.Flyer => Burden.Flyer, _ => Burden.Boat } });
            if (ArrowFlight.Meets(from - Feet(before), to - Feet(after), radius, height) is { } where && !(where >= met))
                met = where;
        }
        if (met is { } part)
            arrow.Touches = before + (after - before) * part;
    }

    /// <summary>Asks to dig or raise the ground. Nothing changes until the server agrees.</summary>
    public void Dig(Vector3 at, bool raise)
    {
        _writer.Begin(MessageType.Dig).Vector3(at);
        _writer.Bool(raise);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    public void PlaceCellar(Vector3 at)
    {
        _writer.Begin(MessageType.PlaceCellar).Vector3(at);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>Offers to exchange names with someone nearby, or accepts their offer.</summary>
    public void Greet(uint id)
    {
        _writer.Begin(MessageType.Greet).UInt32(id);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>Takes what someone carries who is asleep.</summary>
    public void Rob(uint id) => Ask(MessageType.Rob, id);

    /// <summary>Tells the admins about someone. The server answers with <see cref="Noticed"/>.</summary>
    /// <param name="id">Who it is about, for <see cref="ReportOn.Someone"/>.</param>
    /// <param name="name">The same for <see cref="ReportOn.Name"/>.</param>
    public void Report(ReportOn on, ReportKind kind, string note, uint id = 0, string name = "")
    {
        _writer.Begin(MessageType.Tell).Byte((byte)TellKind.Report);
        _writer.Byte((byte)on);
        _writer.VarUInt(id);
        _writer.String(name);
        _writer.Byte((byte)kind);
        _writer.String(note);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    private byte[] _picture = [];
    private int _pictureSent;

    /// <summary>Tells whoever runs the server about a problem with the game. The server answers with <see cref="Noticed"/> once all of it is there.</summary>
    /// <param name="picture">A JPEG picture, or nothing. It is sent a bit at a time, so that playing goes on as before.</param>
    public void Send(Problem problem, byte[] picture)
    {
        (_picture, _pictureSent) = (picture, 0);
        _writer.Begin(MessageType.Tell).Byte((byte)TellKind.Problem);
        problem.Write(_writer);
        _writer.VarUInt((uint)picture.Length);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    private void SendPicture()
    {
        if (_pictureSent >= _picture.Length)
            return;
        var part = _picture.AsSpan(_pictureSent, Math.Min(Problem.PictureStep, _picture.Length - _pictureSent));
        _writer.Begin(MessageType.Tell).Byte((byte)TellKind.Picture);
        _writer.Bytes(part);
        _net.Send(0, _writer.Span, Delivery.Reliable);
        _pictureSent += part.Length;
        if (_pictureSent == _picture.Length)
            _picture = [];
    }

    public void Ask(AdminWish wish, string name = "", string text = "", uint hours = 0)
    {
        _writer.Begin(MessageType.Admin).Byte((byte)wish);
        _writer.String(name);
        _writer.String(text);
        _writer.VarUInt(hours);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    private readonly List<RollingLog> _rolling = [];

    /// <summary>The logs and trunks near the player that move, where they are at some moment.</summary>
    private List<RollingLog> Rolling(double tick)
    {
        _rolling.Clear();
        foreach (var item in _objects.Values)
            if (!item.Resting && item.Form.IsWood && item.Frame == 0 && Vector3.DistanceSquared(item.Latest.Position, Predicted.Position) < 400f)
                _rolling.Add(item.Foresee(tick));
        return _rolling;
    }

    /// <summary>Whether nothing hurts them or runs out. For testing only.</summary>
    public bool God { get; private set; }

    public void SetGod(bool on)
    {
        God = Pack.Endless = on;
        _writer.Begin(MessageType.Tell).Byte((byte)TellKind.God);
        _writer.Bool(on);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>For testing: a ship of their own, or one of pirates.</summary>
    public void Call(bool pirates)
    {
        _writer.Begin(MessageType.Tell).Byte((byte)(pirates ? TellKind.CallPirates : TellKind.CallShip));
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>Calls the flying animal that belongs to the player.</summary>
    public void CallBird()
    {
        _writer.Begin(MessageType.Tell).Byte((byte)TellKind.CallBird);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>Tame flying animals on their way without a rider. Whoever draws them says when one is there.</summary>
    public IReadOnlyDictionary<uint, TameFlight> Flights => _flights;
    private readonly Dictionary<uint, TameFlight> _flights = [];
    public void Landed(uint id) => _flights.Remove(id);

    /// <summary>Begins to fly freely, or lands on whatever is below. For testing only.</summary>
    public void Soar(bool on)
    {
        _writer.Begin(MessageType.Soar).Byte((byte)(on ? 1 : 0));
        _writer.Vector3(Here);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>Flies on by this much. Call once per tick, also with nothing.</summary>
    public void SoarOn(Vector3 by)
    {
        Predicted.Position += by;
        _writer.Begin(MessageType.Soar).Byte(2);
        _writer.Vector3(Predicted.Position);
        _net.Send(0, _writer.Span, Delivery.Unreliable);
    }

    public void Teleport(float x, float z)
    {
        _writer.Begin(MessageType.Teleport).Single(x);
        _writer.Single(z);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>For testing: drops a loose log at a place nearby.</summary>
    public void DropLog(Vector3 at)
    {
        _writer.Begin(MessageType.DropLog).Vector3(at);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>Asks to color something found with a dye from the pack.</summary>
    public void Dye(int from, int to, bool trim)
    {
        _writer.Begin(MessageType.Dye).Byte((byte)from);
        _writer.Byte((byte)to);
        _writer.UInt16(Pack.All[from].Item);
        _writer.Bool(trim);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>Whether dragging one thing in the pack onto another colors it.</summary>
    public bool Dyes(int from, int to, bool trim) => from != to && from >= 0 && to >= 0 && from < Pack.All.Count && to < Pack.All.Count && !Pack.All[from].Empty && !Pack.All[to].Empty
        && Pack.All[to].Find.Takes(Data.Items[Pack.All[from].Item].Dyes, trim);

    /// <summary>Asks to move some of one slot to another. Nothing changes until the server agrees.</summary>
    public void MoveItem(int from, int to, int count)
    {
        // Saying which item was meant stops a late request from moving something else that has since taken its place.
        _writer.Begin(MessageType.MoveItem).Byte((byte)from);
        _writer.Byte((byte)to);
        _writer.UInt16(Pack.All[from].Item);
        _writer.UInt16((ushort)count);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    public void DropItem(int slot, int count)
    {
        _writer.Begin(MessageType.DropItem).Byte((byte)slot);
        _writer.UInt16(Pack.All[slot].Item);
        _writer.UInt16((ushort)count);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    public void PickUp(uint id)
    {
        _writer.Begin(MessageType.PickUp).UInt32(id);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>Takes one of the first slots of the pack in hand.</summary>
    public void Hold(int slot)
    {
        Hand = slot;
        _writer.Begin(MessageType.Hold).Byte((byte)slot);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>Picks up a branch or stone that has always lain there.</summary>
    public void Gather(PropId id)
    {
        id.Write(_writer.Begin(MessageType.Gather));
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    private void Ask(MessageType type, uint id)
    {
        _writer.Begin(type).UInt32(id);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>Takes a log or something else large onto the shoulder.</summary>
    public void Lift(uint id) => Ask(MessageType.Lift, id);
    /// <summary>Takes hold of a cart by its shafts.</summary>
    public void Pull(uint cart) => Ask(MessageType.Pull, cart);
    /// <summary>Gets on a tame horse or into a boat.</summary>
    public void Mount(uint id) => Ask(MessageType.Mount, id);
    /// <summary>Gets hold of a wild animal in the air.</summary>
    public void Grab(uint flyer)
    {
        _writer.Begin(MessageType.Grab).VarUInt(flyer);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }
    private readonly Dictionary<uint, WildFlyer> _flyers = [];
    /// <summary>All the wild animals that fly, wherever they are.</summary>
    public IReadOnlyDictionary<uint, WildFlyer> Flyers => _flyers;
    public event Action<FlyerNews, FlyerKind, int>? FlyerTold;
    /// <summary>What sky pirates do that concerns the player, and the number of their ship, or 0.</summary>
    public event Action<PirateNews, ushort>? PiratesTold;
    /// <summary>The pirate ship that is after the player, or 0.</summary>
    public ushort HuntedBy => _hunters.Count > 0 ? _hunters[^1] : (ushort)0;
    /// <summary>How many of their ships are after the player.</summary>
    public int Hunters => _hunters.Count;
    private readonly List<ushort> _hunters = [];
    /// <summary>Gets into a boat that someone rows.</summary>
    public void Board(uint driver) => Ask(MessageType.Board, driver);
    /// <summary>Holds out what is in hand to an animal.</summary>
    public void Feed(uint creature)
    {
        _writer.Begin(MessageType.Feed).VarUInt(creature);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }
    /// <summary>Asks a trader on the road to stop. If they do, what they lay out is in <see cref="Shops"/>.</summary>
    public void Talk(uint trader)
    {
        _writer.Begin(MessageType.Talk).VarUInt(trader);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    private void AtShop(uint trader, ShopAct act, int a = 0, int b = 0, int c = 0, int d = 0)
    {
        _writer.Begin(MessageType.AtShop).VarUInt(trader);
        _writer.Byte((byte)act);
        foreach (int number in (ReadOnlySpan<int>)[a, b, c, d])
            _writer.VarUInt((uint)number);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>Buys everything that lies in one place on the stand of a trader.</summary>
    public void Buy(ShopView shop, in ShopLot lot) => AtShop(shop.Trader, ShopAct.Buy, lot.Place, lot.Item.Item, lot.Item.Count, lot.Cost);
    /// <summary>Puts something out of the pack where the trader can have a look at it. It only changes hands with <see cref="Accept"/>.</summary>
    public void Offer(ShopView shop, int slot, int count) => AtShop(shop.Trader, ShopAct.Offer, slot, Pack.Slots[slot].Item, count);
    public void Accept(ShopView shop) => AtShop(shop.Trader, ShopAct.Accept, shop.Offer?.Worth ?? 0);
    public void TakeBack(ShopView shop) => AtShop(shop.Trader, ShopAct.TakeBack);
    /// <summary>Takes on a job by putting an arrow through the note.</summary>
    public void Pin(ShopView shop, int note) => AtShop(shop.Trader, ShopAct.Pin, note, shop.Notes.Count);
    /// <summary>Gives it up again.</summary>
    public void Unpin(ShopView shop, int note) => AtShop(shop.Trader, ShopAct.Unpin, note, shop.Notes.Count);
    /// <param name="index">Its place among <see cref="Jobs"/>.</param>
    public void Renounce(ShopView shop, int index) => AtShop(shop.Trader, ShopAct.Renounce, index, Jobs.Count);
    /// <summary>Asks a trader who holds out one thing for another.</summary>
    public void Next(ShopView shop) => AtShop(shop.Trader, ShopAct.Next);
    public void HandIn(ShopView shop, int index) => AtShop(shop.Trader, ShopAct.HandIn, index, Jobs.Count);

    /// <summary>Puts what is on the shoulder into a cart.</summary>
    public void LoadCart(uint cart) => Ask(MessageType.LoadCart, cart);

    /// <summary>Takes something out of a cart onto the shoulder.</summary>
    public void UnloadCart(uint cart, ushort item)
    {
        _writer.Begin(MessageType.UnloadCart).UInt32(cart);
        _writer.UInt16(item);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>Ties up the ship that they steer to whatever is close, or unties it.</summary>
    public void TieShip()
    {
        _writer.Begin(MessageType.TieShip);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>Lets go of whatever is on the shoulder, or of the cart.</summary>
    public void PutDown()
    {
        _writer.Begin(MessageType.PutDown);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    public void Craft(Recipe recipe, int count)
    {
        _writer.Begin(MessageType.Craft).UInt16(recipe.Index);
        _writer.Byte((byte)Math.Clamp(count, 1, Crafting.MostAtOnce));
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    public void Repair(int slot)
    {
        _writer.Begin(MessageType.Repair).Byte((byte)slot);
        _writer.UInt16(Pack.Slots[slot].Item);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    public void StopMaking()
    {
        _writer.Begin(MessageType.StopMaking);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>Builds what is on the shoulder.</summary>
    /// <param name="make">A piece to be made of what is in the pack instead.</param>
    /// <param name="fromHand">Whether it is in hand.</param>
    public void Place(in Site site, PieceKind? make = null, bool fromHand = false)
    {
        _writer.Begin(MessageType.Place).VarUInt(site.Building);
        _writer.Byte((byte)(site.At.Facing | (make != null ? 4 : 0) | (fromHand ? 8 : 0) | site.At.Spot << 4));
        site.At.Write(_writer);
        if (site.Building == 0)
        {
            _writer.Vector3(site.Origin);
            _writer.Single(site.Yaw);
        }
        if (make != null)
            _writer.Byte(make.Index);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>Sets up what is in hand in front of the player. See <see cref="Standing"/>.</summary>
    /// <param name="make">What to make out of the pack and set up instead.</param>
    public void StandUp(float yaw, float ahead = Standing.Nearest, float turned = 0f, ItemKind? make = null)
    {
        _writer.Begin(MessageType.StandUp).Bool(make != null);
        _writer.UInt16(make?.Index ?? Pack.Slots[Hand].Item);
        _writer.Single(yaw);
        _writer.Single(ahead);
        _writer.Single(turned);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>Wakes the figurehead of the ship that the player steers.</summary>
    public void WakeFigure()
    {
        _writer.Begin(MessageType.WakeFigure);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>Digs a cellar with the hatch that is in hand or chosen. Its stairs start here.</summary>
    public void PlaceHatch(Vector3 at, PieceKind? make = null) => Place(new Site(0, default, at), make, fromHand: make == null);

    /// <summary>For automated checks, which slot of those at hand holds something that can be built, or -1.</summary>
    public int Brought
    {
        get
        {
            for (int i = 0; i < Pack.HandSlots; i++)
                if (Pack.KindIn(i) is { Found: false } kind && Data.PieceOf(kind) != null)
                    return i;
            return -1;
        }
    }

    /// <summary>For automated checks, builds that, and goes back to what was in hand before.</summary>
    public void PlaceBrought(in Site site)
    {
        int before = Hand;
        if (Brought is >= 0 and var slot && slot != Hand)
            Hold(slot);
        Place(site, fromHand: true);
        if (before != Hand)
            Hold(before);
    }

    /// <summary>For automated checks, takes what stands by itself in hand and sets it up. False if there is none, or it has to come to hand first.</summary>
    public bool StandBrought(float yaw)
    {
        int slot = Pack.Slots.ToList().FindIndex(s => !s.Empty && Data.Items[s.Item].Stands != null);
        if (slot >= Pack.HandSlots)
            MoveItem(slot, Hand, Pack.Slots[slot].Count);
        if (slot is < 0 or >= Pack.HandSlots)
            return false;
        Hold(slot);
        StandUp(yaw);
        return true;
    }

    private void AskPiece(MessageType type, uint id)
    {
        _writer.Begin(type).VarUInt(id);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <param name="apart">Whether a piece of a ship goes back into the pack as what it was made of, for which it takes no hammer.</param>
    public void TakeDown(uint piece, bool apart = false)
    {
        _writer.Begin(MessageType.TakeDown).VarUInt(piece);
        _writer.Bool(apart);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }
    /// <summary>Repairs a piece with the hammer in hand.</summary>
    public void Mend(uint piece) => AskPiece(MessageType.Mend, piece);
    /// <summary>Asks how worn a piece is. See <see cref="Condition"/>.</summary>
    public void Inspect(uint piece) => AskPiece(MessageType.Inspect, piece);
    /// <summary>Opens or closes a door, or opens a chest.</summary>
    public void UsePiece(uint piece) => AskPiece(MessageType.UsePiece, piece);
    /// <summary>Takes a workbench along, or a campfire apart.</summary>
    public void TakeBench(uint id) => Ask(MessageType.TakeBench, id);

    /// <summary>Moves things between the pack and the open chest, or within the chest.</summary>
    public void MoveInChest(bool fromChest, int from, bool toChest, int to, int count)
    {
        if (Chest == null)
            return;
        _writer.Begin(MessageType.MoveInChest).Bool(fromChest);
        _writer.Byte((byte)from);
        _writer.Bool(toChest);
        _writer.Byte((byte)to);
        _writer.UInt16((fromChest ? Chest : Pack).All[from].Item);
        _writer.UInt16((ushort)count);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    public void CloseChest()
    {
        if (ChestId == 0)
            return;
        (ChestId, Chest) = (0, null);
        _closing++;
        _writer.Begin(MessageType.CloseChest);
        _net.Send(0, _writer.Span, Delivery.Reliable);
        ChestChanged?.Invoke();
    }

    /// <summary>Chooses whether someone the player has met may build here, and open doors and chests.</summary>
    public void Allow(string name, bool allowed)
    {
        _writer.Begin(MessageType.Allow).String(name);
        _writer.Bool(allowed);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>The clan the player is in, or null.</summary>
    public ClanInfo? Clan { get; private set; }
    /// <summary>For how many more seconds they can't be in a clan, as of when that was last heard.</summary>
    public int ClanWait { get; private set; }
    public event Action? ClanChanged;
    /// <summary>Someone asks the player to join: the clan, and who.</summary>
    public event Action<string, string>? Invited;
    public event Action<ClanProblem>? ClanRefused;

    /// <param name="name">Of the new clan, or of whoever to invite or send away.</param>
    public void AskClan(ClanWish wish, string name = "")
    {
        _writer.Begin(MessageType.Clan).Byte((byte)wish);
        if (wish is ClanWish.Found or ClanWish.Invite or ClanWish.Accept or ClanWish.Expel)
            _writer.String(name);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>Throws out the fishing line. Does nothing without a rod in hand or enough water there.</summary>
    public void Cast(float x, float z)
    {
        _writer.Begin(MessageType.Cast).Single(x);
        _writer.Single(z);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>Pulls the line in, with whatever bites at that moment.</summary>
    public void Reel()
    {
        _writer.Begin(MessageType.Reel);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>Plants one of what is in a slot of the pack.</summary>
    private static NewTree[] ReadTrees(ref PacketReader r)
    {
        var trees = new List<NewTree>();
        for (uint n = r.VarUInt(); n > 0 && !r.Failed; n--)
        {
            byte index = r.Byte(), kind = r.Byte(), at = r.Byte();
            bool grown = (kind & 0x80) != 0;
            var tree = new NewTree(index, (PropKind)(kind & 0x7F), (byte)(at & 15), (byte)(at >> 4), grown, grown ? r.Single() : 0f);
            if (tree.Valid && !r.Failed && trees.TrueForAll(t => t.Index != index))
                trees.Add(tree);
        }
        return [.. trees];
    }

    /// <summary>The server answered how worn a piece is, and whether they may do as they like with it.</summary>
    public event Action<uint, float, bool>? ConditionTold;
    /// <summary>Something built was damaged: by whom or 0 for a blast, how worn it is now, and whether its owners are away.</summary>
    public event Action<uint, uint, float, bool>? PieceStruck;
    /// <summary>Someone lit a charge: its id, where it lies, and for how many seconds it burns.</summary>
    public event Action<uint, Vector3, float>? ChargeSet;
    public event Action<uint, Vector3>? Blast;
    /// <summary>Someone lit a rocket: which item, on what it stands and where there, in how many seconds it flies up, and how.</summary>
    public event Action<ushort, ushort, Vector3, float, Rocket>? RocketLit;

    /// <summary>Someone used a staff, the player too: who, what for, where their feet were, and which way they looked.</summary>
    public event Action<uint, Spell, Vector3, float, float>? SpellCast;
    /// <summary>One of the player's own charms did something: which place on the belt.</summary>
    public event Action<int>? CharmWoke;
    /// <summary>A power does something at a place, now or for a while.</summary>
    public event Action<DeedInfo>? DeedSeen;
    /// <summary>Someone near tried their luck, or a music box plays.</summary>
    public event Action<LuckInfo>? LuckSeen;
    /// <summary>There is something to say about the legendary power of the player.</summary>
    public event Action<LegendNote>? LegendSaid;
    /// <summary>A figurehead does something, or still rests.</summary>
    public event Action<FigureInfo>? FigureWoke;
    private long _restsUntil;
    /// <summary>For how many seconds the legendary power of the player still rests.</summary>
    public int PowerRests => (int)Math.Max(0, (_restsUntil - Environment.TickCount64 + 999) / 1000);

    private readonly Dictionary<uint, Landrise> _rises = [];
    /// <summary>Land that rises near the player right now.</summary>
    public IReadOnlyCollection<Landrise> Rises => _rises.Values;

    /// <summary>The number of the last input before which the ground lifted the player.</summary>
    private uint _lastLifted;

    /// <summary>Lets the ground rise in the same tick as on the server, and whoever stands on it along with it.</summary>
    /// <returns>How far it lifted the player.</returns>
    private float RaiseGround(double tick)
    {
        if (_rises.Count == 0 || Terrain is not { } land)
            return 0f;
        ref var at = ref Predicted.Position;
        float before = at.Y;
        foreach (var rise in _rises.Values.ToList())
        {
            float was = land.StandingHeightAt(at.X, at.Z);
            rise.Play((uint)Math.Max(0.0, Math.Floor(tick + 0.001)), Builds);
            if (Predicted.Frame == 0)
                at.Y = rise.Carry(at, was, Builds);
            if (rise.Over)
                _rises.Remove(rise.Id);
        }
        return at.Y - before;
    }

    /// <summary>For how many seconds the luck of the player still rests, or 0 if nobody tempts it here.</summary>
    public event Action<int>? LuckRests;
    /// <summary>One of those ended early.</summary>
    public event Action<uint>? DeedOver;
    /// <summary>A ward: its number, the island it is on, where on that, its radius, and for how many seconds it stays.</summary>
    public event Action<uint, ushort, Vector3, float, float, bool>? WardRaised;
    /// <summary>What part of a ward is left. At 0 it is gone.</summary>
    public event Action<uint, float>? WardStruck;

    /// <summary>Lightning or a rock is about to come down: where, and at which tick of the server.</summary>
    public event Action<StrikeKind, ushort, Vector3, uint>? Strike;

    /// <summary>A gun or cannon was fired: where, and whether it was a cannon.</summary>
    public event Action<Vector3, bool>? Shot;

    /// <summary>Loads the gun in hand. That takes a few seconds, like making something.</summary>
    public void LoadGun()
    {
        _writer.Begin(MessageType.LoadGun).Byte((byte)Hand);
        _writer.UInt16(Pack.Slots[Hand].Item);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>Loads a cannon, or fires it to where someone looks, as far as it can turn there.</summary>
    public void UseCannon(uint id, bool fires, float yaw, float pitch)
    {
        _writer.Begin(MessageType.UseCannon).UInt32(id);
        _writer.Bool(fires);
        _writer.Single(MathF.IEEERemainder(yaw, MathF.Tau));
        _writer.Single(pitch);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>Loads a cannon on the ship they are on, or fires it to where someone looks, as seen from its deck.</summary>
    public void UseShipCannon(uint piece, bool fires, float yaw, float pitch)
    {
        _writer.Begin(MessageType.UseShipCannon).VarUInt(piece);
        _writer.Bool(fires);
        _writer.Single(MathF.IEEERemainder(yaw, MathF.Tau));
        _writer.Single(pitch);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>Ropes between ships and behind bolts that are in the air.</summary>
    public IReadOnlyCollection<ShipRope> Ropes => _ropes.Values;
    private readonly Dictionary<uint, ShipRope> _ropes = [];
    /// <summary>A rope was shot, holds now or is gone: what it was before, and what it is now.</summary>
    public event Action<ShipRope, ShipRope>? RopeChanged;

    /// <summary>A mooring post told where all of their ships are.</summary>
    public event Action<IReadOnlyList<ShipSpot>>? ShipsFound;

    /// <summary>Sets down a charge and lights it.</summary>
    public void SetCharge(int slot, Vector3 at)
    {
        _writer.Begin(MessageType.SetCharge).Byte((byte)slot);
        _writer.UInt16(Pack.Slots[slot].Item);
        _writer.Vector3(at);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>Sticks a rocket into the ground and lights it.</summary>
    public void LightRocket(int slot)
    {
        _writer.Begin(MessageType.LightRocket).Byte((byte)slot);
        _writer.UInt16(Pack.Slots[slot].Item);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    public void Plant(int slot, int x, int z)
    {
        _writer.Begin(MessageType.Plant).Byte((byte)slot);
        _writer.UInt16(Pack.Slots[slot].Item);
        _writer.Int16((short)x);
        _writer.Int16((short)z);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <param name="early">Whether to pull it up if it isn't ripe, which only gives back what was planted.</param>
    public void Harvest(int x, int z, bool early = false)
    {
        _writer.Begin(MessageType.Harvest).Int16((short)x);
        _writer.Int16((short)z);
        _writer.Bool(early);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>Forms snowballs out of the snow underfoot.</summary>
    public void FormSnow()
    {
        _writer.Begin(MessageType.FormSnow);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    public void Drink()
    {
        _writer.Begin(MessageType.Drink);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>Puts on what is in a slot of the pack. Whatever was worn there goes where that was.</summary>
    /// <summary>Only for films: nothing else is put on over a costume.</summary>
    public bool InCostume { get; set; }
    public void Wear(int slot)
    {
        if (!InCostume)
            MoveItem(slot, PlaceFor(Data.Items[Pack.Slots[slot].Item].Worn), 1);
    }

    /// <summary>Where something would go that is worn there. A charm takes the first free place, or else that of the first one.</summary>
    private int PlaceFor(WornOn place) => Pack.SlotFor(place) + (place == WornOn.Charm ? Math.Max(0, Enumerable.Range(0, Pack.CharmSlots).FirstOrDefault(i => Pack.All[Pack.SlotFor(place) + i].Empty)) : 0);

    /// <summary>Takes off what is worn. Returns false if there is no room for it.</summary>
    public bool TakeOff(WornOn place, int which = 0)
    {
        int free = Pack.Slots.ToList().FindIndex(s => s.Empty);
        if (free >= 0)
            MoveItem(Pack.SlotFor(place) + which, free, 1);
        return free >= 0;
    }

    /// <summary>Eats one of what is in a slot of the pack, or drinks from it.</summary>
    public void Eat(int slot)
    {
        _writer.Begin(MessageType.Eat).Byte((byte)slot);
        _writer.UInt16(Pack.Slots[slot].Item);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>Takes in an essence or eats a strange fruit from a slot of the pack, for good.</summary>
    public void TryLuck(int slot)
    {
        _writer.Begin(MessageType.TryLuck).Byte((byte)slot);
        _writer.UInt16(Pack.All[slot].Item);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    public void Absorb(int slot)
    {
        _writer.Begin(MessageType.Absorb).Byte((byte)slot);
        _writer.UInt16(Pack.Slots[slot].Item);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    private ushort _said;
    /// <summary>Someone nearby says something: who, which piece of it, how loudly, and the packed sound.</summary>
    public event HeardHandler? Heard;
    public delegate void HeardHandler(uint speaker, ushort sequence, Loudness loudness, ReadOnlySpan<byte> sound);
    private readonly HashSet<uint> _muting = [];
    /// <summary>The player now hears someone again, or no longer, because they asked for it. Not raised for someone muted long ago who comes near, as that would give them away.</summary>
    public event Action<uint, bool>? MuteChanged;

    /// <summary>Says something to whoever is near.</summary>
    /// <param name="sound">Packed sound of <see cref="VoiceRules.FrameMs"/>.</param>
    public void Say(Loudness loudness, ReadOnlySpan<byte> sound)
    {
        if (!Joined)
            return;
        _writer.Begin(MessageType.Voice).UInt16(++_said);
        _writer.Byte((byte)loudness);
        _writer.Bytes(sound);
        _net.Send(0, _writer.Span, Delivery.Unreliable);
    }

    /// <summary>Lets time pass between two things said, so that a pause isn't taken for a loss.</summary>
    public void Pause() => _said += 100;

    public void Mute(uint id, bool mute)
    {
        _muting.Add(id);
        _writer.Begin(MessageType.Mute).VarUInt(id);
        _writer.Bool(mute);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>Whether taking in one of these would still do anything.</summary>
    public bool Gains(Power power) => Data.Powers?.Helps(Powers[power]) == true;

    /// <summary>Puts one of what is in a slot of the pack on a fire: a pot, or into the pot an ingredient or a drink of water.</summary>
    public void PutOn(uint fire, int slot)
    {
        _writer.Begin(MessageType.Cook).UInt32(fire);
        _writer.Bool(true);
        _writer.Byte((byte)slot);
        _writer.UInt16(Pack.Slots[slot].Item);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>Takes a portion out of the pot on a fire, or the pot itself if nothing is in it.</summary>
    public void TakeOff(uint fire)
    {
        if (Objects.GetValueOrDefault(fire)?.Pot is not { } pot)
            return;
        _writer.Begin(MessageType.Cook).UInt32(fire);
        _writer.Bool(false);
        _writer.Byte(pot.Seen);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>Puts one of what is in a slot of the pack on a fire.</summary>
    public void AddFuel(uint fire, int slot)
    {
        _writer.Begin(MessageType.AddFuel).UInt32(fire);
        _writer.Byte((byte)slot);
        _writer.UInt16(Pack.Slots[slot].Item);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>For testing: changes the weather over this region for everyone.</summary>
    public void ChangeSky(SkyKind sky)
    {
        _writer.Begin(MessageType.ChangeSky).Byte((byte)sky);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>For testing: moves the time of day on for everyone.</summary>
    /// <param name="part">Up to 1, for a whole day.</param>
    public void SkipTime(float part)
    {
        _writer.Begin(MessageType.SkipTime).Single(part);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>For testing: puts an animal in front of the player.</summary>
    public void Summon(CreatureKind kind)
    {
        _writer.Begin(MessageType.Summon).Byte((byte)kind);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>For testing: creates a cart in front of the player.</summary>
    public void MakeCart(ObjectKind kind = ObjectKind.Cart, BoatKind boat = default)
    {
        _writer.Begin(MessageType.MakeCart).Byte((byte)kind);
        _writer.Byte((byte)boat);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>For testing: creates items.</summary>
    public void GiveItem(ushort item, int count, Trait traits = Trait.None, Find find = default)
    {
        _writer.Begin(MessageType.GiveItem).UInt16(item);
        _writer.UInt16((ushort)count);
        _writer.Byte((byte)traits);
        _writer.Bool(find.Made);
        if (find.Made)
            find.Write(_writer);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    /// <summary>For tests, like <see cref="GiveItem"/>.</summary>
    public void LearnGift(Gift gift)
    {
        _writer.Begin(MessageType.LearnGift);
        gift.Write(_writer);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    private void SendHello()
    {
        _writer.Begin(MessageType.Hello).UInt16(SimConfig.ProtocolVersion);
        _writer.String(_name);
        Guise.Write(_writer);
        _writer.Bytes(Key?.Public ?? []);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    private void Answer(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> salt)
    {
        byte[] words = PlayerKey.Words(nonce, _name.Trim(), Key?.Public ?? []);
        _writer.Begin(MessageType.Prove).Bytes(salt.Length > 0 && Password.Trim() != "" ? PlayerKey.Prove(PlayerKey.Stretch(Password, salt), words) : []);
        _writer.Bytes(Key?.Sign(words) ?? []);
        _net.Send(0, _writer.Span, Delivery.Reliable);
    }

    private void SendInputs(double now)
    {
        int count = Math.Min(InputRepeat, _history.Count);
        double view = ViewTick(now);
        uint whole = (uint)view;
        _writer.Begin(MessageType.Input).UInt32(_sequence);
        _writer.Single(Math.Clamp((float)(view - whole), 0f, 0.999f));
        _writer.UInt32(whole);
        _writer.Byte((byte)count);
        for (int i = _history.Count - count; i < _history.Count; i++)
            _history[i].Input.Write(_writer);
        _net.Send(0, _writer.Span, Delivery.Unreliable);
    }

    private void OnPacket(int peer, ReadOnlySpan<byte> data)
    {
        BytesReceived += data.Length;
        var r = new PacketReader(data);
        switch ((MessageType)r.Byte())
        {
            case MessageType.Challenge:
                var (nonce, salt) = (r.Bytes(PlayerKey.NonceSize).ToArray(), r.Bytes(PlayerKey.SaltSize).ToArray());
                if (r.Complete && !Joined)
                    Answer(nonce, salt);
                break;
            case MessageType.InQueue:
                if (((int)r.VarUInt(), (int)r.VarUInt()) is var inLine && r.Complete)
                    Queue = inLine;
                break;
            case MessageType.Welcome:
                LocalId = r.UInt32();
                SetClock(r.UInt32());
                Confirmed = Predicted = MoveState.Read(ref r);
                ulong landId = r.UInt32() | (ulong)r.UInt32() << 32;
                ShortcutsAllowed = r.Bool();
                IsAdmin = r.Bool();
                Guise = Guise.Read(ref r) ?? Guise;
                if (landId != 0 && _lands != null)
                {
                    if (_lands(landId) is not { } land)
                    {
                        DisconnectReason = "Your map is different from the server's. Please update your game.";
                        _net.Disconnect(0, DisconnectReason);
                        break;
                    }
                    Terrain = new TerrainMap(land);
                    Terrain.Flora.Wild = Data.Wild;
                    var builds = Builds = new BuildingMap(Data.Building);
                    builds.Protect(Terrain);
                    Crops = new CropMap();
                }
                Joined = !r.Failed;
                break;
            case MessageType.AdminSight:
                if (AdminSight.Read(ref r) is var sight && r.Complete)
                {
                    Sight = sight;
                    SightChanged?.Invoke();
                }
                break;
            case MessageType.Notice:
                if (r.String(1000) is var notice && !r.Failed)
                    Noticed?.Invoke(notice);
                break;
            case MessageType.Announcement:
                if (r.String(AdminSight.MaxNews * 4) is var said2 && !r.Failed)
                    Announced?.Invoke(said2);
                break;
            case MessageType.Watching:
                if ((r.VarUInt(), r.String(SimConfig.MaxNameLength * 4)) is var watched && !r.Failed)
                {
                    Watching = watched;
                    _history.Clear();
                }
                break;
            case MessageType.Soaring:
                if (r.Bool() is var soars && !r.Failed)
                {
                    if (soars && !Soaring)
                        Predicted = new MoveState { Position = Here };
                    Soaring = soars;
                    _history.Clear();
                }
                break;
            case MessageType.GameData:
                try
                {
                    Data = GameData.Parse(r.String(GameData.MaxText), r.String(GameData.MaxText), r.String(GameData.MaxText), r.String(GameData.MaxText));
                    Pack = new Pack(Data);
                }
                catch (InvalidDataException)
                {
                    DisconnectReason = "The server's rules could not be read. Please update your game.";
                    _net.Disconnect(0, DisconnectReason);
                }
                break;
            case MessageType.DayTime:
                if ((r.UInt32(), r.Single()) is var day && !r.Failed)
                    _day = day;
                break;
            case MessageType.Skies:
                for (int i = r.Byte(); i > 0 && !r.Failed; i--)
                {
                    var (biome, from, to, since) = ((Biome)r.Byte(), (SkyKind)r.Byte(), (SkyKind)r.Byte(), r.UInt32());
                    if (!r.Failed && Enum.IsDefined(from) && Enum.IsDefined(to))
                        _skies[biome] = new RegionSky(from, to, since);
                }
                break;
            case MessageType.Vitals:
            {
                var vitals = new Vitals { Most = r.Byte(), Health = r.Byte(), Food = r.Byte(), Water = r.Byte(), Exposure = r.SByte() };
                float feels = r.SByte() / 50f;
                int flags = r.Byte();
                byte effect = r.Byte();
                (vitals.Effect, vitals.Strength, vitals.EffectFor) = ((Effect)(effect & 15), (byte)(effect >> 4), r.Byte() * 10f);
                vitals.Poison = r.Byte();
                if (!r.Failed)
                    (Vitals, Weather, Trouble) = (vitals, (feels, (flags & 1) != 0), (Trouble)(flags >> 1));
                break;
            }
            case MessageType.Heard:
                while (r.Remaining > 0)
                {
                    uint speaker = r.VarUInt();
                    ushort said = r.UInt16();
                    var loudness = (Loudness)r.Byte();
                    var sound = r.Bytes(VoiceRules.MaxBytes);
                    if (!r.Failed && _entities.ContainsKey(speaker))
                        Heard?.Invoke(speaker, said, loudness, sound);
                }
                break;
            case MessageType.Muted:
            {
                uint whom = r.VarUInt();
                bool muted = r.Bool();
                if (r.Complete && _entities.TryGetValue(whom, out var silent))
                {
                    silent.Muted = muted;
                    if (_muting.Remove(whom))
                        MuteChanged?.Invoke(whom, muted);
                }
                break;
            }
            case MessageType.Powers:
                if ((Powers.Read(ref r), r.VarUInt()) is var (powers, rests) && !r.Failed)
                {
                    _restsUntil = Environment.TickCount64 + rests * 1000L;
                    // The first one only tells what was so before.
                    var gained = _powersKnown ? Enum.GetValues<Power>().Where(p => powers[p] > Powers[p]).ToList() : [];
                    bool learned = _powersKnown && powers.Gift != Powers.Gift;
                    (Powers, _powersKnown) = (powers, true);
                    PowersChanged?.Invoke();
                    gained.ForEach(p => Strengthened?.Invoke(p));
                    if (learned)
                        Learned?.Invoke(powers.Gift);
                }
                break;
            case MessageType.Pack:
                if (Pack.Read(ref r, Data) is { } pack)
                {
                    Pack = pack;
                    Pack.Endless = God;
                    PackChanged?.Invoke();
                }
                break;
            case MessageType.Frames:
            {
                var frames = new List<MovingFrame>();
                for (int n = r.UInt16(); n > 0 && !r.Failed; n--)
                    if (MovingFrame.Read(ref r) is var frame && !r.Failed)
                        frames.Add(frame);
                if (!r.Failed)
                {
                    // Whether a vault is open comes with its puzzle, and where its balls lie.
                    Frames.Replace(frames.Select(f => Frames.Get(f.Id) is { } known && known.ShapeSeed == f.ShapeSeed ? f with { Open = known.Open, Balls = known.Balls } : f).ToList());
                    foreach (ushort left in _picked.Keys.Where(id => Frames.Get(id) == null).ToList())
                        _picked.Remove(left);
                    foreach (ushort left in _puzzles.Keys.Where(id => Frames.Get(id) == null).ToList())
                        _ = _puzzles.Remove(left) | _clues.Remove(left);
                }
                break;
            }
            case MessageType.ShipEnter:
                ReadShip(ref r);
                break;
            case MessageType.ShipLeave:
                if (r.UInt16() is var sailed && !r.Failed && Frames.Ship(sailed) != null)
                {
                    // Someone may have taken it apart under them.
                    if (Predicted.Frame == sailed)
                    {
                        var last = Frames.At(sailed, FrameTick(_stepped));
                        var world = last.ToWorld(Predicted.Position);
                        Predicted.Velocity = last.Out(Predicted.Velocity) + last.VelocityAt(world);
                        (Predicted.Frame, Predicted.Position, Predicted.Facing) = (0, world, last.FacingOut(Predicted.Facing));
                    }
                    Frames.RemoveShip(sailed);
                    _shipStates.Remove(sailed);
                    foreach (uint loose in _ropes.Values.Where(rope => rope.From == sailed || rope.To == sailed).Select(rope => rope.Id).ToList())
                        _ropes.Remove(loose);
                }
                break;
            case MessageType.ShipState:
                if ((r.UInt16(), ShipState.Read(ref r)) is var (told, doing) && !r.Failed && Frames.Ship(told) != null)
                    _shipStates[told] = doing;
                break;
            case MessageType.ShipIsMine:
                if ((r.UInt16(), r.Bool()) is var (whose, may) && !r.Failed && Frames.Ship(whose) is { } sails)
                    sails.Mine = may;
                break;
            case MessageType.ShipSpots:
            {
                var spots = new List<ShipSpot>();
                while (r.Remaining > 0 && !r.Failed)
                    spots.Add(ShipSpot.Read(ref r));
                if (!r.Failed)
                    ShipsFound?.Invoke(spots);
                break;
            }
            case MessageType.ShipLegs:
                while (r.Remaining > 0)
                    if ((r.UInt16(), ShipLeg.Read(ref r)) is var (which, leg) && !r.Failed && leg.Sound && Frames.Ship(which) is { } ship)
                    {
                        double tick = FrameTick(_now);
                        var expected = ship.PlacedAt(tick, Frames).Middle;
                        ship.Add(leg);
                        LargestShipJump = MathF.Max(LargestShipJump, Vector3.Distance(expected, ship.PlacedAt(tick, Frames).Middle));
                    }
                break;
            case MessageType.IslandPuzzle:
            {
                var (on, wrong, unlocked) = (r.UInt16(), r.Bool(), r.Bool());
                var stones = new byte[r.Byte()];
                for (int i = 0; i < stones.Length; i++)
                    stones[i] = r.Byte();
                var moves = new List<BallMove>();
                while (!r.Failed && r.Remaining > 0)
                    moves.Add(new BallMove(r.Byte(), r.UInt32(), r.UInt32()));
                if (r.Failed)
                    break;
                _puzzles[on] = new PuzzleState(stones, wrong, [.. moves]);
                if (Frames.Get(on) is { } its && (its.Open != unlocked || moves.Count > 0))
                    Frames.Set(its with { Open = unlocked, Balls = moves.Count == 0 ? [] : IslandShape.Of(its.ShapeSeed, its.Radius).BallsAt(stones, [.. moves]) });
                PuzzleChanged?.Invoke(on);
                break;
            }
            case MessageType.Carries:
                if (((Element)r.Byte(), r.UInt32()) is var carries && !r.Failed)
                    Carries = carries;
                break;
            case MessageType.Whisper:
                if ((r.UInt16(), (Whisper)r.Byte(), (Rune)r.Byte()) is var heeds && !r.Failed)
                    Heeds = heeds;
                break;
            case MessageType.Tablet:
            {
                ushort on = r.UInt16();
                if (!_clues.TryGetValue(on, out var clues))
                    _clues[on] = clues = new Rune?[IslandShape.OrderLength];
                for (int n = r.Byte(); n > 0 && !r.Failed; n--)
                    if ((r.Byte(), (Rune)r.Byte()) is var (place, rune) && !r.Failed && place < clues.Length && Enum.IsDefined(rune))
                        clues[place] = rune;
                TabletRead?.Invoke(on);
                break;
            }
            case MessageType.IslandGone:
                if ((r.UInt16(), new GoneProps(0, r.UInt64(), r.UInt64())) is var (island, picked) && !r.Failed)
                {
                    _picked[island] = picked;
                    IslandPicked?.Invoke(island);
                }
                break;
            case MessageType.EntitiesEnter:
                ReadEnter(ref r);
                break;
            case MessageType.EntitiesLeave:
                for (uint n = r.VarUInt(); n > 0 && !r.Failed; n--)
                    _entities.Remove(r.VarUInt());
                break;
            case MessageType.Snapshot:
                ReadSnapshot(ref r);
                break;
            case MessageType.Ground:
                Terrain?.ReadPatch(ref r);
                break;
            case MessageType.Cellars:
                for (uint n = r.VarUInt(); n > 0 && !r.Failed; n--)
                    if (Cellar.Read(ref r) is var cellar && !r.Failed && Terrain?.AddCellar(cellar) == true)
                        CellarAdded?.Invoke(cellar);
                break;
            case MessageType.Rock:
                for (uint of = r.VarUInt(), n = r.VarUInt(); n > 0 && !r.Failed; n--)
                    if (new RockCell((sbyte)r.Byte(), (sbyte)r.Byte()) is var cell && r.Byte() is var left && !r.Failed)
                        Terrain?.SetRock(of, cell, left == 0 ? RockState.Dug : new RockState((byte)(left - 1)));
                break;
            case MessageType.PropsGone:
                for (uint n = r.VarUInt(); n > 0 && !r.Failed; n--)
                    if (((int)r.Int16(), (int)r.Int16()) is var tile && new GoneProps(r.UInt64(), r.UInt64(), r.UInt64()) is var goneProps
                        && ReadTrees(ref r) is var newTrees && !r.Failed)
                        Terrain?.Flora.Set(tile, goneProps, newTrees);
                break;
            case MessageType.Struck:
                if (StruckInfo.Read(ref r) is var struck && !r.Failed)
                {
                    if (struck.Cut is { } cut)
                        SetScars(struck.Prop, struck.Object, [.. _scars.GetValueOrDefault((struck.Prop, struck.Object)) ?? [], cut]);
                    Struck?.Invoke(struck);
                }
                break;
            case MessageType.Scars:
            {
                PropId? carved = r.Bool() ? PropId.Read(ref r) : null;
                uint carvedItem = carved == null ? r.VarUInt() : 0;
                var all = new List<Scar>();
                for (int n = r.Byte(); n > 0 && !r.Failed; n--)
                    all.Add(Scar.Read(ref r));
                if (!r.Failed)
                    SetScars(carved, carvedItem, all);
                break;
            }
            case MessageType.Held:
            {
                uint holder = r.VarUInt();
                var (hand, find, shoulder, load, head, dress, arm, shield, hat) = (ReadHeld(ref r), ReadFind(ref r), ReadHeld(ref r), ReadFind(ref r), ReadHeld(ref r), Dress.Read(ref r, Data), ReadHeld(ref r), ReadFind(ref r), ReadFind(ref r));
                var rides = Ridden.Read(ref r);
                var under = (Spell)r.Byte();
                var wings = ReadHeld(ref r);
                if (holder == LocalId)
                    (Shoulder, ShoulderFind, Rides) = (shoulder, load, rides);
                else if (_entities.TryGetValue(holder, out var other))
                    (other.Held, other.Find, other.Shoulder, other.ShoulderFind, other.Head, other.Dress, other.Arm, other.Shield, other.Hat, other.Rides, other.Under, other.Wings) = (hand, find, shoulder, load, head, dress, arm, shield, hat, rides, under, wings);
                break;
            }
            case MessageType.Rope:
            {
                uint roped = r.VarUInt();
                (ushort, Vector3)? hook = r.Bool() ? (r.UInt16(), r.Vector3()) : null;
                if (!r.Failed && _entities.TryGetValue(roped, out var climber))
                    climber.Rope = hook;
                break;
            }
            case MessageType.Flyers:
            {
                var all = new List<WildFlyer>();
                for (uint n = r.VarUInt(); n > 0 && !r.Failed; n--)
                    all.Add(WildFlyer.Read(ref r));
                if (r.Failed)
                    break;
                _flyers.Clear();
                foreach (var one in all)
                    _flyers[one.Id] = one;
                break;
            }
            case MessageType.FlyerNews:
                if (((FlyerNews)r.Byte(), new FlyerKind(r.VarUInt()), (int)r.Byte()) is var (news, about, much) && !r.Failed)
                    FlyerTold?.Invoke(news, about, much);
                break;
            case MessageType.TameFlight:
                if (TameFlight.Read(ref r) is { } trip)
                    _flights[trip.Id] = trip;
                break;
            case MessageType.ShipRope:
            {
                var rope = new ShipRope(r.VarUInt(), r.VarUInt(), r.UInt16(), r.VarUInt(), r.UInt16(), r.Vector3(), r.Vector3(), r.VarUInt(), r.Byte(), r.VarUInt());
                if (r.Failed || !float.IsFinite(rope.At.LengthSquared() + rope.Way.LengthSquared()))
                    break;
                var before = _ropes.GetValueOrDefault(rope.Id);
                if (rope.Gone)
                    _ropes.Remove(rope.Id);
                else
                    _ropes[rope.Id] = rope;
                RopeChanged?.Invoke(before, rope);
                break;
            }
            case MessageType.PirateNews:
                if (((PirateNews)r.Byte(), r.UInt16()) is var (told2, pirates) && !r.Failed && Enum.IsDefined(told2))
                {
                    _hunters.Remove(pirates);
                    if (told2 == PirateNews.Hunts)
                        _hunters.Add(pirates);
                    PiratesTold?.Invoke(told2, pirates);
                }
                break;
            case MessageType.Fed:
                if ((r.VarUInt(), (int)r.Byte(), (int)r.Byte()) is var (fed, meals, takes) && !r.Failed)
                    Fed?.Invoke(fed, meals, takes);
                break;
            case MessageType.Shop:
                if (ShopView.Read(ref r, Data) is not { } shop)
                    break;
                var wasThere = _shops.GetValueOrDefault(shop.Trader);
                if (shop.Pose == null)
                    _shops.Remove(shop.Trader);
                else
                    _shops[shop.Trader] = shop;
                ShopChanged?.Invoke(shop, wasThere);
                break;
            case MessageType.Jobs:
                if (Job.ReadAll(ref r) is var jobs && !r.Failed)
                {
                    Jobs = jobs;
                    JobsChanged?.Invoke();
                }
                break;
            case MessageType.Dealt:
                if (((TradeResult)r.Byte(), (int)r.VarUInt()) is var (result, coins) && !r.Failed)
                    Dealt?.Invoke(result, coins);
                break;
            case MessageType.Cargo:
                if (_objects.GetValueOrDefault(r.VarUInt()) is { } cart && ReadCargo(ref r) is { } cargo)
                {
                    cart.Cargo = cargo;
                    ObjectChanged?.Invoke(cart);
                }
                break;
            case MessageType.Fire:
            {
                uint since = r.UInt32();
                if (_objects.GetValueOrDefault(r.VarUInt()) is { } fire && r.VarUInt() is var seconds && PotView.Read(ref r, Data.Items.Count) is var pot && !r.Failed)
                {
                    fire.BurnsUntil = since + seconds * (double)SimConfig.TickRate;
                    var before = fire.Pot;
                    fire.Pot = pot;
                    PotChanged?.Invoke(fire, before);
                }
                break;
            }
            case MessageType.Making:
                ReadMaking(ref r);
                break;
            case MessageType.Known:
            {
                var before = _known.ToHashSet();
                for (uint n = r.VarUInt(); n > 0 && !r.Failed; n--)
                    if (r.VarUInt() is var item && !r.Failed && item < Data.Items.Count)
                        _known.Add((ushort)item);
                if (Data.Recipes.Where(recipe => recipe.KnownTo(_known) && !recipe.KnownTo(before)).ToList() is { Count: > 0 } revealed)
                    Revealed?.Invoke(revealed);
                break;
            }
            case MessageType.BuildingEnter:
            {
                uint id = r.VarUInt();
                var origin = r.Vector3();
                float yaw = r.Single();
                if (!r.Failed && Builds?.Buildings.ContainsKey(id) == true)
                    // The ground may have lifted it.
                    Builds.Open(id, origin, yaw);
                for (uint n = r.VarUInt(); n > 0 && !r.Failed && Builds != null; n--)
                    if (Piece.Read(ref r, Data) is { } piece)
                        Builds.Add(Builds.Open(id, origin, yaw), piece);
                break;
            }
            case MessageType.BuildingLeave:
                Builds?.Forget(r.VarUInt());
                break;
            case MessageType.PieceBuilt:
                uint house = r.VarUInt();
                if (Built.FirstOrDefault(b => b.Map.Buildings.ContainsKey(house)).Map is { } into && Piece.Read(ref r, Data) is { } built)
                    into.Add(into.Buildings[house], built);
                break;
            case MessageType.PiecesGone:
                for (uint n = r.VarUInt(); n > 0 && !r.Failed; n--)
                    if (r.VarUInt() is var gone)
                        FindPiece(gone)?.Map.Remove(gone);
                break;
            case MessageType.PieceOpen:
                if (r.VarUInt() is var door && r.Bool() is var open && !r.Failed)
                    FindPiece(door)?.Map.SetOpen(door, open);
                break;
            case MessageType.Condition:
            {
                var (piece, worn, mine, cost) = (r.VarUInt(), r.Byte() / 100f, r.Bool(), new List<(ItemKind, int)>());
                for (int i = r.Byte(); i > 0 && !r.Failed; i--)
                    if ((r.UInt16(), r.UInt16()) is var (item, count) && item < Data.Items.Count)
                        cost.Add((Data.Items[item], count));
                if (!r.Failed)
                {
                    Condition = (piece, worn, mine, cost);
                    ConditionTold?.Invoke(piece, worn, mine);
                }
                break;
            }
            case MessageType.PieceStruck:
                if ((r.VarUInt(), r.VarUInt(), r.Byte() / 100f, r.Bool()) is var (striker, struckPiece, nowWorn, tough) && !r.Failed)
                {
                    if (Condition is { } shown && shown.Piece == struckPiece)
                        Condition = shown with { Worn = nowWorn };
                    PieceStruck?.Invoke(striker, struckPiece, nowWorn, tough);
                }
                break;
            case MessageType.ChargeSet:
                if ((r.VarUInt(), r.Vector3(), r.VarUInt()) is var (lit, laid, fuse) && !r.Failed)
                    ChargeSet?.Invoke(lit, laid, fuse / (float)SimConfig.TickRate);
                break;
            case MessageType.Blast:
                if ((r.VarUInt(), r.Vector3()) is var (blown, blownAt) && !r.Failed)
                    Blast?.Invoke(blown, blownAt);
                break;
            case MessageType.RocketLit:
                if ((r.UInt16(), r.UInt16(), r.Vector3(), r.Vector3(), r.VarUInt(), r.UInt32()) is var (rocket, stands, stuck, seenAt, hisses, seed) && !r.Failed && rocket < Data.Items.Count)
                    RocketLit?.Invoke(rocket, Frames.Has(stands) ? stands : (ushort)0, Frames.Has(stands) ? stuck : seenAt, hisses / (float)SimConfig.TickRate, new Rocket(seed));
                break;
            case MessageType.SpellCast:
                if ((r.VarUInt(), (Spell)r.Byte(), r.Vector3(), r.Single(), r.Single()) is var (caster, spell, castAt, castYaw, castPitch) && !r.Failed)
                    SpellCast?.Invoke(caster, spell, castAt, castYaw, castPitch);
                break;
            case MessageType.DeedSeen:
                if ((r.VarUInt(), (Spell)r.Byte(), r.VarUInt(), (ushort)r.VarUInt(), r.Vector3(), r.Single()) is var (actId, deedDone, doneBy, doneOn, doneAt, doneYaw)
                    && (r.Single(), r.Single(), r.Single(), r.Single(), r.Bool()) is var (deedReach, deedFar, deedWarns, deedLasts, deedStood) && !r.Failed && Items.Deed.Of(deedDone) is { } known)
                    DeedSeen?.Invoke(new DeedInfo(actId, known, doneBy, doneOn, doneAt, doneYaw, deedReach, deedFar, deedWarns, deedLasts, deedStood));
                break;
            case MessageType.DeedOver:
                if (r.VarUInt() is var overId && !r.Failed)
                    DeedOver?.Invoke(overId);
                break;
            case MessageType.LuckSeen:
                if ((r.VarUInt(), Find.Read(ref r), (ushort)r.VarUInt(), r.Vector3(), r.Single(), r.Byte(), (Fate)r.Byte(), r.Single()) is var (luckBy, luckFind, luckOn, luckAt, luckYaw, luckRoll, luckFate, luckSeconds) && !r.Failed && luckFind is { Fine: true, Family: FindSort.Luck })
                    LuckSeen?.Invoke(new LuckInfo(luckBy, luckFind, luckOn, luckAt, luckYaw, luckRoll, luckFate, luckSeconds));
                break;
            case MessageType.LandRises:
                if ((r.VarUInt(), r.UInt32(), r.Bool() ? r.Single() : float.NaN, (LandNews)r.Byte()) is var (rising, risesAt, level, landNews) && !r.Failed && Terrain is { } lifted)
                {
                    if (!_rises.TryGetValue(rising, out var rise))
                        _rises[rising] = rise = new Landrise(lifted, rising, level);
                    if (landNews == LandNews.Ends)
                        rise.End(risesAt);
                    else if (landNews == LandNews.Block)
                    {
                        if (LandBlock.Read(ref r) is { } block)
                            rise.Add(risesAt, block);
                    }
                    else if ((r.Single(), r.Single(), r.Single(), r.Single()) is var (riseX, riseZ, riseWide, riseHigh) && !r.Failed && riseWide is > 0f and <= Landrise.Broad && MathF.Abs(riseX) + MathF.Abs(riseZ) < 1e6f)
                        rise.Add(new LandStamp(risesAt, new Vector2(riseX, riseZ), riseWide, riseHigh));
                }
                break;
            case MessageType.LegendSays:
                if ((LegendNote)r.Byte() is var note && !r.Failed)
                    LegendSaid?.Invoke(note);
                break;
            case MessageType.FigureWoke:
                if (FigureInfo.Read(ref r) is var figure && !r.Failed && Enum.IsDefined(figure.Deed) && Frames.Ship(figure.Ship) != null)
                    FigureWoke?.Invoke(figure);
                break;
            case MessageType.LuckRests:
                if (r.UInt16() is var luckRests && !r.Failed)
                    LuckRests?.Invoke(luckRests);
                break;
            case MessageType.CharmWoke:
                if (r.Byte() is < Pack.CharmSlots and var woke && !r.Failed)
                    CharmWoke?.Invoke(woke);
                break;
            case MessageType.WardRaised:
                if ((r.VarUInt(), (ushort)r.VarUInt(), r.Vector3(), r.Single(), r.Single(), r.Bool()) is var (ward, wardOn, wardAt, wide, lasts, stood) && !r.Failed)
                    WardRaised?.Invoke(ward, wardOn, wardAt, wide, lasts, stood);
                break;
            case MessageType.WardStruck:
                if ((r.VarUInt(), r.Byte()) is var (struckWard, share) && !r.Failed)
                    WardStruck?.Invoke(struckWard, share / 100f);
                break;
            case MessageType.Strike:
                if (((StrikeKind)r.Byte(), r.UInt16(), r.Vector3(), r.UInt32()) is var (strike, struckOn, struckAt, lands) && !r.Failed && Enum.IsDefined(strike) && Frames.Has(struckOn))
                    Strike?.Invoke(strike, struckOn, struckAt, lands);
                break;
            case MessageType.Shot:
                if ((r.Vector3(), r.Bool()) is var (firedAt, cannon) && !r.Failed)
                    Shot?.Invoke(firedAt, cannon);
                break;
            case MessageType.Refused:
                BuildRefused?.Invoke((BuildProblem)r.Byte());
                break;
            case MessageType.Chest:
            {
                uint chestId = r.VarUInt();
                var chest = chestId == 0 ? null : Pack.Read(ref r, Data, chest: true);
                if (r.Failed)
                    break;
                // Until the server answers that it is closed, news about it is old and must not open it again.
                if (_closing > 0)
                {
                    _closing -= chestId == 0 ? 1 : 0;
                    break;
                }
                if (chest == null && Chest == null)
                    break;
                (ChestId, Chest) = (chest == null ? 0 : chestId, chest);
                ChestChanged?.Invoke();
                break;
            }
            case MessageType.People:
            {
                var people = new List<(string, bool)>();
                for (uint n = r.VarUInt(); n > 0 && !r.Failed; n--)
                    people.Add((r.String(SimConfig.MaxNameLength * 4), r.Bool()));
                if (r.Failed)
                    break;
                People = people;
                PeopleChanged?.Invoke();
                break;
            }
            case MessageType.ClanIs:
            {
                var (its, wait, me) = (r.String(SimConfig.MaxNameLength * 4), r.VarUInt(), (int)r.VarUInt());
                var members = new List<(string, bool)>();
                for (uint n = r.VarUInt(); n > 0 && !r.Failed; n--)
                    members.Add((r.String(SimConfig.MaxNameLength * 4), r.Bool()));
                if (r.Failed)
                    break;
                (Clan, ClanWait) = (its == "" ? null : new ClanInfo(its, members, me), (int)wait);
                ClanChanged?.Invoke();
                break;
            }
            case MessageType.Invited:
                if ((r.String(SimConfig.MaxNameLength * 4), r.String(SimConfig.MaxNameLength * 4)) is var (asking, asker) && !r.Failed)
                    Invited?.Invoke(asking, asker);
                break;
            case MessageType.ClanRefused:
                if ((ClanProblem)r.Byte() is var why && !r.Failed)
                    ClanRefused?.Invoke(why);
                break;
            case MessageType.ToolBroke:
                if (r.UInt16() is var broken && !r.Failed && broken < Data.Items.Count)
                    ToolBroke?.Invoke(Data.Items[broken]);
                break;
            case MessageType.Greeting:
                Greeted?.Invoke(r.UInt32());
                break;
            case MessageType.Met:
                uint met = r.UInt32();
                string name = r.String(SimConfig.MaxNameLength * 4);
                if (r.Failed)
                    break;
                if (_entities.TryGetValue(met, out var friend))
                    friend.Name = name;
                Met?.Invoke(met, name);
                break;
            case MessageType.Died:
            {
                var (cause, by) = ((DeathCause)r.Byte(), r.String(SimConfig.MaxNameLength * 4));
                Woke = (Waking)r.Byte();
                Died?.Invoke(cause, by);
                break;
            }
            case MessageType.Bed:
                (_bed, _bedReady) = (r.VarUInt(), _now + r.VarUInt());
                BedChanged?.Invoke();
                break;
            case MessageType.Slept:
            {
                var sleep = new Sleep(r.VarUInt(), (SleepFate)r.Byte(), (DeathCause)r.Byte(), r.String(SimConfig.MaxNameLength * 4));
                Woke = (Waking)r.Byte();
                if (!r.Failed)
                    Slept?.Invoke(sleep);
                break;
            }
            case MessageType.ObjectsEnter:
            {
                uint tick = r.UInt32();
                for (uint n = r.VarUInt(); n > 0 && !r.Failed; n--)
                {
                    uint id = r.VarUInt();
                    if (ObjectForm.Read(ref r) is not { } form)
                        break;
                    bool resting = r.Bool();
                    ushort on = (ushort)r.VarUInt();
                    var pose = ObjectPose.Read(ref r);
                    var items = form.Kind == ObjectKind.Drop ? ItemStack.Read(ref r) : default;
                    var load = form.HasCargo ? ReadCargo(ref r) : [];
                    uint fire = form.Kind == ObjectKind.Campfire ? r.VarUInt() : 0, burns = fire >> 1;
                    var pot = form.Kind == ObjectKind.Campfire ? PotView.Read(ref r, Data.Items.Count) : null;
                    var state = form.Kind == ObjectKind.Cache ? (CacheState)r.Byte() : CacheState.Empty;
                    if (state is CacheState.Opening or CacheState.Offers)
                        items = ItemStack.Read(ref r);
                    var opening = state == CacheState.Opening ? new ChestOpening(tick - r.VarUInt(), r.VarUInt(), (ChestLight)r.Byte(), r.Byte() / 100f, r.Single(), ReadCargo(ref r) ?? []) : null;
                    if (r.Failed || load == null)
                        break;
                    var item = _objects[id] = new RemoteObject(id, form, items, on, on == 0 ? null : () => Frames.At(on, FrameTick(_now))) { State = state, Opening = opening, Belongs = (fire & 1) != 0, Cargo = load, Pot = pot, BurnsUntil = tick + burns * (double)SimConfig.TickRate };
                    item.Add(tick, pose, resting);
                    ObjectChanged?.Invoke(item);
                }
                break;
            }
            case MessageType.ObjectsRest:
            {
                uint tick = r.UInt32();
                for (uint n = r.VarUInt(); n > 0 && !r.Failed; n--)
                {
                    uint id = r.VarUInt();
                    var pose = ObjectPose.Read(ref r);
                    if (!r.Failed && _objects.TryGetValue(id, out var item) && item.Add(tick, pose, resting: true))
                        ObjectChanged?.Invoke(item);
                }
                break;
            }
            case MessageType.ObjectsMove:
                ReadMovers(ref r);
                break;
            case MessageType.ObjectsLeave:
                for (uint n = r.VarUInt(); n > 0 && !r.Failed; n--)
                    if (r.VarUInt() is var gone && _objects.Remove(gone))
                        ObjectGone?.Invoke(gone);
                break;
            case MessageType.CreaturesEnter:
                for (uint n = r.VarUInt(); n > 0 && !r.Failed; n--)
                    if ((r.VarUInt(), (CreatureKind)r.Byte(), r.VarUInt(), (ushort)r.VarUInt(), r.VarUInt()) is var (creature, kind, cave, of, look) && (look != 0 ? r.Byte() : 0u) is var number && (1f + r.Byte() / 100f, Leg.Read(ref r)) is var (strength, leg) && !r.Failed && Enum.IsDefined(kind))
                        _creatures[creature] = new RemoteCreature(creature, kind, cave, leg, of, Frames.Get(of) is { } home ? IslandShape.Of(home.ShapeSeed, home.Radius) : null, strength, Frames, look, number);
                break;
            case MessageType.CreatureGo:
                if ((r.VarUInt(), Leg.Read(ref r)) is var (goes, next) && !r.Failed)
                    _creatures.GetValueOrDefault(goes)?.Trail.Add(next);
                break;
            case MessageType.CreaturesLeave:
                bool killed = r.Bool();
                for (uint n = r.VarUInt(); n > 0 && !r.Failed; n--)
                    if (r.VarUInt() is var lost && _creatures.Remove(lost))
                    {
                        if (_shops.Remove(lost, out var left))
                            ShopChanged?.Invoke(ShopView.Gone(lost), left);
                        CreatureGone?.Invoke(lost, killed);
                    }
                break;
            case MessageType.Fishing:
            {
                uint fisher = r.VarUInt();
                var state = (LineState)r.Byte();
                var line = state == LineState.None ? default : new FishingLine(state, r.Vector3());
                if (r.Failed || !Enum.IsDefined(state))
                    break;
                if (fisher == LocalId)
                    Line = line;
                else if (_entities.TryGetValue(fisher, out var angler))
                    angler.Line = line;
                break;
            }
            case MessageType.NotePlayed:
                if ((r.VarUInt(), r.Byte()) is var (player, played) && !r.Failed && played <= Flute.Notes)
                {
                    if (player == LocalId)
                        Note = 0;
                    else if (_entities.TryGetValue(player, out var plays))
                        plays.Note = played;
                }
                break;
            case MessageType.Gestured:
                if ((r.VarUInt(), (Gesture)r.Byte()) is var (who, does) && !r.Failed && Enum.IsDefined(does))
                {
                    if (who == LocalId)
                        _gesture = default;
                    else if (_entities.TryGetValue(who, out var them))
                        them.Gesture = does;
                }
                break;
            case MessageType.Caught:
                if (r.UInt16() is var fish && !r.Failed && fish < Data.Items.Count)
                    Caught?.Invoke(Data.Items[fish]);
                break;
            case MessageType.Crops:
                for (uint n = r.VarUInt(); n > 0 && !r.Failed; n--)
                {
                    (int, int) at = (r.Int16(), r.Int16());
                    uint planted = r.VarUInt(), ago = planted == 0 ? 0 : r.VarUInt();
                    if (r.Failed)
                        break;
                    if (planted == 0)
                        Crops?.Remove(at);
                    else if (planted <= Data.Items.Count && Data.Farming?.Of(Data.Items[(int)planted - 1]) is { } kind)
                        Crops?.Set(at, new Crop(kind, _now - ago));
                }
                break;
            case MessageType.CropsLeave:
                for (uint n = r.VarUInt(); n > 0 && !r.Failed; n--)
                    if (((int)r.Int16(), (int)r.Int16()) is var far && !r.Failed)
                        Crops?.Clear(far);
                break;
            case MessageType.GunAims:
                if ((r.UInt16(), (int)r.Byte(), r.Single(), r.Single(), r.Bool()) is var (where, gun, turned, raised, fires) && !r.Failed && float.IsFinite(turned) && float.IsFinite(raised))
                    GunAimed?.Invoke(where, gun, turned, raised, fires);
                break;
            case MessageType.CreatureHurt:
                CreatureHurt?.Invoke(r.VarUInt(), r.Bool());
                break;
            case MessageType.Blow:
                if (BlowNews.Read(ref r) is var blow && !r.Failed)
                    BlowSeen?.Invoke(blow);
                break;
            case MessageType.Happenings:
            {
                uint count = r.VarUInt();
                var all = new List<Happening>();
                for (uint i = 0; i < count && i < Happening.Most && !r.Failed; i++)
                    all.Add(Happening.Read(ref r));
                if (r.Failed)
                    break;
                var before = _happenings.Select(h => h.Id).ToHashSet();
                _happenings.Clear();
                _happenings.AddRange(all);
                foreach (var one in all)
                    if (!before.Contains(one.Id))
                        HappeningBegan?.Invoke(one);
                break;
            }
            case MessageType.HappeningOver:
            {
                uint id = r.VarUInt();
                var end = (HappeningEnd)r.Byte();
                if (r.Failed || _happenings.Find(h => h.Id == id) is not { } over)
                    break;
                _happenings.Remove(over);
                HappeningEnded?.Invoke(over, end);
                break;
            }
            case MessageType.ArrowFlies:
            {
                uint id = r.VarUInt(), owner = r.VarUInt(), sequence = r.VarUInt();
                var flight = ArrowFlight.Read(ref r);
                var look = (ShotLook)r.Byte();
                var ball = look == ShotLook.Orb ? Find.Read(ref r) : default;
                float lead = r.Single();
                if (r.Failed)
                    break;
                var arrow = owner == LocalId ? _arrows.Find(a => a.Id == 0 && a.Sequence == sequence) : null;
                if (arrow == null)
                    _arrows.Add(arrow = new RemoteArrow(owner, sequence, flight, look) { Find = ball });
                // Their own may have been lit as it was let go, which only the server knows.
                (arrow.Id, arrow.Flight, arrow.Lead, arrow.Look) = (id, flight, lead, look);
                break;
            }
            case MessageType.SnowFormed:
                if (r.VarUInt() is var former && !r.Failed)
                    SnowFormed?.Invoke(former);
                break;
            case MessageType.ArrowLit:
            {
                uint id = r.VarUInt();
                if (!r.Failed && _arrows.Find(a => a.Id == id) is { } burning)
                    burning.Look = ShotLook.FireArrow;
                break;
            }
            case MessageType.Fires:
            {
                ushort burnsOn = r.UInt16();
                for (uint n = r.VarUInt(); n > 0 && !r.Failed; n--)
                {
                    var square = (r.Int16(), r.Int16());
                    var blaze = new Blaze(r.UInt32(), r.UInt32(), r.Single(), r.Bool());
                    if (r.Failed)
                        break;
                    if (burnsOn == 0)
                        Frames.Fires.Set(square, blaze);
                    else
                        Frames.Strike(burnsOn, square, blaze, ServerTick(_now));
                }
                foreach (var square in Frames.Fires.Squares.Where(s => Wildfire.Over(s.Value, ServerTick(_now))).Select(s => s.Key).ToList())
                    Frames.Fires.Remove(square);
                break;
            }
            case MessageType.ArrowEnds:
            {
                uint id = r.VarUInt(), after = r.VarUInt();
                var how = (ArrowEnd)r.Byte();
                if (r.Failed || _arrows.Find(a => a.Id == id) is not { } arrow)
                    break;
                (arrow.EndsAt, arrow.End) = (arrow.Flight.Birth + after / (double)RemoteArrow.EndSteps, how);
                ArrowEnded?.Invoke(arrow);
                break;
            }
            case MessageType.Hit:
                HitReceived?.Invoke(r.UInt32(), r.UInt32(), r.Bool(), (BlowResult)r.Byte());
                break;
            case MessageType.Hurt:
                Hurt?.Invoke((DeathCause)r.Byte(), r.Byte(), r.Bool() ? r.Single() : null);
                break;
        }
    }

    private void SetClock(uint serverTick)
    {
        double sample = serverTick - _now * SimConfig.TickRate;
        if (!_clockSet || Math.Abs(sample - _clockOffset) > SimConfig.TickRate)
        {
            _clockOffset = sample;
            _clockSet = true;
            return;
        }
        // Early packets are the truest measure of the clock, so follow them faster than late ones.
        _clockOffset += (sample - _clockOffset) * (sample > _clockOffset ? 0.1 : 0.01);
    }

    private void ReadEnter(ref PacketReader r)
    {
        uint tick = r.UInt32();
        for (uint n = r.VarUInt(); n > 0 && !r.Failed; n--)
        {
            uint id = r.VarUInt();
            var entity = new RemoteEntity(id, r.String(SimConfig.MaxNameLength * 4), Frames);
            entity.Add(tick, new EntityPose(r.UInt16(), r.Vector3(), r.Single(), r.Byte(), r.Byte()));
            entity.Slumber = (Slumber)r.Byte();
            entity.Guise = Guise.Read(ref r) ?? entity.Guise;
            (entity.Held, entity.Find, entity.Shoulder, entity.ShoulderFind, entity.Head, entity.Dress, entity.Arm, entity.Shield, entity.Hat) = (ReadHeld(ref r), ReadFind(ref r), ReadHeld(ref r), ReadFind(ref r), ReadHeld(ref r), Dress.Read(ref r, Data), ReadHeld(ref r), ReadFind(ref r), ReadFind(ref r));
            entity.Rides = Ridden.Read(ref r);
            entity.Under = (Spell)r.Byte();
            entity.Wings = ReadHeld(ref r);
            if (!r.Failed)
                _entities[id] = entity;
        }
    }

    private void ReadMaking(ref PacketReader r)
    {
        uint recipe = r.VarUInt();
        ushort item = (ushort)r.VarUInt();
        int left = (int)r.VarUInt(), ticks = (int)r.VarUInt(), passed = (int)r.VarUInt();
        var problem = (CraftProblem)r.Byte();
        if (r.Failed || recipe > Data.Recipes.Count || item >= Math.Max(1, Data.Items.Count))
            return;
        Making = left == 0 ? null : new MakingInfo(recipe == 0 ? null : Data.Recipes[(int)recipe - 1], item, left, Math.Max(1, ticks));
        _makingSince = _now - passed * (double)SimConfig.TickDelta;
        MakingChanged?.Invoke(problem);
    }

    private static Find ReadFind(ref PacketReader r) => r.Bool() ? Find.Read(ref r) : default;

    /// <summary>One more than the item, so that 0 can mean an empty hand.</summary>
    private ushort? ReadHeld(ref PacketReader r) => r.VarUInt() is > 0 and var item && item <= Data.Items.Count ? (ushort)(item - 1) : null;

    /// <summary>Returns null if the message is damaged.</summary>
    private ItemStack[]? ReadCargo(ref PacketReader r)
    {
        var cargo = new ItemStack[r.Byte()];
        for (int i = 0; i < cargo.Length && !r.Failed; i++)
            if ((cargo[i] = ItemStack.Read(ref r)) is { Empty: false } stack && stack.Item >= Data.Items.Count)
                return null;
        return r.Failed ? null : cargo;
    }

    private void ReadMovers(ref PacketReader r)
    {
        uint tick = r.UInt32();
        Vector3 origin = r.Vector3();
        for (int n = r.Byte(); n > 0 && !r.Failed; n--)
        {
            uint id = r.VarUInt();
            var pose = new ObjectPose(origin + SnapshotCodec.ReadOffset(ref r), PackedRotation.Unpack(r.UInt32()));
            if (r.Failed || !_objects.TryGetValue(id, out var item))
                continue;
            // Everyone hears where things are in the world, but what is on an island is kept by its place there.
            if (item.Frame != 0)
                pose = Frames.At(item.Frame, tick).ToLocal(pose);
            bool rested = item.Resting;
            if (item.Add(tick, pose, resting: false) && rested)
                ObjectChanged?.Invoke(item);
        }
    }

    private void ReadSnapshot(ref PacketReader r)
    {
        uint tick = r.UInt32();
        uint acknowledged = r.UInt32();
        var self = MoveState.Read(ref r);
        int count = r.UInt16();
        if (r.Failed || tick <= _latestSnapshot)
            return;
        _latestSnapshot = tick;
        SnapshotsReceived++;
        SetClock(tick);

        Vector3 viewer = Frames.At(self.Frame, tick).ToWorld(self.Position);
        for (; count > 0 && !r.Failed; count--)
        {
            var (id, frame, offset, facing, flags, strike) = SnapshotCodec.Read(ref r, self.Frame);
            if (r.Failed || !_entities.TryGetValue(id, out var entity))
                continue;
            Vector3 origin = frame == self.Frame ? self.Position : Frames.At(frame, tick).ToLocal(viewer);
            entity.Add(tick, new EntityPose(frame, origin + offset, facing, flags, strike));
        }

        // Before predicting again, because the cart in someone's hands is not solid to them.
        bool pull = self.Cart != Confirmed.Cart;
        Confirmed = self;
        if (pull)
            PullChanged?.Invoke(self.Cart);
        if (acknowledged != 0 && _adrift == null)
            SetAhead(acknowledged, tick);
        // They know best where they are.
        if (Soaring)
            return;
        // Not yet the answer to anything that was done since, but nothing else tells where they are now.
        if (_collision != null && _history.Count > 0)
            Reconcile(self, acknowledged);
        else
            Predicted = self;
    }

    /// <summary>For checks: how far a ship was from where it should have been when news of it came too late.</summary>
    public float LargestShipJump { get; private set; }

    /// <summary>Everything built that the player knows of: all houses, and the hull of each ship.</summary>
    public IEnumerable<(BuildingMap Map, ShipFrame? Ship)> Built =>
        (Builds is { } houses ? [(houses, (ShipFrame?)null)] : Enumerable.Empty<(BuildingMap, ShipFrame?)>()).Concat(Frames.Ships.Where(s => s.Hull != null).Select(s => (s.Hull!, (ShipFrame?)s)));

    private readonly Dictionary<ushort, ShipState> _shipStates = [];
    /// <summary>How a ship is doing, as far as is known.</summary>
    public ShipState StateOf(ushort ship) => _shipStates.GetValueOrDefault(ship);

    /// <summary>A built piece, and the ship it is a part of, if it is.</summary>
    public (BuildingMap Map, Building.Building Building, Piece Piece, ShipFrame? Ship)? FindPiece(uint id)
    {
        foreach (var (map, ship) in Built)
            if (map.Find(id) is var (building, piece))
                return (map, building, piece, ship);
        return null;
    }

    private void ReadShip(ref PacketReader r)
    {
        ushort id = r.UInt16();
        uint building = r.VarUInt();
        bool mine = r.Bool(), pirates = r.Bool();
        var legs = new List<ShipLeg>();
        for (int n = r.Byte(); n > 0 && !r.Failed; n--)
            legs.Add(ShipLeg.Read(ref r));
        var hull = new BuildingMap(Data.Hulls);
        var home = hull.Open(building, ShipFrame.Corner, 0f);
        for (uint n = r.VarUInt(); n > 0 && !r.Failed; n--)
            if (Piece.Read(ref r, Data) is { } piece)
                hull.Add(home, piece);
        if (r.Failed || !FrameTable.IsShip(id) || legs.Count == 0 || !legs.TrueForAll(l => l.Sound))
            return;
        var ship = new ShipFrame(id) { Hull = hull, Mine = mine, Pirates = pirates };
        foreach (var leg in legs)
            ship.Add(leg);
        Frames.SetShip(ship);
    }

    private void Reconcile(in MoveState self, uint acknowledged)
    {
        int i = _history.FindIndex(h => h.Input.Sequence == acknowledged);
        if (i < 0)
            return;
        // Whoever sits in someone else's boat goes where that goes, and has nothing to predict.
        if (self.Burden == Burden.Seat)
        {
            _history.RemoveRange(0, i + 1);
            VisualOffset = Vector3.Zero;
            Predicted = self;
            return;
        }
        var predictedThen = _history[i].After;
        _history.RemoveRange(0, i + 1);

        // Rising ground may lift them earlier or later here than there, if a packet was late. Both end up on the same ground.
        const float ticksOff = 3f;
        if ((_rises.Count > 0 || acknowledged <= _lastLifted + 3) && predictedThen.Frame == 0 && self.Frame == 0 && predictedThen.Grounded && self.Grounded && MathF.Abs(predictedThen.Position.Y - self.Position.Y) < ticksOff)
            predictedThen.Position.Y = self.Position.Y;
        float error = predictedThen.Frame == self.Frame
            ? Vector3.Distance(predictedThen.Position, self.Position)
            : float.MaxValue;
        if (error <= CorrectionThreshold && Vector3.Distance(predictedThen.Velocity, self.Velocity) < 0.1f
            && predictedThen.Stamina == self.Stamina && predictedThen.Flags == self.Flags && predictedThen.Slow == self.Slow && predictedThen.Load == self.Load
            && predictedThen.Burden == self.Burden && predictedThen.Cart == self.Cart && Vector3.Distance(predictedThen.Axle, self.Axle) <= CorrectionThreshold
            && (predictedThen.Flyer, predictedThen.FlyerBreath, predictedThen.Buck, predictedThen.FlyerHealth) == (self.Flyer, self.FlyerBreath, self.Buck, self.FlyerHealth)
            && predictedThen.AirTicks == self.AirTicks && predictedThen.JumpWait == self.JumpWait && predictedThen.Down == self.Down
            && (predictedThen.SwingTicks, predictedThen.DrawTicks, predictedThen.Guard, predictedThen.Windup, predictedThen.Guarded, predictedThen.GuardRest, predictedThen.Dodge, predictedThen.Stagger, predictedThen.Glider, predictedThen.Breath, predictedThen.Fleet, predictedThen.Spell, predictedThen.SpellCost, predictedThen.SpellReach, predictedThen.SpellRest, predictedThen.SpellWait, predictedThen.ClickHeld, predictedThen.Grapple, predictedThen.HookFrame, predictedThen.Speared)
                == (self.SwingTicks, self.DrawTicks, self.Guard, self.Windup, self.Guarded, self.GuardRest, self.Dodge, self.Stagger, self.Glider, self.Breath, self.Fleet, self.Spell, self.SpellCost, self.SpellReach, self.SpellRest, self.SpellWait, self.ClickHeld, self.Grapple, self.HookFrame, self.Speared)
            && (predictedThen.Strike, predictedThen.Falls, predictedThen.Rests, predictedThen.Alert, predictedThen.Next, predictedThen.KeysHeld, predictedThen.Fists) == (self.Strike, self.Falls, self.Rests, self.Alert, self.Next, self.KeysHeld, self.Fists)
            && (predictedThen.Engine, predictedThen.EnginePush, predictedThen.EngineLasts, predictedThen.EngineSpent) == (self.Engine, self.EnginePush, self.EngineLasts, self.EngineSpent)
            && (predictedThen.Gift, predictedThen.GiftCost, predictedThen.GiftReach, predictedThen.GiftRest, predictedThen.GiftTicks, predictedThen.GiftWait, predictedThen.GiftFor, predictedThen.GiftHeld, predictedThen.GiftCharges, predictedThen.GiftSpent, predictedThen.HexFor, predictedThen.Hex)
                == (self.Gift, self.GiftCost, self.GiftReach, self.GiftRest, self.GiftTicks, self.GiftWait, self.GiftFor, self.GiftHeld, self.GiftCharges, self.GiftSpent, self.HexFor, self.Hex)
            && MathF.Abs(predictedThen.Rope - self.Rope) <= CorrectionThreshold && (predictedThen.Rope > 0f) == (self.Rope > 0f) && Vector3.Distance(predictedThen.Hook, self.Hook) <= CorrectionThreshold)
            return;

        LastCorrection = (predictedThen, self);
        // The server disagreed. Start again from its answer and replay everything it hasn't seen yet.
        double nowTick = FrameTick(_stepped);
        Vector3 before = Frames.At(Predicted.Frame, nowTick).ToWorld(Predicted.Position) + VisualOffset;
        Predicted = self;
        // The ground is as high as it is now for all of it, but each answer that is yet to come is about how it was then.
        float rises = _history.Sum(h => h.Lifted);
        if (Predicted.Frame == 0)
            Predicted.Position.Y += rises;
        for (int k = 0; k < _history.Count; k++)
        {
            double then = nowTick - (_sequence - _history[k].Input.Sequence);
            _collision!.PlaceFrames(Frames, then);
            Locomotion.Step(ref Predicted, _history[k].Input, _collision, Frames, then);
            Locomotion.KeepOffWood(ref Predicted, _collision, Rolling(then));
            if (God)
                Predicted.Refresh();
            rises -= _history[k].Lifted;
            var after = Predicted;
            if (after.Frame == 0)
                after.Position.Y -= rises;
            _history[k] = _history[k] with { After = after };
        }
        Vector3 offset = before - Frames.At(Predicted.Frame, nowTick).ToWorld(Predicted.Position);
        Corrections++;
        LargestCorrection = MathF.Max(LargestCorrection, offset.Length());
        // Large jumps are teleports or respawns: show those immediately.
        VisualOffset = offset.Length() < 3f ? offset : Vector3.Zero;
    }
}
