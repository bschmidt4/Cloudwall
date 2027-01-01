using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Cloudwall.Shared.Items;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Uses the window for crafting with the mouse and the keyboard, on a server for testing. "--making-check" with "make", and then "again" after a restart.</summary>
public partial class MakingCheck(LaunchArgs args, Action<string, string, string> join) : WindowCheck(args, "making")
{
    public MakingCheck() : this(new LaunchArgs([]), (_, _, _) => { }) { }

    private CraftView View => Find<CraftView>("CraftView");
    private Recipe Of(string item) => Client.Session.Data.RecipeFor(Client.Session.Data.Find(item)!)!;
    /// <summary>Really in the pack. Gods have enough of everything otherwise.</summary>
    private int Count(string item) => Client.Session.Pack.Slots.Where(i => !i.Empty && i.Item == Client.Session.Data.Find(item)!.Index).Sum(i => i.Count);

    /// <summary>Through the whole window, just as a player would.</summary>
    private async Task Click(Vector2? at, MouseButton button = MouseButton.Left)
    {
        if (at is not { } place)
        {
            Is("there is something to click on", false);
            return;
        }
        GetViewport().PushInput(new InputEventMouseMotion { Position = place, GlobalPosition = place });
        foreach (bool down in new[] { true, false })
            GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = button, Pressed = down, Position = place, GlobalPosition = place });
        await Wait(0.1);
    }

    /// <summary>Opens or closes the pack. Keys do nothing without a mouse to capture.</summary>
    private async Task Pack()
    {
        if (Windowed)
            await Type(Key.Tab);
        else
            GetTree().Root.FindChildren("*", "", true, false).OfType<PackView>().Last().Toggle();
        await Wait(0.3);
    }

    private Task Turn(Shelf shelf) => Click(Find<Button>("Shelf" + shelf).GetGlobalRect().GetCenter());

    private async Task Search(string words)
    {
        await Click(Find<LineEdit>("FindRecipe").GetGlobalRect().Position + new Vector2(20, 12));
        foreach (char letter in words)
        {
            var key = OS.FindKeycodeFromString(letter.ToString().ToUpperInvariant());
            foreach (bool down in new[] { true, false })
                GetViewport().PushInput(new InputEventKey { PhysicalKeycode = key, Keycode = key, Unicode = letter, Pressed = down });
        }
        await Wait(0.3);
    }

    /// <summary>Until the server has answered, which takes longer on a busy computer, and a moment more in case it does too much.</summary>
    private async Task Until(Func<bool> so)
    {
        for (int i = 0; i < 80 && !so(); i++)
            await Wait(0.1);
        await Wait(0.5);
    }

    private static string Names(IEnumerable<Recipe> all) => string.Join(", ", all.Select(r => r.Makes.Name));

    protected override async Task Run()
    {
        if (!Windowed)
            GetWindow().Size = new Vector2I(1920, 1080);
        bool again = Args.Get("making-check", "") == "again";
        join("Maker", "127.0.0.1", "");
        for (int i = 0; i < 150 && !Joined; i++)
            await Wait(0.2);
        Is("joined", Joined);
        await Wait(1);
        var session = Client.Session;
        session.SetGod(true);
        await Until(() => session.God);
        await Pack();
        await Wait(0.5);
        Is("a god", session.God);
        await (again ? Again() : Make());
    }

    private async Task Make()
    {
        var session = Client.Session;
        var data = session.Data;
        var seen = new List<Recipe>();
        foreach (var shelf in new[] { Shelf.Tools, Shelf.Weapons, Shelf.Armor, Shelf.Camp, Shelf.Building, Shelf.Ships })
        {
            await Turn(shelf);
            var (things, whole) = View.Open;
            GD.Print($"[making] {shelf}: {things.Count}");
            Is($"{shelf} is seen without scrolling", whole && things.Count > 0, $"there are {things.Count}");
            seen.AddRange(things);
            await Picture("shelf-" + shelf.ToString().ToLowerInvariant());
        }
        Is("everything is on one shelf", seen.Count == data.Recipes.Count && seen.Distinct().Count() == seen.Count, $"these are not or twice: {Names(data.Recipes.Except(seen).Concat(seen.GroupBy(r => r).Where(g => g.Count() > 1).Select(g => g.Key)))}");

        // By hand, one and then three
        await Turn(Shelf.Weapons);
        await Click(View.PlaceOf(Of("arrow")));
        await Click(View.MakeButton);
        await Until(() => Count("arrow") >= 5);
        Is("made some arrows", 5, Count("arrow"));
        foreach (string more in new[] { "More", "More" })
            await Click(Find<Button>(more).GetGlobalRect().GetCenter());
        await Click(View.MakeButton);
        await Until(() => Count("arrow") >= 20);
        Is("and three times as many", 20, Count("arrow"));

        await Search("iron");
        var found = View.Open.Things;
        await Picture("search");
        Is("finds what is made of iron", found.Contains(Of("iron_axe")) && found.Contains(Of("grapple")) && found.All(r => r.Makes.Name.Contains("iron", StringComparison.OrdinalIgnoreCase) || r.Needs.Any(n => n.Kind.Name.Contains("iron", StringComparison.OrdinalIgnoreCase))), Names(found));
        Is("and typing opens or closes nothing", View.IsVisibleInTree());
        await Click(View.PlaceOf(Of("iron_axe")));
        await Click(View.MakeButton);
        await Until(() => Count("iron_axe") >= 1);
        Is("made an iron axe", 1, Count("iron_axe"));

        await Dress();

        await Turn(Shelf.Tools);
        Is("a shelf ends the search", "", Find<LineEdit>("FindRecipe").Text);
        await Click(View.PlaceOf(Of("grapple")), MouseButton.Right);
        await Click(View.PlaceOf(Of("stone_axe")));
        await Click(Find<Button>("LikeRecipe").GetGlobalRect().GetCenter());
        await Turn(Shelf.Favorites);
        Is("keeps favorites", Names([Of("stone_axe"), Of("grapple")]), Names(View.Open.Things.OrderBy(r => r.Index)));

        // As everyone else, with only a few things. What can't be made stays in its place, but making it does nothing.
        session.SetGod(false);
        await Until(() => !session.God);
        await Turn(Shelf.Ready);
        Is("ready is only what can be made", View.Open.Things.All(r => r.Needs.All(n => Count(n.Kind.Id) >= n.Count)), Names(View.Open.Things));
        int before = Count("stone_axe");
        await Click(Find<Button>("ShelfFavorites").GetGlobalRect().GetCenter());
        await Click(View.PlaceOf(Of("grapple")) ?? View.MakeButton);
        await Click(View.MakeButton);
        await Wait(1);
        Is("nothing is made of nothing", (before, 0), (Count("stone_axe"), Count("grapple")));
        await Pack();
        Is("closed", !View.IsVisibleInTree());

        // What it looks like for someone who has gathered a little of much
        if (Windowed)
        {
            for (int i = 0; i < 3; i++)
                await Type(Key.Apostrophe);
            await Wait(1);
            await Type(Key.Tab);
            foreach (var shelf in new[] { Shelf.Ready, Shelf.Tools, Shelf.Armor, Shelf.Repair })
            {
                await Turn(shelf);
                await Picture("player-" + shelf.ToString().ToLowerInvariant());
            }
        }
    }

    /// <summary>Puts clothes on by giving them to the person in the window, or into their slot where there is no room for one.</summary>
    private async Task Dress()
    {
        var session = Client.Session;
        var pack = GetTree().Root.FindChildren("*", "", true, false).OfType<PackView>().Last();
        var doll = GetTree().Root.FindChildren("*", "", true, false).OfType<DollView>().Last();
        async Task Drag(Vector2 from, Vector2 to)
        {
            GetViewport().PushInput(new InputEventMouseMotion { Position = from, GlobalPosition = from });
            GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = from, GlobalPosition = from });
            GetViewport().PushInput(new InputEventMouseMotion { Position = to, GlobalPosition = to, Relative = to - from });
            GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = to, GlobalPosition = to });
            await Wait(0.2);
        }
        var middle = doll.GetGlobalRect().Position + new Vector2(doll.Size.X * 0.5f, 300);
        await Picture("doll-bare");
        foreach (var (item, place) in new[] { ("iron_cap", WornOn.Head), ("scale_vest", WornOn.Body), ("wooden_shield", WornOn.Arm) })
        {
            View.Offers().Press(Of(item));
            await Until(() => Count(item) > 0);
            int slot = session.Pack.Slots.ToList().FindIndex(s => !s.Empty && s.Item == session.Data.Find(item)!.Index);
            if (slot < 0)
            {
                Is($"made {item}", false);
                continue;
            }
            await Drag(pack.CenterOf(slot), doll.IsVisibleInTree() ? middle : pack.WornAt(place));
            await Until(() => Count(item) == 0);
            Is($"wears {item}", session.Data.Find(item)!.Index, session.Pack.Worn[(int)place - 1].Item);
        }
        Is("the person is there if there is room", doll.IsVisibleInTree() == (pack.Person != null));
        await Picture("doll-front");
        if (doll.IsVisibleInTree())
        {
            float before = pack.Person!.Rotation.Y;
            await Drag(middle, middle + new Vector2(-90, 0));
            Is("the person turns", Mathf.Abs(Mathf.AngleDifference(before, pack.Person.Rotation.Y)) > 0.5f);
            await Picture("doll-side");
        }
        var clan = GetTree().Root.FindChildren("*", "", true, false).OfType<ClanView>().Last();
        clan.Found("Makers");
        await Until(() => session.Clan != null);
        Is("founded a clan", "Makers", session.Clan?.Name);
        Is("it is below the person or the pack", (!doll.IsVisibleInTree() || clan.GetGlobalRect().Position.Y >= doll.GetGlobalRect().End.Y) && clan.GetGlobalRect().End.Y <= GetViewport().GetVisibleRect().Size.Y, $"{clan.GetGlobalRect()} and {doll.GetGlobalRect()}");
        Is("and reaches into nothing", !clan.GetGlobalRect().Intersects(View.GetGlobalRect()) && (!doll.IsVisibleInTree() || clan.GetGlobalRect().End.X <= pack.WornAt(WornOn.Head).X) && pack.CenterOf(0).Y > 60f, $"{clan.GetGlobalRect()}");
        await Picture("doll-clan");

        // Everything else that can be worn, which can only be found
        foreach (var (item, form, place) in new[] { ("found_legs", BladeForm.Baggy, WornOn.Legs), ("found_boots", BladeForm.TallBoots, WornOn.Feet), ("found_gloves", BladeForm.LongGloves, WornOn.Hands), ("found_back", BladeForm.Cape, WornOn.Back) })
        {
            var kind = session.Data.Find(item)!;
            var find = Enumerable.Range(0, 100000).Select(i =>
            {
                var dice = new Cloudwall.Shared.World.Dice((uint)i);
                return Cloudwall.Shared.Items.Find.Roll(kind, FindGrade.Relic, Craftwork.Any(i % 2 == 0, ref dice), ref dice);
            }).First(f => f.Form == form);
            session.GiveItem(kind.Index, 1, find: find);
            await Until(() => Count(item) > 0);
            int slot = session.Pack.Slots.ToList().FindIndex(s => !s.Empty && s.Item == kind.Index);
            Is($"was given {item}", slot >= 0);
            if (slot < 0)
                continue;
            await Drag(pack.CenterOf(slot), doll.IsVisibleInTree() ? middle : pack.WornAt(place));
            await Until(() => Count(item) == 0);
            Is($"wears {item}", kind.Index, session.Pack.Worn[(int)place - 1].Item);
        }
        if (doll.IsVisibleInTree())
            await Drag(middle, middle + new Vector2(90, 0));
        await Picture("doll-dressed");
    }

    private async Task Again()
    {
        await Turn(Shelf.Favorites);
        Is("the favorites are still there", Names([Of("stone_axe"), Of("grapple")]), Names(View.Open.Things.OrderBy(r => r.Index)));
        Is("and what was made last", "wooden_shield, scale_vest, iron_cap, iron_axe, arrow", string.Join(", ", Craftbook.Recent));
        await Click(View.PlaceOf(Of("grapple")), MouseButton.Right);
        Is("one is a favorite no more", Names([Of("stone_axe")]), Names(View.Open.Things));
    }
}
