using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>What hostile people do while there is nobody to fight: they sit at the fire, talk, walk their rounds, and go to see what that noise was.</summary>
public sealed partial class WorldCreatures
{
    private enum Errand : byte { None, Fire, Talk, Round }

    public sealed partial class Creature
    {
        /// <summary>What it is on its way to do, where it looks once it is there, and for how long it stays.</summary>
        internal byte Errand;
        internal Vector2 Looks;
        internal uint Stays;
    }

    /// <summary>How much further away than they notice someone they hear something.</summary>
    private const float Hears = 1.6f;

    /// <summary>How far from the middle of their camp they walk about.</summary>
    private static float Grounds(Band band) => band.Radius + 3f;

    private void LiveInCamp(Creature c, Band band, uint tick, Vector2 here, IReadOnlyList<Person> people)
    {
        if (!c.Trail.Latest.Over(tick))
            return;
        if (tick >= c.NextReact && tick >= c.NextStrike && Notices(c, here, people, c.Rules.Alarm * Hears) is { } someone)
        {
            // It is not sure, so it looks, and maybe goes a few steps nearer.
            c.NextReact = tick + (uint)_random.Next(100, 220);
            c.Until = tick + (uint)_random.Next(50, 90);
            c.Errand = 0;
            Vector2 way = someone.Flat - here;
            if (_random.Next(2) == 0 && way.Length() > 4f && Vector2.Distance(here, band.At) < Grounds(band))
                Head(c, tick, here, MathF.Atan2(way.Y, way.X), c.Rules.Walk, 3f);
            else
                Eye(c, tick, here, someone.Flat);
            return;
        }
        if (c.Errand != 0)
        {
            // It got there, or as near as it could.
            bool sits = (Errand)c.Errand == Errand.Fire && Vector2.Distance(here, band.At) < 4.5f && c.Rules.Kind != CreatureKind.Chief;
            c.Errand = 0;
            c.Until = tick + c.Stays;
            Go(c, Leg.Standing(tick, here, Leg.FacingTo(here, c.Looks), sits ? Stance.Sits : Stance.Free));
            return;
        }
        if (tick < c.Until)
            return;
        float roll = _random.NextSingle();
        Vector2 goal;
        if (roll < 0.35f)
        {
            // On the side of the fire where it is already, so that nobody walks through it
            goal = band.At + Toward(AngleFrom(band.At, here) + (_random.NextSingle() - 0.5f)) * (2.2f + 0.5f * _random.NextSingle());
            (c.Errand, c.Looks, c.Stays) = ((byte)Errand.Fire, band.At, (uint)_random.Next(240, 700));
        }
        else if (roll < 0.6f && band.Members.Where(o => o != c && o.Mood == Mood.Calm && o.Errand == 0 && o.Trail.Latest.Over(tick)).MinBy(o => Vector2.Distance(o.Trail.At(tick), here)) is { } mate)
        {
            var there = mate.Trail.At(tick);
            goal = Vector2.Distance(here, there) < 1.6f || here == there ? here : there + Vector2.Normalize(here - there) * 1.3f;
            (c.Errand, c.Looks, c.Stays) = ((byte)Errand.Talk, there, (uint)_random.Next(150, 420));
            // The other one turns around to listen, unless it sits.
            if (mate.Trail.Latest.Stance == Stance.Free)
                Eye(mate, tick, there, here);
            mate.Until = Math.Max(mate.Until, tick + c.Stays);
        }
        else if (roll < 0.9f || Shoots(c))
        {
            // A stretch along the edge of the camp, and then a look out into the land
            float angle = AngleFrom(band.At, here) + c.Way * (0.5f + 0.6f * _random.NextSingle());
            goal = band.At + Toward(angle) * (band.Radius + 1f);
            (c.Errand, c.Looks, c.Stays) = ((byte)Errand.Round, band.At + Toward(angle) * 100f, (uint)_random.Next(40, 150));
        }
        else
        {
            goal = c.Home;
            (c.Errand, c.Looks, c.Stays) = ((byte)Errand.Round, here, (uint)_random.Next(60, 200));
        }
        Vector2 to = goal - here;
        if (to.Length() > 0.4f)
            Head(c, tick, here, MathF.Atan2(to.Y, to.X), c.Rules.Walk, MathF.Min(to.Length(), 9f));
    }

    /// <summary>What one of a crew does at its post: it looks out, now this way and now that.</summary>
    private void KeepWatch(Creature c, uint tick, Vector2 here)
    {
        if (!c.Trail.Latest.Over(tick))
            return;
        if (!c.Works && tick >= c.Until)
        {
            c.Until = tick + (uint)_random.Next(60, 200);
            c.Looks = new Vector2(c.Faces + (_random.NextSingle() - 0.5f) * 1.8f, 0f);
        }
        float faces = c.Works || c.Looks.X == 0f ? c.Faces : c.Looks.X;
        if (MathF.Abs(Between(c.Trail.Latest.Facing, faces)) > 0.1f)
            Go(c, Leg.Standing(tick, here, faces));
    }
}
