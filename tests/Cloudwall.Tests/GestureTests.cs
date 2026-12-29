using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Shared.World.Towns;
using Xunit;
using static Cloudwall.Tests.ThemeTests;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>What people say without words, and how those on islands answer.</summary>
public sealed class GestureTests
{
    private static Vector3 Start => GatherTests.Land.Starts[0] is var land ? new Vector3(land.X, GatherTests.Land.HeightAt((int)land.X, (int)land.Z) + 0.1f, land.Z) : default;

    private static (Session S, ClientSession Ann, ClientSession Ben) Two(bool predicts = true)
    {
        var s = new Session(Start) { Predicts = predicts };
        var ann = s.Join("Ann");
        var ben = s.Join("Ben");
        s.Run(30);
        return (s, ann, ben);
    }

    private static Gesture Seen(ClientSession by, ClientSession of) => by.Entities[of.LocalId].Gesture;

    [Fact]
    public void Others_see_every_gesture_until_it_is_over()
    {
        var (s, ann, ben) = Two();
        Assert.Equal(Enum.GetValues<Gesture>().Length - 1, Gestures.All.Distinct().Count());
        foreach (var gesture in Gestures.All)
        {
            Assert.True(ann.Say(gesture));
            Assert.Equal(gesture, ann.Gesture);
            // Not two at once
            Assert.False(ann.Say(Gesture.Wave));
            s.Run(5);
            Assert.Equal(gesture, Seen(ben, ann));
            s.Run(150);
            Assert.Equal(gesture.Ticks() == 0 ? gesture : Gesture.None, ann.Gesture);
            Assert.Equal(ann.Gesture, Seen(ben, ann));
        }
        Assert.True(ann.Say(Gesture.Sit));
        // Whoever comes later sees them sit there.
        var cid = s.Join("Cid");
        s.Run(10);
        Assert.Equal(Gesture.Sit, Seen(cid, ann));
        // Walking on ends it, for all of them.
        s.Control = c => c == ann ? (0f, 1f, 0f, Buttons.None) : default;
        s.Run(20);
        Assert.Equal((Gesture.None, Gesture.None, Gesture.None), (ann.Gesture, Seen(ben, ann), Seen(cid, ann)));
        Assert.False(ann.Say(Gesture.Dance));
    }

    [Fact]
    public void Blows_and_hands_that_are_busy_end_a_gesture()
    {
        var (s, ann, ben) = Two();
        Assert.True(ann.Say(Gesture.Dance));
        s.Run(20);
        Assert.Equal(Gesture.Dance, Seen(ben, ann));
        s.Control = c => c == ann ? (0f, 0f, 0f, Buttons.Attack) : default;
        s.Run(10);
        Assert.Equal((Gesture.None, Gesture.None), (ann.Gesture, Seen(ben, ann)));
    }

    [Fact]
    public void Whoever_points_turns_to_where_they_look_and_whoever_sits_does_not()
    {
        var (s, ann, _) = Two();
        s.Control = c => c == ann ? (0f, 0f, 2f, Buttons.None) : default;
        s.Run(10);
        float before = ann.Predicted.Facing;
        Assert.True(MathF.Abs(MathF.IEEERemainder(before - 2f, MathF.Tau)) > 0.3f);
        ann.Say(Gesture.Sit);
        s.Run(40);
        Assert.Equal(before, ann.Predicted.Facing);
        ann.Say(Gesture.Point);
        s.Run(30);
        Assert.Equal(0f, MathF.IEEERemainder(ann.Predicted.Facing - 2f, MathF.Tau), 0.01f);
        s.Run(10);
        Assert.Equal(0f, MathF.IEEERemainder(s.Clients[1].Entities[ann.LocalId].Sample(s.Clients[1].ViewTick(s.Now)).Facing - 2f, MathF.Tau), 0.05f);
    }

    // --- Those who live on islands ---------------------------------------------------------------

    private static Colony Among(IslandFolk folk, params IslandTheme[] themes)
    {
        foreach (var theme in themes)
            foreach (var shape in Shapes(theme, 150, Near, folk).Where(s => s.Town!.Event == IslandEvent.None && s.Customs.Odd.Count == 0))
                return new Colony(shape);
        throw new InvalidOperationException($"no island of {folk} people");
    }

    private static List<TradeResult> Hear(Colony all)
    {
        var heard = new List<TradeResult>();
        all.Herd.Tells += (_, _, what, _) => heard.Add(what);
        return heard;
    }

    private static void Says(Colony all, uint id, Vector2 at, Gesture gesture, uint since, Vector2? looks = null)
    {
        all.Put(id, at, looks);
        all.People[id] = all.People[id] with { Says = gesture, SaysSince = since };
    }

    [Theory]
    [InlineData(Gesture.Wave, Stance.Waves)]
    [InlineData(Gesture.Bow, Stance.Bows)]
    [InlineData(Gesture.Cheer, Stance.Cheers)]
    [InlineData(Gesture.Dance, Stance.Dances)]
    public void Friendly_people_answer_once(Gesture gesture, Stance answer)
    {
        var all = Among(IslandFolk.Friendly, IslandTheme.Village, IslandTheme.Farm);
        all.Run(30);
        var one = all.Villagers[0];
        uint since = all.Tick;
        var at = all.At(one) + new Vector2(2.5f, 0f);
        Assert.True(all.Until(() => one.Trail.Latest.Stance == answer, 60, () => Says(all, 1, at, gesture, since)));
        // They look at whoever they answer.
        Assert.Equal(0f, MathF.IEEERemainder(one.Trail.Latest.Facing - Leg.FacingTo(all.At(one), at), MathF.Tau), 0.2f);
        Assert.True(all.Until(() => one.Trail.Latest.Stance != answer, 300, () => Says(all, 1, at, gesture, since)));
        int again = 0;
        all.Run(200, () => { Says(all, 1, at, gesture, since); again += one.Trail.Latest.Stance == answer ? 1 : 0; });
        Assert.Equal(0, again);
    }

    [Fact]
    public void The_haughty_only_see_those_who_bow_to_them()
    {
        var all = Among(IslandFolk.Haughty, IslandTheme.Palace, IslandTheme.City);
        var heard = Hear(all);
        all.Run(30);
        var one = all.Villagers[0];
        foreach (var gesture in Gestures.All.Where(g => g != Gesture.Bow))
        {
            uint since = all.Tick;
            all.Run(80, () => Says(all, 1, all.At(one) + new Vector2(2f, 0f), gesture, since));
        }
        Assert.Empty(heard);
        for (int i = 0; i < 2; i++)
        {
            uint since = all.Tick;
            all.Run(100, () => Says(all, 1, all.At(one) + new Vector2(2f, 0f), Gesture.Bow, since));
        }
        Assert.Equal([TradeResult.Noticed], heard);
    }

    [Fact]
    public void Two_who_dance_together_are_both_thanked()
    {
        var all = Among(IslandFolk.Merry, Enum.GetValues<IslandTheme>().Where(t => t is not (IslandTheme.Vault or IslandTheme.Wild)).ToArray());
        var thanked = new HashSet<uint>();
        all.Herd.Tells += (_, who, what, _) =>
        {
            if (what == TradeResult.DancedAlong)
                thanked.Add(who);
        };
        all.Run(30);
        uint since = all.Tick;
        var one = all.Villagers[0];
        // Near the one who looks at who joins in, who answers both of them first
        var here = Vector2.Lerp(all.At(one), all.Middle, 0.5f);
        Assert.True(all.Until(() => thanked.Count == 2, 1500, () =>
        {
            Says(all, 1, here + new Vector2(1f, 0f), Gesture.Dance, since);
            Says(all, 2, here - new Vector2(1f, 0f), Gesture.Dance, since + 7);
        }));
    }

    /// <summary>Their own game may think that they stand while the server is a few steps behind.</summary>
    [Fact]
    public void Nobody_dances_only_for_themselves()
    {
        var (s, ann, ben) = Two();
        var stood = s.Server.StateOf(ann.LocalId)!.Value.Position;
        s.Server.MoveTo(ann.LocalId, stood + new Vector3(0f, 1.5f, 0f));
        Assert.True(ann.Say(Gesture.Dance));
        s.Run(60);
        Assert.Equal(ann.Gesture, Seen(ben, ann));
        // Too long in the air
        ann.Say(Gesture.None);
        s.Run(20);
        ann.Say(Gesture.Sit);
        s.Server.MoveTo(ann.LocalId, stood + new Vector3(0f, 60f, 0f));
        s.Run(45);
        Assert.Equal((Gesture.None, Gesture.None), (ann.Gesture, Seen(ben, ann)));
    }

    [Theory]
    [InlineData(IslandFolk.Merry, Gesture.Dance, TradeResult.DancedAlong)]
    [InlineData(IslandFolk.Devout, Gesture.Kneel, TradeResult.PrayedAlong)]
    public void Whoever_joins_in_for_a_while_is_thanked_once(IslandFolk folk, Gesture with, TradeResult result)
    {
        var all = Among(folk, Enum.GetValues<IslandTheme>().Where(t => t is not (IslandTheme.Vault or IslandTheme.Wild)).ToArray());
        var heard = Hear(all);
        all.Run(30);
        uint since = all.Tick;
        // Doing something else beside them is nothing.
        all.Run(900, () => Says(all, 1, all.Middle, Gesture.Clap, since));
        Assert.DoesNotContain(result, heard);
        Assert.True(all.Until(() => heard.Contains(result), 5400, () => Says(all, 1, all.Middle, with, since)));
        all.Run(1500, () => Says(all, 1, all.Middle, with, since));
        Assert.Single(heard, result);
    }

    [Fact]
    public void The_shy_come_to_whoever_sits_still_and_run_from_whoever_stands()
    {
        var all = Among(IslandFolk.Shy, IslandTheme.Village, IslandTheme.Farm, IslandTheme.Garden);
        var heard = Hear(all);
        all.Run(30);
        var at = all.Middle;
        float Nearest() => all.Villagers.Min(v => Vector2.Distance(all.At(v), at));
        all.Run(600, () => all.Put(1, at));
        Assert.True(Nearest() > 4f, $"{Nearest():F1} m");
        Assert.Empty(heard);
        uint since = all.Tick;
        Assert.True(all.Until(() => heard.Contains(TradeResult.Trusted), 2400, () => Says(all, 1, at, Gesture.Sit, since)), $"the nearest is {Nearest():F1} m away");
        Assert.True(Nearest() < 4f);
        Assert.Contains(all.Villagers, v => v.Trail.Latest.Stance == Stance.Sits);
        // Up again, and they are gone.
        all.Run(300, () => all.Put(1, at));
        Assert.True(Nearest() > 4f, $"{Nearest():F1} m");
        Assert.Single(heard);
    }

    [Fact]
    public void A_bow_earns_a_present_on_a_real_server()
    {
        var (s, ann, island, herd) = Visit(IslandTheme.Palace, IslandFolk.Haughty, what: IslandEvent.None);
        var party = herd.Parties[0];
        var heard = new List<TradeResult>();
        ann.Dealt += (result, _) => heard.Add(result);
        int had = ann.Pack.Slots.Count(i => !i.Empty);
        for (int i = 0; i < 12 && !heard.Contains(TradeResult.Noticed); i++)
        {
            Put(s, ann, island, herd.PositionOf(party.Villagers[i % party.Villagers.Count], s.Server.CurrentTick) is var p ? new Vector2(p.X + 1.5f, p.Z) : default);
            s.Run(20);
            ann.Say(Gesture.Bow);
            s.Run(70);
        }
        Assert.Contains(TradeResult.Noticed, heard);
        s.Run(10);
        Assert.True(ann.Pack.Slots.Count(i => !i.Empty) > had);
    }
}
