using System;
using System.Linq;
using System.Threading.Tasks;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>
/// An automated check of the build menu, with its real buttons. "--design-check build" builds a ship piece by piece, saves it as a design, takes it apart,
/// and has a larger one built. "--design-check again" is for the next start, and looks whether the design is still there.
/// </summary>
public partial class DesignCheck(LaunchArgs args, Action<string, string, string> join) : WindowCheck(args, "design")
{
    private const string Name1 = "Ann's raft & 2";

    public DesignCheck() : this(new LaunchArgs([]), (_, _, _) => { }) { }

    private Shared.Net.ClientSession Session => Client.Session;
    private BuildView Builds => Client.Builds!;
    private int Planks => Session.Pack.CountOf(Session.Data.Find("plank")!.Index);
    private Building? Home => Session.Frames.Ships.FirstOrDefault()?.Hull?.Buildings.Values.FirstOrDefault();
    private bool Open => Find<BuildMenu>("BuildMenu").Visible;
    private System.Numerics.Vector3 _spot;

    private async Task Until(string what, Func<bool> done, double seconds = 5)
    {
        for (double t = 0; t < seconds && !done(); t += 0.1)
            await Wait(0.1);
        Is(what, done(), $"\"{Builds.Prompt.ReplaceLineEndings(" / ")}\", {Home?.Pieces.Count ?? 0} pieces, {Planks} planks");
    }

    private async Task Choose(string button)
    {
        Client.ShowBuilder(true);
        await Wait(0.1);
        Press(button);
        Is($"{button} closes the window", !Open && Builds.Active);
    }

    /// <summary>Looks around until something could be built.</summary>
    private async Task<bool> Aim()
    {
        for (float pitch = -0.35f; pitch > -1f; pitch -= 0.15f)
            for (float side = 0f; side < 1.3f; side += 0.12f)
                foreach (float way in new[] { side, -side })
                {
                    Client.Look(MathF.PI + way, pitch);
                    // The camera follows a frame later.
                    for (int i = 0; i < 3; i++)
                        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    if (Builds.Placing)
                        return true;
                }
        return false;
    }

    protected override async Task Run()
    {
        join("Ann", "127.0.0.1", "");
        for (int i = 0; i < 100 && !Joined; i++)
            await Wait(0.2);
        Is("joined", Joined);
        await Wait(1);
        Session.BuildRefused += why => GD.Print($"[design] refused: {why}");
        _spot = BuildPilot.FindSpot(Session);
        Session.Teleport(_spot.X, _spot.Z);
        if (Args.Get("design-check", "") == "again")
            await Again();
        else
            await Build();
    }

    private async Task Build()
    {
        Session.GiveItem(Session.Data.Find("plank")!.Index, 16);
        await Until("it has planks", () => Planks == 16);
        Client.ShowBuilder(true);
        await Wait(0.3);
        Is("the window is open", Open);
        Is("without a ship there is nothing to save", Find<Button>("SaveDesign").Disabled);
        await Picture("window");
        await Choose("Piece_keel");
        Is("there is room for a keel", await Aim());
        await Picture("keel");
        Is("a click builds", Builds.Build());
        await Until("the keel lies there and was paid for", () => Home?.Pieces.Count == 1 && Planks == 4);
        await Choose("Piece_wood_floor");
        Is("there is room for a floor", await Aim());
        await Picture("floor");
        Builds.Build();
        await Until("the floor as well", () => Home?.Pieces.Count == 2 && Planks == 0);
        await Aim();
        Is("without planks there is no more", !Builds.Placing);

        Client.ShowBuilder(true);
        await Wait(0.3);
        Press("SaveDesign");
        Is("a design needs a name", Designs.Own(Session.Data).Any(), false);
        Find<LineEdit>("DesignName").Text = Name1;
        Press("SaveDesign");
        await Wait(0.1);
        Is("the design is saved", Designs.Own(Session.Data).SingleOrDefault() is { Name: Name1, Pieces.Count: 2 });
        Is("and in the list", FindButton(Name1) != null);
        await Picture("saved");
        foreach (var piece in Home!.Pieces.OrderBy(p => p.Shape == PieceShape.Keel).ToList())
        {
            Session.TakeDown(piece.Id, apart: true);
            await Wait(0.4);
        }
        await Until("all of it came back", () => Home == null && Planks == 16);

        Session.SetGod(true);
        await Until("a god", () => Session.God);
        await Whole("Small airship", "design");
        var shape = ShipShape.Of(Home!);
        Is("it flies", Session.Data.Ships!.Rise(shape) > 0.5f && shape.Helm);
        Client.ShowBuilder(true);
        await Wait(0.3);
        await Picture("flies");
        Client.ShowBuilder(false);

        // The keys mean something else with something on the shoulder.
        await Choose("Piece_keel");
        Session.GiveItem(Session.Data.Find("sail")!.Index, 1);
        await Until("with a sail on the shoulder nothing is chosen any more", () => Session.Predicted.Burden == Burden.Shoulder && !Builds.Active);
        Builds.Choose(Session.Data.Pieces.First(p => p.Shape == PieceShape.Keel));
        Is("nor can anything be", !Builds.Active);
    }

    private Button? FindButton(string design) => GetTree().Root.FindChildren("Design_" + design.ValidateNodeName(), "", true, false).OfType<Button>().LastOrDefault(b => !b.IsQueuedForDeletion());

    /// <summary>Has a whole design built, and walks around it until it is done.</summary>
    private async Task Whole(string name, string picture)
    {
        var design = Designs.Own(Session.Data).Concat(Designs.Ready(Session.Data)).Single(d => d.Name == name);
        await Choose("Design_" + name.ValidateNodeName());
        Is("there is room for it", await Aim());
        await Picture(picture + "-plan");
        Builds.Build();
        await Until("it was begun", () => Home?.Pieces.Count >= 1);
        for (int i = 0; i < 24 && Builds.Active; i++)
        {
            float around = i * MathF.Tau / 8f;
            if (i == 2)
                await Picture(picture + "-half");
            var middle = Session.Frames.Ships.First().PlacedAt(Session.FrameNow, Session.Frames).ToWorld(new System.Numerics.Vector3(0f, 0f, 3f));
            Session.Teleport(middle.X + MathF.Sin(around) * 6.5f, middle.Z + MathF.Cos(around) * 6.5f);
            await Wait(2);
        }
        Is($"all of {name} is built", !Builds.Active && Home != null && !design.Missing(Home).Any(), $"{Home?.Pieces.Count} of {design.Pieces.Count} are, {Builds.Prompt}");
        await Picture(picture + "-done");
    }

    private async Task Again()
    {
        Is("the design is still there", Designs.Own(Session.Data).SingleOrDefault() is { Name: Name1, Pieces.Count: 2 });
        await Until("and so is the ship", () => Home is { Pieces.Count: > 10 });
        Designs.Forget(Name1);
        Is("a design can be forgotten", !Designs.Own(Session.Data).Any());
    }
}
