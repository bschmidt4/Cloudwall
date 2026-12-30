using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World.Towns;

namespace Cloudwall.Server;

/// <summary>Those who live among the buildings of an island: traders at their stalls and villagers, or bands who took the place over.</summary>
public sealed partial class WorldCreatures
{
    /// <summary>How far a guard stands from the trader, to the front and to the side.</summary>
    private static readonly Vector2 Beside = new(1.6f, 2.2f);
    private const int MostTraders = 4;
    /// <summary>How large someone must be to sell from behind a counter.</summary>
    private const float SeesOver = 0.8f;

    /// <summary>How near someone must come before villagers greet them, and how near before shy ones run.</summary>
    private const float Greets = 4.5f, Fears = 11f;

    /// <summary>From how far away a thief comes for someone, how near they must be, and how long they run with what they took or leave someone alone who has nothing.</summary>
    private const float Follows = 9f, Snatches = 1.6f;
    private const uint EscapeTicks = 20 * SimConfig.TickRate, LurkTicks = 40 * SimConfig.TickRate;

    public sealed partial class Creature
    {
        /// <summary>How many coins it took from someone.</summary>
        public int Loot { get; internal set; }
        /// <summary>Until when it runs from everyone, and when it tries again.</summary>
        internal uint RunsUntil, TriesAt;
    }

    /// <summary>A thief is beside someone at a place. Returns how many coins it got.</summary>
    internal Func<Creature, Vector2, int>? Picks { get; set; }

    /// <summary>
    /// Puts people where they belong: friendly ones have traders with a guard at some of the stalls, haughty ones have guards everywhere,
    /// and shy ones have neither.
    /// </summary>
    internal void Inhabit(Town town, TradeRules trade, uint tick)
    {
        _trade = trade;
        var (middle, radius) = town.Squares.Count > 0 ? town.Squares[0] : (Vector2.Zero, 8f);
        Party Settle((Vector2 At, float Yaw) post)
        {
            var party = new Party { Post = post, Frame = frame, Folk = town.Folk, Event = town.Event, Appeared = true };
            _parties.Add(party);
            return party;
        }
        Creature Join(Party party, CreatureRules kind, Vector2 at) => Joins(party, kind, at, Next(kind));
        Creature Joins(Party party, CreatureRules kind, Vector2 at, (uint Id, float Size) who)
        {
            var (id, size) = who;
            var c = new Creature(id, kind, (0, 0), Leg.Standing(tick, at, party.Post!.Value.Yaw + MathF.PI), Islanders.MightOf(size)) { Party = party, Frame = frame, Size = size };
            return _all[c.Id] = c;
        }
        var stands = town.Stands.ToList();
        if (town.Folk is IslandFolk.Shy or IslandFolk.Haunted)
            Settle((middle, 0f));
        else
            for (int left = town.Event == IslandEvent.Market ? Math.Clamp(stands.Count * 3 / 4, 1, MostTraders * 2) : Math.Clamp(stands.Count / 2, 1, MostTraders); left > 0 && stands.Count > 0; left--)
            {
                int pick = _random.Next(stands.Count);
                var (at, yaw, counter) = stands[pick];
                stands.RemoveAt(pick);
                var who = Next(trade.Trader);
                // Whoever is too small to look over the counter comes out in front of it.
                if (counter != null && who.Size < SeesOver && at + new Vector2(MathF.Sin(yaw), MathF.Cos(yaw)) * 2.1f is var before && CanLive(before, 1f))
                    (at, counter) = (before, null);
                var party = Settle((at, yaw));
                party.Counter = counter;
                party.Trader = Joins(party, trade.Trader, party.At, who);
                for (int tries = 0; tries < 12 && party.Guard == null; tries++)
                    if (GuardPost(party, tries) is var post && CanLive(post, Tallest))
                        party.Guard = Join(party, trade.Guard, post);
                Stocked?.Invoke(party);
            }
        if (town.Folk is IslandFolk.Haughty or IslandFolk.Suspicious)
            // Around the square, looking at whoever crosses it
            for (int i = 0, many = island!.People.Fighters(island.Far ? 6 : 3); i < many; i++)
                for (int tries = 0; tries < 8; tries++)
                {
                    float angle = (i + tries * 0.11f) * MathF.Tau / many;
                    var at = middle + new Vector2(MathF.Sin(angle), MathF.Cos(angle)) * radius * 0.9f;
                    if (!CanLive(at, Tallest))
                        continue;
                    var party = Settle((at, angle + MathF.PI));
                    party.Guard = Join(party, trade.Guard, at);
                    break;
                }
        if (_parties.Count == 0)
            return;
        // Everyone else belongs to the first of them. For a feast they all come to the square.
        bool feast = town.Event == IslandEvent.Feast, together = feast || town.Folk is IslandFolk.Merry or IslandFolk.Devout or IslandFolk.Playful or >= IslandFolk.Adoring;
        var first = _parties[0];
        (first.Middle, first.Round, first.Open) = (middle, radius, OpenNear(middle, radius));
        if (town.Folk == IslandFolk.Busy)
            first.Works = WorksIn(town);
        for (int folk = island!.People.Villagers(island.Radius) + (feast ? 4 : 0), tries = folk * 25; folk > 0 && tries > 0; tries--)
            if ((town.Squares.Count > 0 && (together || tries % 2 == 0) ? middle + Around(0f, radius) : Around(0f, MathF.Min(island.Radius * 0.5f, 60f))) is var spot && CanLive(spot, Tallest) && CanLeave(spot))
            {
                first.Villagers.Add(Join(first, trade.Villager, spot));
                folk--;
            }
        PickOdd(first);
        if (town.Folk == IslandFolk.Hiding)
            first.Nooks = Corners(town);
        else if (town.Folk == IslandFolk.Racing && first.Villagers.Count > 0)
            first.Track = TrackFrom(first);
    }

    /// <summary>Whether someone who lives there, or an animal, can begin at a place. Platforms for guns are for those who fire them: anyone else would be stuck up there.</summary>
    private bool CanLive(Vector2 at, float tall) => CanStand(at, null, out float height, tall: tall) && (island == null || MathF.Abs(height - island.GroundAt(at.X, at.Y)) < 0.05f);

    /// <summary>Whether someone gets a few steps away from there in any direction. Nobody begins between the rim of a fountain and what stands in it.</summary>
    private bool CanLeave(Vector2 at)
    {
        const float far = 3.2f;
        for (int i = 0; i < 16; i++)
        {
            var way = Toward(i * MathF.Tau / 16f);
            float height = OnGround(at).Y, done = 0f;
            for (; done < far; done += Step)
            {
                var (a, b) = (at + way * done, at + way * (done + Step));
                if (!CanStand(b, height, out float there, wades: Wades, tall: Tallest) || wall(new Vector3(a.X, height + Knee, a.Y), new Vector3(b.X, there + Knee, b.Y)))
                    break;
                height = there;
            }
            if (done >= far)
                return true;
        }
        return false;
    }

    /// <summary>The number of someone new, and how large they are because of that.</summary>
    private (uint Id, float Size) Next(CreatureRules kind)
    {
        uint id = ids?.Invoke() ?? _nextId++;
        return (id, island?.People.SizeOf(kind.Kind, id) ?? 1f);
    }

    /// <summary>How much room those who live here need.</summary>
    private float Tallest => island?.People is not { } people ? 1f : people.Build == IslandBuild.Mixed ? 1.6f : MathF.Max(1f, people.Size);

    private static Vector2 GuardPost(Party party, int number)
    {
        var (at, yaw) = party.Post!.Value;
        (float sin, float cos) = MathF.SinCos(yaw);
        float aside = (number % 2 == 0 ? 1f : -1f) * (Beside.Y + number / 4 * 0.5f), ahead = Beside.X - number / 2 % 2 * 1.5f;
        return at + new Vector2(sin, cos) * ahead + new Vector2(cos, -sin) * aside;
    }

    /// <summary>Those who stay in one place. They come back to it after they had to run.</summary>
    private void Dwell(Party party, uint tick, IReadOnlyList<Vector3> people)
    {
        Turn(party, tick);
        Betray(party, tick);
        // Stone feels nothing.
        bool scared = tick < party.ScaredUntil && party.Folk != IslandFolk.Haunted;
        if (party.Shop is { } open && (scared || party.Fights || party.Trader == null))
            Leave(party, open);
        foreach (var c in party.Members.ToList())
        {
            if (c.Mood != Mood.Calm || tick < c.Busy)
                continue;
            if (!scared && tick >= party.ScaredUntil && tick - party.ScaredUntil > HealTicks)
                c.Health = c.Most;
            var here = c.Trail.At(tick);
            if (scared && c != party.Guard)
                RunScared(party, c, tick);
            else if (party.GoneUntil != 0 || c != party.Trader && c != party.Guard)
                Mingle(party, c, tick, here, people);
            else if (party.Folk == IslandFolk.Suspicious && c == party.Guard && Shadow(party, c, tick, here))
                continue;
            else if (Vector2.Distance(here, c.Home) is var away && away < 0.6f)
            {
                if (c == party.Trader && !party.Fights)
                {
                    Sell(party, c, tick);
                    continue;
                }
                float facing = party.Post!.Value.Yaw + MathF.PI;
                if (!c.Trail.Latest.Over(tick) || MathF.Abs(MathF.IEEERemainder(facing - c.Trail.Latest.Facing, MathF.Tau)) > 0.3f)
                    Go(c, Leg.Standing(tick, here, facing));
            }
            else if (tick >= c.Until)
            {
                c.Until = tick + SimConfig.TickRate;
                Head(c, tick, here, MathF.Atan2(c.Home.Y - here.Y, c.Home.X - here.X), c.Rules.Walk * 1.5f, MathF.Min(away, 4f));
            }
        }
    }

    /// <summary>What villagers do, unless their island has a way of its own: the shy run from strangers, the friendly stop and turn to them, and the haughty go on as if nobody was there.</summary>
    private void Mingle(Party party, Creature c, uint tick, Vector2 here, IReadOnlyList<Vector3> people)
    {
        if (Answers(party, c, tick, here))
            return;
        if (Keeps(party, c, tick, here))
            return;
        if (c.Odd != null)
        {
            BeOdd(party, c, tick, here);
            return;
        }
        // Only the first of several traders has any villagers, and their guards are none.
        if (party.Villagers.Contains(c) && Live(party, c, tick, here))
            return;
        var (near, distance) = party.Folk == IslandFolk.Haughty ? (default, float.MaxValue) : NearestTo(here, people);
        if (party.Folk == IslandFolk.Shy && Trusts(party, c, tick, here))
            return;
        if (party.Folk == IslandFolk.Shy && distance < Fears)
            Shrink(c, tick, here, near, distance);
        else if (party.Folk == IslandFolk.Thievish && c.Id % 2 == 0 && (distance < Follows || tick < c.RunsUntil))
            Steal(c, tick, here, near, distance);
        else if (party.Folk is IslandFolk.Friendly or IslandFolk.Generous or IslandFolk.Thievish or IslandFolk.Helpful or IslandFolk.Suspicious or IslandFolk.Moonstruck or IslandFolk.Begging or IslandFolk.Treacherous && distance < Greets)
            Eye(c, tick, here, near);
        else
            Wander(c, tick, here);
    }

    /// <summary>Comes closer as if by chance, puts a hand into a pocket and runs.</summary>
    private void Steal(Creature c, uint tick, Vector2 here, Vector2 near, float distance)
    {
        if (tick >= c.RunsUntil && tick < c.TriesAt)
        {
            Wander(c, tick, here);
            return;
        }
        if (tick >= c.RunsUntil && distance < Snatches)
        {
            c.Loot = Picks?.Invoke(c, near) ?? 0;
            c.TriesAt = tick + EscapeTicks + LurkTicks;
            if (c.Loot > 0)
                c.RunsUntil = tick + EscapeTicks;
            c.Until = 0;
            return;
        }
        if (tick < c.Until && !c.Trail.Latest.Over(tick))
            return;
        c.Until = tick + SimConfig.TickRate / 2;
        var way = near - here;
        if (tick >= c.RunsUntil)
            Head(c, tick, here, MathF.Atan2(way.Y, way.X), c.Rules.Walk * 1.7f, MathF.Min(MathF.Max(0.3f, distance - 0.9f), 3f));
        else if (distance < Follows * 2f)
            Flee(c, tick, here, distance > 0.01f ? -way / distance : Vector2.UnitX);
    }

    /// <summary>Wild animals that lie before a place where people live. Returns all of them.</summary>
    internal List<Creature> Beset(Vector2 camp, uint tick)
    {
        var fierce = Kinds.Where(k => k.Attack is { InCaves: 0 }).ToList();
        var here = fierce.Where(k => k.Lives.GetValueOrDefault(island!.Biome) > 0f).ToList();
        var all = new List<Creature>();
        if (fierce.Count == 0)
            return all;
        var kind = here.Count > 0 ? Pick(here) : fierce[_random.Next(fierce.Count)];
        for (int left = Math.Max(island!.Far ? 4 : 2, _random.Next(kind.Attack!.PackLeast, kind.Attack.PackMost + 1)), tries = 200; left > 0 && tries > 0; tries--)
            if (camp + Around(0f, 5f) is var at && CanLive(at, 1f))
            {
                all.Add(Add(kind, at, tick, site: 200));
                left--;
            }
        return all;
    }

    /// <summary>Animals that moved in where nobody lives any more: some that defend what is there, near the buildings.</summary>
    private void SettleRuins(Town town, List<CreatureRules> guards, uint tick)
    {
        var houses = town.Plots.Take(Math.Max(1, town.Houses)).ToList();
        for (int packs = guards.Count == 0 ? 0 : island!.Far ? 5 : 2, number = 0; number < packs; number++)
        {
            var kind = Pick(guards);
            var middle = houses[_random.Next(houses.Count)].At;
            for (int left = _random.Next(kind.Attack!.PackLeast, kind.Attack.PackMost + 1), tries = 60; left > 0 && tries > 0; tries--)
                if (middle + Around(4f, 14f) is var at && CanLive(at, 1f))
                {
                    Add(kind, at, tick, site: 100 + number);
                    left--;
                }
        }
    }
}
