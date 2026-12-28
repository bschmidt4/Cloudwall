using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Art;
using Cloudwall.Game.World;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>
/// What luck looks and sounds like: a card that is drawn, a music box that plays, and what came of it in words. Dice, coins and jars
/// are real things that fall, which <see cref="ObjectField"/> draws.
/// </summary>
/// <param name="say">Tells the player something, for so many seconds.</param>
public partial class LuckField(ClientSession session, ChargeField effects, Action<string, float> say) : Node3D
{
    private sealed class Scene(LuckInfo info, Node3D view, double begun)
    {
        public readonly LuckInfo Info = info;
        public readonly Node3D View = view;
        public readonly double Begun = begun;
        public double Ends = begun + info.Seconds;
        /// <summary>The card.</summary>
        public Node3D? Part;
        public double NextNote;
    }

    /// <summary>Whoever is further away than this doesn't read what others rolled.</summary>
    private const float Reads = 25f;
    private const float CardSeconds = 3.2f;
    private readonly List<Scene> _scenes = [];
    private double _time, _tick;

    public LuckField() : this(null!, null!, null!) { }

    /// <summary>All that was seen. For tests.</summary>
    public List<LuckInfo> Seen { get; } = [];
    public int Count => _scenes.Count;

    public override void _Ready()
    {
        session.LuckSeen += OnSeen;
        session.LuckRests += OnRests;
    }

    public override void _ExitTree()
    {
        session.LuckSeen -= OnSeen;
        session.LuckRests -= OnRests;
    }

    // --- Before it is used ------------------------------------------------------------------------

    private Find InHand => session.Predicted.Burden == Burden.None && session.InHand is { Family: FindSort.Luck, Toy: false, Find: { Made: true } find } ? find : default;

    /// <summary>Uses what is in hand. Returns whether it is anything of that kind.</summary>
    public bool Click()
    {
        if (!InHand.Made)
            return false;
        session.TryLuck(session.Hand);
        return true;
    }

    public string Prompt => InHand.Made && _scenes.Count == 0 ? "Click: " + Does(InHand) : "";

    private static string Does(in Find find) => find.Form switch
    {
        BladeForm.Dice => "roll the dice", BladeForm.TwoFates => "flip the coin", BladeForm.Deck => "draw a card", BladeForm.MusicBox => "wind it up and put it down", _ => "throw the jar",
    };

    /// <summary>What there is to know about one that lies in a pack.</summary>
    public static string About(ItemStack stack, LuckRules rules)
    {
        var find = stack.Find;
        string rests = $"Its luck needs {Time(rules.RestOf(find.Form))} to come back";
        switch (find.Form)
        {
            case BladeForm.Dice:
                return $"Click to roll them.\n{string.Join("\n", Enumerable.Range(2, 11).Select(n => $"{n}: {Luck.Tell(Luck.OfThrow(find, n))}"))}\n{rests}";
            case BladeForm.TwoFates:
                return $"Click to flip it in a fight. The sun brings you {Luck.Tell(Luck.OfCoin(find))}. The moon brings your enemy the same, or heals the animal you fight. If there is nobody, it takes it out on you. {rests}";
            case BladeForm.Deck:
                var cards = Luck.OfDeck(find);
                var left = Luck.CardsLeft(find, stack.Wear);
                return $"Click to draw a card. {left.Count} of {cards.Length} {(left.Count == 1 ? "is" : "are")} left, and each works once: {string.Join(", ", left.Select(i => cards[i]).OrderByDescending(Luck.ToneOf).Select(Luck.Tell))}";
            case BladeForm.MusicBox:
                return $"Click to wind it up and put it down. For {rules.BoxSeconds:0} seconds, {Luck.Tell(Luck.OfBox(find))} who hears it up to {rules.BoxReach:0} m away, also you. {rests}".Replace("everyone runs faster who hears it", "everyone who hears it runs faster");
            default:
                return "Click to throw it, and it breaks. A storm may come out, or scorpions, or gold, or a friend. Nobody can tell beforehand";
        }
    }

    private static string Time(float seconds) => seconds < 90f ? $"{seconds:0} seconds" : $"{Mathf.CeilToInt(seconds / 60f)} minutes";

    private void OnRests(int seconds)
    {
        Sounds.Flat("ui-no");
        say(seconds == 0 ? "Nobody tempts luck where everyone arrives." : $"Its luck needs another {Time(seconds)} to come back.", 3f);
    }

    // --- News -------------------------------------------------------------------------------------

    private Placed On(in LuckInfo info) => session.Frames.At(info.Frame, _tick);

    private void OnSeen(LuckInfo info)
    {
        Seen.Add(info);
        if (!session.Frames.Has(info.Frame))
            return;
        Vector3 at = On(info).ToWorld(info.At).ToGodot();
        switch (info.Find.Form)
        {
            case BladeForm.MusicBox:
                var view = new Node3D { Position = at };
                var scene = new Scene(info, view, _time);
                view.AddChild(new MeshInstance3D { Mesh = Trinkets.Box(info.Find, open: true), Position = new Vector3(0, 0.135f, 0), Scale = Vector3.One * 1.5f });
                view.AddChild(new OmniLight3D { Position = new Vector3(0, 0.6f, 0), LightColor = Blades.ColorOf(info.Find.TrimColor), OmniRange = 4f, LightEnergy = 1.2f });
                view.AddChild(new AudioStreamPlayer3D { Stream = TuneOf(info.Find), UnitSize = 7f, MaxDistance = 45f, Autoplay = true, Bus = Sounds.World });
                Sounds.At("put-down", at);
                if (Near(at))
                    say($"A music box plays, and {Luck.Tell(Luck.OfBox(info.Find))}.", 4f);
                AddChild(view);
                _scenes.Add(scene);
                break;
            case BladeForm.Deck:
                view = new Node3D { Position = at };
                scene = new Scene(info, view, _time) { Ends = _time + CardSeconds, Part = new Node3D() };
                view.AddChild(scene.Part);
                scene.Part.AddChild(new MeshInstance3D { Mesh = Trinkets.Card(info.Find, info.Fate, 0.62f) });
                scene.Part.AddChild(new Label3D { Text = Trinkets.Short(info.Fate), Position = new Vector3(0, -0.2f, 0.012f), PixelSize = 0.0018f, FontSize = 64, OutlineSize = 0, Modulate = new Color(0.16f, 0.1f, 0.12f) });
                AddChild(view);
                _scenes.Add(scene);
                Sounds.At("page", at + Vector3.Up);
                Tell(info, at);
                break;
            default:
                Tell(info, at);
                break;
        }
    }

    private bool Near(Vector3 at) => at.DistanceTo(session.Here.ToGodot()) < Reads;

    /// <summary>What came of it, to be seen, heard and read.</summary>
    private void Tell(in LuckInfo info, Vector3 at)
    {
        bool mine = info.By == session.LocalId;
        string who = mine ? "You" : session.Entities.GetValueOrDefault(info.By) is { Name: { Length: > 0 } name } ? name : "Someone";
        if (Near(at) || mine)
            say(info.Find.Form switch
            {
                BladeForm.Dice when info.Roll == byte.MaxValue => $"{(mine ? "Your" : "Their")} dice are gone over the edge. They will find their way back.",
                BladeForm.TwoFates or BladeForm.Jar when info.Roll == byte.MaxValue => "It is gone over the edge, and nothing comes of it.",
                BladeForm.Dice => $"{who} rolled {(info.Roll is 8 or 11 ? "an" : "a")} {info.Roll}, and it brings {Luck.Tell(info.Fate)}.",
                BladeForm.TwoFates => info.Roll == 1 ? $"The sun is up: {Luck.Tell(info.Fate)} for {(mine ? "you" : who == "Someone" ? "whoever flipped it" : who)}." : $"The moon is up. {(mine ? "Your enemy gets what you hoped for, or you feel it" : "It is on the other side now")}.",
                BladeForm.Deck => $"{who} drew a card: {Luck.Tell(info.Fate)}.",
                _ => $"The jar breaks, and out comes {(info.Fate == Fate.Bolt ? "a storm" : Luck.Tell(info.Fate))}.",
            }, 5f);
        if (info.Roll == byte.MaxValue)
            return;
        var tone = info.Find.Form == BladeForm.TwoFates && info.Roll == 0 ? Tone.Bad : Luck.ToneOf(info.Fate);
        var color = Trinkets.ColorOf(info.Fate);
        Sounds.At(tone switch { Tone.Best => "puzzle-solved", Tone.Good => "spell-heal", Tone.Odd => "spell-jump", Tone.Bad => "ward-breaks", _ => "thunder-far" }, at + Vector3.Up);
        effects.Burst(at + new Vector3(0, 0.4f, 0), tone is Tone.Best or Tone.Worst ? 90 : 45, 1.1, 1.5f, tone == Tone.Best ? 6f : 4f, -5f, ChargeField.Glowing(0.05f, color));
        if (info.Find.Form == BladeForm.Jar)
        {
            Sounds.At("pot-drop", at, 4f, 1.4f);
            effects.Burst(at + new Vector3(0, 0.2f, 0), 40, 1.2, 1.5f, 5f, -14f, new BoxMesh { Size = new Vector3(0.07f, 0.015f, 0.05f), Material = Blades.Metal(info.Find.WrapColor, 0.3f) });
        }
        if (info.Fate == Fate.Fog)
            Cloud(info.Find.Form == BladeForm.Jar ? at : at with { Y = at.Y - 0.2f });
        if (info.Fate == Fate.Flames)
            effects.Burst(at + new Vector3(0, 0.2f, 0), 60, 0.8, 2f, 5f, 2f, ChargeField.Flames(0.8f), Vector3.Up, 80f);
    }

    /// <summary>Thick enough that nobody sees who is in it.</summary>
    private void Cloud(Vector3 at)
    {
        var fog = new CpuParticles3D
        {
            Position = at + new Vector3(0, 1f, 0), Amount = 90, Lifetime = 7, OneShot = true, Explosiveness = 0.55f, Direction = Vector3.Up, Spread = 180f, InitialVelocityMin = 0.1f, InitialVelocityMax = 0.5f, Gravity = Vector3.Zero,
            EmissionShape = CpuParticles3D.EmissionShapeEnum.Sphere, EmissionSphereRadius = 5f, ScaleAmountMin = 0.7f, ScaleAmountMax = 1.4f, Mesh = ChargeField.Smoke(1.7f),
        };
        AddChild(fog);
        fog.Finished += fog.QueueFree;
    }

    // --- Tunes ------------------------------------------------------------------------------------

    private static readonly Dictionary<Find, AudioStreamWav> Tunes = [];
    private const float Beat = 0.26f;
    /// <summary>In half tones. Which ones a tune is made of goes by what it does.</summary>
    private static int[] TonesOf(Tune tune) => tune switch
    {
        Tune.Hop => [0, 4, 7, 9, 12, 16], Tune.Haste => [0, 2, 4, 7, 9, 12], Tune.Mend => [0, 4, 7, 11, 12, 14], Tune.Weary => [0, 3, 5, 7, 10, 12], Tune.Drift => [0, 2, 6, 8, 12, 14], _ => [0, 3, 7, 8, 12, 15],
    };

    /// <summary>Every box has a tune of its own, plucked on thin tongues of steel.</summary>
    private static AudioStreamWav TuneOf(in Find box)
    {
        if (Tunes.TryGetValue(box, out var known))
            return known;
        if (Tunes.Count > 20)
            Tunes.Clear();
        const int beats = 32;
        var dice = new Shared.World.Dice((uint)(box.First * 8191 + box.Second * 131 + box.Length * 7 + box.Width));
        int[] scale = TonesOf(Luck.OfBox(box));
        var notes = new float[beats];
        int step = 2;
        for (int i = 0; i < beats; i++)
        {
            step = Math.Clamp(step + dice.Next(5) - 2, 0, scale.Length - 1);
            // The second half begins like the first.
            notes[i] = i is >= 16 and < 24 ? notes[i - 16] : i % 4 == 0 || dice.Next(3) > 0 ? 523f * MathF.Pow(2f, scale[i == beats - 1 ? 0 : step] / 12f) : 0f;
        }
        return Tunes[box] = ChargeField.Sound(beats * Beat, true, t =>
        {
            float all = 0f;
            int now = (int)(t / Beat);
            // Each note rings on into the next few, also from the end into the beginning.
            for (int back = 0; back < 5; back++)
                if (notes[(now - back + beats) % beats] is > 0f and var pitch)
                {
                    float since = t - (now - back) * Beat, soft = MathF.Exp(-since * 3.6f);
                    all += soft * (0.2f * MathF.Sin(MathF.Tau * pitch * since) + 0.07f * MathF.Sin(MathF.Tau * pitch * 3.01f * since) * MathF.Exp(-since * 9f));
                    if ((now - back + beats) % 8 == 0)
                        all += soft * 0.12f * MathF.Sin(MathF.Tau * pitch * 0.5f * since);
                }
            return all;
        });
    }

    // --- Every frame ------------------------------------------------------------------------------

    /// <param name="now">The moment that islands are drawn at.</param>
    public void Draw(double now, double delta)
    {
        (_time, _tick) = (_time + delta, now);
        for (int i = _scenes.Count - 1; i >= 0; i--)
        {
            var s = _scenes[i];
            if (_time > s.Ends || !session.Frames.Has(s.Info.Frame))
            {
                s.View.QueueFree();
                _scenes.RemoveAt(i);
                continue;
            }
            var on = On(s.Info);
            float yaw = on.FacingOut(s.Info.Yaw), passed = (float)(_time - s.Begun);
            Vector3 at = on.ToWorld(s.Info.At).ToGodot();
            (s.View.Position, s.View.Rotation) = (at, new Vector3(0, yaw, 0));
            switch (s.Info.Find.Form)
            {
                case BladeForm.Deck:
                    // Out of the hand, turned around once, and then up and away
                    float rise = Mathf.Min(1f, passed * 2.5f), gone = Mathf.Clamp((passed - CardSeconds + 0.4f) / 0.4f, 0f, 1f), flip = Mathf.Min(1f, passed / 0.7f);
                    s.Part!.Position = new Vector3(0.75f, 0.9f + 0.6f * rise + 0.5f * gone + 0.03f * Mathf.Sin(passed * 3f), -1.05f);
                    s.Part.Rotation = new Vector3(0, Mathf.Pi * (1f - flip) * (2f - flip), 0);
                    s.Part.Scale = Vector3.One * Mathf.Max(0.01f, rise * (1f - gone));
                    break;
                case BladeForm.MusicBox when _time >= s.NextNote:
                    s.NextNote = _time + Beat * 2f;
                    effects.Burst(at + new Vector3(0, 0.5f, 0), 2, 1.6, 0.6f, 1.3f, 0.4f, ChargeField.Glowing(0.06f, Blades.ColorOf(s.Info.Find.TrimColor)), Vector3.Up, 45f);
                    break;
            }
        }
    }
}
