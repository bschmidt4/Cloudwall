using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World.Towns;

namespace Cloudwall.Server;

/// <summary>
/// How people on islands answer what a visitor says without words, see <see cref="Gesture"/>. Most wave back, but some ways of people have something
/// that only they are pleased about. Nobody is told what that is.
/// </summary>
public sealed partial class WorldCreatures
{
    public sealed partial class Creature
    {
        /// <summary>What it answers, until when, and where it looks meanwhile.</summary>
        internal Stance Answer;
        internal uint AnswerUntil;
        internal Vector2 AnswerTo;
        /// <summary>What it answered last from each visitor: when that began. Nobody answers the same thing twice, however many there are.</summary>
        internal Dictionary<uint, uint>? Answered;
    }

    /// <summary>From how near people see what someone means, how near the haughty must be bowed to, and from how near the shy watch someone who sits.</summary>
    private const float Understands = 9f, BowsWithin = 5f, Watches = 18f, SitsBeside = 2.6f;
    /// <summary>From how far away they watch a rocket.</summary>
    private const float Delighted = 70f;
    /// <summary>For how long someone must dance or kneel along, and sit still before the shy dare to come.</summary>
    private const uint DanceAlongTicks = 15 * SimConfig.TickRate, PrayAlongTicks = 8 * SimConfig.TickRate, CalmsTicks = 6 * SimConfig.TickRate;

    /// <summary>Whether people of this kind answer strangers at all. The others are in the middle of something, or too proud or afraid.</summary>
    private static bool Polite(IslandFolk folk) => folk is IslandFolk.Friendly or IslandFolk.Generous or IslandFolk.Thievish or IslandFolk.Helpful or IslandFolk.Suspicious or IslandFolk.Moonstruck
        or IslandFolk.Treacherous or IslandFolk.Begging or IslandFolk.Curious or IslandFolk.Merry or IslandFolk.Adoring or IslandFolk.Backward;

    /// <summary>What people do back. None if they only look.</summary>
    private static Stance AnswerTo(Gesture gesture) => gesture switch
    {
        Gesture.Wave => Stance.Waves,
        Gesture.Bow or Gesture.Clap => Stance.Bows,
        Gesture.Cheer => Stance.Cheers,
        Gesture.Dance => Stance.Dances,
        _ => Stance.Free,
    };

    /// <summary>Lets one of them answer a visitor. False if there is nothing to answer.</summary>
    private bool Answers(Party party, Creature c, uint tick, Vector2 here)
    {
        if (tick < c.AnswerUntil)
        {
            Eye(c, tick, here, c.AnswerTo, c.Answer);
            return true;
        }
        bool haughty = party.Folk == IslandFolk.Haughty;
        if (!haughty && !Polite(party.Folk) || party.Guide == c.Id || c.Trail.Latest.Stance == Stance.Sleeps || tick < c.RunsUntil)
            return false;
        Person? speaker = null;
        float nearest = haughty ? BowsWithin : Understands;
        foreach (var p in _seen)
            if (p is { Elsewhere: false, Says: not Gesture.None } && c.Answered?.GetValueOrDefault(p.Id) != p.SaysSince && Vector2.Distance(p.Flat, here) is var away && away < nearest)
                (speaker, nearest) = (p, away);
        if (speaker is not { } guest || haughty && guest.Says != Gesture.Bow)
            return false;
        // One after the other, as nobody understands at once.
        if (tick - guest.SaysSince < 10 + c.Id * 7 % 24)
            return false;
        if (c.Answered is not { Count: < 50 })
            c.Answered = [];
        c.Answered[guest.Id] = guest.SaysSince;
        (c.Answer, c.AnswerTo) = (AnswerTo(guest.Says), guest.Flat);
        int lasts = guest.Says.Ticks();
        if (guest.Says == Gesture.Point && guest.Facing is { } facing)
            // They look where that one points.
            c.AnswerTo = guest.Flat - new Vector2(MathF.Sin(facing), MathF.Cos(facing)) * 40f;
        else if (party.Folk == IslandFolk.Backward)
            c.AnswerTo = here * 2f - guest.Flat;
        // Whoever dances is joined for a while.
        c.AnswerUntil = tick + (uint)(guest.Says == Gesture.Dance ? 8 * SimConfig.TickRate : lasts > 0 ? lasts : 2 * SimConfig.TickRate);
        Eye(c, tick, here, c.AnswerTo, c.Answer);
        if (haughty && party.Once(guest.Id, TradeResult.Noticed))
            Tells?.Invoke(party, guest.Id, TradeResult.Noticed, 0);
        return true;
    }

    /// <summary>A rocket burst above them. Whoever has nothing against strangers cheers, one after the other.</summary>
    public void Delight(Vector2 below, uint tick)
    {
        foreach (var party in Parties)
            if (Polite(party.Folk) && tick >= party.ScaredUntil)
                foreach (var c in party.Villagers)
                    if (c.Mood == Mood.Calm && tick >= c.RunsUntil && c.Trail.Latest.Stance != Stance.Sleeps && party.Guide != c.Id && Vector2.Distance(c.Trail.At(tick), below) < Delighted)
                        (c.Answer, c.AnswerTo, c.AnswerUntil) = (Stance.Cheers, below, tick + 60 + c.Id * 11 % 45);
    }

    /// <summary>Someone plays the flute among them. Whoever has nothing against strangers dances, for as long as it goes on.</summary>
    public void Enchant(Vector2 player, uint tick)
    {
        foreach (var party in Parties)
            if (Polite(party.Folk) && tick >= party.ScaredUntil)
                foreach (var c in party.Villagers)
                    if (c.Mood == Mood.Calm && tick >= c.RunsUntil && c.Trail.Latest.Stance != Stance.Sleeps && party.Guide != c.Id && Vector2.Distance(c.Trail.At(tick), player) < Flute.Pleases)
                        (c.Answer, c.AnswerTo, c.AnswerUntil) = (Stance.Dances, player, tick + Flute.LingersTicks);
    }

    /// <summary>How long someone bends down for snow before they throw it.</summary>
    public const int FormsSnow = 34;

    /// <summary>A snowball hit one of them. Whoever has nothing against strangers laughs, or gets some snow too. Returns false if they do nothing.</summary>
    /// <param name="back">Whether there is snow.</param>
    public bool Pelted(Party party, Creature c, Vector2 by, uint tick, bool back)
    {
        if (!Polite(party.Folk) || tick < party.ScaredUntil || party.Villagers.IndexOf(c) < 0 || c.Mood != Mood.Calm || tick < c.RunsUntil || c.Trail.Latest.Stance == Stance.Sleeps || party.Guide == c.Id
            || tick < c.AnswerUntil && c.Answer == Stance.Kneels)
            return false;
        (c.Answer, c.AnswerTo, c.AnswerUntil) = (back ? Stance.Kneels : Stance.Cheers, by, tick + (back ? FormsSnow + 10u : 60u));
        return true;
    }

    /// <summary>They stand up again and throw. Returns false if something came between.</summary>
    public bool ThrowsSnow(Creature c, Vector2 at, uint tick)
    {
        if (c.Answer != Stance.Kneels || tick >= c.AnswerUntil || c.Mood != Mood.Calm || tick < c.RunsUntil)
            return false;
        (c.Answer, c.AnswerTo, c.AnswerUntil) = (Stance.Cheers, at, tick + 45);
        return true;
    }

    /// <summary>Counts for how long visitors do the same as everyone there. Call it for each of them.</summary>
    private void JoinsIn(Party party, Creature c, uint tick, Gesture with, bool now, uint takes, TradeResult result)
    {
        if (party.Villagers.IndexOf(c) != 0)
            return;
        foreach (var p in _seen)
        {
            bool does = p.Says == with && !p.Elsewhere && Vector2.Distance(p.Flat, party.Middle) < party.Round + 6f;
            // It goes on where it was when all of them do it again.
            if (does && !now)
                continue;
            if (Spend(party, p.Id, does) >= takes && party.Once(p.Id, result))
                Tells?.Invoke(party, p.Id, result, 0);
        }
    }

    /// <summary>The shy run from strangers. But whoever sits down and keeps still is watched, and after a while they come and sit beside them.</summary>
    private bool Trusts(Party party, Creature c, uint tick, Vector2 here)
    {
        Person? sitter = null;
        float nearest = Watches;
        foreach (var p in _seen)
            if (p is { Elsewhere: false, Says: Gesture.Sit } && tick - p.SaysSince >= CalmsTicks && Vector2.Distance(p.Flat, here) is var away && away < nearest)
                (sitter, nearest) = (p, away);
        if (sitter is not { } guest)
            return false;
        // Anyone else who walks around there scares them all the same.
        foreach (var p in _seen)
            if (p.Id != guest.Id && !p.Elsewhere && p.Says != Gesture.Sit && Vector2.Distance(p.Flat, here) < Fears)
                return false;
        party.Engaged = tick + 60;
        if (nearest > SitsBeside + 0.6f)
        {
            Follow(c, tick, here, guest.Flat, SitsBeside, c.Rules.Walk * 0.8f, Stance.Free);
            return true;
        }
        Eye(c, tick, here, guest.Flat, Stance.Sits, slack: 0.5f);
        if (party.Once(guest.Id, TradeResult.Trusted))
            Tells?.Invoke(party, guest.Id, TradeResult.Trusted, 0);
        return true;
    }
}
