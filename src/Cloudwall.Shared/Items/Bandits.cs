using System.Numerics;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Shared.Items;

/// <summary>How many of each kind are together.</summary>
public sealed record Crew(int Bandits = 0, int Archers = 0, int Chiefs = 0);

/// <summary>Camps of hostile people.</summary>
/// <param name="ReturnMinutes">How long after the last of them was killed others move in, unless someone has built there.</param>
/// <param name="Sizes">Who lives in a small, a middling and a large one.</param>
/// <param name="Loot">What is in the chest of each size.</param>
public sealed record CampRules(float ReturnMinutes, IReadOnlyList<Crew> Sizes, IReadOnlyList<LootTable> Loot);

/// <summary>Hostile people who lie in wait beside the roads.</summary>
/// <param name="Count">How many such groups there are at a time.</param>
/// <param name="ReturnMinutes">How long after one was beaten another lies in wait somewhere else.</param>
/// <param name="FromStart">None are closer than this many meters to where new players arrive.</param>
/// <param name="Notice">How close someone must come before they jump up.</param>
public sealed record AmbushRules(int Count, float ReturnMinutes, float FromStart, float Notice, IReadOnlyList<Crew> Crews);

/// <summary>Something that everyone nearby hears about, and that only the first can have.</summary>
/// <param name="EveryMinutes">How long it takes on average until someone hears of another one.</param>
/// <param name="LastsMinutes">How long there is time for it.</param>
/// <param name="From">At least this many meters from someone, and at most <paramref name="To"/>.</param>
/// <param name="Heard">How far away people hear of it.</param>
/// <param name="FallSeconds">How long before it lands a star can be seen.</param>
/// <param name="BeastStrength">How many times as strong a great beast is as others of its kind.</param>
public sealed record HappeningRules(float EveryMinutes, float LastsMinutes, float From, float To, float Heard, float FallSeconds, float BeastStrength, Crew Robbers, LootTable Star, LootTable Beast, LootTable Robbed);

/// <summary>Hostile people who fly ships, and have hideouts on some of the islands far out.</summary>
/// <param name="Each">There is one ship for this many people in the sky, and at least one if there is anyone.</param>
/// <param name="CalmMinutes">How long after the first of them got there it comes at the earliest.</param>
/// <param name="ReturnMinutes">How long after one was beaten the next one comes.</param>
/// <param name="Worth">They go after whoever has things with them that a trader would ask this many coins for.</param>
/// <param name="Sees">From how far away they see that.</param>
/// <param name="ChaseMinutes">They give up if they haven't hit anything for this long.</param>
/// <param name="Range">From how far away they like to fire.</param>
/// <param name="LoadSeconds">How long they take to load a cannon.</param>
/// <param name="Miss">How many degrees off they fire at most.</param>
/// <param name="Strength">How many times as strong they are as others.</param>
/// <param name="Crew">Who is on a ship.</param>
/// <param name="Loot">What is in the chest there.</param>
/// <param name="Hideout">Who is in a hideout.</param>
public sealed record PirateRules(int Each, float CalmMinutes, float ReturnMinutes, float Worth, float Sees, float ChaseMinutes, float Range, float LoadSeconds, float Miss, float Strength,
    Crew Crew, LootTable Loot, Crew Hideout, LootTable HideoutLoot)
{
    public const int MostCrew = 8;
}

/// <summary>Hostile people, and what else goes on in the land.</summary>
public sealed record BanditRules(CreatureRules Bandit, CreatureRules Archer, CreatureRules Chief, CampRules Camps, AmbushRules Ambushes, HappeningRules Events, PirateRules? Pirates = null)
{
    public const int MostTogether = 12;

    public List<CreatureRules> Of(Crew crew) => [.. Enumerable.Repeat(Bandit, crew.Bandits), .. Enumerable.Repeat(Archer, crew.Archers), .. Enumerable.Repeat(Chief, crew.Chiefs)];
}

public enum HappeningKind : byte
{
    /// <summary>A chest that falls from the sky.</summary>
    Star,
    /// <summary>One animal that is much stronger than others.</summary>
    Beast,
    /// <summary>Hostile people with what they stole.</summary>
    Robbers,
}

public enum HappeningEnd : byte { Won, TakenByOthers, TooLate }

/// <summary>What someone hears of one.</summary>
/// <param name="Animal">Which animal it is, for a beast.</param>
/// <param name="Lands">For a star: when it lands.</param>
public sealed record Happening(uint Id, HappeningKind Kind, Vector2 At, uint Lands, uint Ends, CreatureKind Animal = default)
{
    public const int Most = 50;

    public void Write(PacketWriter w)
    {
        w.VarUInt(Id);
        w.Byte((byte)Kind);
        w.Single(At.X);
        w.Single(At.Y);
        w.UInt32(Lands);
        w.UInt32(Ends);
        w.Byte((byte)Animal);
    }

    public static Happening Read(ref PacketReader r) => new(r.VarUInt(), (HappeningKind)r.Byte(), new Vector2(r.Single(), r.Single()), r.UInt32(), r.UInt32(), (CreatureKind)r.Byte());
}
