using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector2 = System.Numerics.Vector2;

namespace Cloudwall.Game.Client;

/// <summary>
/// What a trader has, looks for and pays others to do, beside the pack. Rows are kept and updated, so that a click is never lost.
/// Selling happens in the pack.
/// </summary>
public partial class TradeView(ClientSession session) : PanelContainer
{
    private static readonly Color Pale = new(1, 1, 1, 0.75f);
    /// <summary>How many of something the second button buys, if there are as many.</summary>
    private const int Many = 10;
    /// <summary>Traders move on, so what one says about another is soon old.</summary>
    private const double HeardSeconds = 600;

    /// <summary>A line with up to two buttons, and what those do at the moment.</summary>
    private sealed class Row
    {
        public readonly HBoxContainer Box = new();
        public readonly ItemPicture Picture = new() { CustomMinimumSize = new Vector2(32, 32), SizeFlagsVertical = SizeFlags.ShrinkCenter };
        public readonly Label Text = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill, AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsVertical = SizeFlags.ShrinkCenter };
        public readonly Button First = new() { FocusMode = FocusModeEnum.None }, Second = new() { FocusMode = FocusModeEnum.None };
        public Action? OnFirst, OnSecond;

        public Row()
        {
            Box.AddThemeConstantOverride("separation", 8);
            foreach (var part in new Control[] { Picture, Text, First, Second })
                Box.AddChild(part);
            First.Pressed += () => OnFirst?.Invoke();
            Second.Pressed += () => OnSecond?.Invoke();
        }
    }

    private readonly Label _title = new(), _purse = new(), _says = new(), _wants = new(), _next = new();
    private readonly Label _offersTitle = new() { Text = "They pay for" }, _ownTitle = new() { Text = "What you have taken on. Any trader pays for it" };
    private readonly VBoxContainer _goods = new(), _offers = new(), _own = new();
    private readonly List<Row> _goodsRows = [], _offerRows = [], _ownRows = [];
    /// <summary>The job to give up, until that is confirmed with a second click.</summary>
    private Job? _sure;
    /// <summary>The trader whose words are shown.</summary>
    private uint? _with;
    private (NVector2 At, double When)? _heard;
    private double _clock;

    public TradeView() : this(null!) { }

    public override void _Ready()
    {
        Skin.Glass(this);
        CustomMinimumSize = new Vector2(500, 0);
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 8);
        AddChild(box);
        _title.Text = "A wandering trader";
        Skin.Head(_title, 19);
        _says.AddThemeColorOverride("font_color", new Color(1f, 0.92f, 0.65f));
        var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(0, 290), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        _goods.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(_goods);
        foreach (var text in new[] { _purse, _says, _wants, _next })
            text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        foreach (var text in new[] { _wants, _next })
            text.AddThemeColorOverride("font_color", Pale);
        foreach (var title in new[] { _offersTitle, _ownTitle })
            Skin.Head(title, 15);
        foreach (var child in new Control[] { _title, _purse, _says, scroll, _wants, _offersTitle, _offers, _ownTitle, _own, _next })
            box.AddChild(child);
        Visible = false;
        session.WaresChanged += OnWares;
        session.PackChanged += Refresh;
        session.JobsChanged += Refresh;
        session.Dealt += OnDealt;
    }

    public override void _ExitTree()
    {
        session.WaresChanged -= OnWares;
        session.PackChanged -= Refresh;
        session.JobsChanged -= Refresh;
        session.Dealt -= OnDealt;
    }

    public override void _Process(double delta) => _clock += delta;

    private void OnWares()
    {
        if (session.Wares is { Next: { } next })
            _heard = (new NVector2(session.Here.X, session.Here.Z) + next, _clock);
        // Nor does what an earlier one said count for the next.
        if (session.Wares?.Trader != _with)
            (_says.Text, _sure, _with) = ("", null, session.Wares?.Trader);
        Refresh();
    }

    private void OnDealt(TradeResult result, int coins) => _says.Text = Says(result, coins, session.Data);

    public static string Says(TradeResult result, int coins, GameData data) => result switch
    {
        TradeResult.Bought => $"You paid {Coins(coins)}.",
        TradeResult.Sold => $"You got {Coins(coins)}.",
        TradeResult.TookJob => "It's a deal.",
        TradeResult.Paid => $"Well done. You got {Coins(coins)}.",
        TradeResult.GaveUp => "You gave that up.",
        TradeResult.TooFewCoins => $"That costs {Coins(coins)}. You don't have that many.",
        TradeResult.NoRoom => "There is no room for it in your pack.",
        TradeResult.PurseEmpty => "The trader doesn't have that many coins.",
        TradeResult.Worthless => "The trader won't give even one coin for that.",
        TradeResult.TooManyJobs => $"You can take on {coins} things at once. Finish one or give it up first.",
        TradeResult.NotDone => "That isn't done yet.",
        TradeResult.Gone => "That is no longer there.",
        TradeResult.Grudge => "The trader has heard what you did to one of them, and won't deal with you for a while.",
        TradeResult.NotHere => "Traders don't deal this close to where people arrive. Wait until they have walked on.",
        TradeResult.Scared => "The trader is too scared to talk.",
        TradeResult.Beneath => "They look right past you. Someone like you is beneath them.",
        TradeResult.Thanks => $"The people here thank you for your help, and give you {Coins(coins)}.",
        TradeResult.Gift => $"A present for a guest: {(coins < data.Items.Count ? data.Items[coins].Name.ToLowerInvariant() : "something")}.",
        TradeResult.Robbed => $"Someone took {Coins(coins)} out of your pocket and runs!",
        TradeResult.GotBack => $"You have your {Coins(coins)} back.",
        TradeResult.Tagged => "You're it! Catch one of them.",
        TradeResult.Caught => "Got one! Now run.",
        TradeResult.HideBegins => coins == 1 ? "Someone hides from you. Find them." : $"{coins} of them hide from you. Find them all.",
        TradeResult.Found => coins == 1 ? "Found one! There is one more." : $"Found one! {coins} more to go.",
        TradeResult.FoundAll => "You found all of them!",
        TradeResult.RaceBegins => $"A race to the one who waves! It begins in {coins} seconds. Stay here until then.",
        TradeResult.TooEarly => "Too early. Come back to the start to try again.",
        TradeResult.RaceWon => "You won the race!",
        TradeResult.RaceLost => "They were faster. Go back to the start for another race.",
        TradeResult.SeenMoving => "They saw you move. Go back and begin again.",
        TradeResult.CreptUp => "You did it! Nobody saw you coming.",
        TradeResult.Revered => "They kneel before you, as if you came from the sky.",
        TradeResult.Listened => "That was a good story, and they are glad you listened.",
        TradeResult.Overheard => "They forgot that you were there, and you heard what they whispered. Now they want you to keep it to yourself.",
        TradeResult.Reconciled => "You ended their quarrel, at least for now.",
        TradeResult.Ate => $"Someone ate what you held out, and paid you {Coins(coins)}.",
        TradeResult.Betrayed => "It was a trap!",
        TradeResult.GunsAim => "The guns of this island are aimed at you! Don't fly straight.",
        TradeResult.GunsWarn => "They fire a warning. Turn around, or the next shot is meant for you.",
        TradeResult.GunsWake => "The guns of this island turn toward you. They were waiting for that!",
        TradeResult.GunsSilent => "Nobody is left to fire the guns. They fall silent.",
        TradeResult.TollAsked => $"They want {Coins(coins)} from you. Stay, and you pay. Walk away, and you don't.",
        TradeResult.TollPaid => $"You paid {Coins(coins)}, and they leave you alone.",
        _ => "",
    };

    private static string Coins(int count) => count == 1 ? "1 coin" : $"{count} coins";

    private static string Plural(string kind) => kind switch
    {
        nameof(CreatureKind.Wolf) => "wolves", nameof(CreatureKind.Toad) => "giant toads", nameof(CreatureKind.Lizard) => "ember lizards", _ => kind.ToLowerInvariant() + "s",
    };

    /// <summary>What someone has to do, how far along they are, and where to go.</summary>
    private string Describe(Job job, float yaw, bool own)
    {
        switch (job.Kind)
        {
            case JobKind.Bring:
                var item = session.Data.Find(job.What);
                return $"Bring {item?.Name.ToLowerInvariant() ?? job.What} ({Mathf.Min(item == null ? 0 : session.Pack.CountOf(item.Index), job.Count)} of {job.Count})";
            case JobKind.Hunt:
                return own ? $"Hunt {Plural(job.What)} ({job.Done} of {job.Count})" : $"Hunt {(job.Count == 1 ? "a " + job.What.ToLowerInvariant() : $"{job.Count} {Plural(job.What)}")}";
            default:
                return job.Complete ? $"You have been to {job.What}" : $"Go to {job.What}, {Where(job.Place, yaw)}";
        }
    }

    /// <summary>How far a place is, with an arrow that shows the way from where the player looks.</summary>
    public string Where(NVector2 place, float yaw)
    {
        var to = place - new NVector2(session.Here.X, session.Here.Z);
        int eighth = Mathf.PosMod(Mathf.RoundToInt((yaw - Mathf.Atan2(-to.X, -to.Y)) / (Mathf.Pi / 4f)), 8);
        return $"{(to.Length() < 950f ? $"{Mathf.Round(to.Length() / 10f) * 10f:0} m" : $"{to.Length() / 1000f:0.0} km")} {"↑↗→↘↓↙←↖"[eighth]}";
    }

    private bool CanBePaid(Job job) => job.Complete && (job.Kind != JobKind.Bring || session.Data.Find(job.What) is { } item && session.Pack.CountOf(item.Index) >= job.Count);

    /// <summary>A reminder of what the player has taken on, for the edge of the screen.</summary>
    /// <param name="yaw">Where they look.</param>
    public string Reminder(float yaw)
    {
        if (session.Jobs.Count == 0)
            return "";
        var lines = session.Jobs.Select(j => $"{Describe(j, yaw, own: true)}{(CanBePaid(j) ? "  ✓" : "")}");
        if (session.Jobs.Any(CanBePaid))
            lines = lines.Append("Find a trader on the roads to be paid").Concat(_heard is { } heard && _clock - heard.When < HeardSeconds ? [$"One was {Where(heard.At, yaw)}"] : []);
        return string.Join('\n', lines);
    }

    /// <summary>How many of something the trader can pay for, and how much. (0, 0) if they give nothing for it.</summary>
    public (int Count, int Coins) Offer(in ItemStack stack, int count)
    {
        if (session.Wares is not { } wares || session.Data.Trade is not { } rules || stack.Empty)
            return default;
        bool wanted = wares.Wants.Contains(stack.Item);
        for (int n = Math.Min(count, stack.Count); n > 0; n--)
            if (rules.Worth(stack with { Count = (ushort)n }, session.Data, wanted) is var worth && worth <= wares.Purse)
                return worth > 0 ? (n, worth) : default;
        return default;
    }

    /// <summary>Sells what is in a slot of the pack, or as much of it as the trader can pay for.</summary>
    public void Sell(int slot, int count)
    {
        if (slot < 0 || slot >= session.Pack.Slots.Count || session.Pack.Slots[slot] is not { Empty: false } stack)
            return;
        // Even if they don't want it, so that they say why.
        session.Sell(slot, Math.Max(1, Offer(stack, count).Count));
    }

    private static List<Row> Fill(List<Row> rows, VBoxContainer into, int count)
    {
        while (rows.Count < count)
        {
            var row = new Row();
            rows.Add(row);
            into.AddChild(row.Box);
        }
        for (int i = 0; i < rows.Count; i++)
            rows[i].Box.Visible = i < count;
        return rows;
    }

    private void Refresh()
    {
        if (session.Wares is not { } wares || session.Data.Trade is not { } rules)
            return;
        int have = session.Pack.CountOf(rules.Coin.Index);
        float yaw = session.Predicted.Facing;
        _purse.Text = $"They have {Coins(wares.Purse)}, and you have {have}. Shift-click something in your pack to sell it.";
        // Whatever hardly anybody has comes first.
        int first = wares.Rare.Empty ? 0 : 1;
        var goods = Fill(_goodsRows, _goods, wares.Stock.Count + first);
        if (first > 0)
        {
            var (kind, row, item) = (session.Data.KindOf(wares.Rare), goods[0], wares.Rare.Item);
            row.Picture.Show(kind, kind.Color);
            row.Text.Text = $"{kind.Name}\n{PackView.About(kind, kind.Find)}";
            row.First.Text = $"1 for {TradeRules.Cost(kind, 1)}";
            row.First.Disabled = have < TradeRules.Cost(kind, 1);
            row.Second.Visible = false;
            row.OnFirst = () => session.Buy(item, 1);
        }
        for (int i = 0; i < wares.Stock.Count; i++)
        {
            var (item, count) = wares.Stock[i];
            var (kind, row) = (session.Data.Items[item], goods[i + first]);
            int many = Math.Min(count, Many);
            row.Picture.Show(kind, kind.Color);
            row.Text.Text = count > 1 ? $"{kind.Name} ({count})" : kind.Name;
            row.First.Text = $"1 for {TradeRules.Cost(kind, 1)}";
            row.Second.Text = $"{many} for {TradeRules.Cost(kind, many)}";
            row.First.Disabled = have < TradeRules.Cost(kind, 1);
            row.Second.Disabled = have < TradeRules.Cost(kind, many);
            row.Second.Visible = many > 1;
            (row.OnFirst, row.OnSecond) = (() => session.Buy(item, 1), () => session.Buy(item, many));
        }
        _wants.Text = $"They pay more for {string.Join(", ", wares.Wants.Select(w => session.Data.Items[w].Name.ToLowerInvariant()))}.";
        _wants.Visible = wares.Wants.Count > 0;
        _offersTitle.Visible = wares.Jobs.Count > 0;
        var offers = Fill(_offerRows, _offers, wares.Jobs.Count);
        for (int i = 0; i < wares.Jobs.Count; i++)
        {
            var (row, index) = (offers[i], i);
            row.Picture.Visible = row.Second.Visible = false;
            row.Text.Text = $"{Describe(wares.Jobs[i], yaw, own: false)}: {Coins(wares.Jobs[i].Pay)}";
            row.First.Text = "Take on";
            row.First.Disabled = session.Jobs.Count >= rules.Jobs.AtOnce;
            row.OnFirst = () => session.TakeJob(index);
        }
        _ownTitle.Visible = session.Jobs.Count > 0;
        var own = Fill(_ownRows, _own, session.Jobs.Count);
        for (int i = 0; i < session.Jobs.Count; i++)
        {
            var (row, index, job) = (own[i], i, session.Jobs[i]);
            row.Picture.Visible = false;
            row.Text.Text = $"{Describe(job, yaw, own: true)}: {Coins(job.Pay)}";
            row.First.Text = job.Kind == JobKind.Bring ? "Hand over" : "Get paid";
            row.First.Disabled = !CanBePaid(job);
            row.OnFirst = () => session.HandIn(index);
            row.Second.Text = ReferenceEquals(_sure, job) ? "Sure?" : "Give up";
            row.OnSecond = () =>
            {
                if (ReferenceEquals(_sure, job))
                    session.GiveUp(index);
                _sure = ReferenceEquals(_sure, job) ? null : job;
                Refresh();
            };
        }
        _next.Visible = wares.Next != null;
        _next.Text = wares.Next is { } next ? $"\"Another of us should be about {Where(new NVector2(session.Here.X, session.Here.Z) + next, yaw)} from here.\"" : "";
    }

    /// <summary>Clicks on the first button that can be used and says this, beside a text that starts like that. For automated checks.</summary>
    public bool Press(string beside, string text)
    {
        foreach (var row in _goodsRows.Concat(_offerRows).Concat(_ownRows))
            foreach (var button in new[] { row.First, row.Second })
                if (row.Box.Visible && button.Visible && !button.Disabled && row.Text.Text.StartsWith(beside) && button.Text.StartsWith(text))
                {
                    button.EmitSignal(BaseButton.SignalName.Pressed);
                    return true;
                }
        return false;
    }
}
