using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>How things fall on ships, which the physics knows nothing about.</summary>
public sealed partial class FleetTests
{
    private static Vector3 LocalOf(Session s, uint id) => s.Server.Frames.At(s.Objects.FrameOf(id), s.Server.CurrentTick).ToLocal(s.Objects.PoseOf(id)!.Value.Position);

    [Theory]
    [InlineData("iron_sword", 1)]
    [InlineData("cannonball", 1)]
    [InlineData("plank", 7)]
    public void What_is_dropped_on_a_flying_ship_falls_and_comes_to_lie_flat_and_everyone_sees_it(string item, int count)
    {
        var s = new Session(Start, data: Data);
        ClientSession ann = Enter(s, "Ann"), ben = Enter(s, "Ben");
        var ship = Launch(s, High);
        s.Server.PutAboard(ann.LocalId, ship.Id, new(3f, 0.05f, 2f));
        s.Server.PutAboard(ben.LocalId, ship.Id, new(2f, 0.05f, 0f));
        ship.Steered = _ => new ShipWish(new(0f, 0.5f, -8f), 0.3f);
        s.Run(40);
        uint id = s.Objects.ThrowAboard(ship.Id, new(3f, 1.2f, 0f), [new ItemStack(Item(item), (ushort)count)], new Vector3(0.4f, 1.5f, 0.3f));
        s.Run(6);
        Assert.True(s.Objects.IsMoving(id));
        float high = LocalOf(s, id).Y;
        Assert.True(high > 1f, $"it is at {high}");
        s.Run(14);
        // Ben sees it on its way down, and close to where it is although the ship flies on.
        var seen = ben.Objects[id];
        Assert.False(seen.Resting);
        Assert.InRange(Vector3.Distance(seen.Placed.Position, LocalOf(s, id)), 0f, 0.8f);
        s.Run(200);
        Assert.False(s.Objects.IsMoving(id));
        var lump = Lying.Of([new ItemStack(Item(item), (ushort)count)], Data);
        Assert.InRange(LocalOf(s, id).Y, lump.Size.Y / 2f - 0.02f, lump.Size.Y / 2f + 0.12f);
        Assert.True(ben.Objects[id].Resting);
        Assert.InRange(Vector3.Distance(ben.Objects[id].Placed.Position, LocalOf(s, id)), 0f, 0.001f);
        if (!lump.Round)
            Assert.InRange(MathF.Abs(Vector3.Transform(Vector3.UnitY, ben.Objects[id].Placed.Rotation).Y), 0.99f, 1.001f);
    }

    /// <summary>A long slope beside the middle of a ship, that ends on a floor.</summary>
    private sealed class Cliff(Session s, ushort ship, float rise) : ICollisionWorld
    {
        private float HeightAt(float x) => MathF.Max(0f, -x * rise);
        public bool Sweep(Vector3 feet, Vector3 motion, out SweepHit hit) => (hit = default).Travel != default;
        public bool Ray(Vector3 from, Vector3 to, out Vector3 at) => Ray(from, to, out at, out _);
        public bool Ray(Vector3 from, Vector3 to, out Vector3 at, out ushort on)
        {
            var frame = s.Server.Frames.At(ship, s.Server.CurrentTick);
            (from, to, at, on) = (frame.ToLocal(from), frame.ToLocal(to), to, ship);
            float a = from.Y - HeightAt(from.X), b = to.Y - HeightAt(to.X);
            if (a < 0f || b > 0f || a == b)
                return false;
            // Halving it is exact enough, also across the foot of the slope.
            for (int i = 0; i < 30; i++)
            {
                var half = (from + to) / 2f;
                if (half.Y > HeightAt(half.X))
                    from = half;
                else
                    to = half;
            }
            at = frame.ToWorld(to);
            return true;
        }
    }

    [Theory]
    [InlineData("iron_sword", 2.5f)]
    [InlineData("iron_sword", 1.9f)]
    [InlineData("wooden_shield", 2.2f)]
    [InlineData("cannonball", 2.2f)]
    public void Nothing_gets_stuck_in_a_cliff(string item, float rise)
    {
        var s = new Session(Start, data: Data);
        var ann = Enter(s, "Ann");
        var ship = Launch(s, High);
        s.Server.PutAboard(ann.LocalId, ship.Id, new(3f, 0.05f, 2f));
        s.Run(20);
        s.Objects.Ground = new Cliff(s, ship.Id, rise);
        ItemStack[] it = [new ItemStack(Item(item), 1)];
        uint id = s.Objects.ThrowAboard(ship.Id, new(-2f, 2f * rise + 1f, 0f), it, default);
        s.Run(230);
        Assert.False(s.Objects.IsMoving(id));
        var at = LocalOf(s, id);
        // Down at the foot, as nothing holds on a slope like that
        Assert.True(at.X > -0.6f, $"it hangs at {at}");
        Assert.InRange(at.Y, 0f, 0.6f);
    }

    [Fact]
    public void A_power_aimed_at_the_deck_flies_along_with_the_ship()
    {
        var s = new Session(Start, data: Data);
        ClientSession ann = Enter(s, "Ann"), ben = Enter(s, "Ben");
        var ship = Launch(s, High);
        s.Server.PutAboard(ann.LocalId, ship.Id, new(3f, 0.05f, 2f));
        s.Server.PutAboard(ben.LocalId, ship.Id, new(2f, 0.05f, 0f));
        ship.Steered = _ => new ShipWish(new(0f, 0f, -8f), 0f);
        s.Server.Teach(ann.LocalId, new Gift(Spell.Thunder, Way.Quick, Price.Food, Flaw.Noise, 128, 128, 0, 0, Cue.Press));
        s.Run(40);
        var seen = new List<DeedInfo>();
        ben.DeedSeen += seen.Add;
        int t = 0;
        // Down at the planks right in front of them
        s.Pitch = _ => -1.2f;
        s.Control = c => c == ann ? (0f, 0f, 0f, t++ is 2 or 3 ? Buttons.Gift : Buttons.None) : (0f, 0f, 0f, Buttons.None);
        s.Run(20);
        Assert.Equal(ship.Id, Assert.Single(seen).Frame);
        Assert.InRange(seen[0].At.Y, -0.1f, 0.3f);
    }

    [Fact]
    public void A_music_box_on_the_deck_plays_on_as_the_ship_flies()
    {
        var s = new Session(Start, data: Data);
        var ann = Enter(s, "Ann");
        var ship = Launch(s, High);
        s.Server.PutAboard(ann.LocalId, ship.Id, new(1f, 0.05f, 1f));
        var luck = Data.Items.First(i => i is { Toy: false, Found: true, Family: FindSort.Luck });
        Find find = default;
        for (uint i = 0; find.Form != BladeForm.MusicBox; i++)
        {
            var dice = new Dice(i * 17 + 3);
            find = Find.Roll(luck, FindGrade.Relic, Craftwork.Any(true, ref dice), ref dice);
        }
        ann.GiveItem(luck.Index, 1, find: find);
        s.Run(40);
        var seen = new List<LuckInfo>();
        ann.LuckSeen += seen.Add;
        ann.TryLuck(ann.Pack.Slots.ToList().FindIndex(i => i.Find == find));
        s.Run(5);
        Assert.Equal(ship.Id, Assert.Single(seen).Frame);
    }

    [Fact]
    public void What_flies_over_the_rail_goes_on_falling_beside_the_ship()
    {
        var s = new Session(Start, data: Data);
        var ann = Enter(s, "Ann");
        var ship = Launch(s, High);
        s.Server.PutAboard(ann.LocalId, ship.Id, new(3f, 0.05f, 0f));
        s.Run(20);
        s.Objects.ThrowAboard(ship.Id, new(3f, 1.2f, 0f), [new ItemStack(Item("stone"), 2)], new Vector3(9f, 3f, 0f));
        s.Run(30);
        uint id = Assert.Single(s.Objects.Ids, i => s.Objects.ContentsOf(i) is [var one] && one.Item == Item("stone"));
        Assert.Equal((0, 2), (s.Objects.FrameOf(id), (int)s.Objects.ContentsOf(id)![0].Count));
    }

    [Fact]
    public void Two_that_land_together_become_one_pile_and_one_picked_out_of_the_air_is_not_doubled()
    {
        var s = new Session(Start, data: Data);
        var ann = Enter(s, "Ann");
        var ship = Launch(s, High);
        s.Server.PutAboard(ann.LocalId, ship.Id, new(3f, 0.05f, 2f));
        s.Run(20);
        s.Objects.ThrowAboard(ship.Id, new(3f, 1f, 0f), [new ItemStack(Item("stone"), 2)], default);
        s.Objects.ThrowAboard(ship.Id, new(3.2f, 1.6f, 0f), [new ItemStack(Item("stone"), 3)], default);
        s.Run(120);
        Assert.Equal(5, All(s, "stone"));
        uint pile = Assert.Single(s.Objects.Ids, i => s.Objects.ContentsOf(i) is [var one] && one.Item == Item("stone"));
        // Taking some of what still falls leaves the rest falling.
        uint id = s.Objects.ThrowAboard(ship.Id, new(3f, 3f, -1f), [new ItemStack(Item("iron"), 4)], default);
        s.Run(3);
        uint rest = s.Objects.SetContents(id, [new ItemStack(Item("iron"), 1)]);
        Assert.True(s.Objects.IsMoving(rest));
        s.Run(120);
        Assert.False(s.Objects.IsMoving(rest));
        Assert.InRange(LocalOf(s, rest).Y, 0f, 0.2f);
        Assert.NotEqual(pile, rest);
    }
}
