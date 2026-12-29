using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Health and needs, stamina, messages, and the screen fades around dying.</summary>
public partial class Hud : CanvasLayer
{
    private readonly ColorRect _fade = new() { Color = Colors.Transparent, MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Wheel _stamina = new("stamina", 16f, 4f);
    /// <summary>Behind windows.</summary>
    private readonly ColorRect _scrim = new() { Color = new Color(0f, 0f, 0f, 0.55f), MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
    private readonly Sign _message = new() { FontSize = 19, Widest = 820f, Up = true };
    private float _messageTime, _flash;
    private Color _flashColor;

    public Label Status { get; } = new() { Position = new Vector2(16, 12) };
    /// <summary>What a key would do right now.</summary>
    public Sign Prompt { get; } = new() { FontSize = 15, Plate = null, Side = 0f, Widest = 330f, Brief = true };
    /// <summary>Further down than usual, where it doesn't hide what one looks at.</summary>
    public bool PromptLow { set => Prompt.AnchorTop = Prompt.AnchorBottom = value ? 0.66f : 0.56f; }

    /// <summary>How the player's own voice is set.</summary>
    public Label Voice { get; } = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };

    /// <summary>What the player's own power is, and whether it has rested.</summary>
    public Label Gift { get; } = new() { Visible = false };

    /// <summary>What a new player could do next.</summary>
    public Sign Advice { get; } = new() { FontSize = 17, Color = Skin.Sun, Widest = 720f };

    /// <summary>The island someone is on or near.</summary>
    public Label Island { get; } = new() { HorizontalAlignment = HorizontalAlignment.Center };

    /// <summary>What the player has taken on for coins.</summary>
    public Sign Jobs { get; } = new() { FontSize = 16, Color = Skin.Sun, Side = 1f, Widest = 440f };

    private const float Low = 20f;
    private readonly VBoxContainer _meters = new() { Visible = false };
    private readonly Hearts _health = new();
    private readonly Wheel _food = new("food", 16f, 4f), _water = new("water", 16f, 4f), _cold = new("cold", 16f, 4f), _heat = new("heat", 16f, 4f);
    private readonly WarmthDial _warmth = new() { Visible = false };
    private readonly Label _weather = new();
    /// <summary>What the last good meal does.</summary>
    private readonly Label _meal = new();
    private readonly Label _poison = new(), _trouble = new();

    /// <param name="vitals">Null on worlds without needs.</param>
    public void ShowVitals(Vitals? vitals, (float Feels, bool Wet) weather, float clock, bool badAir = false, Trouble trouble = Trouble.None)
    {
        _meters.Visible = _warmth.Visible = vitals != null;
        _warmth.Feels = weather.Feels;
        if (vitals is not { } v)
            return;
        bool exposed = Mathf.Abs(v.Exposure) >= Vitals.Full - 1f;
        _health.Show(v.Health, v.Most, v.Food == 0f || v.Water == 0f || exposed || v.Poison > 0f || v.Health < Low);
        _food.Show(v.Food / Vitals.Full, 1f, new Color(1f, 0.66f, 0.26f), v.Food < Low);
        _water.Show(v.Water / Vitals.Full, 1f, new Color(0.25f, 0.68f, 1f), v.Water < Low);
        (_cold.Visible, _heat.Visible) = (v.Exposure < 0f, v.Exposure > 0f);
        _cold.Show(Mathf.Max(0f, -v.Exposure) / Vitals.Full, 1f, new Color(0.68f, 0.90f, 1f), v.Exposure < -60f);
        _heat.Show(Mathf.Max(0f, v.Exposure) / Vitals.Full, 1f, new Color(1f, 0.42f, 0.16f), v.Exposure > 60f);
        string feels = weather.Feels switch
        {
            < -0.7f => "Freezing", < -Vitals.Pleasant => "Cold", > 0.7f => "Scorching", > Vitals.Pleasant => "Hot", _ => "",
        };
        _meal.Text = v.Effect == Effect.None ? "" : $"{(v.Strength == 3 ? "Very " + v.Effect.ToString().ToLowerInvariant() : v.Strength == 1 ? "Slightly " + v.Effect.ToString().ToLowerInvariant() : v.Effect)}, {(v.EffectFor > 90f ? $"{v.EffectFor / 60f:0} min" : $"{v.EffectFor:0} s")}";
        _poison.Text = badAir ? "This air is poison. Get out of it, or wear a mask" : "Poisoned. A raw herb helps";
        _poison.Visible = v.Poison > 0f;
        _trouble.Text = trouble == Trouble.Sand ? "The sand hurts. Wear a mask, or get behind a wall or rock" : "You are breathing ash. Wear a mask, or get under a roof";
        _trouble.Visible = trouble != Trouble.None;
        _meal.Visible = _meal.Text != "";
        _weather.Text = weather.Wet ? feels == "" ? "Wet" : feels + ", wet" : feels;
        _weather.Visible = _weather.Text != "";
    }

    private readonly ColorRect _dark = new() { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
    private float _blind;

    /// <summary>What someone sees whose eyes were darkened: hardly anything.</summary>
    public void Darken(bool blind, float delta)
    {
        _blind = Mathf.MoveToward(_blind, blind ? 1f : 0f, delta * (blind ? 6f : 1.5f));
        _dark.Visible = _blind > 0f;
        _dark.Color = new Color(0.02f, 0.01f, 0.04f, 0.94f * _blind);
    }

    private readonly PanelContainer _steed = new() { Visible = false };
    private readonly Label _steedName = new(), _lean = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Gauge _steedBreath = new("breath", 200f, 10f), _steedHealth = new("heart", 200f, 10f);

    /// <summary>How whatever someone flies on is doing, and which way to lean while it tries to throw them off.</summary>
    public void ShowSteed(in MoveState me, float clock)
    {
        _steed.Visible = me.Burden == Burden.Flyer && me.Buck == 0;
        _lean.Visible = me.Burden == Burden.Flyer && me.Buck > 0;
        if (me.Burden != Burden.Flyer)
            return;
        var kind = new FlyerKind(me.Flyer);
        if (me.Buck > 0)
        {
            int ago = Locomotion.BuckTicks - me.Buck;
            var lean = kind.LeanAt(ago / Locomotion.BuckTurnTicks);
            _lean.Text = $"{Controls.Say(lean.X < 0f ? "◀  A: lean left" : lean.X > 0f ? "D: lean right  ▶" : lean.Y > 0f ? "▲  W: lean forward" : "▼  S: lean back")}\nHold on to {kind.Name}: {(me.Buck + SimConfig.TickRate - 1) / SimConfig.TickRate} s";
            // Flares up whenever it changes its mind
            _lean.Modulate = ago % Locomotion.BuckTurnTicks < Locomotion.BuckGrace ? new Color(1f, 0.85f, 0.35f) : Colors.White;
            return;
        }
        _steedName.Text = kind.Name;
        float breath = 100f * me.FlyerBreath / kind.Breath;
        _steedBreath.Show(breath / 100f, new Color(0.68f, 0.90f, 1f), breath < 25f);
        _steedHealth.Show(me.FlyerHealth / Vitals.Full, new Color(0.96f, 0.27f, 0.30f), me.FlyerHealth < 30);
    }

    private readonly Sign _tooHeavy = new() { FontSize = 19, Plate = Skin.Plate(new Color(0.62f, 0.10f, 0.08f, 0.85f)), Widest = 720f };
    /// <summary>For how many minutes there was fuel when it was last told, or many.</summary>
    private int _fuelTold = int.MaxValue;

    /// <summary>What someone has to know about the ship they are on: that it sinks, and to whoever steers, that the fuel runs out.</summary>
    public void ShowShip(ShipState? on, bool steers)
    {
        bool sinks = on is { Tied: false } && on.Value.Weight > on.Value.Lift;
        if (!sinks)
            _tooHeavy.Text = "";
        if (on is not { } s)
            return;
        if (sinks)
            _tooHeavy.Text = $"Too heavy: the ship sinks. It weighs {s.Weight} kg, but its balloons only carry {s.Lift} kg. Repair them, throw something off, or land";
        int fuel = !steers || s.Engines == 0 ? int.MaxValue : s.Minutes;
        if (fuel <= 1 && fuel < _fuelTold)
            Say(fuel == 0 ? "No fuel" : "Fuel for 1 more minute", 4f);
        _fuelTold = fuel;
    }

    public override void _Ready()
    {
        // What one rides has its instruments at the lower right, so that the way ahead stays free.
        void Panel(PanelContainer panel, params Control[] parts)
        {
            Skin.Glass(panel, 16f, window: false);
            var box = new VBoxContainer();
            box.AddThemeConstantOverride("separation", 6);
            foreach (var part in parts)
                box.AddChild(part);
            panel.AddChild(box);
            (panel.GrowHorizontal, panel.GrowVertical) = (Control.GrowDirection.Begin, Control.GrowDirection.Begin);
            Place(panel, 1f, 1f, new Rect2(-24, -158, 0, 0));
        }
        Place(_tooHeavy, 0.5f, 0.2f, new Rect2(0, 0, 0, 0));
        Skin.Head(_steedName, 17);
        Panel(_steed, _steedName, _steedBreath, _steedHealth);
        _lean.AddThemeFontOverride("font", Skin.Title);
        _lean.AddThemeFontSizeOverride("font_size", 32);
        Skin.Float(_lean);
        Place(_lean, 0.5f, 0.27f, new Rect2(-400, 0, 800, 90));
        _scrim.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _scrim.Material = Skin.Blur;
        AddChild(_scrim);
        _fade.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_fade);
        _hurt.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _hurt.Material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/vignette.gdshader") };
        AddChild(_hurt);
        Place(_from, 0.5f, 0.5f, new Rect2(0, 0, 0, 0));
        // Long lines wrap instead of running off the screen.
        Status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        (Status.AnchorRight, Status.OffsetRight) = (1f, -16f);
        // Out of the way below, where nobody looks who doesn't want to know
        (Status.AnchorTop, Status.AnchorBottom, Status.OffsetTop, Status.OffsetBottom) = (1f, 1f, -34f, -12f);
        Status.VerticalAlignment = VerticalAlignment.Bottom;
        Status.GrowVertical = Control.GrowDirection.Begin;
        Status.AddThemeFontSizeOverride("font_size", 13);
        Skin.Float(Status);
        Status.Modulate = new Color(1f, 1f, 1f, 0.8f);
        AddChild(Status);
        _dark.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        // Behind all that is written
        AddChild(_dark);
        MoveChild(_dark, 0);
        var needs = new HBoxContainer();
        needs.AddThemeConstantOverride("separation", 8);
        foreach (var part in new Control[] { _food, _water, _stamina, _cold, _heat })
            needs.AddChild(part);
        _meters.AddThemeConstantOverride("separation", 8);
        foreach (var part in new Control[] { _health, needs, Gift, _meal, _weather, _poison, _trouble })
            _meters.AddChild(part);
        Skin.Chip(_trouble, new Color(1f, 0.75f, 0.45f));
        Skin.Chip(_poison, new Color(0.72f, 1f, 0.45f));
        Skin.Chip(Gift, Colors.White);
        Skin.Chip(_meal, Skin.Sun);
        Skin.Chip(_weather, Colors.White);
        Place(_meters, 0f, 0f, new Rect2(26, 22, 300, 140));
        Place(_warmth, 1f, 1f, new Rect2(-100, -150, 76, 76));
        Place(_message, 0.5f, 1f, new Rect2(0, -152, 0, 0));
        Place(_news, 0.5f, 0f, new Rect2(0, 102, 0, 0));
        Place(_blow, 0.5f, 0.3f, new Rect2(0, 0, 0, 0));
        Place(Advice, 0.5f, 0f, new Rect2(0, 54, 0, 0));
        Skin.Head(Island, 22);
        Island.RemoveThemeStyleboxOverride("normal");
        Skin.Float(Island);
        Place(Island, 0.5f, 0f, new Rect2(-500, 18, 1000, 30));
        Skin.Float(Voice);
        Voice.AddThemeFontSizeOverride("font_size", 15);
        Place(Voice, 1f, 1f, new Rect2(-660, -70, 636, 50));
        Place(Jobs, 1f, 0.25f, new Rect2(-20, 0, 0, 0));
        // Beside the player and not over them
        Place(Prompt, 0.5f, 0.56f, new Rect2(96, 0, 0, 0));
    }

    private void Place(Control c, float x, float y, Rect2 at)
    {
        (c.AnchorLeft, c.AnchorRight, c.AnchorTop, c.AnchorBottom) = (x, x, y, y);
        (c.OffsetLeft, c.OffsetTop, c.OffsetRight, c.OffsetBottom) = (at.Position.X, at.Position.Y, at.End.X, at.End.Y);
        AddChild(c);
    }

    private readonly Sign _blow = new() { FontSize = 22, Color = Skin.Sun, Plate = null };
    private float _blowTime;

    /// <summary>How a blow ended. It has a line of its own, so that it never hides anything more important.</summary>
    public void ShowBlow(string text) => (_blow.Text, _blowTime) = (text, 1.2f);

    private readonly Sign _news = new() { Font = Skin.Title, FontSize = 20, Color = Skin.Sun, Widest = 860f };
    private float _newsTime;

    /// <summary>What an admin tells everyone. It has a place of its own and stays for a while.</summary>
    public void Announce(string text)
    {
        (_news.Text, _newsTime) = (text, 15f);
        Diary.Note(text);
    }

    public string News => _newsTime > 0f ? _news.Text : "";

    /// <summary>Whether there is still something to read that <see cref="Say"/> would replace.</summary>
    public bool Speaking => _messageTime > 0f;

    public void Say(string text, float seconds = 5f)
    {
        _message.Text = Controls.Say(text);
        _messageTime = seconds;
        Diary.Note(text);
    }

    /// <summary>Points at whatever just hurt the player.</summary>
    private readonly HurtArc _from = new() { Visible = false };
    private readonly ColorRect _hurt = new() { Color = Colors.Transparent, MouseFilter = Control.MouseFilterEnum.Ignore };
    private float _hurtTime, _hurtAlpha;
    private float? _hurtFrom;

    /// <summary>The edges of the screen turn red for a moment, more so for a heavy blow.</summary>
    /// <param name="from">The direction it came from, as a yaw.</param>
    public void ShowHurt(int amount, float? from)
    {
        (_hurtTime, _hurtFrom) = (1f, from);
        _hurtAlpha = Mathf.Clamp(0.35f + amount / 60f, 0.35f, 0.95f);
    }

    public static string HowTheyWoke(Waking woke) => woke switch
    {
        Waking.Bed => " You wake up in your bed.",
        Waking.BedNotReady => " You used your bed only a moment ago, so you wake up where you first arrived.",
        Waking.NoRoom => " There is no room to stand beside your bed, so you wake up where you first arrived.",
        _ => "",
    };

    /// <summary>What became of the player while they were away. Nothing is said about a quiet night.</summary>
    public void ShowSleep(Sleep sleep, Waking woke)
    {
        string who = string.IsNullOrEmpty(sleep.By) ? "Someone" : sleep.By;
        string says = (sleep.Fate, sleep.Cause) switch
        {
            (SleepFate.Robbed, _) => $"{who} robbed you while you were asleep.",
            (SleepFate.Killed, DeathCause.Slain) => $"{who} killed you while you were asleep.",
            (SleepFate.Killed, DeathCause.Lost) => "The island you slept on drifted away, and you were lost with it.",
            (SleepFate.Killed, DeathCause.Void) => "You fell into the void while you were asleep.",
            (SleepFate.Killed, DeathCause.Fell) => "You fell to your death while you were asleep.",
            (SleepFate.Killed, DeathCause.Crushed) => "You were crushed by a log while you were asleep.",
            (SleepFate.Killed, DeathCause.Poison) => "You left while poisoned, and died of it." + (string.IsNullOrEmpty(sleep.By) ? "" : $" It was {sleep.By}."),
            (SleepFate.Killed, DeathCause.Blast) => "You were blown up while you were asleep.",
            (SleepFate.Killed, _) => "You died while you were asleep.",
            _ => "",
        };
        if (says != "")
            Say(says + (sleep.Fate == SleepFate.Killed ? HowTheyWoke(woke) : ""), 12f);
    }

    public void ShowDeath(DeathCause cause, string by, Waking woke)
    {
        _flash = 1f;
        _flashColor = cause switch
        {
            DeathCause.Drowned => new Color(0.02f, 0.1f, 0.18f),
            DeathCause.Cold => new Color(0.75f, 0.85f, 0.95f),
            DeathCause.Heat or DeathCause.Burnt => new Color(0.5f, 0.18f, 0.05f),
            _ => Colors.Black,
        };
        Say(cause switch
        {
            DeathCause.Void => "You were lost to the void.",
            DeathCause.Drowned => "You drowned.",
            DeathCause.Starved => "You starved.",
            DeathCause.Thirst => "You died of thirst.",
            DeathCause.Cold => "You froze to death.",
            DeathCause.Heat => "You died of the heat.",
            DeathCause.Burnt => by == "" ? "You burned to death." : $"You burned to death in a fire that {by} lit.",
            DeathCause.Slain => by == "" ? "Someone killed you." : $"{by} killed you.",
            DeathCause.Fell => "You fell to your death.",
            DeathCause.Crushed => "You were crushed by a log.",
            DeathCause.Poison => by == "" ? "You died of poison." : $"{by} killed you with poison.",
            DeathCause.Boar => "A boar killed you.",
            DeathCause.Wolf => "Wolves killed you.",
            DeathCause.Bear => "A bear killed you.",
            DeathCause.Scorpion => "A scorpion killed you.",
            DeathCause.Cat => "A cat killed you.",
            DeathCause.Toad => "A giant toad killed you.",
            DeathCause.Lizard => "An ember lizard killed you.",
            DeathCause.Crawler => "Something in the dark killed you.",
            DeathCause.Lightning => "You were struck by lightning.",
            DeathCause.Rock => "A glowing rock hit you.",
            DeathCause.Sand => "You died in the sandstorm.",
            DeathCause.Ash => "You choked on ash.",
            DeathCause.Guard => "The guard of a trader killed you.",
            DeathCause.Bandit => "Bandits killed you.",
            DeathCause.Warrior => "A warrior beat you.",
            DeathCause.Stone => "You turned your back on the stone people.",
            DeathCause.Lost => "You were lost with the island.",
            DeathCause.Blast => "You were blown up.",
            _ => "You died.",
        } + HowTheyWoke(woke), woke == Waking.Start ? 5f : 8f);
    }

    /// <param name="height">The character's height in the world. Far below the clouds, all light fades.</param>
    public void Show(in MoveState state, float height, float delta, float yaw)
    {
        bool tired = state.Has(MoveFlags.Exhausted);
        _stamina.Show(state.Stamina / (float)Locomotion.MaxStamina, state.MostStamina / (float)Locomotion.MaxStamina, tired ? Skin.Bad : Skin.Good, tired);
        _scrim.Modulate = Colors.White with { A = Mathf.MoveToward(_scrim.Modulate.A, Skin.Reading ? 1f : 0f, delta * 6f) };
        // One thing to read at a time
        Advice.Visible = Prompt.Visible = Jobs.Visible = !Skin.Reading;
        _scrim.Visible = _scrim.Modulate.A > 0f;

        _messageTime -= delta;
        if (_messageTime <= 0f)
            _message.Text = "";
        _newsTime -= delta;
        if (_newsTime <= 0f)
            _news.Text = "";
        _blowTime -= delta;
        if (_blowTime <= 0f)
            _blow.Text = "";
        _flash = Mathf.MoveToward(_flash, 0f, delta * 0.5f);
        float dark = Mathf.SmoothStep(-250f, -800f, height);
        _hurtTime = Mathf.MoveToward(_hurtTime, 0f, delta * 1.5f);
        _fade.Color = _flash > 0f ? _flashColor with { A = _flash } : Colors.Black with { A = dark };
        _hurt.Color = new Color(0.85f, 0.04f, 0.08f, _hurtAlpha * _hurtTime);
        _from.Visible = _hurtTime > 0f && _hurtFrom != null;
        if (_hurtFrom is not { } from)
            return;
        // Yaw grows to the left, turns on the screen to the right.
        _from.Rotation = yaw - from;
        _from.Modulate = Colors.White with { A = Mathf.Min(1f, _hurtTime * 1.5f) };
    }
}
