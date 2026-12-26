using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Storage;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>Matchlocks and cannons.</summary>
public sealed partial class BowTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("guns").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    private static ItemKind Item(string id) => Data.Find(id)!;
    private static CannonRules Rules => Data.Cannon!;

    /// <summary>Ann holds a loaded gun, or an empty one with what it needs.</summary>
    private static Range Armed(float away = Away, bool loaded = true, int delay = 1, string benHas = "", int shots = 1)
    {
        var r = new Range(away, arrows: 0, delay: delay, benHas: benHas) { Speed = Item("loaded_matchlock").Bow!.Speed };
        r.Ann.GiveItem(Item(loaded ? "loaded_matchlock" : "matchlock").Index, 1);
        r.Ann.GiveItem(Item("fire_powder").Index, shots);
        r.Ann.GiveItem(Item("stone_shot").Index, shots);
        r.Ann.Hold(1);
        r.S.Run(15);
        return r;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void A_shot_hits_whoever_runs_past_and_then_the_gun_is_empty(int delay)
    {
        var r = Armed(delay: delay);
        r.Leads = true;
        // Up and down in front of her, which is hard to hit with an arrow.
        r.BenDoes = t => (t / 30 % 2 == 0 ? 1f : -1f, Buttons.None);
        r.AnnDoes = Draw(18);
        r.Run(60);
        Assert.Equal([BlowResult.Hit], r.Blows);
        Assert.Equal([60], r.Hurt);
        Assert.Equal("matchlock", r.Ann.InHand!.Id);
        Assert.Equal(1, r.Ann.Pack.Slots[1].Wear);
        // What is loose in the pack was not used up.
        Assert.Equal(1, r.Ann.Pack.CountOf(Item("fire_powder").Index));
        // It can't shoot again before it is loaded.
        r.Run(60);
        Assert.Empty(r.Blows);
    }

    [Fact]
    public void Loading_takes_six_seconds_and_what_it_needs_and_ends_when_something_else_is_held()
    {
        var r = Armed(loaded: false);
        var problems = new List<CraftProblem>();
        r.Ann.MakingChanged += p => { if (p != CraftProblem.None) problems.Add(p); };
        r.Ann.LoadGun();
        r.Run(100);
        Assert.True(Data.IsBall(Data.Items[r.Ann.Making!.Value.Item]));
        r.Ann.Hold(0);
        r.Run(10);
        Assert.Null(r.Ann.Making);
        Assert.Equal([CraftProblem.Interrupted], problems);
        r.Ann.Hold(1);
        r.Run(5);
        r.Ann.LoadGun();
        r.Run(170);
        Assert.Equal("matchlock", r.Ann.InHand!.Id);
        r.Run(20);
        Assert.Equal("loaded_matchlock", r.Ann.InHand!.Id);
        Assert.Equal(0, r.Ann.Pack.CountOf(Item("fire_powder").Index));
        Assert.Equal(0, r.Ann.Pack.CountOf(Item("stone_shot").Index));
        r.AnnDoes = Draw(18);
        r.Run(40);
        Assert.Equal([60], r.Hurt);
        r.Ann.LoadGun();
        r.Run(10);
        Assert.Null(r.Ann.Making);
        Assert.Equal([CraftProblem.Interrupted, CraftProblem.Materials], problems);
    }

    [Fact]
    public void A_gun_with_traits_is_emptied_like_any_other_and_never_shoots_arrows()
    {
        var r = new Range() { Speed = 200f };
        r.Ann.GiveItem(Item("loaded_matchlock").Index, 1, Trait.Light);
        r.Ann.Hold(2);
        r.S.Run(15);
        Assert.Equal(Item("loaded_matchlock").Index, r.Ann.Pack.Slots[2].Item);
        Assert.NotEqual(Trait.None, r.Ann.Pack.Slots[2].Traits);
        int arrows = r.Ann.Pack.CountOf(Item("arrow").Index);
        r.AnnDoes = Draw(18);
        r.Run(40);
        Assert.Equal([60], r.Hurt);
        Assert.Equal(Item("matchlock").Index, r.Ann.Pack.Slots[2].Item);
        Assert.Equal(arrows, r.Ann.Pack.CountOf(Item("arrow").Index));
    }

    [Fact]
    public void A_shield_only_stops_half_of_a_ball()
    {
        var r = new Range(arrows: 0, benWears: "wooden_shield") { Speed = 200f };
        r.Ann.GiveItem(Item("loaded_matchlock").Index, 1);
        r.Ann.Hold(1);
        r.S.Run(15);
        r.BenDoes = _ => (0f, Buttons.Guard);
        r.AnnDoes = Draw(18);
        r.Run(40);
        Assert.Equal([BlowResult.Blocked], r.Blows);
        Assert.Equal([30], r.Hurt);
    }

    [Fact]
    public void A_ball_gets_weaker_with_distance()
    {
        var gun = Item("loaded_matchlock").Bow!;
        Assert.Equal(1f, gun.ShareAt(20f));
        Assert.Equal(1f, gun.ShareAt(60f));
        Assert.Equal(0.625f, gun.ShareAt(90f));
        Assert.Equal(0.25f, gun.ShareAt(120f));
        Assert.Equal(0.25f, gun.ShareAt(500f));
        Assert.Equal(1f, Bow.ShareAt(500f));
    }

    [Fact]
    public void A_shot_is_heard_two_hundred_meters_away_and_by_whoever_shoots_it_at_once()
    {
        var r = Armed();
        ClientSession near = r.S.Join("Cat"), far = r.S.Join("Dan");
        r.S.Server.MoveTo(near.LocalId, Field + new Vector3(0f, 0f, 180f));
        r.S.Server.MoveTo(far.LocalId, Field + new Vector3(0f, 0f, 230f));
        var heard = new List<string>();
        foreach (var c in new[] { r.Ben, near, far })
            c.Shot += (at, cannon) => heard.Add($"{(c == r.Ben ? "Ben" : c == near ? "Cat" : "Dan")} {cannon} {Vector3.Distance(at, Field) < 3f}");
        r.AnnDoes = Draw(18);
        r.Run(40);
        Assert.Equal(["Ben False True", "Cat False True"], heard.Order());
    }

    // --- Cannons --------------------------------------------------------------------------------

    /// <summary>Someone behind a cannon that points along -Z.</summary>
    private static (Session S, ClientSession Ann, uint Cannon) Gunner(IWorldStore? store = null, int shots = 6)
    {
        var s = new Session(Field, store, Data, delay: 1);
        var ann = s.Join("Ann");
        ann.GiveItem(Item("fire_powder").Index, 4 * shots);
        ann.GiveItem(Item("cannonball").Index, Math.Min(5, shots));
        if (shots > 5)
            ann.GiveItem(Item("cannonball").Index, shots - 5);
        // It is pulled along its -Z, so its shafts end where Ann stands.
        uint id = s.Objects.Add(CartShape.Pose(Field + new Vector3(0f, 0f, -CartShape.Longest), Field), resting: true, ObjectForm.Cannon);
        s.Run(10);
        return (s, ann, id);
    }

    private static void Load(Session s, ClientSession who, uint cannon)
    {
        who.UseCannon(cannon, fires: false, 0f, 0f);
        s.Run(Rules.LoadTicks + 10);
    }

    [Fact]
    public void A_cannon_turns_only_a_little()
    {
        var pose = CartShape.Pose(new Vector3(0f, 0f, -3f), default);
        var (yaw, pitch) = Rules.Aim(pose, 0.1f, 0.2f);
        Assert.Equal((0.1f, 0.2f), (MathF.Round(yaw, 3), MathF.Round(pitch, 3)));
        Assert.True(CannonRules.Way(yaw, 0f).Z < -0.9f);
        // Where it looks to hit something is where the ball goes.
        Vector3 target = new(3f, 6f, -90f);
        (yaw, pitch) = Rules.Towards(pose, target);
        var flight = ArrowFlight.Launch(0, CannonRules.Middle(pose), CannonRules.Way(yaw, pitch) * Rules.Speed);
        Assert.True(Enumerable.Range(0, 900).Min(i => Vector3.Distance(flight.At(i / 10.0), target)) < 0.4f);
        (yaw, pitch) = Rules.Aim(pose, 2f, 1.5f);
        Assert.Equal((15f, 30f), (MathF.Round(yaw * 180f / MathF.PI, 2), MathF.Round(pitch * 180f / MathF.PI, 2)));
        (yaw, pitch) = Rules.Aim(pose, -2f + MathF.Tau, -1f);
        Assert.Equal((-15f, -10f), (MathF.Round(yaw * 180f / MathF.PI, 2), MathF.Round(pitch * 180f / MathF.PI, 2)));
    }

    [Fact]
    public void Five_shots_of_a_cannon_open_a_stone_wall()
    {
        var (s, ann, cannon) = Gunner();
        var ben = s.Join("Ben");
        s.Server.MoveTo(ben.LocalId, Field + new Vector3(8f, 0f, 0f));
        PieceKind Of(string id) => Data.PieceOf(Item(id))!;
        var origin = Field + new Vector3(-1.5f, 0.1f, -25f);
        s.Server.AddBuilding(origin, 0f, [(Of("stone_foundation"), new Place(0, 0, 0)), (Of("stone_wall"), new Place(0, 0, 1))], "ben");
        s.Run(40);
        // In tests nothing that is built is solid by itself.
        s.Wall = (_, to) => MathF.Abs(to.Z - (origin.Z + 3f)) < 0.3f && MathF.Abs(to.X - Field.X) < 1.5f && to.Y < Field.Y + 3f;
        uint wall = ben.Builds!.Buildings.Values.Single().Pieces.Single(p => p.Shape == PieceShape.Wall).Id;
        var heard = new List<bool>();
        ben.Shot += (_, big) => heard.Add(big);
        for (int i = 1; i <= 5; i++)
        {
            // Nothing happens before it is loaded.
            ann.UseCannon(cannon, fires: true, 0f, 0.03f);
            s.Run(10);
            Assert.Equal(i - 1, heard.Count);
            Load(s, ann, cannon);
            Assert.Single(ben.Objects[cannon].Cargo);
            ann.UseCannon(cannon, fires: true, 0f, 0.03f);
            s.Run(30);
            Assert.Equal(i, heard.Count);
            Assert.Empty(ben.Objects[cannon].Cargo);
            if (i < 5)
                Assert.Equal(0.2 * i, s.Server.WornOf(wall), 0.01);
        }
        Assert.All(heard, Assert.True);
        Assert.Null(ben.Builds.Find(wall));
        Assert.Equal(1, ann.Pack.CountOf(Item("cannonball").Index));
        Assert.Equal(4, ann.Pack.CountOf(Item("fire_powder").Index));
    }

    [Fact]
    public void A_cannonball_kills_and_nobody_works_a_cannon_from_far_away()
    {
        var (s, ann, cannon) = Gunner(shots: 2);
        var ben = s.Join("Ben");
        s.Server.MoveTo(ben.LocalId, Field + new Vector3(0f, 0f, -20f));
        s.Run(10);
        var deaths = new List<DeathCause>();
        ben.Died += (cause, _) => deaths.Add(cause);
        ben.GiveItem(Item("fire_powder").Index, 4);
        ben.GiveItem(Item("cannonball").Index, 1);
        s.Run(5);
        Load(s, ben, cannon);
        Assert.Empty(ann.Objects[cannon].Cargo);
        Load(s, ann, cannon);
        ben.UseCannon(cannon, fires: true, 0f, 0f);
        s.Run(10);
        Assert.Single(ann.Objects[cannon].Cargo);
        ann.UseCannon(cannon, fires: true, 0f, 0f);
        s.Run(30);
        Assert.Equal([DeathCause.Slain], deaths);
    }

    [Fact]
    public void Nobody_fires_a_cannon_out_of_the_safe_area()
    {
        var start = GatherTests.Land.Starts[0];
        var at = new Vector3(start.X + 20f, 0f, start.Z);
        at.Y = GatherTests.Land.HeightAt((int)at.X, (int)at.Z);
        var s = new Session(at, null, Data);
        var ann = s.Join("Ann");
        uint id = s.Objects.Add(CartShape.Pose(at + new Vector3(0f, 0f, -CartShape.Longest), at), resting: true, ObjectForm.Cannon, [new ItemStack(Item("cannonball").Index, 1)]);
        s.Run(10);
        var refused = new List<BuildProblem>();
        ann.BuildRefused += refused.Add;
        ann.UseCannon(id, fires: true, 0f, 0f);
        s.Run(10);
        Assert.Equal([BuildProblem.NearArrivals], refused);
        Assert.Single(ann.Objects[id].Cargo);
    }

    [Fact]
    public void Someone_can_pull_a_loaded_cannon_away_and_it_is_still_loaded_after_a_restart()
    {
        string file = Path.Combine(_folder, "cannon.db");
        using (var store = new SqliteWorldStore(file))
        {
            var (s, ann, cannon) = Gunner(store);
            Load(s, ann, cannon);
            ann.Pull(cannon);
            s.Run(10);
            Assert.Equal(Burden.Cart, ann.Confirmed.Burden);
            // Nobody fires one that someone pulls.
            ann.UseCannon(cannon, fires: true, 0f, 0f);
            s.Run(10);
            Assert.Single(ann.Objects[cannon].Cargo);
            ann.PutDown();
            s.Run(30);
            s.Server.SaveNow();
        }
        using var saved = new SqliteWorldStore(file);
        var again = new Session(Field, saved, Data);
        var back = again.Join("Ann");
        again.Run(20);
        var it = Assert.Single(back.Objects.Values, o => o.Kind == ObjectKind.Cannon);
        Assert.Equal(Item("cannonball").Index, Assert.Single(it.Cargo).Item);
    }

    [Theory]
    [InlineData("\"into\": \"loaded_matchlock\"", "\"into\": \"bow\"")]
    [InlineData("\"ball\": \"stone_shot\"", "\"ball\": \"log\"")]
    [InlineData("\"gun\": true, ", "")]
    [InlineData("\"range\": 60", "\"range\": -1")]
    public void A_gun_that_cannot_work_is_refused(string right, string wrong)
    {
        Assert.Contains(right, Data.ItemsText);
        Assert.Throws<InvalidDataException>(() => GameData.Parse(Data.ItemsText.Replace(right, wrong), Data.RulesText, Data.RecipesText, Data.PiecesText, Data.DishesText));
    }
}
