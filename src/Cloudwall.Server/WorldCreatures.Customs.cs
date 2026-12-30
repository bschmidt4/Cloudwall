using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World.Towns;

namespace Cloudwall.Server;

/// <summary>What people on an island do at night and in their breaks, and those few who aren't like the others, see <see cref="Customs"/>. All of it goes together with every way of <see cref="Live"/>.</summary>
public sealed partial class WorldCreatures
{
    public sealed partial class Party
    {
        /// <summary>A level place near the middle with nothing on it.</summary>
        internal Vector2 Open;
        /// <summary>Until when a visitor is part of what they do. Nobody leaves to sleep or eat in the middle of that.</summary>
        internal uint Engaged;
    }

    public sealed partial class Creature
    {
        /// <summary>How it differs from the others there, and whom it always goes with.</summary>
        public Oddity? Odd { get; internal set; }
        internal Creature? Friend;
        /// <summary>Which place it wants to take, since when, and whether it did, or gave up.</summary>
        internal int Plan;
        internal uint PlanSince;
        internal bool There;
        /// <summary>Until when it is awake although it should sleep.</summary>
        internal uint UpUntil;
    }

    private Customs? _customs;
    private Customs CustomsHere => _customs ??= island?.Customs ?? Customs.Usual;

    /// <summary>How often they all stop what they do, and for how long.</summary>
    private const uint BreakEvery = 9 * 60 * SimConfig.TickRate, BreakTicks = 50 * SimConfig.TickRate;
    /// <summary>For how long someone tries to get to a place.</summary>
    private const uint TriesFor = 20 * SimConfig.TickRate;
    /// <summary>How near someone who runs must come to wake people.</summary>
    private const float Noisy = 5f;

    /// <summary>Whether they have a break at a moment.</summary>
    internal static bool Pauses(uint tick) => tick % BreakEvery >= BreakEvery - BreakTicks;

    /// <summary>Goes to a place and does something there. If there is no way, it does the same wherever it got to.</summary>
    /// <param name="plan">A number that is different for every place, so that it begins anew.</param>
    /// <returns>Whether it is there.</returns>
    private bool Take(Creature c, uint tick, Vector2 here, int plan, Vector2 place, Vector2 looks, Stance stance, float speed, uint tries = TriesFor)
    {
        if (c.Plan != plan)
            (c.Plan, c.PlanSince, c.There) = (plan, tick, false);
        if (!c.There && Vector2.Distance(here, place) > 0.7f && tick - c.PlanSince < tries)
        {
            Follow(c, tick, here, place, 0f, speed, Stance.Free);
            return false;
        }
        c.There = true;
        Eye(c, tick, here, looks, stance);
        return true;
    }

    private void Face(Creature c, uint tick, Vector2 here, float facing, Stance stance = Stance.Free) => Eye(c, tick, here, here - new Vector2(MathF.Sin(facing), MathF.Cos(facing)), stance);

    /// <summary>The place nearest to another where someone can stand.</summary>
    private Vector2 Footing(Vector2 wish)
    {
        for (int i = 0; i < 30; i++)
            if (wish + Toward(i * 2.4f) * (0.18f * i) is var at && CanStand(at, null, out _))
                return at;
        return wish;
    }

    /// <summary>A place with free ground around it, as near to the middle as there is one.</summary>
    private Vector2 OpenNear(Vector2 middle, float radius)
    {
        (Vector2 At, int Free) best = (Footing(middle), 0);
        for (int i = 0; i < 40; i++)
        {
            var at = middle + Toward(i * 2.4f) * (radius * 0.85f * i / 40f);
            if (!CanStand(at, null, out _))
                continue;
            int free = 0;
            for (int k = 0; k < 16; k++)
                if (CanStand(at + Toward(k * MathF.Tau / 8f) * (k < 8 ? 1.5f : 3f), null, out _))
                    free++;
            if (free > best.Free)
                best = (at, free);
            if (free == 16)
                break;
        }
        return best.At;
    }

    /// <summary>Beside everything that stands there.</summary>
    private List<Vector2> Corners(Town town)
    {
        var all = new List<Vector2>();
        foreach (var plot in town.Plots)
            for (int side = 0; side < 4 && all.Count < 160; side++)
            {
                float yaw = plot.Yaw + side * MathF.PI / 2f;
                var at = plot.At + new Vector2(MathF.Sin(yaw), MathF.Cos(yaw)) * ((side % 2 == 0 ? plot.Half.Y : plot.Half.X) + 0.7f);
                if (CanStand(at, null, out _))
                    all.Add(at);
            }
        return all;
    }

    private static float RingFor(Party party, float part) => MathF.Max(MathF.Max(2.6f, party.Round * part), party.Villagers.Count * 1.1f / MathF.Tau);

    /// <summary>Lets one do what everyone does at night or in a break. False if it is no time for that.</summary>
    private bool Keeps(Party party, Creature c, uint tick, Vector2 here)
    {
        if (!Folks.HasCustoms(party.Folk) || tick < party.Engaged || party.Guide != 0 || party.ItIs != 0 || party.Villagers.IndexOf(c) is not (>= 0 and var number))
            return false;
        int many = party.Villagers.Count;
        Vector2 Seat(float part) => Footing(party.Middle + Toward(number * MathF.Tau / many) * RingFor(party, part));
        if (_night && CustomsHere.Night != NightCustom.Usual)
        {
            switch (CustomsHere.Night)
            {
                case NightCustom.Asleep: Sleep(c, tick, here); break;
                case NightCustom.Fireside: Take(c, tick, here, -1, Seat(0.45f), party.Middle, Stance.Sits, c.Rules.Walk * 1.4f); break;
                case NightCustom.Vigil: Take(c, tick, here, -2, Seat(0.65f), party.Middle, Stance.Kneels, c.Rules.Walk * 1.2f); break;
                case NightCustom.Dancing: Dance(party, c, tick, here); break;
                default: Pray(party, c, tick, here, kneels: false); break;
            }
            return true;
        }
        if (_night || !Pauses(tick) || CustomsHere.Break == BreakCustom.None)
            return false;
        int turn = (int)(tick / BreakEvery) * 10;
        switch (CustomsHere.Break)
        {
            case BreakCustom.Meal:
                var circle = Footing(party.Middle + Toward(number / 4 * 2.4f) * party.Round * 0.55f);
                Take(c, tick, here, -10 - turn, Footing(circle + Toward(number % 4 * MathF.PI / 2f) * 0.95f), circle, Stance.Sits, c.Rules.Walk * 1.6f);
                break;
            case BreakCustom.Nap: Face(c, tick, here, c.Id, Stance.Sleeps); break;
            case BreakCustom.Prayer: Face(c, tick, here, party.Post!.Value.Yaw, Stance.Kneels); break;
            case BreakCustom.Dance: Dance(party, c, tick, here); break;
            default:
                // One stands before the others, who all look at them.
                (float sin, float cos) = MathF.SinCos(party.Post!.Value.Yaw);
                Vector2 ahead = new(sin, cos), aside = new(cos, -sin);
                var place = number == 0 ? party.Open + ahead * 2.6f : party.Open + aside * (((number - 1) % 4 - 1.5f) * 1.1f) - ahead * ((number - 1) / 4 * 1.2f);
                Take(c, tick, here, -11 - turn, Footing(place), number == 0 ? party.Open : place + ahead * 40f, number == 0 && tick / 90 % 2 == 0 ? Stance.Dances : Stance.Free, c.Rules.Walk * 1.8f);
                break;
        }
        return true;
    }

    /// <summary>Lies down at home. Someone who runs past wakes it for a moment.</summary>
    private void Sleep(Creature c, uint tick, Vector2 here)
    {
        if (Nearest(_seen, here, Noisy) is { Pace: > 5.5f })
            c.UpUntil = tick + 8 * SimConfig.TickRate;
        if (tick < c.UpUntil && Nearest(_seen, here, Curiosity) is { } noisy)
            Eye(c, tick, here, noisy.Flat);
        else
            Take(c, tick, here, -3, c.Home, here + Toward(c.Id), Stance.Sleeps, c.Rules.Walk * 1.3f);
    }

    // --- Those who aren't like the others -------------------------------------------------------

    /// <summary>Picks a few who are odd. Not among those who all have to play along.</summary>
    private void PickOdd(Party party)
    {
        if (!Folks.HasCustoms(party.Folk) || party.Folk == IslandFolk.Playful)
            return;
        int left = party.Villagers.Count / 3, last = party.Villagers.Count - 1;
        foreach (var odd in CustomsHere.Odd)
        {
            int takes = odd == Oddity.Inseparable ? 2 : 1;
            if (left < takes)
                continue;
            left -= takes;
            var one = party.Villagers[last--];
            one.Odd = odd;
            if (takes == 2)
                (party.Villagers[last].Odd, party.Villagers[last--].Friend) = (odd, one);
        }
    }

    /// <summary>Those who do what everyone does there.</summary>
    private static List<Creature> Ordinary(Party party) => party.Villagers.FindAll(v => v.Odd == null);

    private void BeOdd(Party party, Creature c, uint tick, Vector2 here)
    {
        var guest = Nearest(_seen, here, Curiosity);
        float distance = guest is { } who ? Vector2.Distance(here, who.Flat) : float.MaxValue;
        switch (c.Odd)
        {
            case Oddity.Shadow: Gather(party, c, tick, here); break;
            case Oddity.Sleeper: Sleep(c, tick, here); break;
            case Oddity.Dancer: Face(c, tick, here, tick / 60 * 1.3f + c.Id, Stance.Dances); break;
            case Oddity.Pious: Take(c, tick, here, -20, c.Home, party.Middle, Stance.Kneels, c.Rules.Walk); break;
            case Oddity.Runner:
                float ring = MathF.Max(4f, party.Round * 0.8f);
                Follow(c, tick, here, Footing(party.Middle + Toward(AngleFrom(party.Middle, here) + MathF.Min(1f, 5f / ring)) * ring), 0.3f, 3.6f, Stance.Free);
                break;
            case Oddity.Timid when distance < Fears: Shrink(c, tick, here, guest!.Value.Flat, distance); break;
            case Oddity.Gazer:
                var (edge, outward) = EdgeFrom(party, c);
                Take(c, tick, here, -21, edge, edge + outward * 60f, Stance.Free, c.Rules.Walk, tries: 60 * SimConfig.TickRate);
                break;
            case Oddity.Speaker:
                var to = distance < 12f ? guest!.Value.Flat : party.Middle;
                Eye(c, tick, here, to, tick / 100 % 3 != 0 ? Stance.Dances : Stance.Free, slack: 0.6f);
                break;
            case Oddity.Pickpocket when distance < Follows || tick < c.RunsUntil: Steal(c, tick, here, guest?.Flat ?? here, distance); break;
            case Oddity.Inseparable when c.Friend is { } friend && _all.ContainsKey(friend.Id):
                Follow(c, tick, here, friend.Trail.At(tick), 0.9f, c.Rules.Walk * 1.5f, Stance.Free);
                break;
            default: Wander(c, tick, here); break;
        }
    }

    /// <summary>Runs from someone who comes too close.</summary>
    private void Shrink(Creature c, uint tick, Vector2 here, Vector2 near, float distance)
    {
        if (tick < c.Until && !c.Trail.Latest.Over(tick))
            return;
        c.Until = tick + SimConfig.TickRate / 2;
        Flee(c, tick, here, distance > 0.01f ? Vector2.Normalize(here - near) : Vector2.UnitX);
    }

    /// <summary>The last place before the edge, or before a cliff on the way, as seen from the middle, and which way is out.</summary>
    private (Vector2 At, Vector2 Out) EdgeFrom(Party party, Creature c)
    {
        var way = Toward(AngleFrom(party.Middle, c.Home));
        var last = c.Home;
        for (float far = 0f; far < island!.Radius * 1.5f; far += 1f)
            if (c.Home + way * (far + 2f) is var at && c.Home + way * far is var here && !(MathF.Abs(island.GroundAt(at.X, at.Y) - island.GroundAt(here.X, here.Y)) < 2.4f))
                break;
            else if (CanStand(c.Home + way * far, null, out _))
                last = c.Home + way * far;
        return (last, way);
    }
}
