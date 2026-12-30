using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World.Towns;
using Xunit;
using static Cloudwall.Tests.ThemeTests;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>Flutes that people play for each other.</summary>
public sealed class FluteTests
{
    private static readonly GameData Data = LivingTests.Real;
    private static readonly ItemKind Kind = Data.Find("flute")!;

    private static (Session S, ClientSession Ann, ClientSession Ben) Two()
    {
        var s = new Session(CombatTests.Field, data: Data) { Predicts = true };
        var ann = s.Join("Ann");
        var ben = s.Join("Ben");
        ann.GiveItem(Kind.Index, 1);
        s.Run(10);
        return (s, ann, ben);
    }

    [Fact]
    public void Looking_further_up_is_a_higher_note_and_every_one_can_be_reached()
    {
        for (byte note = 1; note <= Flute.Notes; note++)
            Assert.Equal(note, Flute.At(Flute.PitchOf(note)));
        Assert.Equal((1, Flute.Notes), (Flute.At(-1.3f), Flute.At(1f)));
        // A hand that trembles doesn't change it back and forth.
        float between = (Flute.PitchOf(4) + Flute.PitchOf(5)) / 2f;
        Assert.Equal(4, Flute.At(between + 0.005f, 4));
        Assert.Equal(5, Flute.At(between - 0.005f, 5));
        Assert.Equal(6, Flute.At(Flute.PitchOf(6), 4));
    }

    [Fact]
    public void Others_hear_every_note_until_it_ends()
    {
        var (s, ann, ben) = Two();
        foreach (byte note in new byte[] { 3, 7, 1, 10, 0 })
        {
            ann.Play(note);
            s.Run(8);
            Assert.Equal((note, note), (ann.Note, ben.Entities[ann.LocalId].Note));
        }
        // Whoever comes later hears the one that is on.
        ann.Play(5);
        s.Run(10);
        Assert.Equal(5, s.Join("Cat").Entities[ann.LocalId].Note);
    }

    [Fact]
    public void It_ends_when_the_flute_is_put_away_or_they_have_better_things_to_do()
    {
        var (s, ann, ben) = Two();
        ann.Play(4);
        s.Run(10);
        ann.Hold(ann.Hand == 3 ? 4 : 3);
        s.Run(10);
        Assert.Equal((0, 0), (ann.Note, ben.Entities[ann.LocalId].Note));
        // Nothing to play it on
        ann.Play(4);
        s.Run(10);
        Assert.Equal((0, 0), (ann.Note, ben.Entities[ann.LocalId].Note));
        ann.Hold(ann.Pack.Slots.ToList().FindIndex(i => i.Item == Kind.Index));
        s.Run(5);
        ann.Play(4);
        s.Run(10);
        Assert.Equal(4, ben.Entities[ann.LocalId].Note);
        s.Server.Curse(ann.LocalId, Hex.Frozen, 1f);
        s.Run(10);
        Assert.Equal((0, 0), (ann.Note, ben.Entities[ann.LocalId].Note));
        // And doesn't go on by itself
        s.Run(60);
        Assert.Equal(0, ben.Entities[ann.LocalId].Note);
    }

    [Fact]
    public void Walking_and_sitting_go_with_it_but_running_does_not()
    {
        var (s, ann, ben) = Two();
        s.Control = c => (0f, c == ann ? 1f : 0f, 0f, Buttons.None);
        s.Run(30);
        ann.Play(2);
        s.Run(20);
        Assert.Equal(2, ben.Entities[ann.LocalId].Note);
        s.Control = c => (0f, c == ann ? 1f : 0f, 0f, c == ann ? Buttons.Sprint : Buttons.None);
        s.Run(30);
        Assert.Equal((0, 0), (ann.Note, ben.Entities[ann.LocalId].Note));
        s.Control = null;
        s.Run(30);
        Assert.True(ann.Say(Gesture.Sit));
        ann.Play(6);
        s.Run(20);
        Assert.Equal((Gesture.Sit, 6), (ben.Entities[ann.LocalId].Gesture, ben.Entities[ann.LocalId].Note));
    }

    [Fact]
    public void Many_notes_at_once_only_count_as_the_last_one()
    {
        var (s, ann, ben) = Two();
        for (int i = 0; i < 200; i++)
            ann.Play((byte)(1 + i % 9));
        ann.Play(8);
        s.Run(6);
        Assert.Equal(8, ben.Entities[ann.LocalId].Note);
        Assert.Contains(ann.LocalId, ben.Entities.Keys);
    }

    [Theory]
    [InlineData(IslandFolk.Friendly, true)]
    [InlineData(IslandFolk.Shy, false)]
    public void People_on_islands_dance_to_it_and_stop_when_it_does(IslandFolk folk, bool dance)
    {
        var all = new Colony(Shapes(IslandTheme.Village, 400, Near, folk).First(s => s.Town!.Event == IslandEvent.None));
        all.Put(1, all.Middle);
        all.Run(60);
        var dancing = new HashSet<uint>();
        for (int i = 0; i < 10; i++)
        {
            all.Herd.Enchant(all.Middle, all.Tick);
            all.Run(15, () => dancing.UnionWith(all.Villagers.Where(v => v.Trail.Latest.Stance == Stance.Dances).Select(v => v.Id)));
        }
        Assert.Equal(dance, dancing.Count > 0);
        all.Run(Flute.LingersTicks + 60);
        Assert.DoesNotContain(all.Villagers, v => v.Trail.Latest.Stance == Stance.Dances);
    }
}
