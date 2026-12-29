using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>What only works on a server for testing: god mode, and calling ships.</summary>
public sealed partial class FleetTests
{
    [Theory, InlineData(true), InlineData(false)]
    public void Only_gods_survive_a_long_fall(bool god)
    {
        var s = new Session(High, null, Data);
        var ann = Enter(s, "Ann");
        bool died = false;
        ann.Died += (_, _) => died = true;
        if (god)
            ann.SetGod(true);
        s.Run(240);
        Assert.Equal(!god, died);
        Assert.Equal(god, ann.God);
        if (god)
            Assert.Equal(ann.Vitals!.Value.Most, ann.Vitals.Value.Health);
    }

    [Fact]
    public void A_god_makes_and_builds_without_materials_until_it_ends()
    {
        var s = new Session(Start, null, Data);
        var ann = Enter(s, "Ann");
        s.Run(60);
        var recipe = Data.Recipes.First(r => r.AtBench && r.Needs.Count > 0 && r.Makes.Worn == default);
        int Have() => ann.Pack.Slots.Where(i => i.Item == recipe.Makes.Index).Sum(i => i.Count);
        ann.Craft(recipe, 1);
        s.Run(30);
        Assert.Equal(0, Have());
        ann.SetGod(true);
        s.Run(10);
        ann.Craft(recipe, 1);
        s.Run(30);
        Assert.Equal(recipe.Count, Have());
        ann.SetGod(false);
        s.Run(10);
        ann.Craft(recipe, 1);
        s.Run(600);
        Assert.Equal(recipe.Count, Have());
        Assert.False(ann.Pack.Endless);
    }

    [Theory, InlineData(false), InlineData(true)]
    public void A_ship_comes_when_called_and_belongs_to_who_called_it(bool flying)
    {
        var s = new Session(Start, null, Data) { Predicts = true };
        var ann = Enter(s, "Ann");
        s.Run(60);
        if (flying)
        {
            ann.Soar(true);
            s.Run(10);
            Assert.True(ann.Soaring);
        }
        ann.Call(pirates: false);
        s.Run(60);
        var ship = Assert.Single(s.Server.Ships.Values);
        Assert.False(ann.Soaring);
        Assert.Equal(ship.Id, ann.Predicted.Frame);
        Assert.True(ann.Predicted.Position.Y > -0.5f, $"{ann.Predicted.Position} is not on the deck");
        float height = Now(s, ship).Middle.Y;
        s.Run(300);
        Assert.Equal(ship.Id, ann.Predicted.Frame);
        Assert.InRange(Now(s, ship).Middle.Y, height - 3f, height + 3f);
        Assert.False(ann.Frames.Ship(ship.Id)!.Pirates);
    }

    [Fact]
    public void Pirates_come_when_called_but_stay_off_the_land()
    {
        var s = Wild();
        var ann = Enter(s, "Ann");
        List<string> told = [];
        ann.Noticed += told.Add;
        s.Run(60);
        ann.Call(pirates: true);
        s.Run(30);
        var far = Assert.Single(s.Server.Ships.Values);
        Assert.NotNull(s.Server.HerdOn(far.Id));
        var middle = Now(s, far).Middle;
        Assert.True(new Vector2(middle.X, middle.Z).Length() > s.Map.Land.EdgeRadius(middle.X, middle.Z));
        Assert.Contains(told, t => t.Contains("A pirate cutter is"));
    }

    [Fact]
    public void Pirates_called_from_a_ship_out_there_come_near_it()
    {
        var s = Wild();
        var ship = Carrier(s, Beyond(s, 500f).At);
        var ann = Sailor(s, ship, "Ann", new(3f, 0.05f, 2f));
        ann.Call(pirates: true);
        s.Run(30);
        var pirates = Assert.Single(s.Server.Ships.Values, x => x.Id != ship.Id);
        Assert.InRange(Apart(s, pirates, ship), 50f, 420f);
    }

    /// <summary>Islands and ships are drawn and bumped into where they are at that moment, and nobody without a body makes the inputs that it is counted by otherwise.</summary>
    [Theory, InlineData(true), InlineData(false)]
    public void Time_goes_on_evenly_for_whoever_flies_through_everything_and_lands_again(bool predicts)
    {
        var s = new Session(Start, null, Data) { Predicts = predicts };
        var ann = Enter(s, "Ann");
        s.Run(90);
        double Ahead() => ann.FrameNow - s.Server.CurrentTick;
        double usual = Ahead(), last = ann.FrameNow;
        void Watch(int ticks, string when)
        {
            for (int i = 0; i < ticks; i++)
            {
                if (ann.Soaring)
                    ann.SoarOn(new Vector3(0.1f, 0f, 0f));
                s.Run(1);
                Assert.True(ann.FrameNow - last is > 0.4 and < 1.6, $"{when}, tick {i}: {ann.FrameNow - last} ticks passed at once");
                Assert.True(Math.Abs(Ahead() - usual) < 1.6, $"{when}, tick {i}: {Ahead()} ticks ahead instead of {usual}");
                last = ann.FrameNow;
            }
        }
        for (int again = 0; again < 2; again++)
        {
            ann.Soar(true);
            Watch(400, "flying");
            Assert.True(ann.Soaring);
            ann.Soar(false);
            Watch(120, "landed");
            Assert.False(ann.Soaring);
        }
    }
}
