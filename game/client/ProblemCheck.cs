using System;
using System.Linq;
using System.Threading.Tasks;
using Cloudwall.Shared.Net;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>
/// An automated check that tells about problems with the real windows. "--problem-check tell" sends a note with a picture and one without, and then ends the
/// game as a crash would. "--problem-check crash" is for the next start: it sends what happened before. "--problem-check after" looks whether that is over.
/// </summary>
public partial class ProblemCheck(LaunchArgs args, Action<Node> show, Action<string, string, string> join) : WindowCheck(args, "problem")
{
    public ProblemCheck() : this(new LaunchArgs([]), _ => { }, (_, _, _) => { }) { }

    private const string Password = "open sesame";

    protected override Task Run() => Args.Get("problem-check", "") switch { "crash" => Crash(), "after" => After(), _ => Tell() };

    private bool Offered => GetTree().Root.FindChildren("Crash", "", true, false).Any(n => !n.IsQueuedForDeletion());

    private async Task Enter()
    {
        join("Ann", "127.0.0.1", Password);
        for (int i = 0; i < 100 && !Joined; i++)
            await Wait(0.2);
        Is("joined", Joined);
        await Wait(0.5);
    }

    private async Task Answered(string what, string answer)
    {
        var view = Find<ProblemView>("ProblemView");
        for (int i = 0; i < 100 && !view.Answer.Contains(answer); i++)
            await Wait(0.1);
        Is(what, view.Answer.Contains(answer), $"it says \"{view.Answer}\"");
    }

    private async Task Write(string note)
    {
        var text = Find<TextEdit>("ProblemNote");
        text.Text = note;
        text.EmitSignal(TextEdit.SignalName.TextChanged);
        await Wait(0.1);
    }

    private async Task Tell()
    {
        show(new JoinMenu("", (_, _, _) => { }));
        await Wait(0.2);
        Is("nothing is said about a crash", !Offered);
        await Enter();
        GD.PushError($"Something broke with \"{Password}\" at 10.1.2.3 in {System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile)}");
        await Type(Key.Minus);
        await Wait(0.3);
        var view = Find<ProblemView>("ProblemView");
        Is("the key opens the window", view.Visible);
        Is("an empty note can't be sent", Find<Button>("ProblemSend").Disabled);
        Is("a picture is there wherever there is a screen", Windowed, Find<CheckBox>("ProblemPicture").Visible);
        if (!Windowed)
        {
            // Something with many colors, so that it takes several parts
            var made = Image.CreateEmpty(1600, 900, false, Image.Format.Rgb8);
            for (int y = 0; y < 900; y++)
                for (int x = 0; x < 1600; x++)
                    made.SetPixel(x, y, new Color(x % 97 / 97f, y % 61 / 61f, (x ^ y) % 256 / 255f));
            view.Open(made);
        }
        await Write("The tree hangs in the air");
        await Picture("window");
        Press("ProblemSend");
        await Answered("a note with a picture arrives", "arrived");
        await Write("Another one");
        Press("ProblemSend");
        await Answered("not one right after the other", "Wait a minute");
        await Type(Key.Escape);
        Is("Escape closes it", !view.Visible);
        await Type(Key.Escape);
        await Wait(0.1);
        Press("TellProblem");
        await Wait(0.3);
        Is("the menu opens it too", view.Visible && !Find<GameMenu>("GameMenu").Visible);
        Diary.Note("Just before the end");
        GD.Print("[problem] PASS so far, and now it crashes");
        await Wait(0.2);
        // As sudden as a real one, but without a window that asks somebody about it
        System.Diagnostics.Process.GetCurrentProcess().Kill();
    }

    private async Task Crash()
    {
        show(new JoinMenu("", (_, _, _) => { }));
        await Wait(0.2);
        Is("it asks about the crash", Offered);
        Is("and knows what happened", Diary.Crash?.Contains("Just before the end") == true, Diary.Crash ?? "nothing");
        Press("CrashShow");
        await Picture("crash");
        Press("CrashSend");
        await Enter();
        Is("it is not kept", Diary.Crash == null);
        await Wait(1);
    }

    private async Task After()
    {
        show(new JoinMenu("", (_, _, _) => { }));
        await Wait(0.2);
        Is("nothing is asked again", !Offered);
    }
}
