using System;
using System.Linq;
using System.Threading.Tasks;
using Cloudwall.Game.Client.People;
using Cloudwall.Game.Client.Selfie;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>
/// An automated check that makes a character like a person, with the mouse and the real buttons, and joins with it. "--creator-check make" is for the first time.
/// "--creator-check again" makes another one and joins the same world, where they must still be who they were. "--creator-check selfie" gives photos instead, from the folder of "--selfies".
/// </summary>
public partial class CreatorCheck(LaunchArgs args, Action<Node> show, Action<string, string, string> join) : WindowCheck(args, "creator")
{
    public CreatorCheck() : this(new LaunchArgs([]), _ => { }, (_, _, _) => { }) { }

    protected override Task Run()
    {
        // Without a real window it would be tiny, with no room for the choices.
        if (!Windowed)
            GetTree().Root.Size = new Vector2I(1920, 1080);
        return Args.Get("creator-check", "") switch { "again" => Again(), "selfie" => Photos(), _ => Make() };
    }

    private CreatorView View => GetTree().Root.FindChildren("*", "", true, false).OfType<CreatorView>().Last(v => !v.IsQueuedForDeletion());
    private TitleScene Scene => GetTree().Root.FindChildren("*", "", true, false).OfType<TitleScene>().Last();
    private bool Open => GetTree().Root.FindChildren("*", "", true, false).OfType<CreatorView>().Any(v => !v.IsQueuedForDeletion());

    /// <summary>Where a part is in the window now.</summary>
    private Vector2 Find(Handle part, float side)
    {
        var person = Scene.Person!;
        var body = BaseBody.Of(View.Guise.Figure);
        var puppet = person.Puppet;
        int bone = puppet.Bone("mixamorig_" + (part.Bone == "" ? "Head" : side < 0f ? part.Bone.Replace("Left", "Right") : part.Bone));
        var at = part.At with { X = part.At.X * side };
        at = part.Bone == "" ? body.Seat(HeadShape.Move(at, View.Guise)) : at;
        return Scene.Camera.UnprojectPosition(puppet.GlobalTransform * (puppet.PoseOf(bone) * puppet.RestOf(bone).AffineInverse() * (body.Stand * at)));
    }

    private async Task Mouse(Vector2 from, Vector2 by, MouseButton button = MouseButton.Left)
    {
        // Through the window like a real mouse, so that it also shows whether the mouse gets there at all
        var held = button == MouseButton.Left ? MouseButtonMask.Left : MouseButtonMask.Right;
        Tell(new InputEventMouseMotion { Position = from });
        await Wait(0.05);
        Tell(new InputEventMouseButton { Position = from, ButtonIndex = button, Pressed = true, ButtonMask = held });
        for (int i = 1; i <= 8; i++)
        {
            Tell(new InputEventMouseMotion { Position = from + by * i / 8f, Relative = by / 8f, ButtonMask = held });
            await Wait(0.02);
        }
        Tell(new InputEventMouseButton { Position = from + by, ButtonIndex = button, Pressed = false });
        await Wait(0.3);
    }

    private void Tell(InputEventMouse input)
    {
        input.GlobalPosition = input.Position;
        GetViewport().PushInput(input, true);
    }

    private static Handle Free(Spot spot) => Handle.Free[(int)spot];
    private static Handle Part(string name) => Handle.Head.Concat(Handle.Body).First(h => h.Name == name);

    private async Task Pulls(string name, float side, Vector2 by, Shape shape, bool more)
    {
        float was = View.Guise[shape];
        await Mouse(Find(Part(name), side), by);
        float now = View.Guise[shape];
        Is($"pulling at \"{name}\" changes {shape}", more ? now > was + 0.05f : now < was - 0.05f, $"it went from {was} to {now}");
    }

    private async Task Make()
    {
        string asked = "";
        show(new JoinMenu("", (name, _, _) => asked = name));
        await Wait(0.4);
        Find<Button>("Character");
        GetTree().Root.FindChildren("*", "", true, false).OfType<LineEdit>().First(l => l.PlaceholderText == "Your name").Text = "Maker";
        Press("JoinNow");
        await Wait(0.3);
        Is("nobody joins without a character", asked == "" && Open);
        await Picture("creator-body");

        // The body, from the front
        await Pulls("Belly", 1f, new Vector2(0, 60), Shape.Fat, true);
        await Pulls("Shoulder", 1f, new Vector2(30, 0), Shape.Shoulders, true);
        await Pulls("Height", 1f, new Vector2(0, -20), Shape.Height, true);
        Find<HSlider>("Muscle").Value = 0.6;
        await Wait(0.5);
        Is("sliders count", 0.6f, View.Guise[Shape.Muscle]);
        Is("and are seen", View.Guise, Scene.Person!.Like!.Guise);
        await Picture("creator-pulled-body");

        // The face, first from the front
        Is("the choices can be seen", Find<HSlider>("Muscle").GetGlobalRect() is var r && r.Size.X > 100f && Find<HSlider>("Muscle").GetParent().GetParent().GetParent<Control>().Size.Y > 300f);
        Press("TabNose");
        await Wait(1);
        // Straight at them, so that both sides can be reached
        await Mouse(new Vector2(GetViewport().GetVisibleRect().Size.X - 12, 40), new Vector2(-32, 0));
        await Wait(0.6);
        await Pulls("Side of the nose", 1f, new Vector2(16, 0), Shape.NoseWidth, true);
        await Pulls("Side of the nose", -1f, new Vector2(-16, 0), Shape.NoseWidth, true);
        await Pulls("Eye", 1f, new Vector2(14, 0), Shape.EyeSpacing, true);
        await Pulls("Eye", -1f, new Vector2(0, 18), Shape.EyeHeight, false);
        await Pulls("Jaw", 1f, new Vector2(40, 0), Shape.JawWidth, true);
        await Pulls("Chin", 1f, new Vector2(0, 40), Shape.ChinLength, true);
        await Pulls("Brow", 1f, new Vector2(0, -20), Shape.BrowHeight, true);
        var before = View.Guise;
        // Then from the side
        await Mouse(new Vector2(GetViewport().GetVisibleRect().Size.X - 12, 40), new Vector2(142, 0));
        await Wait(1);
        Is("turning around changes nobody", before, View.Guise);
        float nose = View.Guise[Shape.NoseOut];
        var tip = Find(Part("Tip of the nose"), 1f);
        // Ahead is to one side of the window now.
        float ahead = MathF.Sign(tip.X - Find(Part("Ear"), 1f).X);
        await Mouse(tip - new Vector2(ahead * 6f, 0f), new Vector2(ahead * 40f, 0f));
        Is("from the side a nose is pulled out", View.Guise[Shape.NoseOut] > nose + 0.05f, $"it went from {nose} to {View.Guise[Shape.NoseOut]}");
        await Picture("creator-side");
        await Mouse(new Vector2(GetViewport().GetVisibleRect().Size.X - 12, 40), new Vector2(-110, 0));
        Press("Undo");
        Is("undone", nose, View.Guise[Shape.NoseOut]);

        // Any place wherever they want, on both sides or on one
        Press("TabSculpt");
        // Straight at them again
        await Mouse(new Vector2(GetViewport().GetVisibleRect().Size.X - 12, 40), new Vector2(-32, 0));
        await Wait(1);
        before = View.Guise;
        await Mouse(Find(Free(Spot.Cheekbone), 1f), new Vector2(30, 0));
        Pulled left = View.Guise.At(Spot.Cheekbone), right = View.Guise.At(Spot.Cheekbone, true);
        Is("a cheek is pulled out on both sides", left.X > 0.1f && left.X == right.X, $"{left} and {right}");
        Is("no shape changed", before, View.Guise.Smooth());
        Find<CheckButton>("SculptAlike").ButtonPressed = false;
        await Mouse(Find(Free(Spot.MouthCorner), -1f), new Vector2(0, -25));
        Is("one corner of the mouth is pulled up by itself", View.Guise.At(Spot.MouthCorner, true).Y > 0.2f && View.Guise.At(Spot.MouthCorner).Y == 0f);
        Is("its name is there", "Mouth corner, right side", Find<Label>("SculptPlace").Text);
        Find<HSlider>("SculptZ").Value = 0.5;
        Is("and its slider goes on from there", 0.5f, View.Guise.At(Spot.MouthCorner, true).Z);
        await Wait(0.5);
        await Picture("creator-sculpt");
        Press("SculptFromRight");
        Is("then the other side is made like it", View.Guise.At(Spot.MouthCorner, true).Y, View.Guise.At(Spot.MouthCorner).Y);
        Press("SculptRest");
        Is("one place is put back", 0f, View.Guise.At(Spot.MouthCorner, true).Y);
        Is("the others stay", left.X, View.Guise.At(Spot.Cheekbone).X);

        // Kinds of what a face has, each by one button
        Press("TabHead");
        Press("EarsElf");
        Is("ears like an elf", View.Guise[Shape.EarPoint] > 0.5f);
        await Wait(0.4);
        await Picture("creator-head");

        Press("TabHair");
        Is("every hairstyle can be chosen", Enum.GetValues<HairStyle>().All(h => Find<Button>("HairStyle" + h) != null));
        Press("HairsTied");
        await Wait(0.2);
        Is("one sort of hair is shown at a time", Find<Button>("HairStyleBun").IsVisibleInTree() && !Find<Button>("HairStyleCrop").IsVisibleInTree());
        Press("FringeStyleStraight");
        Press("TipColor12");
        Press("HairStyleBraid");
        Is("the ends have a color of their own", (FringeStyle.Straight, 0x2F5AA8u), (View.Guise.Fringe, View.Guise.TipColor));
        Press("HairColor8");
        Is("the beard goes along with the hair", (HairStyle.Braid, 0xA8542Eu, 0xA8542Eu), (View.Guise.Hair, View.Guise.HairColor, View.Guise.BeardColor));
        await Picture("creator-hair");
        Press("TabBeard");
        Press("BeardStyleFull");
        Press("TabSkin");
        Press("Skin7");
        Press("ScarStyleClaws");
        await Wait(0.4);
        await Picture("creator-skin");
        Press("FigureWoman");
        await Wait(0.4);
        Is("everything is open to both", (Figure.Woman, BeardStyle.Full, HairStyle.Braid), (View.Guise.Figure, View.Guise.Beard, View.Guise.Hair));
        Press("TabEyes");
        await Picture("creator-woman");
        Press("Undo");
        await Wait(0.4);
        Is("the man again", Figure.Man, View.Guise.Figure);
        var wanted = View.Guise;
        Press("CreatorDone");
        await Wait(0.3);
        Is("chosen", (wanted, false), (JoinMenu.Chosen, Open));
        await Picture("creator-menu");
        Press("JoinNow");
        await Wait(0.2);
        Is("now they can join", "Maker", asked);
        await Enter(wanted);
    }

    private SelfieView Selfies => GetTree().Root.FindChildren("*", "", true, false).OfType<SelfieView>().Last(v => !v.IsQueuedForDeletion());
    private bool Taking => GetTree().Root.FindChildren("*", "", true, false).OfType<SelfieView>().Any(v => !v.IsQueuedForDeletion());

    private async Task Until(string what, Func<bool> so, float most)
    {
        for (float waited = 0f; waited < most && !so(); waited += 0.1f)
            await Wait(0.1);
        Is(what, so(), $"after {most} s it says \"{(Taking ? Selfies.FindChildren("Says", "", true, false).Cast<Label>().First().Text : "")}\"");
    }

    /// <summary>Someone who gives photos of themselves, first from files and then from the camera. They show a person of the game, so it is known what should come out.</summary>
    private async Task Photos()
    {
        string folder = Args.Get("selfies", "");
        string[] files = [.. System.IO.Directory.GetFiles(folder, "*.jpg").Order()];
        show(new JoinMenu("", (_, _, _) => { }));
        await Wait(0.4);
        Press("Character");
        await Wait(0.3);
        Find<HSlider>("Fat").Value = 0.4;
        var before = View.Guise;
        Press("Selfie");
        await Wait(0.3);
        Is("no face is made of nothing", Find<Button>("SelfieMake").Disabled);

        // Phones save photos lying on their side, with a note about which way is up.
        var upright = Photo.Load(files[0])!;
        var lying = upright.Picture();
        lying.Rotate90(ClockDirection.Counterclockwise);
        byte[] plain = lying.SaveJpgToBuffer(0.95f), note = [0xFF, 0xE1, 0, 34, .. "Exif\0\0MM"u8, 0, 42, 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, 6, 0, 0, 0, 0, 0, 0];
        var turned = Photo.Read([.. plain[..2], .. note, .. plain[2..]]);
        Is("photos lying on their side are turned upright", turned != null && new[] { (0.3f, 0.2f), (0.5f, 0.45f), (0.8f, 0.9f), (0.1f, 0.6f) }.All(p => (turned.At(new Vector2(p.Item1, p.Item2) * upright.Wide) - upright.At(new Vector2(p.Item1, p.Item2) * upright.Wide)).Length() < 40f));
        Is("without the note they stay as they are", 1, Photo.Turned(plain));
        string cameras = string.Join(", ", await Task.Run(Webcam.All));
        GD.Print($"[creator] cameras of this computer: {(cameras == "" ? "none" : cameras)}");

        // Something that is no photo, one that can't be read, and one from the side, dropped onto the window
        string wrong = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "cloudwall-no-photo.jpg");
        System.IO.File.WriteAllText(wrong, "This is no photo");
        GetWindow().EmitSignal(Window.SignalName.FilesDropped, new[] { wrong });
        await Wait(1);
        System.IO.File.Delete(wrong);
        Is("what isn't a photo is told", Selfies.FindChildren("Says", "", true, false).Cast<Label>().First().Text.Contains("not a photo") && Find<Button>("SelfieMake").Disabled);
        GetWindow().EmitSignal(Window.SignalName.FilesDropped, new[] { files[3] });
        await Until("a side was found", () => Find<Button>("AwaySide").Visible, 15f);
        Is("a side alone is not enough", Find<Button>("SelfieMake").Disabled);
        GetWindow().EmitSignal(Window.SignalName.FilesDropped, files[..3]);
        await Until("all four are where they belong", () => new[] { "Front", "Half", "OtherHalf", "Side" }.All(a => Find<Button>("Away" + a).Visible), 25f);
        await Picture("creator-photos");
        Press("SelfieMake");
        await Until("a face was made", () => !Taking, 25f);
        await Wait(1);
        Judge("from files", before);
        await Picture("creator-from-photos");
        Press("Undo");
        Is("undone", before, View.Guise);

        // The same with a camera that shows them in turn
        Press("Selfie");
        await Wait(0.3);
        Press("SelfieCamera");
        await Wait(2);
        await Picture("creator-camera");
        await Until("the camera took all four by itself", () => new[] { "Front", "Half", "OtherHalf", "Side" }.All(a => Find<Button>("Away" + a).Visible), 40f);
        await Until("and went off", () => !Find<TextureRect>("Live").Visible, 5f);
        Press("SelfieMake");
        await Until("a face was made from the camera", () => !Taking, 25f);
        Judge("from the camera", before);

        // Leaving in the middle of it changes nothing
        var made = View.Guise;
        Press("Selfie");
        await Wait(0.2);
        Press("SelfieCamera");
        await Wait(0.7);
        Press("SelfieBack");
        await Wait(0.5);
        Is("back without a new face", (made, false), (View.Guise, Taking));
        Is("they are seen as they are", View.Guise, Scene.Person!.Like!.Guise);
    }

    /// <summary>Whether someone looks like the person in tools/selfie, who has dark skin, short black hair, blue eyes, a wide jaw, a humped nose and a chin that stands out.</summary>
    private void Judge(string from, Guise before)
    {
        var g = View.Guise;
        Is($"{from}: the skin", g.Skin is > 52 and < 80, $"it is {g.Skin}");
        Is($"{from}: the hair", g.Hair is HairStyle.Crop or HairStyle.Shaved && Likeness.Rgb(g.HairColor).Luminance < 0.12f, $"it is {g.Hair} of {g.HairColor:X6}");
        Is($"{from}: the eyes are blue", Likeness.Rgb(g.EyeColor) is var eye && eye.B > eye.R * 1.4f, $"they are {g.EyeColor:X6}");
        Is($"{from}: no beard", BeardStyle.None, g.Beard);
        foreach (var shape in new[] { Shape.JawWidth, Shape.BridgeHump, Shape.ChinOut, Shape.MouthWidth })
            Is($"{from}: {shape}", g[shape] > 0.12f, $"it is only {g[shape]}");
        Is($"{from}: the head is narrow", g[Shape.HeadWidth] < -0.05f, $"it is {g[Shape.HeadWidth]}");
        Is($"{from}: the body stays", (before[Shape.Fat], before.Figure), (g[Shape.Fat], g.Figure));
    }

    private async Task Again()
    {
        show(new JoinMenu("", (_, _, _) => { }));
        await Wait(0.4);
        var first = JoinMenu.Chosen;
        Is("the character is still there after a restart", (HairStyle.Braid, BeardStyle.Full, ScarStyle.Claws), (first.Hair, first.Beard, first.Scar));
        Press("Character");
        await Wait(0.3);
        Press("Random");
        Press("TabHair");
        Press("HairStyleMohawk");
        Press("CreatorDone");
        await Wait(0.3);
        Is("someone else now", !JoinMenu.Chosen.Equals(first) && JoinMenu.Chosen.Hair == HairStyle.Mohawk);
        await Enter(first);
    }

    private async Task Enter(Guise expected)
    {
        join("Maker", "127.0.0.1", "");
        for (int i = 0; i < 300 && !Joined; i++)
            await Wait(0.1);
        await Wait(1);
        Is("in the world", Joined);
        Is("they are who they first came as", expected, Client.Guise);
        // The world remembers nobody who leaves at once.
        await Wait(11);
        await Picture("creator-world-" + Args.Get("creator-check", ""));
    }
}
