using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Stamina bar, messages, and the screen fades around dying.</summary>
public partial class Hud : CanvasLayer
{
    private readonly ColorRect _fade = new() { Color = Colors.Transparent, MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly ProgressBar _stamina = new() { MaxValue = Locomotion.MaxStamina, ShowPercentage = false };
    private readonly StyleBoxTexture _fill = Skin.Fill();
    private readonly Label _message = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private float _messageTime, _flash;
    private Color _flashColor;

    public Label Status { get; } = new() { Position = new Vector2(16, 12) };
    /// <summary>What a key would do right now.</summary>
    public Label Prompt { get; } = new() { HorizontalAlignment = HorizontalAlignment.Center };
    /// <summary>Further down than usual, where it doesn't hide what one looks at.</summary>
    public bool PromptLow { set => Prompt.AnchorTop = Prompt.AnchorBottom = value ? 0.74f : 0.6f; }

    /// <summary>How the player's own voice is set.</summary>
    public Label Voice { get; } = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };

    /// <summary>What the player's own power is, and whether it has rested.</summary>
    public Label Gift { get; } = new() { Visible = false };

    /// <summary>What a new player could do next.</summary>
    public Label Advice { get; } = new() { HorizontalAlignment = HorizontalAlignment.Center };

    /// <summary>The island someone is on or near.</summary>
    public Label Island { get; } = new() { HorizontalAlignment = HorizontalAlignment.Center };

    /// <summary>What the player has taken on for coins.</summary>
    public Label Jobs { get; } = new() { HorizontalAlignment = HorizontalAlignment.Right };

    /// <summary>Someone's health and needs, from full to empty.</summary>
    private sealed partial class Meter : HBoxContainer
    {
        private readonly ProgressBar _bar = new() { MaxValue = Vitals.Full, ShowPercentage = false, CustomMinimumSize = new Vector2(180, 14), SizeFlagsVertical = SizeFlags.ShrinkCenter };
        private readonly StyleBoxTexture _fill = Skin.Fill();
        private readonly Label _label = new() { CustomMinimumSize = new Vector2(76, 0) };

        public Meter() : this("") { }

        public Meter(string name)
        {
            _bar.AddThemeStyleboxOverride("fill", _fill);
            _label.Text = name;
            AddChild(_label);
            AddChild(_bar);
        }

        /// <param name="most">More than usual makes the bar longer.</param>
        public void Show(float value, Color color, bool warn, float clock, float most = Vitals.Full)
        {
            _bar.MaxValue = most;
            _bar.CustomMinimumSize = new Vector2(180f * most / Vitals.Full, 14);
            _bar.Value = value;
            _fill.ModulateColor = color;
            // Pulses while something needs attention.
            Modulate = warn ? new Color(1f, 1f, 1f, 0.65f + 0.35f * Mathf.Sin(clock * 5f)) : Colors.White;
        }

        public string Title { set => _label.Text = value; }
    }

    private const float Low = 20f;
    private readonly VBoxContainer _meters = new() { Visible = false };
    private readonly Meter _health = new("Health"), _food = new("Food"), _water = new("Water"), _exposure = new();
    private readonly Label _weather = new();
    /// <summary>What the last good meal does.</summary>
    private readonly Label _meal = new();
    private readonly Label _poison = new(), _trouble = new();

    /// <param name="vitals">Null on worlds without needs.</param>
    public void ShowVitals(Vitals? vitals, (float Feels, bool Wet) weather, float clock, bool badAir = false, Trouble trouble = Trouble.None)
    {
        _meters.Visible = vitals != null;
        if (vitals is not { } v)
            return;
        bool exposed = Mathf.Abs(v.Exposure) >= Vitals.Full - 1f;
        _health.Show(v.Health, new Color(0.85f, 0.28f, 0.25f), v.Food == 0f || v.Water == 0f || exposed || v.Poison > 0f, clock, v.Most);
        _food.Show(v.Food, new Color(0.86f, 0.62f, 0.25f), v.Food < Low, clock);
        _water.Show(v.Water, new Color(0.3f, 0.6f, 0.9f), v.Water < Low, clock);
        _exposure.Visible = v.Exposure != 0f;
        _exposure.Title = v.Exposure < 0f ? "Cold" : "Heat";
        _exposure.Show(Mathf.Abs(v.Exposure), v.Exposure < 0f ? new Color(0.62f, 0.85f, 1f) : new Color(1f, 0.5f, 0.15f), Mathf.Abs(v.Exposure) > 60f, clock);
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
    }

    private readonly VBoxContainer _steed = new() { Visible = false };
    private readonly Label _steedName = new(), _lean = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Meter _steedBreath = new("Breath"), _steedHealth = new("Health");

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
        _steedBreath.Show(breath, new Color(0.75f, 0.85f, 0.95f), breath < 25f, clock);
        _steedHealth.Show(me.FlyerHealth, new Color(0.85f, 0.28f, 0.25f), me.FlyerHealth < 30, clock);
    }

    private readonly VBoxContainer _ship = new() { Visible = false };
    private readonly Label _shipSpeed = new(), _shipDrive = new(), _shipKeys = new() { Modulate = new Color(1f, 1f, 1f, 0.7f) };
    private readonly Label _tooHeavy = new() { HorizontalAlignment = HorizontalAlignment.Center, Visible = false };
    private readonly Meter _throttle = new("Throttle"), _load = new("Weight");

    /// <summary>How the ship is doing that someone is on. Only whoever steers sees all of it.</summary>
    /// <param name="speed">In meters per second, ahead and up.</param>
    public void ShowShip(ShipState? on, bool steers, float ahead, float up, float clock)
    {
        _ship.Visible = on != null && steers;
        _tooHeavy.Visible = on is { Tied: false } && on.Value.Weight > on.Value.Lift;
        if (on is not { } s)
            return;
        _tooHeavy.Text = $"Too heavy: the ship sinks. It weighs {s.Weight} kg, but its balloons only carry {s.Lift} kg. Repair them, throw something off, or land";
        if (!steers)
            return;
        _shipSpeed.Text = s.Moored ? "Moored. Here it is as safe as your base" : s.Tied ? "Tied up. Away from a mooring post in your base, anyone can take it" : $"{ahead * 3.6f:0} km/h{(s.Throttle < 0 ? ", backwards" : "")}{(up > 0.2f ? ", rising" : up < -0.2f ? ", sinking" : "")}";
        _throttle.Show(Mathf.Abs(s.Throttle), s.Throttle < 0 ? new Color(0.85f, 0.55f, 0.3f) : new Color(0.45f, 0.75f, 0.9f), false, clock);
        bool full = s.Weight * 1.05f > s.Lift;
        _load.Show(s.Lift == 0 ? 100f : Mathf.Min(100f, 100f * s.Weight / s.Lift), full ? new Color(0.85f, 0.28f, 0.25f) : new Color(0.7f, 0.65f, 0.5f), full, clock);
        string engines = s.Engines == 0 ? "" : s.Minutes == 0 ? "The engines have no fuel. " : $"Fuel for {s.Minutes} min. ";
        if (s.Engines == 1)
            engines = engines.Replace("engines have", "engine has");
        else if (s.Burning > 0 && s.Burning < s.Engines)
            engines = $"Only {s.Burning} of {s.Engines} engines {(s.Burning == 1 ? "has" : "have")} fuel, for {s.Minutes} min. ";
        _shipDrive.Text = $"{s.Weight} of {s.Lift} kg. {engines}{(s.Throttle > 0 && s.Wind > 0 ? $"The sails catch {s.Wind}% of the wind" : "")}";
        _shipKeys.Text = Controls.Say("W and S: throttle, A and D: turn, Space and Ctrl: up and down");
    }

    public override void _Ready()
    {
        foreach (var part in new Control[] { _shipSpeed, _throttle, _load, _shipDrive, _shipKeys })
            _ship.AddChild(part);
        Place(_ship, 0.5f, 1f, new Rect2(-240, -270, 480, 130));
        _tooHeavy.AddThemeFontSizeOverride("font_size", 20);
        _tooHeavy.AddThemeColorOverride("font_color", new Color(1f, 0.6f, 0.4f));
        Place(_tooHeavy, 0.5f, 0.2f, new Rect2(-400, 0, 800, 30));
        foreach (var part in new Control[] { _steedName, _steedBreath, _steedHealth })
            _steed.AddChild(part);
        Place(_steed, 0.5f, 1f, new Rect2(-135, -210, 270, 84));
        _lean.AddThemeFontSizeOverride("font_size", 34);
        _lean.AddThemeConstantOverride("outline_size", 8);
        _lean.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.6f));
        Place(_lean, 0.5f, 0.36f, new Rect2(-400, 0, 800, 90));
        _fade.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_fade);
        _from.AddThemeFontOverride("font", Skin.Title);
        _from.AddThemeFontSizeOverride("font_size", 44);
        _from.AddThemeColorOverride("font_color", new Color(1f, 0.25f, 0.2f));
        AddChild(_from);
        // Long lines wrap instead of running off the screen.
        Status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        (Status.AnchorRight, Status.OffsetRight) = (1f, -16f);
        Status.AddThemeFontSizeOverride("font_size", 13);
        Status.Modulate = new Color(1f, 1f, 1f, 0.7f);
        AddChild(Status);
        foreach (var part in new Control[] { _trouble, _poison, Gift, _meal, _weather, _exposure, _health, _food, _water })
            _meters.AddChild(part);
        _trouble.AddThemeColorOverride("font_color", new Color(1f, 0.75f, 0.45f));
        _poison.AddThemeColorOverride("font_color", new Color(0.6f, 0.9f, 0.35f));
        _meal.AddThemeColorOverride("font_color", new Color(1f, 0.85f, 0.5f));
        _meters.GrowVertical = Control.GrowDirection.Begin;
        _meters.Alignment = BoxContainer.AlignmentMode.End;
        Place(_meters, 0f, 1f, new Rect2(20, -160, 270, 140));
        _stamina.AddThemeStyleboxOverride("fill", _fill);
        Place(_stamina, 0.5f, 1f, new Rect2(-140, -112, 280, 14));
        _message.AddThemeFontOverride("font", Skin.Title);
        _message.AddThemeFontSizeOverride("font_size", 23);
        _message.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        Place(_message, 0.5f, 0.72f, new Rect2(-500, 0, 1000, 40));
        Skin.Head(_news, 24);
        _news.AddThemeColorOverride("font_color", new Color(1f, 0.85f, 0.4f));
        Place(_news, 0.5f, 0f, new Rect2(-450, 92, 900, 70));
        _blow.AddThemeFontSizeOverride("font_size", 24);
        _blow.AddThemeColorOverride("font_color", new Color(1f, 0.92f, 0.65f));
        Place(_blow, 0.5f, 0.3f, new Rect2(-400, 0, 800, 36));
        Advice.AddThemeFontSizeOverride("font_size", 18);
        Advice.AddThemeColorOverride("font_color", new Color(1f, 0.92f, 0.65f));
        Place(Advice, 0.5f, 0f, new Rect2(-700, 56, 1400, 30));
        Skin.Head(Island, 20);
        Place(Island, 0.5f, 0f, new Rect2(-500, 22, 1000, 30));
        Place(Voice, 1f, 1f, new Rect2(-640, -70, 620, 50));
        Jobs.AddThemeColorOverride("font_color", new Color(1f, 0.92f, 0.65f));
        Jobs.AddThemeConstantOverride("outline_size", 6);
        Jobs.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.6f));
        Place(Jobs, 1f, 0.25f, new Rect2(-520, 0, 500, 120));
        Prompt.AddThemeFontSizeOverride("font_size", 20);
        Place(Prompt, 0.5f, 0.6f, new Rect2(-400, 0, 800, 30));
    }

    private void Place(Control c, float x, float y, Rect2 at)
    {
        (c.AnchorLeft, c.AnchorRight, c.AnchorTop, c.AnchorBottom) = (x, x, y, y);
        (c.OffsetLeft, c.OffsetTop, c.OffsetRight, c.OffsetBottom) = (at.Position.X, at.Position.Y, at.End.X, at.End.Y);
        AddChild(c);
    }

    private readonly Label _blow = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private float _blowTime;

    /// <summary>How a blow ended. It has a line of its own, so that it never hides anything more important.</summary>
    public void ShowBlow(string text) => (_blow.Text, _blowTime) = (text, 1.2f);

    private readonly Label _news = new() { HorizontalAlignment = HorizontalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.WordSmart };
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
    private readonly Label _from = new() { Text = "▲", HorizontalAlignment = HorizontalAlignment.Center, Visible = false };
    private float _hurtTime, _hurtAlpha;
    private float? _hurtFrom;

    /// <summary>The screen turns red for a moment, more so for a heavy blow.</summary>
    /// <param name="from">The direction it came from, as a yaw.</param>
    public void ShowHurt(int amount, float? from)
    {
        (_hurtTime, _hurtFrom) = (1f, from);
        _hurtAlpha = Mathf.Clamp(0.15f + amount / 100f, 0.15f, 0.6f);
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
            DeathCause.Lost => "You were lost with the island.",
            DeathCause.Blast => "You were blown up.",
            _ => "You died.",
        } + HowTheyWoke(woke), woke == Waking.Start ? 5f : 8f);
    }

    /// <param name="height">The character's height in the world. Far below the clouds, all light fades.</param>
    public void Show(in MoveState state, float height, float delta, float yaw)
    {
        _stamina.MaxValue = state.MostStamina;
        _stamina.Value = state.Stamina;
        _stamina.Visible = state.Stamina < state.MostStamina;
        _fill.ModulateColor = state.Has(MoveFlags.Exhausted) ? new Color(0.85f, 0.25f, 0.2f) : new Color(0.45f, 0.8f, 0.3f);

        _messageTime -= delta;
        _message.Visible = _messageTime > 0f;
        _newsTime -= delta;
        _news.Visible = _newsTime > 0f;
        _blowTime -= delta;
        _blow.Visible = _blowTime > 0f;
        _flash = Mathf.MoveToward(_flash, 0f, delta * 0.5f);
        float dark = Mathf.SmoothStep(-250f, -800f, height);
        _hurtTime = Mathf.MoveToward(_hurtTime, 0f, delta * 1.5f);
        _fade.Color = _flash > 0f ? _flashColor with { A = _flash } : _hurtTime > 0f ? new Color(0.6f, 0.02f, 0.02f, _hurtAlpha * _hurtTime) : Colors.Black with { A = dark };
        _from.Visible = _hurtTime > 0f && _hurtFrom != null;
        if (_hurtFrom is not { } from)
            return;
        // Yaw grows to the left, turns on the screen to the right.
        _from.PivotOffset = _from.Size / 2f;
        _from.Rotation = yaw - from;
        _from.Position = GetViewport().GetVisibleRect().Size / 2f - _from.Size / 2f + Vector2.Up.Rotated(_from.Rotation) * 150f;
        _from.Modulate = Colors.White with { A = Mathf.Min(1f, _hurtTime * 1.5f) };
    }
}
