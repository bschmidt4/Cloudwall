using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World.Towns;

namespace Cloudwall.Server;

/// <summary>Bandits on islands who aren't like all others: some hide, some want coins, and some are cowards.</summary>
public sealed partial class WorldCreatures
{
    public sealed partial class Band
    {
        /// <summary>They hide between houses until someone is right among them.</summary>
        internal bool Hides;
        /// <summary>All of them run as soon as one falls.</summary>
        internal bool Cowards;
        /// <summary>They want coins, and leave alone whoever pays.</summary>
        internal bool Greedy;
        /// <summary>Who paid, who won't, and since when they ask someone.</summary>
        internal readonly HashSet<uint> Paid = [], Foes = [];
        internal readonly Dictionary<uint, uint> Asked = [];
    }

    /// <summary>Takes coins from someone who was asked for them, or none if they don't have enough. The second one only says how many they want.</summary>
    internal Func<uint, int>? Charges { get; set; }
    internal Action<uint>? Demands { get; set; }

    /// <summary>How near someone must come to those who hide, or stand to those who want coins.</summary>
    private const float Springs = 7f, Pays = 4.5f;
    private const uint PayTicks = 5 * SimConfig.TickRate;

    /// <summary>Puts each of them beside a house.</summary>
    internal void Conceal(Band band, Town town, uint tick)
    {
        band.Hides = true;
        var nooks = Corners(town).Where(n => Vector2.Distance(n, band.At) < band.Radius + 14f).OrderBy(_ => _random.Next()).ToList();
        foreach (var (c, nook) in band.Members.Zip(nooks))
        {
            c.Home = nook;
            Go(c, Leg.Standing(tick, nook, Leg.FacingTo(nook, band.At), Stance.Sits));
        }
    }

    /// <summary>Whether one stays hidden. All of them jump out at once.</summary>
    private bool Hidden(Creature c, uint tick, Vector2 here, IReadOnlyList<Person> people)
    {
        foreach (var p in people)
            if (p is { Safe: false, Glides: false, Elsewhere: false } && Vector2.Distance(p.Flat, here) < Springs * (1f - p.Hidden) && tick >= c.NextStrike && IsLevel(c, here, p))
            {
                Rouse(c, p, tick, here);
                return true;
            }
        Take(c, tick, here, 700 + (int)(c.CalmSince % 1000), c.Home, c.Band!.At, Stance.Sits, c.Rules.Walk * 1.8f, tries: 60 * SimConfig.TickRate);
        return true;
    }

    /// <summary>One goes to a stranger and wants coins. Whoever stays there for a moment pays, and whoever can't has to fight. False if there is nobody to ask.</summary>
    private bool Asks(Creature c, Band band, uint tick, Vector2 here, IReadOnlyList<Person> people)
    {
        if (Notices(c, here, people, c.Rules.Alarm * 1.3f) is not { } near || band.Foes.Contains(near.Id))
            return false;
        var first = band.Members.Where(m => m.Mood == Mood.Calm).MinBy(m => (Vector2.Distance(m.Trail.At(tick), near.Flat), m.Id))!;
        float distance = Vector2.Distance(here, near.Flat);
        if (first != c)
        {
            Eye(c, tick, here, near.Flat);
            return true;
        }
        if (distance > 2.4f)
            Follow(c, tick, here, near.Flat, 2f, c.Rules.Walk * 1.8f, Stance.Free);
        else
            Eye(c, tick, here, near.Flat, Stance.Warns);
        if (distance > Pays)
        {
            band.Asked.Remove(near.Id);
            return true;
        }
        if (!band.Asked.TryGetValue(near.Id, out uint since))
        {
            band.Asked[near.Id] = tick;
            Demands?.Invoke(near.Id);
        }
        else if (tick - since >= PayTicks)
        {
            band.Asked.Remove(near.Id);
            ((Charges?.Invoke(near.Id) ?? 0) > 0 ? band.Paid : band.Foes).Add(near.Id);
        }
        return true;
    }

    /// <summary>One of them fell, and that is enough for the others.</summary>
    private void Scare(Band band, Creature fallen, uint tick)
    {
        var there = fallen.Trail.At(tick);
        foreach (var c in band.Members.ToList())
        {
            RunFrom(c, tick, Find(_seen, c.Prey)?.Flat ?? there);
            c.Until = tick + (uint)_random.Next(300, 500);
        }
    }
}
