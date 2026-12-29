using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World.Towns;

namespace Cloudwall.Server;

/// <summary>More ways of people that they have in common: they adore, mimic, march, whisper, quarrel, tell stories, walk backwards, beg and betray.</summary>
public sealed partial class WorldCreatures
{
    public sealed partial class Party
    {
        /// <summary>Who has been told what already, as nobody needs to hear it twice.</summary>
        private readonly HashSet<(uint, TradeResult)> _told = [];
        internal bool Once(uint id, TradeResult what) => _told.Add((id, what));
        /// <summary>For how many ticks each visitor listened, or stood between two sides, or was among them.</summary>
        internal readonly Dictionary<uint, uint> Spent = [];
        /// <summary>For those who quarrel: until when they don't.</summary>
        internal uint PeaceUntil;
        /// <summary>For those who are hungry: when one of them eats again, and how much they still can.</summary>
        internal uint EatsAt;
        internal int Appetite = 12;
        /// <summary>Whether they have shown who they are.</summary>
        public bool Betrayed { get; internal set; }
    }

    public sealed partial class Creature
    {
        /// <summary>For one that mimics someone: whom, and where both of them were when it began.</summary>
        internal uint Copies;
        internal Vector2 CopiedFrom, CopiedAt;
    }

    /// <summary>Something happened between people and a visitor: what, and a number that goes with it.</summary>
    internal event Action<Party, uint, TradeResult, int>? Tells;
    /// <summary>Someone who is hungry eats what a visitor holds out. Returns whether there was anything.</summary>
    internal Func<uint, bool>? Feeds { get; set; }
    /// <summary>Who those are who only pretend to be friendly. Where there are none they stay friendly.</summary>
    internal IReadOnlyList<CreatureRules>? Traitors { get; set; }

    private const uint StoryTicks = 25 * SimConfig.TickRate, BetweenTicks = 8 * SimConfig.TickRate, PeaceTicks = 180 * SimConfig.TickRate, OverhearTicks = 30 * SimConfig.TickRate, TrustTicks = 30 * SimConfig.TickRate;
    /// <summary>How near someone must be to those who whisper before they stop, and to a story to hear it.</summary>
    private const float Hush = 7f, HearsStory = 6.5f;
    /// <summary>Slower than this someone stands still.</summary>
    private const float Still = 0.4f;

    /// <summary>Counts for how long someone does something. Call it whenever one of the villagers thinks, but only for one of them.</summary>
    private static uint Spend(Party party, uint id, bool does) => party.Spent[id] = does ? party.Spent.GetValueOrDefault(id) + ThinkEvery : 0;

    /// <summary>They kneel before whoever comes, and walk behind them.</summary>
    private void Adore(Party party, Creature c, uint tick, Vector2 here)
    {
        if (Find(_seen, party.Guest) is not { Elsewhere: false } guest || Vector2.Distance(guest.Flat, party.Middle) > party.Round + 45f)
        {
            party.Guest = Nearest(_seen, party.Middle, party.Round + 12f)?.Id ?? 0;
            Wander(c, tick, here);
            return;
        }
        int number = party.Villagers.IndexOf(c);
        float distance = Vector2.Distance(here, guest.Flat), stop = 2.2f + MathF.Sqrt(number) * 1.3f;
        if (distance > stop + (guest.Pace > Still ? 0.5f : 3f))
        {
            Follow(c, tick, here, guest.Flat, stop, Math.Clamp(guest.Pace * 1.1f, c.Rules.Walk * 1.8f, 5f), Stance.Free);
            return;
        }
        Eye(c, tick, here, guest.Flat, Stance.Kneels, slack: 0.5f);
        if (party.Villagers.Count(v => v.Trail.Latest.Stance == Stance.Kneels) * 2 >= party.Villagers.Count && party.Once(guest.Id, TradeResult.Revered))
            Tells?.Invoke(party, guest.Id, TradeResult.Revered, 0);
    }

    /// <summary>They go wherever a stranger goes, at the same moment, and look where they look.</summary>
    private void Mimic(Creature c, uint tick, Vector2 here)
    {
        if (Nearest(_seen, here, 15f) is not { } guest || Vector2.Distance(here, guest.Flat) < 1f)
        {
            c.Copies = 0;
            Wander(c, tick, here);
            return;
        }
        if (c.Copies != guest.Id)
            (c.Copies, c.CopiedFrom, c.CopiedAt) = (guest.Id, guest.Flat, here);
        var place = c.CopiedAt + guest.Flat - c.CopiedFrom;
        float off = Vector2.Distance(here, place);
        // Something is in the way, so it goes on from where it is.
        if (off > 5f)
            (c.CopiedFrom, c.CopiedAt, off) = (guest.Flat, here, 0f);
        if (off > 0.6f)
            Follow(c, tick, here, place, 0f, Math.Clamp(MathF.Max(guest.Pace, off * 1.5f), 1f, 7f), Stance.Free);
        else if (guest.Facing is { } facing)
            Face(c, tick, here, facing, guest.Says.Stance());
        else
            Eye(c, tick, here, guest.Flat, guest.Says.Stance());
    }

    /// <summary>In rows of three around the square. From time to time they halt, and turn on the spot, all at once.</summary>
    private void March(Party party, Creature c, uint tick, Vector2 here)
    {
        const uint walks = 18 * SimConfig.TickRate, halts = 6 * SimConfig.TickRate;
        int number = party.Villagers.IndexOf(c);
        uint into = tick % (walks + halts), round = tick / (walks + halts);
        float pace = c.Rules.Walk * 0.9f, half = Math.Clamp(party.Round * 0.6f, 3f, 9f);
        float walked = (round * (ulong)walks + Math.Min(into, walks)) * SimConfig.TickDelta * pace % (half * 8f);
        int side = (int)(walked / (half * 2f)) % 4;
        Vector2 ahead = Toward(side * MathF.PI / 2f), aside = new(-ahead.Y, ahead.X);
        var place = party.Middle - aside * half + ahead * (walked % (half * 2f) - half) - ahead * (number / 3 * 1.3f) + aside * ((number % 3 - 1) * 1.15f);
        float distance = Vector2.Distance(here, place);
        if (into >= walks && (distance < 1.2f || into > walks + 45))
            Eye(c, tick, here, here + Toward(side * MathF.PI / 2f + (into - walks) / 45 * MathF.PI / 2f) * 10f);
        else if (distance > 0.6f)
            Follow(c, tick, here, place + (into < walks - 30 ? ahead * pace : default), 0f, Math.Clamp(distance * 0.9f, pace, c.Rules.Walk * 2.4f), Stance.Free);
    }

    /// <summary>They stand together in threes. Whoever comes near only sees them stare, unless they stand still for long enough to be forgotten.</summary>
    private void Whisper(Party party, Creature c, uint tick, Vector2 here)
    {
        int number = party.Villagers.IndexOf(c), groups = Math.Max(1, (party.Villagers.Count + 1) / 3);
        int shift = (int)(tick / (45 * SimConfig.TickRate));
        int group = (number / 3 + shift * (number % 3)) % groups;
        var circle = Footing(party.Middle + Toward(group * 2.4f + 0.7f) * party.Round * 0.65f);
        var guest = Nearest(_seen, here, Hush);
        // The first one keeps count for all.
        if (number == 0)
            foreach (var p in _seen)
                Spend(party, p.Id, p is { Elsewhere: false, Pace: < Still } && party.Villagers.Exists(v => Vector2.Distance(v.Trail.At(tick), p.Flat) < Hush));
        uint still = guest is { } them ? party.Spent.GetValueOrDefault(them.Id) : 0;
        if (guest is { } stranger && still < OverhearTicks / 2)
        {
            Eye(c, tick, here, stranger.Flat);
            return;
        }
        if (guest is { } forgotten && still >= OverhearTicks && party.Once(forgotten.Id, TradeResult.Overheard))
            Tells?.Invoke(party, forgotten.Id, TradeResult.Overheard, 0);
        Take(c, tick, here, 100 + shift, Footing(circle + Toward(number % 3 * MathF.Tau / 3f) * 0.8f), circle, Stance.Free, c.Rules.Walk * 1.2f);
    }

    /// <summary>Two rows shout at each other, and one after the other goes forward. Someone who stands between them for a while makes peace.</summary>
    private void Quarrel(Party party, Creature c, uint tick, Vector2 here)
    {
        if (tick < party.PeaceUntil)
        {
            Dance(party, c, tick, here);
            return;
        }
        int number = party.Villagers.IndexOf(c), half = (party.Villagers.Count + 1) / 2, row = Math.Min(half, 7);
        var between = Nearest(_seen, party.Open, 2.2f);
        if (number == 0)
        {
            foreach (uint id in party.Spent.Keys.Where(id => id != between?.Id).ToList())
                party.Spent.Remove(id);
            if (between is { } brave && Spend(party, brave.Id, true) >= BetweenTicks)
            {
                party.Spent.Clear();
                party.PeaceUntil = tick + PeaceTicks;
                Tells?.Invoke(party, brave.Id, TradeResult.Reconciled, 0);
                return;
            }
        }
        if (between is { } guest && Vector2.Distance(here, party.Open) < 8f)
        {
            Eye(c, tick, here, guest.Flat);
            return;
        }
        float side = number % 2 == 0 ? 1f : -1f;
        uint phase = tick / (4 * SimConfig.TickRate) % 4;
        bool goes = phase == (side > 0f ? 1u : 3u), yields = phase == (side > 0f ? 3u : 1u);
        // Where there are many they stand behind each other.
        var place = Footing(party.Open + new Vector2(side * ((goes ? 1.7f : yields ? 4.4f : 3.2f) + number / 2 / row * 1.2f), (number / 2 % row - (row - 1) / 2f) * 1.15f));
        bool there = Take(c, tick, here, 200 + (int)phase, place, here - new Vector2(side * 10f, 0f), goes && tick / 24 % 2 == 0 ? Stance.Strikes : yields ? Stance.Free : Stance.Dances, c.Rules.Walk * 1.8f, tries: 3 * SimConfig.TickRate);
        if (there && phase is 0 or 2)
            c.Until = tick + 10;
    }

    /// <summary>One stands and tells, and the others sit around. Whoever stays there quietly hears all of it.</summary>
    private void Narrate(Party party, Creature c, uint tick, Vector2 here)
    {
        int number = party.Villagers.IndexOf(c);
        if (number > 0)
        {
            Take(c, tick, here, 300, Footing(party.Open + Toward(number * 2.4f) * (2.4f + number * 0.28f)), party.Open, Stance.Sits, c.Rules.Walk * 1.3f);
            return;
        }
        Take(c, tick, here, 300, party.Open, here + Toward(tick / 150 * 1.1f), tick / 75 % 3 != 0 ? Stance.Dances : Stance.Free, c.Rules.Walk * 1.3f);
        foreach (var p in _seen)
            if (Spend(party, p.Id, p is { Elsewhere: false, Pace: < Still } && Vector2.Distance(p.Flat, party.Open) < HearsStory) is var spent)
            {
                if (spent > 0)
                    party.Engaged = tick + 60;
                if (spent >= StoryTicks && party.Once(p.Id, TradeResult.Listened))
                    Tells?.Invoke(party, p.Id, TradeResult.Listened, 0);
            }
    }

    /// <summary>They crowd around whoever holds something to eat.</summary>
    private bool Beg(Party party, Creature c, uint tick, Vector2 here)
    {
        Person? rich = null;
        float nearest = 20f;
        foreach (var p in _seen)
            if (p is { Elsewhere: false, Offers.Food: > 0 } && Vector2.Distance(p.Flat, here) is var away && away < nearest)
                (rich, nearest) = (p, away);
        if (rich is not { } guest || party.Appetite == 0)
            return false;
        if (party.Guest != guest.Id)
            (party.Guest, party.EatsAt) = (guest.Id, tick + 4 * SimConfig.TickRate);
        party.Engaged = tick + 60;
        float stop = 1.3f + party.Villagers.IndexOf(c) / 5 * 0.9f;
        Follow(c, tick, here, guest.Flat, stop, c.Rules.Walk * 2f, Stance.Free);
        if (nearest < 2.2f && tick >= party.EatsAt)
        {
            party.EatsAt = tick + 6 * SimConfig.TickRate;
            if (Feeds?.Invoke(guest.Id) == true)
                party.Appetite--;
        }
        return true;
    }

    /// <summary>Waits until a stranger feels safe among them. Then those who were villagers are bandits, and everyone else runs.</summary>
    private void Betray(Party party, uint tick)
    {
        if (party.Folk != IslandFolk.Treacherous || party.Betrayed || party.Villagers.Count == 0 || Traitors is not { Count: > 0 } traitors)
            return;
        Person? victim = null;
        foreach (var p in _seen)
            if (Spend(party, p.Id, p is { Safe: false, Glides: false, Elsewhere: false } && Vector2.Distance(p.Flat, party.Middle) < party.Round + 8f) >= TrustTicks || tick < party.ScaredUntil && Vector2.Distance(p.Flat, party.Middle) < party.Round + 20f && !p.Safe)
                victim = p;
        if (victim is not { } prey)
            return;
        party.Betrayed = true;
        var band = new Band(BandKind.Garrison, (int)Math.Clamp(party.Round, 6f, 14f), traitors) { At = party.Middle, Once = true, Appeared = true, Fresh = false };
        band.Waiting.Clear();
        _bands.Add(band);
        foreach (var (kind, c) in traitors.Zip(party.Villagers.OrderBy(v => Vector2.Distance(v.Trail.At(tick), prey.Flat)).ToList()))
        {
            var at = c.Trail.At(tick);
            Remove(c, killed: false, tick);
            var (id, size) = Next(kind);
            var foe = new Creature(id, kind, (0, 0), Leg.Standing(tick, at, Leg.FacingTo(at, prey.Flat), Stance.Warns), (band.Strength ?? 1f) * Islanders.MightOf(size)) { Band = band, Frame = frame, Size = size, Number = band.NextNumber() };
            _all[foe.Id] = foe;
            band.Living.Add(foe);
        }
        Came?.Invoke(band);
        Rouse(band.Members[0], prey, tick, band.Members[0].Trail.At(tick));
        // A moment to understand what just happened
        foreach (var foe in band.Members)
            foe.Busy = tick + 25 + (uint)_random.Next(20);
        foreach (var other in _parties)
            (other.ScaredUntil, other.Threat) = (tick + PeaceTicks, prey.Flat);
        Tells?.Invoke(party, prey.Id, TradeResult.Betrayed, 0);
    }
}
