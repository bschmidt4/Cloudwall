using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

internal sealed class ServerPlayer(int peer, uint id, string name, string key)
{
    private const int HistoryLength = 32;
    private const int MaxQueued = 12;
    /// <summary>Moves a player may catch up on after a network hiccup. Caps what a speed hack can gain.</summary>
    private const float MaxBudget = 6f;

    public readonly int Peer = peer;
    public readonly uint Id = id;
    public readonly string Name = name;
    /// <summary>Identifies the player in saves, whatever capitals they typed.</summary>
    public readonly string Key = key;
    /// <summary>Which start point they return to after dying.</summary>
    public int Start;

    /// <summary>Who they last offered to exchange names with.</summary>
    public uint GreetedId, GreetedTick, NextGreetTick;

    public MoveState State;
    public Vector3 World;
    public uint LastSequence;
    public double ViewTick;
    public int TicksWithoutInput;
    public float InputBudget;
    /// <summary>Ticks this player is behind the world because their inputs did not arrive.</summary>
    public float Debt;
    public int StepsPlayed;
    /// <summary>Has changed something others can see, so must be remembered.</summary>
    public bool LeftAMark;

    /// <summary>Changed ground tiles this client already has.</summary>
    public readonly HashSet<(int X, int Z)> KnownTiles = [];
    public uint NextDigTick, NextCellarTick;

    public readonly Queue<PlayerInput> Inputs = new();
    private uint _newestQueued;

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
    /// <summary>Every dish they have cooked.</summary>
    public readonly HashSet<byte> Dishes = [];
    public bool KnownToSend;
    public GameServer.Making? Making;
    public Vitals Vitals = new();
    /// <summary>What the player was last told about them.</summary>
    public (byte Health, byte Food, byte Water, sbyte Exposure, sbyte Feels, bool Wet, Effect Effect, byte Tens)? ShownVitals;
    public uint NextDrinkTick, NextEatTick, NextMendTick, NextInspectTick;
    /// <summary>Their fishing line, where they stood when they cast it, and when something bites or gets away.</summary>
    public FishingLine Line;
    public Vector3 CastFrom;
    public uint LineUntil, NextCastTick, NextPlantTick;
    /// <summary>When a log can hurt them again. Otherwise one that rolls over them would do so in every tick.</summary>
    public uint NextCrushTick;
    /// <summary>Buildings this client knows about.</summary>
    public readonly HashSet<uint> Buildings = [];
    /// <summary>Animals this client knows about.</summary>
    public readonly HashSet<uint> Creatures = [];
    /// <summary>The chest they have open, or 0.</summary>
    public uint Chest;
    public bool ChestToSend, PeopleToSend = true;
    /// <summary>The slot of the pack that is in hand.</summary>
    public int Hand;
    /// <summary>What others have been told is in hand, on the shoulder and worn: one more than the item, or 0 for nothing.</summary>
    /// <summary>Whether they were out of breath when they struck, and not only because of it.</summary>
    public bool Tired;
    public (uint Hand, uint Shoulder, uint Head, uint Body, uint Arm) ShownHeld;
    /// <summary>What is on the shoulder, and the id it has in saves.</summary>
    public ItemStack Shoulder;
    public uint ShoulderId;
    /// <summary>The cart they pull, or 0.</summary>
    public uint Cart;
    /// <summary>The tile this client was last told about missing trees from.</summary>
    public (int X, int Z)? PropsFrom;

    private readonly (uint Tick, ushort Frame, Vector3 Position)[] _history = new (uint, ushort, Vector3)[HistoryLength];

    public void Enqueue(PlayerInput input)
    {
        // Packets repeat recent inputs in case one is lost, so most arrive more than once.
        if (input.Sequence <= _newestQueued || Inputs.Count >= MaxQueued)
            return;
        _newestQueued = input.Sequence;
        Inputs.Enqueue(input);
    }

    public void GrantBudget() => InputBudget = MathF.Min(InputBudget + 1f, MaxBudget);

    public void Record(uint tick) => _history[tick % HistoryLength] = (tick, State.Frame, State.Position);

    /// <summary>Where this player was at a past moment, for checking hits against what the attacker saw.</summary>
    public bool TryRewind(double tick, out ushort frame, out Vector3 position)
    {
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
