using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector2 = System.Numerics.Vector2;

namespace Cloudwall.Game.Client;

/// <summary>What the player hears from traders, and what they have promised to do for them.</summary>
public partial class TradeView(ClientSession session) : Node
{
    /// <summary>Traders move on, so what one says about another is soon old.</summary>
    private const double HeardSeconds = 600;

    private (NVector2 At, double When)? _heard;
    private double _clock;

    public TradeView() : this(null!) { }

    public override void _Ready() => session.ShopChanged += OnShop;
    public override void _ExitTree() => session.ShopChanged -= OnShop;
    public override void _Process(double delta) => _clock += delta;

    private void OnShop(ShopView now, ShopView? before)
    {
        if (now is { Next: { } next, Pose: not null })
            _heard = (new NVector2(session.Here.X, session.Here.Z) + next, _clock);
    }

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
        TradeResult.Noticed => "Someone with manners at last! They nod to you, and have something for you.",
        TradeResult.DancedAlong => "They have rarely had a guest who dances like that.",
        TradeResult.PrayedAlong => "They are glad that someone knelt down with them.",
        TradeResult.Trusted => "They are not afraid of you any more.",
        TradeResult.Ate => $"Someone ate what you held out, and paid you {Coins(coins)}.",
        TradeResult.Betrayed => "It was a trap!",
        TradeResult.GunsAim => "The guns of this island are aimed at you! Don't fly straight.",
        TradeResult.GunsWarn => "They fire a warning. Turn around, or the next shot is meant for you.",
        TradeResult.GunsWake => "The guns of this island turn toward you. They were waiting for that!",
        TradeResult.GunsSilent => "Nobody is left to fire the guns. They fall silent.",
        TradeResult.TollAsked => $"They want {Coins(coins)} from you. Stay, and you pay. Walk away, and you don't.",
        TradeResult.TollPaid => $"You paid {Coins(coins)}, and they leave you alone.",
        TradeResult.Closed => "They have settled down for the night. Come back in the morning.",
        TradeResult.NoSpace => "There is no level ground here to put up a stand. Try again a little further along the road.",
        TradeResult.NeedsArrow => "You need an arrow to stick through the note.",
        TradeResult.Occupied => "One thing at a time. Something is lying there already.",
        _ => "",
    };

    public static string Coins(int count) => count == 1 ? "1 coin" : $"{count} coins";

    private static string Plural(string kind) => kind switch
    {
        nameof(CreatureKind.Wolf) => "wolves", nameof(CreatureKind.Toad) => "giant toads", nameof(CreatureKind.Lizard) => "ember lizards", _ => kind.ToLowerInvariant() + "s",
    };

    /// <summary>What someone has to do, how far along they are, and where to go.</summary>
    public string Describe(Job job, float yaw, bool own)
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

    public bool CanBePaid(Job job) => job.Complete && (job.Kind != JobKind.Bring || session.Data.Find(job.What) is { } item && session.Pack.CountOf(item.Index) >= job.Count);

    /// <summary>A reminder of what the player has taken on, for the edge of the screen.</summary>
    /// <param name="yaw">Where they look.</param>
    public string Reminder(float yaw)
    {
        if (session.Jobs.Count == 0)
            return "";
        var lines = session.Jobs.Select(j => $"{Describe(j, yaw, own: true)}{(CanBePaid(j) ? "  ✓" : "")}");
        if (session.Jobs.Any(CanBePaid))
            lines = lines.Append("Find a trader to be paid").Concat(_heard is { } heard && _clock - heard.When < HeardSeconds ? [$"One was {Where(heard.At, yaw)}"] : []);
        return string.Join('\n', lines);
    }
}
