using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World.Towns;

namespace Cloudwall.Server;

/// <summary>Games that people on some islands play with whoever comes: hide and seek, a race, and creeping up on someone who turns around. Whoever wins gets a present.</summary>
public sealed partial class WorldCreatures
{
    public sealed partial class Party
    {
        /// <summary>For those who hide: places beside houses, when the round began, or 0, who was found, and when the next one begins.</summary>
        internal List<Vector2> Nooks = [];
        internal uint HidSince, HidesAt;
        internal readonly HashSet<uint> Found = [];
        internal int Rounds;
        /// <summary>For those who race: from where to where, when it begins or began, or 0, against whom, and when there can be another one.</summary>
        internal (Vector2 From, Vector2 To) Track;
        internal uint RaceAt, Racer, RacesAt;
        /// <summary>For those who creep up on one of them: whether that one looks, since when, and until when it doesn't change.</summary>
        internal bool Looks;
        internal uint LooksSince, TurnsAt;
        /// <summary>Visitors who began from far enough away, and those who must go back there.</summary>
        internal readonly HashSet<uint> Creeps = [];
    }

    public sealed partial class Creature
    {
        internal Vector2 Hideout;
        /// <summary>It was seen moving, so it goes back to where it began.</summary>
        internal bool Out = true;
    }

    private const int MostHiders = 6;
    private const float FindsFrom = 2.4f, RaceSpeed = 6.2f, RaceMost = 40f;
    private const uint SeekTicks = 360 * SimConfig.TickRate, AgainTicks = 60 * SimConfig.TickRate, CountTicks = 4 * SimConfig.TickRate, RaceTicks = 30 * SimConfig.TickRate;

    // --- Hide and seek --------------------------------------------------------------------------

    private void Hide(Party party, Creature c, uint tick, Vector2 here)
    {
        var hiders = Ordinary(party).Take(MostHiders).ToList();
        var guest = Nearest(_seen, party.Middle, party.Round + 60f);
        if (party.HidSince != 0 && (guest == null || tick - party.HidSince > SeekTicks || party.Nooks.Count == 0))
            (party.HidSince, party.HidesAt) = (0, tick + AgainTicks);
        if (party.HidSince == 0)
        {
            if (tick >= party.HidesAt && party.Nooks.Count > 0 && hiders.Count > 0 && Nearest(_seen, party.Middle, party.Round + 6f) is { } seeker)
                Scatter(party, hiders, seeker, tick);
            else
                Wander(c, tick, here);
            return;
        }
        party.Engaged = tick + 60;
        if (!hiders.Contains(c) || party.Found.Contains(c.Id))
        {
            // Watches how the others do
            int number = party.Villagers.IndexOf(c);
            Take(c, tick, here, 400 + party.Rounds * 2, Footing(party.Open + Toward(number * 2.4f) * (2.4f + number * 0.12f)), guest!.Value.Flat, Stance.Free, c.Rules.Walk * 1.8f);
            return;
        }
        Take(c, tick, here, 401 + party.Rounds * 2, c.Hideout, party.Middle, Stance.Sits, 3.8f);
        if (!c.There || Nearest(_seen, here, FindsFrom) is not { } finder || wall(finder.At + new Vector3(0f, 1.4f, 0f), OnGround(here, c) + new Vector3(0f, 0.8f, 0f)))
            return;
        party.Found.Add(c.Id);
        int left = hiders.Count(h => !party.Found.Contains(h.Id));
        Tells?.Invoke(party, finder.Id, left > 0 ? TradeResult.Found : TradeResult.FoundAll, left);
        if (left == 0)
            (party.HidSince, party.HidesAt) = (0, tick + AgainTicks);
    }

    /// <summary>Everyone runs to a place of their own that the seeker can't see from where they are, if there are enough.</summary>
    private void Scatter(Party party, List<Creature> hiders, in Person seeker, uint tick)
    {
        (party.HidSince, party.Rounds) = (tick, party.Rounds + 1);
        party.Found.Clear();
        var eyes = seeker.At + new Vector3(0f, 1.6f, 0f);
        var from = seeker.Flat;
        var all = party.Nooks.Where(n => Vector2.Distance(n, from) is > 6f and < 45f).OrderBy(_ => _random.Next()).ToList();
        if (all.Count < hiders.Count)
            all = [.. party.Nooks.OrderByDescending(n => Vector2.Distance(n, from))];
        all = [.. all.OrderBy(n => wall(eyes, new Vector3(n.X, OnGround(n).Y + 0.8f, n.Y)) ? 0 : 1)];
        var taken = new List<Vector2>();
        foreach (var c in hiders)
        {
            c.Hideout = all.Find(n => taken.TrueForAll(t => Vector2.Distance(t, n) > 5f)) is var nook && nook != default ? nook : all[taken.Count % all.Count];
            taken.Add(c.Hideout);
        }
        Tells?.Invoke(party, seeker.Id, TradeResult.HideBegins, hiders.Count);
    }

    // --- A race ---------------------------------------------------------------------------------

    /// <summary>The longest straight way from the square.</summary>
    private (Vector2, Vector2) TrackFrom(Party party)
    {
        (Vector2 To, float Length) best = (party.Open, 0f);
        for (int i = 0; i < 24; i++)
            if (Toward(i * MathF.Tau / 24f) is var way && Clear(party.Villagers[0], party.Open, way, RaceMost) is var clear && clear > best.Length + 0.5f)
                best = (party.Open + way * (clear - 0.8f), clear);
        return (party.Open, best.To);
    }

    private void Race(Party party, Creature c, uint tick, Vector2 here)
    {
        var (from, to) = party.Track;
        int number = party.Villagers.IndexOf(c);
        if (number == 1)
        {
            // Waits at the other end and waves, so that everyone sees where that is.
            Take(c, tick, here, 500, Footing(to + Vector2.Normalize(to - from) * 0.6f), from, Stance.Dances, c.Rules.Walk * 1.8f, tries: 60 * SimConfig.TickRate);
            return;
        }
        if (number != 0)
        {
            Wander(c, tick, here);
            return;
        }
        if (party.RaceAt == 0)
        {
            Take(c, tick, here, 501 + party.Rounds, from, to, Stance.Free, c.Rules.Walk * 2f);
            if (c.There && tick >= party.RacesAt && Vector2.Distance(from, to) > 6f && Nearest(_seen, here, 3f) is { } rival)
            {
                (party.Racer, party.RaceAt) = (rival.Id, tick + CountTicks);
                Tells?.Invoke(party, rival.Id, TradeResult.RaceBegins, (int)(CountTicks / SimConfig.TickRate));
            }
            return;
        }
        party.Engaged = tick + 60;
        void End(TradeResult? result)
        {
            (party.RaceAt, party.RacesAt, party.Rounds) = (0, tick + 10 * SimConfig.TickRate, party.Rounds + 1);
            if (result is { } how)
                Tells?.Invoke(party, party.Racer, how, 0);
        }
        if (Find(_seen, party.Racer) is not { } racer || tick > party.RaceAt + RaceTicks)
            End(null);
        else if (tick < party.RaceAt)
        {
            Eye(c, tick, here, to);
            // Whoever leaves too early has to begin again.
            if (Vector2.Distance(racer.Flat, from) > 5f)
                End(TradeResult.TooEarly);
        }
        else if (Vector2.Distance(racer.Flat, to) < 2.2f)
            End(TradeResult.RaceWon);
        else if (Vector2.Distance(here, to) < 1.2f)
            End(TradeResult.RaceLost);
        else
            Follow(c, tick, here, to, 0f, RaceSpeed, Stance.Free);
    }

    // --- Creeping up ----------------------------------------------------------------------------

    /// <summary>The first of them looks away, and turns around now and then. The others come nearer meanwhile, and whoever is seen moving goes back.</summary>
    private void Creep(Party party, Creature c, uint tick, Vector2 here)
    {
        int number = party.Villagers.IndexOf(c);
        float far = Math.Clamp(party.Round * 0.9f, 6f, 11f);
        float away = party.Post!.Value.Yaw;
        Vector2 back = -new Vector2(MathF.Sin(away), MathF.Cos(away)), middle = party.Open;
        if (number != 0)
        {
            var caller = party.Villagers[0].Trail.At(tick);
            var line = Footing(middle + Toward(AngleFrom(default, back) + (number - party.Villagers.Count / 2f) * MathF.Min(0.22f, 4f / party.Villagers.Count)) * far);
            if (c.Out)
            {
                if (Take(c, tick, here, 600 + party.Rounds, line, middle, Stance.Free, c.Rules.Walk * 1.8f) && !party.Looks)
                    (c.Out, c.Plan) = (false, 0);
            }
            else if (party.Looks)
            {
                if (!c.Trail.Latest.Over(tick))
                    Go(c, Leg.Standing(tick, here, c.Trail.Latest.Facing));
                // Some lose their balance.
                else if (_random.Next(150) == 0)
                    c.Out = true;
            }
            else if (Vector2.Distance(here, caller) < 1.7f)
                Restart(party);
            else
                Follow(c, tick, here, caller, 1.3f, c.Rules.Walk * (0.6f + number % 3 * 0.15f), Stance.Free);
            return;
        }
        if (Vector2.Distance(here, middle) > 1f && !c.There)
        {
            Take(c, tick, here, 599, middle, middle + back, Stance.Free, c.Rules.Walk * 1.8f);
            return;
        }
        c.There = true;
        if (tick >= party.TurnsAt)
        {
            (party.Looks, party.LooksSince) = (!party.Looks, tick);
            party.TurnsAt = tick + (uint)(party.Looks ? _random.Next(50, 90) : _random.Next(70, 170));
        }
        Eye(c, tick, here, here + (party.Looks ? back : -back) * 10f);
        foreach (var p in _seen)
        {
            float distance = Vector2.Distance(p.Flat, here);
            if (p.Elsewhere || distance > far + 12f)
                party.Creeps.Remove(p.Id);
            else if (distance > far - 1f)
                party.Creeps.Add(p.Id);
            else if (party.Creeps.Contains(p.Id))
            {
                party.Engaged = tick + 60;
                // A moment to stop is only fair.
                if (party.Looks && tick - party.LooksSince > 14 && p.Pace > Still)
                {
                    party.Creeps.Remove(p.Id);
                    Tells?.Invoke(party, p.Id, TradeResult.SeenMoving, 0);
                }
                else if (!party.Looks && distance < 2f)
                {
                    party.Creeps.Remove(p.Id);
                    Tells?.Invoke(party, p.Id, TradeResult.CreptUp, 0);
                    Restart(party);
                }
            }
        }
    }

    private static void Restart(Party party)
    {
        party.Rounds++;
        foreach (var v in party.Villagers)
            v.Out = true;
    }
}
