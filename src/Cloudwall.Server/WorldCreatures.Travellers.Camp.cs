using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>
/// Where traders on the road spend the night. They look for a spot beside it, pitch a small tent, make a fire and sit there for a while.
/// Then all sleep but one guard, who walks around the camp. In the morning they pack up and go on.
/// </summary>
public sealed partial class WorldCreatures
{
    public sealed partial class Party
    {
        public Camp? Camp { get; internal set; }
    }

    public sealed class Camp(Vector2 at, float turn, bool ready)
    {
        /// <summary>Where the fire is.</summary>
        public readonly Vector2 At = at;
        /// <summary>The way from the tent to the fire.</summary>
        internal Vector2 Front => new(MathF.Sin(Turn), MathF.Cos(Turn));
        internal Vector2 Aside => new(MathF.Cos(Turn), -MathF.Sin(Turn));
        internal readonly float Turn = turn;
        internal Vector2 Tent => At - Front * 2.7f;
        internal Vector2 Bed => Tent + Front * 0.72f;
        /// <summary>Whether tent and fire are there, or will be once someone comes near.</summary>
        internal bool Ready = ready;
        /// <summary>Whether they are packing up.</summary>
        public bool Leaves { get; internal set; }
        internal uint Next, SitsUntil;
        internal IEnumerator<int>? Does;
    }

    /// <summary>How long they sit at the fire before they sleep.</summary>
    private const uint EveningTicks = 75 * SimConfig.TickRate;
    /// <summary>How long one guard keeps watch before the next one does.</summary>
    private const uint WatchTicks = 5 * 60 * SimConfig.TickRate;
    /// <summary>How close someone may come before the guard on watch turns to them.</summary>
    private const float WatchSees = 9f, WatchRing = 5.2f;

    /// <summary>Looks for a place for the night, a few steps from the road. Until there is one they walk on.</summary>
    private void Settle(Party party, uint tick, bool ready)
    {
        foreach (var start in _roads!.Places.Take(_roads.Starts))
            if (Vector2.Distance(new Vector2(start.X, start.Z), party.At) < RestFromStart + 15f)
                return;
        Vector2 on = Spot(party, 1f, 0f) - Spot(party, -1f, 0f);
        if (on.LengthSquared() < 0.01f)
            return;
        on = Vector2.Normalize(on);
        var side = new Vector2(-on.Y, on.X) * (_random.Next(2) == 0 ? 1f : -1f);
        for (float far = 8f; far < 15f; far += 2f)
            foreach (float way in (ReadOnlySpan<float>)[1f, -1f])
            {
                var at = party.At + side * way * far + on * (_random.NextSingle() * 6f - 3f);
                if (NearCamp(at) || _parties.Exists(p => p.Camp is { } others && Vector2.Distance(others.At, at) < 60f) || Settled?.Invoke(at, 12f) == true || !IsOpen(at))
                    continue;
                // The tent is on the far side of the fire, and everyone can see from the road that there is someone.
                party.Camp = new Camp(at, MathF.Atan2(-side.X * way, -side.Y * way), ready);
                return;
            }
    }

    /// <summary>Whether there is level ground for a small camp.</summary>
    private bool IsOpen(Vector2 at)
    {
        if (!CanStand(at, null, out float middle))
            return false;
        for (int i = 0; i < 12; i++)
            if (!CanStand(at + Toward(i * MathF.Tau / 6f + (i < 6 ? 0f : 0.5f)) * (i < 6 ? 1.9f : 3.9f), null, out float height) || MathF.Abs(height - middle) > (i < 6 ? 0.45f : 1f))
                return false;
        return true;
    }

    private static void Pitch(Party party, Camp camp) => party.Things.Add(new Furnishing(Dyed(party, CampThing.Shelter), camp.Tent, camp.Turn));
    private static void Kindle(Party party, Camp camp) => party.Things.Add(new Furnishing(ObjectForm.Campfire, camp.At, camp.Turn));
    private static bool Has(Party party, ObjectKind kind) => party.Things.Exists(t => t.Form.Kind == kind);

    /// <summary>Where someone spends the night: whoever has to keep watch elsewhere than the others.</summary>
    private static Vector2 NightPlace(Party party, Camp camp, Creature c)
    {
        if (c == party.Trader)
            return camp.Bed;
        if (c.Rules.Kind == CreatureKind.Mule)
            return camp.At + camp.Aside * (4.2f + 0.3f * c.Number) + camp.Front * (1.6f * c.Number - 1.6f);
        float angle = MathF.Atan2(-camp.Aside.Y, -camp.Aside.X) + (c.Number - 1) * 0.95f;
        return camp.At + Toward(angle) * 2.1f;
    }

    /// <summary>Which of the guards is on watch.</summary>
    private static Creature? Watch(Party party, uint tick) => party.Guarding.Count == 0 ? null : party.Guarding[(int)(tick / WatchTicks % (uint)party.Guarding.Count)];

    /// <summary>What they do from when they leave the road until they are back on it.</summary>
    private void Rest(Party party, Camp camp, uint tick)
    {
        if (tick < party.ScaredUntil || party.Fights)
        {
            // They begin with what they were doing once that is over.
            camp.Does = null;
            foreach (var c in party.Members)
                if (c.Mood == Mood.Calm && tick >= c.Busy && c.Rules.Kind != CreatureKind.Guard)
                    RunScared(party, c, tick);
            return;
        }
        if (!_night)
            camp.Leaves = true;
        var watch = Watch(party, tick);
        foreach (var c in party.Members)
        {
            if (c.Mood != Mood.Calm || tick < c.Busy || c == party.Trader)
                continue;
            var here = c.Trail.At(tick);
            var place = NightPlace(party, camp, c);
            if (c == watch)
                KeepWatch(camp, c, tick, here);
            else if (c.Rules.Kind == CreatureKind.Mule)
                Take(c, tick, here, -61, place, place - camp.Aside * 4f, Stance.Free, 1.3f);
            else
                Take(c, tick, here, -62, place, camp.At, camp.SitsUntil == 0 || tick < camp.SitsUntil || camp.Leaves ? Stance.Sits : Stance.Sleeps, 1.4f);
        }
        if (party.Trader is not { } trader || tick < trader.Busy || tick < camp.Next)
            return;
        camp.Does ??= Night(party, camp, trader).GetEnumerator();
        if (camp.Does.MoveNext())
            camp.Next = tick + (uint)camp.Does.Current;
        else
        {
            party.Things.Clear();
            party.Camp = null;
        }
    }

    /// <summary>Walks around the camp, stops now and then, and keeps an eye on whoever comes close.</summary>
    private void KeepWatch(Camp camp, Creature c, uint tick, Vector2 here)
    {
        if (Nearest(_seen, here, WatchSees) is { } who && Vector2.Distance(who.Flat, camp.At) < WatchSees + 2f)
        {
            Eye(c, tick, here, who.Flat, Vector2.Distance(who.Flat, camp.At) < 4.5f ? Stance.Warns : Stance.Free);
            c.Until = tick + 60;
            return;
        }
        if (tick < c.Until || !c.Trail.Latest.Over(tick))
            return;
        // Every other time they only stand there and look into the dark.
        if (Vector2.Distance(here, camp.At) is var away && MathF.Abs(away - WatchRing) < 1.2f && _random.Next(3) == 0)
        {
            Go(c, Leg.Standing(tick, here, Leg.FacingTo(camp.At, here)));
            c.Until = tick + (uint)_random.Next(90, 240);
            return;
        }
        var to = Footing(camp.At + Toward(AngleFrom(camp.At, here) + 0.7f) * WatchRing);
        Head(c, tick, here, AngleFrom(here, to), 0.9f, MathF.Max(0.5f, Vector2.Distance(here, to)));
        c.Until = tick + (uint)c.Trail.Latest.Ticks + 5;
    }

    private IEnumerable<int> Reach(Creature c, int plan, Vector2 place, Vector2 looks, Stance stance)
    {
        while (!Take(c, _now, c.Trail.At(_now), plan, place, looks, stance, 1.4f))
            yield return ThinkEvery;
    }

    private IEnumerable<int> Night(Party party, Camp camp, Creature trader)
    {
        if (!camp.Leaves)
        {
            if (!Has(party, ObjectKind.Camp))
            {
                foreach (int wait in Reach(trader, -70, camp.Bed + camp.Front * 0.7f, camp.Tent, Stance.Works))
                    yield return wait;
                yield return 90;
                Pitch(party, camp);
                yield return 75;
            }
            if (!Has(party, ObjectKind.Campfire))
            {
                foreach (int wait in Reach(trader, -71, camp.At + camp.Aside * 1.15f, camp.At, Stance.Kneels))
                    yield return wait;
                yield return 110;
                Kindle(party, camp);
                yield return 30;
            }
            if (camp.SitsUntil == 0)
                camp.SitsUntil = _now + EveningTicks;
            while (!camp.Leaves && _now < camp.SitsUntil)
            {
                Take(trader, _now, trader.Trail.At(_now), -72, camp.At + camp.Aside * 1.6f - camp.Front * 0.5f, camp.At, Stance.Sits, 1.2f);
                yield return ThinkEvery;
            }
            while (!camp.Leaves)
            {
                Take(trader, _now, trader.Trail.At(_now), -73, camp.Bed, camp.Bed + camp.Aside, Stance.Sleeps, 1.2f);
                yield return ThinkEvery;
            }
        }
        // It is morning.
        if (trader.Trail.Latest.Stance == Stance.Sleeps)
        {
            Do(trader, camp.At, Stance.Sits);
            yield return 60;
        }
        if (Has(party, ObjectKind.Campfire))
        {
            foreach (int wait in Reach(trader, -74, camp.At + camp.Aside * 1.15f, camp.At, Stance.Kneels))
                yield return wait;
            yield return 60;
            party.Things.RemoveAll(t => t.Form.Kind == ObjectKind.Campfire);
        }
        if (Has(party, ObjectKind.Camp))
        {
            foreach (int wait in Reach(trader, -75, camp.Bed + camp.Front * 0.7f, camp.Tent, Stance.Works))
                yield return wait;
            yield return 100;
            party.Things.RemoveAll(t => t.Form.Kind == ObjectKind.Camp);
            yield return 20;
        }
    }
}
