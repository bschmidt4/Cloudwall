using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

internal sealed class ServerPlayer(int peer, uint id, string name, string key)
{
    /// <summary>What goes on that they have heard of, and until when nothing new begins because of them. See <see cref="Shared.Items.Happening"/>.</summary>
    public readonly HashSet<uint> Heard = [];
    public uint QuietUntil;

    private const int HistoryLength = 32;
    private const int MaxQueued = 12;
    /// <summary>For how long to watch the queue before saying that it is too long.</summary>
    private const int WatchTicks = SimConfig.TickRate;
    /// <summary>Moves a player may catch up on after a network hiccup. Caps what a speed hack can gain.</summary>
    private const float MaxBudget = 6f;

    /// <summary>Their connection, until they leave. Numbers are used again, so afterwards theirs may belong to somebody else.</summary>
    public int Peer = peer;
    public readonly uint Id = id;
    public readonly string Name = name;
    /// <summary>Identifies the player in saves, whatever capitals they typed.</summary>
    public readonly string Key = key;
    /// <summary>Which body they have.</summary>
    public required Cloudwall.Shared.World.Guise Guise;
    /// <summary>The public half of the key that their name belongs to, or "".</summary>
    public required string Identity { get; set; }
    public uint JoinedTick;
    /// <summary>Whether an admin sent them away, so that they don't come first if they have to wait.</summary>
    public bool SentAway;
    /// <summary>For testing: see <see cref="GameServer.SetGod"/>.</summary>
    public bool God;
    /// <summary>Where they fly freely, through everything, or null. For testing only.</summary>
    public Vector3? Soars;
    /// <summary>Where they were at the end of the last tick, measured from what they were on.</summary>
    public (ushort Frame, Vector3 At)? Last;
    /// <summary>Whom they watch unseen, or null, and where they were before that.</summary>
    public ServerPlayer? Watches;
    public (MoveState State, float Ground) WatchesFrom;
    /// <summary>Where they were before they went to someone as an admin.</summary>
    public (MoveState State, float Ground)? CameFrom;
    /// <summary>Which page of their window they look at as an admin.</summary>
    public string AdminPage = "";
    /// <summary>From when on they can report someone again.</summary>
    public uint NextReport;
    /// <summary>The same for problems with the game, the one whose picture is still on its way, and how much of that is here.</summary>
    public Shared.Net.SentProblem? Problem;
    public int PictureHas;
    /// <summary>Who last hurt them, by key, and when.</summary>
    public (string Key, uint Tick)? HurtBy;
    public readonly Suspicion Suspicion = new();
    /// <summary>Which start point they return to after dying.</summary>
    public int Start;

    /// <summary>Who they last offered to exchange names with.</summary>
    public uint GreetedId, GreetedTick, NextGreetTick, NextClanTick;

    /// <summary>Whether this is only the body of someone who left.</summary>
    public bool Asleep => Peer < 0;
    public Sleep Sleep;
    /// <summary>The height of the ground where a body lies, or NaN if there is none.</summary>
    public float Ground;
    /// <summary>From when on their bed works again, in seconds since 1970, and where they last woke up.</summary>
    public long BedReady;
    public Waking Woke;
    public bool BedToSend = true;

    public MoveState State;
    public Vector3 World;
    public uint LastSequence;
    /// <summary>What they saw when they sent an input, and which one that was. Then which one is being played now.</summary>
    public double ViewTick;
    /// <summary>The rope that others were told of.</summary>
    public (ushort Frame, System.Numerics.Vector3 At)? ShownRope;
    public uint ViewSequence, Acting;
    public int TicksWithoutInput;
    public float InputBudget;
    /// <summary>Ticks this player is behind the world because their inputs did not arrive.</summary>
    public float Debt;
    public int StepsPlayed;
    /// <summary>Has changed something others can see, so must be remembered.</summary>
    public bool LeftAMark;

    /// <summary>Changed ground tiles this client already has.</summary>
    public readonly HashSet<(int X, int Z)> KnownTiles = [];
    /// <summary>Further ones with a hill or wall that someone raised, as those are seen from far away.</summary>
    public readonly HashSet<(int X, int Z)> FarTiles = [];
    public uint NextDigTick, NextCellarTick;

    public readonly Queue<PlayerInput> Inputs = new();
    private uint _newestQueued;
    public Buttons LastButtons;
    /// <summary>Which way they last went, or steered.</summary>
    public (sbyte X, sbyte Y) LastMove;
    /// <summary>Which way they last looked. The body only turns once they move.</summary>
    public float LooksAt;
    /// <summary>How many of the waiting inputs are too many, because that many have been waiting all along.</summary>
    public int Overdue { get; private set; }
    private int _fewest = int.MaxValue, _watched;

    /// <summary>Entities this client knows about, with how overdue each one's next update is.</summary>
    public readonly Dictionary<uint, float> Visible = [];
    public readonly WorldObjects.Viewer Objects = new();

    public Pack Pack = new(GameData.Empty);
    /// <summary>The pack as it goes into the next save.</summary>
    public SavedStack[] SavedPack = [];
    public bool PackToSend;
    public uint NextDropTick, NextHaulTick, NextCraftTick, NextRefusal;
    /// <summary>Every kind of item they have ever held, also as it goes into the next save.</summary>
    public readonly HashSet<ushort> Known = [];
    public string[] SavedKnown = [];
    public bool KnownToSend;
    public GameServer.Making? Making;
    public Vitals Vitals = new();
    /// <summary>The essences they took in.</summary>
    public Powers Powers;
    /// <summary>What the power in there does, worked out for <see cref="GiftKnown"/>.</summary>
    public SpellKind? GiftKind;
    public Gift GiftKnown;
    /// <summary>Until when nothing holds them again, as something just did. See GameServer.Deeds.cs.</summary>
    public uint HexFree;
    /// <summary>Where they were lately and how well, if their power can take them back there.</summary>
    public readonly Queue<(uint Tick, ushort Frame, Vector3 At, float Health)> Trail = [];
    /// <summary>What the player was last told about them.</summary>
    public (byte Most, byte Health, byte Food, byte Water, sbyte Exposure, sbyte Feels, byte Flags, byte Effect, byte Tens, byte Poison)? ShownVitals;
    public uint NextDrinkTick, NextEatTick, NextMendTick, NextInspectTick;
    /// <summary>Their fishing line, where they stood when they cast it, and when something bites or gets away.</summary>
    public FishingLine Line;
    public Vector3 CastFrom;
    public uint LineUntil, NextCastTick, NextPlantTick;
    /// <summary>What they say without words, since when, and when they can begin another one.</summary>
    public Gesture Gesture;
    public uint GestureSince, NextGestureTick;
    /// <summary>For how many steps they have slid along on a shield, ever since they came.</summary>
    public uint Slid;
    /// <summary>What they want to do as soon as they stand still, and until when.</summary>
    public Gesture GestureWish;
    public uint WishedUntil;
    /// <summary>The note that everyone hears from their flute, and the one that they want to play now. 0 is none.</summary>
    public byte Note, NoteWish;
    public uint NextNoteTick, LastNoteTick;
    /// <summary>When they can form snowballs again.</summary>
    public uint NextSnowTick;
    /// <summary>How many notes they have played without a long pause.</summary>
    public int Tune;
    /// <summary>When a log can hurt them again. Otherwise one that rolls over them would do so in every tick.</summary>
    public uint NextCrushTick;
    /// <summary>When they may touch a stone of a puzzle again.</summary>
    public uint NextTouchTick;
    /// <summary>Fire or water from an island that they carry in their hands, and until when it lasts.</summary>
    public (Element What, ushort Island, uint Until) Carries;
    /// <summary>What the plate they stand on last told them.</summary>
    public (ushort Island, Whisper Says, Rune Rune) Heeds;
    /// <summary>How many pieces of speech they may send now, as of when.</summary>
    public float VoiceLeft;
    public uint VoiceTick;
    /// <summary>Whom they hear now, when they last did, and how far away that was as a part of how far that voice carries.</summary>
    public readonly List<(uint Speaker, uint Tick, float Part)> Voices = [];
    /// <summary>What they hear in this tick.</summary>
    public readonly PacketWriter ToHear = new(0);
    /// <summary>Who hears them, for how long that holds, and for which kind of voice.</summary>
    public readonly List<ServerPlayer> Listeners = [];
    public uint ListenersUntil;
    public Loudness ListenersFor;
    /// <summary>Buildings this client knows about.</summary>
    public readonly HashSet<uint> Buildings = [];
    /// <summary>Ships that this client knows of.</summary>
    public readonly HashSet<ushort> Ships = [];
    /// <summary>The tick of their last step.</summary>
    public uint SteppedAt;
    /// <summary>Islands that are near enough for this client to know what happens there.</summary>
    public readonly HashSet<ushort> Islands = [];
    /// <summary>Animals this client knows about.</summary>
    public readonly HashSet<uint> Creatures = [];
    /// <summary>What they last heard of the stands of traders they see, by trader. See <see cref="WorldCreatures.Shop.Version"/>.</summary>
    public readonly Dictionary<uint, uint> Shops = [];
    public bool JobsToSend = true;
    /// <summary>What they were promised coins for.</summary>
    public readonly List<Job> Jobs = [];
    /// <summary>The same as they are saved. Only a new array if something changed, so that nobody is saved for nothing.</summary>
    public Job[] SavedJobs = [];
    /// <summary>The chest they have open, or 0.</summary>
    public uint Chest;
    public bool ChestToSend, PeopleToSend = true, ClanToSend = true;
    /// <summary>The clan that asked them to join, or 0, and when it did.</summary>
    public uint InvitedTo, InvitedTick;
    /// <summary>From when on they can be in a clan again, in seconds since 1970.</summary>
    public long ClanReady;
    /// <summary>The slot of the pack that is in hand.</summary>
    public int Hand;
    /// <summary>When their present dodge and guard began. Goes by the server's time, whatever the client does with its own.</summary>
    public uint DodgeTick, GuardTick;
    /// <summary>Nothing anybody does hurts them before this tick, as they have just parried someone.</summary>
    public uint SafeUntil;
    /// <summary>Until when flames spare them, as lightning just threw them down into some.</summary>
    public uint StruckUntil;
    /// <summary>Whose arrow poisoned them, or null.</summary>
    public ServerPlayer? PoisonedBy;
    /// <summary>The slot of the glider they would use, or -1.</summary>
    public int Glider = -1;
    /// <summary>The slot of the grapple whose hook holds them, or -1.</summary>
    public int Roped = -1;
    /// <summary>Whether they used it since they last stood somewhere.</summary>
    public bool Flew;
    /// <summary>Whether they were out of breath when they struck, and not only because of it.</summary>
    public bool Tired;
    /// <summary>How far up they looked with their last input.</summary>
    public float Pitch;
    /// <summary>What others have been told is in hand, on the shoulder and worn: one more than the item, or 0 for nothing.</summary>
    public (uint Hand, Find Find, uint Shoulder, Find Load, uint Head, Dress Dress, uint Arm, Find Shield, Find Hat, Ridden? Rides, Spell Under, uint Wings) ShownHeld;
    /// <summary>When each of their charms can wake again.</summary>
    public readonly Dictionary<Find, uint> CharmRests = [];
    /// <summary>How many strikes in a row landed, and when the last one did.</summary>
    public int Streak;
    public uint StreakTick;
    /// <summary>Until when a charm makes them faster, and by how many percent.</summary>
    public uint HasteUntil;
    public byte HasteBy;
    /// <summary>What is on the shoulder, and the id it has in saves.</summary>
    public ItemStack Shoulder;
    public uint ShoulderId;
    /// <summary>How far it was cut already, if it is a log.</summary>
    internal (GameServer.Work? Work, List<Scar>? Scars) ShoulderCuts;
    /// <summary>The horse or boat they are on, with the load of the boat and the id it has in saves. Not for someone who only sits in one.</summary>
    public (ObjectForm Form, ItemStack[] Contents, uint Id)? Mount;
    /// <summary>What they fly on, or null.</summary>
    public Steed? Steed;
    /// <summary>How much breath that had in the last tick.</summary>
    public ushort LastFlyerBreath;
    /// <summary>Which of their flying animals goes with them: the one they rode or called last.</summary>
    public uint? Companion;
    /// <summary>From when on they can call again.</summary>
    public uint CallsFrom;
    /// <summary>The wild one they race against, and for how many ticks they have been beside it.</summary>
    public (uint Flyer, int Ticks) Race;
    /// <summary>The one they beat, and until when it lets them get on.</summary>
    public (uint Flyer, uint Until) Trust;
    /// <summary>Who rows the boat they sit in, or 0.</summary>
    public uint Driver;
    /// <summary>Which seat they have there.</summary>
    public byte Seat;
    /// <summary>Where the horse or boat they are on last stood on land or water.</summary>
    public (Vector3 At, float Facing) Stood;
    /// <summary>The cart they pull, or 0.</summary>
    public uint Cart;
    /// <summary>The tile this client was last told about missing trees from.</summary>
    public (int X, int Z)? PropsFrom;
    /// <summary>What they know about where tools went into things: which list, and how much of it.</summary>
    public readonly Dictionary<(PropId?, uint), (List<Scar> Scars, int Known)> Scars = [];
    /// <summary>The burning squares of grass that they were told of, and until when those burn as far as they know.</summary>
    public readonly Dictionary<(int X, int Z), uint> KnownFires = [];
    /// <summary>What had happened to fires, and where they were, when they were last told of any.</summary>
    public uint? FireNews;
    public System.Numerics.Vector2 FiresFrom;

    private readonly (uint Tick, ushort Frame, Vector3 Position)[] _history = new (uint, ushort, Vector3)[HistoryLength];

    public void Enqueue(PlayerInput input)
    {
        // Packets repeat recent inputs in case one is lost, so most arrive more than once.
        if (input.Sequence <= _newestQueued || Inputs.Count >= MaxQueued)
            return;
        _newestQueued = input.Sequence;
        Inputs.Enqueue(input);
    }

    /// <summary>
    /// Keeps the queue short. Inputs that pile up in a hiccup would otherwise wait there for good, and delay all this player does
    /// from then on. Call once per tick.
    /// </summary>
    /// <param name="caughtUp">Whether one more than usual was played in this tick.</param>
    public void Shorten(bool caughtUp)
    {
        if (caughtUp)
            Overdue = Math.Max(0, Overdue - 1);
        // Nothing is left to play it with, as that time has already passed without them. Leaving out a press or a release would be noticed.
        else if (Overdue > 0 && Inputs.TryPeek(out var next) && next.Buttons == LastButtons)
        {
            LastSequence = Inputs.Dequeue().Sequence;
            Overdue--;
        }
        _fewest = Math.Min(_fewest, Inputs.Count);
        if (++_watched < WatchTicks)
            return;
        // One may wait, so that an input that comes a little late is not missed.
        Overdue = Math.Max(0, _fewest - 1);
        (_fewest, _watched) = (int.MaxValue, 0);
    }

    public void GrantBudget() => InputBudget = MathF.Min(InputBudget + 1f, MaxBudget);

    public void Record(uint tick) => _history[tick % HistoryLength] = (tick, State.Frame, State.Position);

    /// <summary>Where this player was at a past moment, for checking hits against what the attacker saw.</summary>
    public bool TryRewind(double tick, out ushort frame, out Vector3 position)
    {
        if (Asleep)
        {
            (frame, position) = (State.Frame, State.Position);
            return true;
        }
        uint t0 = (uint)tick;
        var a = _history[t0 % HistoryLength];
        var b = _history[(t0 + 1) % HistoryLength];
        frame = a.Frame;
        position = a.Position;
        if (a.Tick != t0)
            return false;
        if (b.Tick == t0 + 1 && b.Frame == a.Frame)
            position = Vector3.Lerp(a.Position, b.Position, (float)(tick - t0));
        return true;
    }
}
