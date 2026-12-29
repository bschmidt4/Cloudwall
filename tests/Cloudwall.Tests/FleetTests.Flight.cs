using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

public sealed partial class FleetTests
{
    /// <summary>What each of them presses.</summary>
    private readonly Dictionary<ClientSession, (float X, float Y, float Yaw, Buttons Buttons)> _keys = [];
    /// <summary>Right behind the helm of a small ship.</summary>
    private static readonly Vector3 Behind = new(0f, 0.05f, 3f);

    private Session Sky() => new(Start, data: Data) { Predicts = true, Control = c => _keys.GetValueOrDefault(c) };

    private ClientSession Aboard(Session s, Ship ship, string name, Vector3 at)
    {
        var c = Enter(s, name);
        c.BuildRefused += (_refused[c] = []).Add;
        s.Run(10);
        s.Server.PutAboard(c.LocalId, ship.Id, at);
        s.Run(40);
        return c;
    }

    private ClientSession Captain(Session s, Ship ship, string name = "ann")
    {
        var c = Aboard(s, ship, name, Behind);
        c.UsePiece(Part(ship, PieceShape.Helm));
        s.Run(10);
        Assert.Equal(Burden.Helm, c.Predicted.Burden);
        return c;
    }

    private static Placed Now(Session s, Ship ship) => ship.Frame.PlacedAt(s.Server.CurrentTick, s.Server.Frames);
    private static float Ahead(Session s, Ship ship) => Now(s, ship) is var at ? -at.In(at.Speed).Z : 0f;
    private void Press(Session s, ClientSession c, int ticks, float x = 0f, float y = 0f, Buttons buttons = Buttons.None)
    {
        _keys[c] = (x, y, 0f, buttons);
        s.Run(ticks);
        _keys.Remove(c);
    }

    [Fact]
    public void Whoever_is_at_the_helm_flies_the_ship_and_stands_still_themselves()
    {
        var s = Sky();
        var ship = Launch(s, High);
        s.Server.Fill(Part(ship, PieceShape.Engine), new ItemStack(Item("charcoal"), 5));
        s.Run(60);
        Assert.Equal((High, 0), (Now(s, ship).Middle, ship.Tied));
        var ann = Captain(s, ship);
        var stood = ann.Predicted.Position;
        int corrected = ann.Corrections;

        Press(s, ann, 75, y: 1f);
        Assert.Equal((1f, -1), (ship.Throttle, ship.Tied));
        s.Run(500);
        float fast = Ahead(s, ship);
        Assert.InRange(fast, 5f, Data.Ships!.TopSpeed);
        // The throttle stays where it is, and nobody has to hear of a ship that only goes on.
        float yaw = Now(s, ship).Yaw;
        Press(s, ann, 60, x: 1f);
        Assert.True(MathF.IEEERemainder(Now(s, ship).Yaw - yaw, MathF.Tau) < -0.1f);
        // So does the wheel. On its way back it stops in the middle.
        s.Run(120);
        Assert.True(Now(s, ship).Spin < -0.05f);
        Press(s, ann, 60, x: -1f);
        s.Run(120);
        Assert.Equal(0f, Now(s, ship).Spin);
        float high = Now(s, ship).Middle.Y;
        Press(s, ann, 60, buttons: Buttons.Jump);
        s.Run(90);
        Assert.True(Now(s, ship).Middle.Y > high + 1f);
        Assert.Equal(0f, Now(s, ship).Speed.Y);
        high = Now(s, ship).Middle.Y;
        Press(s, ann, 60, buttons: Buttons.Drop);
        s.Run(90);
        Assert.True(Now(s, ship).Middle.Y < high - 1f);

        Assert.Equal(Burden.Helm, ann.Predicted.Burden);
        Assert.InRange(Vector3.Distance(stood, ann.Predicted.Position), 0f, 0.02f);
        Assert.Equal(corrected, ann.Corrections);
        var told = ann.StateOf(ship.Id);
        Assert.Equal((100, 1, 1, true, false), (told.Throttle, told.Burning, told.Engines, told.Steered, told.Tied));
        Assert.True(told.Lift > told.Weight && told.Minutes > 0);

        // It stops in the middle, and only goes backwards once they let go of the key in between.
        Press(s, ann, 150, y: -1f);
        Assert.Equal(0f, ship.Throttle);
        s.Run(300);
        Assert.Equal(0f, Ahead(s, ship));
        Press(s, ann, 150, y: -1f);
        s.Run(200);
        Assert.Equal(-0.3f, ship.Throttle);
        Assert.InRange(Ahead(s, ship), -7f, -0.5f);
    }

    [Fact]
    public void Nothing_is_sent_while_a_ship_goes_straight_on()
    {
        var s = Sky();
        var ship = Launch(s, High);
        s.Server.Fill(Part(ship, PieceShape.Engine), new ItemStack(Item("charcoal"), 5));
        var ann = Captain(s, ship);
        Press(s, ann, 75, y: 1f);
        s.Run(600);
        var last = ship.Frame.Last;
        s.Run(300);
        Assert.InRange(ship.Frame.Last.Start - last.Start, 0u, 300u);
        // At most when the wind changes.
        Assert.InRange(ship.Told.Count, 0, 2);
    }

    [Fact]
    public void Engines_burn_what_is_in_them_and_only_while_they_have_something_to_do()
    {
        var s = Sky();
        var ship = Launch(s, High);
        uint engine = Part(ship, PieceShape.Engine);
        s.Server.Fill(engine, new ItemStack(Item("charcoal"), 2));
        var ann = Captain(s, ship);
        s.Run(200);
        Press(s, ann, 20, buttons: Buttons.Jump);
        Assert.Equal(2, All(s, "charcoal"));
        Press(s, ann, 75, y: 1f);
        s.Run(300);
        Assert.Equal(1, All(s, "charcoal"));
        float driven = Ahead(s, ship);
        s.Run((int)(2.2 * Data.Items[Item("charcoal")].BurnSeconds / Data.Ships!.Burns * SimConfig.TickRate));
        Assert.Equal(0, All(s, "charcoal"));
        // The sail still pulls.
        Assert.InRange(Ahead(s, ship), 0.3f, driven - 1f);
        Assert.Equal((0, 0), (ann.StateOf(ship.Id).Burning, ann.StateOf(ship.Id).Minutes));
    }

    [Fact]
    public void A_ship_that_is_too_heavy_sinks_and_one_that_became_lighter_does_not()
    {
        var s = Sky();
        var ship = Launch(s, High + new Vector3(0f, 200f, 0f));
        var ann = Captain(s, ship);
        Press(s, ann, 10, y: 1f);
        s.Run(30);
        long spare = ship.Shape.LiftGrams - ship.Shape.Grams;
        int stones = (int)(spare / Data.Items[Item("iron")].Grams) + 100;
        for (int left = stones; left > 0; left -= 50)
            s.Objects.DropAboard(ship.Id, new ObjectPose(new(3f, 0.1f, 0f), Quaternion.Identity), [new ItemStack(Item("iron"), 50)]);
        s.Run(100);
        Assert.InRange(Now(s, ship).Speed.Y, -5f, -0.1f);
        Assert.True(ann.StateOf(ship.Id) is var told && told.Weight > told.Lift);
        float at = Now(s, ship).Middle.Y;
        // Nobody can keep it up.
        Press(s, ann, 60, buttons: Buttons.Jump);
        Assert.True(Now(s, ship).Middle.Y < at);
        s.Objects.LoseAboard(ship.Id);
        s.Run(100);
        Assert.Equal(0f, Now(s, ship).Speed.Y);
    }

    [Fact]
    public void Anyone_aboard_can_steer_but_only_one_at_a_time()
    {
        var s = Sky();
        var ship = Launch(s, High, "somebody else");
        ClientSession ann = Captain(s, ship), ben = Aboard(s, ship, "ben", new(0.8f, 0.05f, 3f)), cat = Aboard(s, ship, "cat", new(3f, 0.05f, 0f));
        uint helm = Part(ship, PieceShape.Helm);
        ben.UsePiece(helm);
        cat.UsePiece(helm);
        s.Run(10);
        Assert.Equal((Burden.None, Burden.None), (ben.Predicted.Burden, cat.Predicted.Burden));
        Assert.Equal([BuildProblem.HelmTaken], _refused[ben]);
        Assert.Equal([BuildProblem.TooFar], _refused[cat]);
        ann.PutDown();
        s.Run(10);
        Assert.Equal(Burden.None, ann.Predicted.Burden);
        ben.UsePiece(helm);
        s.Run(10);
        Assert.Equal(Burden.Helm, ben.Predicted.Burden);
        Press(s, ben, 30, y: 1f);
        Assert.True(ship.Throttle > 0.3f);

        // Without a helm there is nothing to hold on to, and the ship stops, because nobody else could stop it.
        s.Server.BreakPiece(helm);
        s.Run(10);
        Assert.Equal((Burden.None, Burden.None), (ben.Predicted.Burden, s.Server.StateOf(ben.LocalId)!.Value.Burden));
        Assert.Equal(0f, ship.Throttle);
    }

    [Fact]
    public void A_ship_goes_on_without_anyone_at_the_helm_but_stops_when_nobody_is_aboard()
    {
        var s = Sky();
        var ship = Launch(s, High);
        s.Server.Fill(Part(ship, PieceShape.Engine), new ItemStack(Item("charcoal"), 5));
        var ann = Captain(s, ship);
        Press(s, ann, 75, y: 1f);
        _keys[ann] = (1f, 0f, 0f, Buttons.Jump);
        s.Run(20);
        ann.PutDown();
        s.Run(6);
        _keys.Remove(ann);
        s.Run(200);
        Assert.True(Ahead(s, ship) > 4f);
        // It flies in circles, as the wheel stays where it was, but it doesn't go on climbing.
        Assert.True(Now(s, ship).Spin < -0.05f);
        Assert.Equal(0f, Now(s, ship).Speed.Y, 3);
        float yaw = Now(s, ship).Yaw;
        s.Run(300);
        Assert.True(MathF.Abs(MathF.IEEERemainder(Now(s, ship).Yaw - yaw, MathF.Tau)) > 0.5f);

        s.Server.PutAboard(ann.LocalId, 0, Start);
        s.Run(60);
        Assert.Equal(1f, ship.Throttle);
        s.Run(450);
        Assert.Equal((0f, 0f, 0f), (ship.Throttle, Ahead(s, ship), Now(s, ship).Spin));
        Assert.Equal(0, ship.Burning);
    }

    [Fact]
    public void Only_what_burns_goes_into_an_engine()
    {
        var s = Sky();
        var ship = Launch(s, High);
        uint engine = Part(ship, PieceShape.Engine);
        var ann = Aboard(s, ship, "ann", new(0f, 0.05f, 4.4f));
        ann.GiveItem(Item("iron"), 3);
        ann.GiveItem(Item("charcoal"), 4);
        s.Run(6);
        int Slot(string item) => Enumerable.Range(0, ann.Pack.Slots.Count).First(i => ann.Pack.Slots[i] is { Empty: false } its && its.Item == Item(item));
        ann.UsePiece(engine);
        s.Run(6);
        Assert.Equal(engine, ann.ChestId);
        ann.MoveInChest(false, Slot("iron"), true, 0, 3);
        s.Run(6);
        Assert.Equal([BuildProblem.OnlyFuel], _refused[ann]);
        ann.MoveInChest(false, Slot("charcoal"), true, 0, 4);
        s.Run(6);
        Assert.Equal((Item("charcoal"), 4), (s.Server.InsideOf(engine)[0].Item, s.Server.InsideOf(engine)[0].Count));
        // Nor by taking the fuel out to where something else is.
        ann.MoveInChest(true, 0, false, Slot("iron"), 4);
        s.Run(6);
        Assert.Equal(2, _refused[ann].Count);
        Assert.Equal(4, s.Server.InsideOf(engine)[0].Count);
    }
}
