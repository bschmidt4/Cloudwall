using System.Numerics;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Shared.Items;

public enum ShopPhase : byte
{
    /// <summary>They stopped, and put up what they lay their goods on.</summary>
    Unfolds,
    Open,
    /// <summary>They put everything away again.</summary>
    Folds,
}

/// <summary>What a trader sells something from.</summary>
public enum ShopKind : byte
{
    /// <summary>A stand of their own that they fold up and take along.</summary>
    Stand,
    /// <summary>A rug before them on the ground.</summary>
    Rug,
    /// <summary>The counter of a stall that always stands there.</summary>
    Stall,
    /// <summary>Nothing. They hold out one thing in their left hand, and the right one for what others have.</summary>
    Hands,
}

/// <summary>Where the stand of a trader is, which hangs folded at the side of an animal while they travel.</summary>
public enum StandIs : byte { Packed, Carried, Down, Up }

/// <summary>
/// How long someone takes for what they do with their hands. Nothing here is made to fit into some time: each movement takes as long as its way and
/// its weight ask for, hands need time to get to the next thing, and all of it together lasts as long as it lasts.
/// </summary>
public static class HandMotion
{
    /// <summary>To move something, in seconds.</summary>
    /// <param name="way">How far its fastest part gets, in meters.</param>
    /// <param name="heavy">1 for something light that both hands hold well, and more for what takes effort.</param>
    public static float Takes(float way, float heavy = 1f) => (0.3f + 0.75f * MathF.Sqrt(way)) * heavy;
    /// <summary>For empty hands to get to something.</summary>
    public static float Reach(float way) => 0.25f + 0.5f * MathF.Sqrt(way);
    /// <summary>How far something got, from 0 to 1, after a share of its time: the way hands move, without a jerk at either end.</summary>
    public static float Smooth(float k) => Math.Min(1f, (k = Math.Clamp(k, 0f, 1f)) * k * k * (k * (k * 6f - 15f) + 10f));

    /// <summary>To take hold of the folded stand, and to lift it from an animal to a shoulder or lay it down.</summary>
    public static readonly float CaseGrip = Reach(0.7f), CaseTakes = Takes(1f, 1.5f);
    /// <summary>The same for a pack, and for a rug that is rolled out.</summary>
    public static readonly float PackGrip = Reach(0.6f), PackTakes = Takes(1.2f, 1.15f), RugGrip = Reach(0.5f), RugTakes = Takes(1.2f, 1.9f);
    /// <summary>To take the rolled rug off the pack, and lay it down unfolded to its whole width.</summary>
    public static readonly float RugBrings = Takes(1.1f, 1.4f);
    public static float PackAll => PackGrip + PackTakes;
    public static float RugAll => RugGrip + RugBrings + RugTakes;
    /// <summary>To lay something onto a table or a rug, or to pick it up again after taking hold of it.</summary>
    public static float GoodsTake(bool rug) => rug ? Takes(1.1f, 1.15f) : Takes(0.8f);
    public static readonly float GoodsGrip = Reach(0.5f);

    /// <summary>As many ticks.</summary>
    public static int Ticks(float seconds) => (int)MathF.Ceiling(seconds * SimConfig.TickRate);
}

/// <summary>
/// What a trader does one after the other to put up their stand, so that they and the stand go together. To put it away, all of it happens the other
/// way around.
/// </summary>
public static class StandMotion
{
    /// <summary>While something is moved. Before it, hands get there.</summary>
    public readonly record struct Span(float From, float To);
    /// <summary>What is done at one side: the pole swings up and is drawn out, its bar is swung to the middle, and the arm forward.</summary>
    public readonly record struct Side(Span Swing, Span Draw, Span Bar, Span Arm);
    /// <summary>They go somewhere: when, until when, and how far that is to the side of the middle, along +X.</summary>
    public readonly record struct Stop(float Leaves, float Arrives, float Aside);

    /// <summary>How much faster it is folded. They have done it often enough, but it is the same work.</summary>
    public const float Faster = 1.15f;
    /// <summary>How fast they step to the side.</summary>
    public const float Steps = 1.1f;

    public static readonly Span StrapA, StrapB, Open, LegA, LegB, Roof, Plate, Lantern;
    public static readonly Side Right, Left;
    public static readonly IReadOnlyList<Stop> Stops;
    /// <summary>How long it takes to put it up, in seconds.</summary>
    public static readonly float Unfolds;

    static StandMotion()
    {
        float now = 0f;
        Span Next(float before, float takes)
        {
            var span = new Span(now + before, now + before + takes);
            now = span.To;
            return span;
        }
        var stops = new List<Stop> { new(0f, 0f, 0f) };
        void Walk(float to)
        {
            float leaves = now + 0.15f, arrives = leaves + MathF.Abs(to - stops[^1].Aside) / Steps + 0.35f;
            stops.Add(new Stop(leaves, arrives, to));
            now = arrives;
        }
        // Whoever comes there bends down to the pole first.
        Side Raise() => new(Next(HandMotion.Reach(0.6f) + 0.3f, HandMotion.Takes(1.4f, 1.15f)), Next(0.12f, HandMotion.Takes(0.28f)), Next(HandMotion.Reach(0.4f), HandMotion.Takes(1.45f)), Next(HandMotion.Reach(0.4f), HandMotion.Takes(1.2f)));
        // Each belt is unbuckled, and then drawn off.
        StrapA = Next(HandMotion.Reach(0.6f) + 0.4f, HandMotion.Takes(0.42f));
        StrapB = Next(HandMotion.Reach(0.4f) + 0.4f, HandMotion.Takes(0.86f));
        Open = Next(HandMotion.Reach(0.4f), HandMotion.Takes(1.5f, 1.35f));
        // Down on their knees first, and up again after
        LegA = Next(0.95f, HandMotion.Takes(1.35f, 1.15f));
        LegB = Next(HandMotion.Reach(0.6f), HandMotion.Takes(1.35f, 1.15f));
        now += 0.45f;
        Walk(0.45f);
        Right = Raise();
        Walk(-0.45f);
        Left = Raise();
        Walk(0f);
        // The roller is turned, one hand after the other.
        Roof = Next(HandMotion.Reach(0.9f), 3.2f);
        Plate = Next(0.85f, HandMotion.Takes(1.1f));
        Lantern = Next(0.85f, HandMotion.Takes(1.75f));
        Unfolds = now + 0.5f;
        Stops = stops;
    }
}


/// <summary>What someone does at the stand of a trader.</summary>
public enum ShopAct : byte
{
    /// <summary>Which place on the stand, which item lies there, how many, and what it costs.</summary>
    Buy,
    /// <summary>Which slot of the pack, which item, and how many.</summary>
    Offer,
    /// <summary>For how many coins.</summary>
    Accept,
    TakeBack,
    /// <summary>Takes on a job: which note, and how many there are.</summary>
    Pin,
    /// <summary>Pulls the arrow out again: the same.</summary>
    Unpin,
    /// <summary>Which of the own jobs, and how many they are.</summary>
    HandIn,
    /// <summary>Gives up work that some other trader wanted done: the same.</summary>
    Renounce,
    /// <summary>Wants to see something else than what they hold in their hand.</summary>
    Next,
}

/// <summary>Where things lie on whatever a trader sells from, measured from the middle of its foot. The front is +Z.</summary>
public static class ShopShape
{
    /// <summary>How high the table of a stand is, and the counter of a stall.</summary>
    public const float High = 0.86f, Counter = 0.95f;
    /// <summary>How far behind it they sit.</summary>
    public const float BehindRug = 1.05f;
    /// <summary>From how far away someone can take part.</summary>
    public const float Reach = 3.6f;
    public const int Notes = 4;

    /// <summary>How far behind it they stand or sit.</summary>
    public static float BehindOf(ShopKind kind) => kind switch { ShopKind.Rug => BehindRug, ShopKind.Stall => 0.85f, ShopKind.Hands => 0.55f, _ => 0.85f };

    /// <summary>How many different things lie there at once.</summary>
    public static int Room(ShopKind kind) => kind switch { ShopKind.Rug => 5, ShopKind.Hands => 1, _ => 6 };

    public static Vector3 LotAt(ShopKind kind, int index) => kind switch
    {
        ShopKind.Rug => new Vector3(-0.68f + 0.42f * index - (index > 2 ? 1.05f : 0f), 0.03f, index > 2 ? 0.26f : -0.22f),
        // One end of it is taken. See Goods.Stall.
        ShopKind.Stall => new Vector3(-0.56f + 0.42f * (index % 3), Counter, index < 3 ? -0.19f : 0.13f),
        ShopKind.Hands => new Vector3(0.24f, 1.1f, 0f),
        _ => new Vector3(-0.72f + 0.42f * (index % 3), High, index < 3 ? -0.16f : 0.18f),
    };

    /// <summary>Where others put what they want to sell. Without a table that is the right hand of the trader.</summary>
    public static Vector3 OfferAt(ShopKind kind) => kind switch
    {
        ShopKind.Rug => new Vector3(0.1f, 0.85f, -BehindRug + 0.45f), ShopKind.Stall => new Vector3(0.72f, Counter + 0.01f, -0.1f), ShopKind.Hands => new Vector3(-0.24f, 1f, 0f),
        _ => new Vector3(0.66f, High + 0.02f, 0.05f),
    };

    /// <summary>Notes hang on the front, lie on the rug, or are held out like anything else.</summary>
    public static Vector3 NoteAt(ShopKind kind, int index) => kind switch
    {
        ShopKind.Rug => new Vector3(0.36f + 0.24f * (index % 2), 0.035f, 0.38f - 0.3f * (index / 2)), ShopKind.Stall => new Vector3(-0.75f + 0.5f * index, 0.6f, 0.395f),
        ShopKind.Hands => LotAt(kind, 0), _ => new Vector3(-0.63f + 0.42f * index, 0.55f, 0.35f),
    };
}

/// <summary>What everyone nearby can see of a trader who sells something.</summary>
/// <param name="Trader">Which one.</param>
/// <param name="Frame">The island it is on, or 0.</param>
/// <param name="Pose">Where on that it is. Null once they have packed everything up.</param>
/// <param name="Stand">Where the stand is. Only matters for a stand that they fold up.</param>
/// <param name="Lots">What lies there: in which place, what, and for how many coins.</param>
/// <param name="Offer">What someone wants to sell them, or null.</param>
/// <param name="Carries">What the trader has in their hands.</param>
/// <param name="Bought">What they bought and have not put away yet. It still lies where it was offered.</param>
/// <param name="Notes">Jobs, and who has taken each on, or 0.</param>
/// <param name="Wants">For what they pay more.</param>
/// <param name="Next">In which direction and how far the nearest other one is, or null.</param>
public sealed record ShopView(uint Trader, ShopKind Kind, ushort Frame, ObjectPose? Pose, ShopPhase Phase, StandIs Stand, int Purse, IReadOnlyList<ShopLot> Lots, ShopOffer? Offer, ItemStack Carries, ItemStack Bought, IReadOnlyList<(Job Job, uint By)> Notes,
    IReadOnlyList<ushort> Wants, Vector2? Next)
{
    public static ShopView Gone(uint trader) => new(trader, default, 0, null, ShopPhase.Folds, StandIs.Packed, 0, [], null, default, default, [], [], null);

    public bool Rug => Kind == ShopKind.Rug;

    /// <summary>Where something at the stand is in the world, or on its island.</summary>
    public Vector3 At(Vector3 local) => Pose is { } pose ? pose.Position + Vector3.Transform(local, pose.Rotation) : default;

    public void Write(PacketWriter w)
    {
        w.VarUInt(Trader);
        w.Bool(Pose != null);
        if (Pose is not { } pose)
            return;
        w.Byte((byte)Kind);
        w.UInt16(Frame);
        pose.Write(w, PackedRotation.Pack(pose.Rotation));
        w.Byte((byte)Phase);
        w.Byte((byte)Stand);
        w.VarUInt((uint)Purse);
        w.Byte((byte)Lots.Count);
        foreach (var lot in Lots)
        {
            w.Byte(lot.Place);
            lot.Item.Write(w);
            w.VarUInt((uint)lot.Cost);
        }
        w.Bool(Offer != null);
        if (Offer is { } offer)
        {
            w.VarUInt(offer.By);
            offer.Item.Write(w);
            w.VarUInt((uint)offer.Worth);
        }
        Carries.Write(w);
        Bought.Write(w);
        w.Byte((byte)Notes.Count);
        foreach (var (job, by) in Notes)
        {
            job.Write(w);
            w.VarUInt(by);
        }
        w.Byte((byte)Wants.Count);
        foreach (ushort item in Wants)
            w.UInt16(item);
        w.Bool(Next != null);
        if (Next is { } next)
        {
            w.Single(next.X);
            w.Single(next.Y);
        }
    }

    /// <summary>Null if it makes no sense.</summary>
    public static ShopView? Read(ref PacketReader r, GameData data)
    {
        uint trader = r.VarUInt();
        if (!r.Bool())
            return r.Failed ? null : Gone(trader);
        var kind = (ShopKind)r.Byte();
        ushort frame = r.UInt16();
        var pose = ObjectPose.Read(ref r);
        var phase = (ShopPhase)r.Byte();
        var stand = (StandIs)r.Byte();
        int purse = (int)r.VarUInt();
        var lots = new List<ShopLot>();
        for (int n = r.Byte(); n > 0 && !r.Failed; n--)
            lots.Add(new ShopLot(r.Byte(), ItemStack.Read(ref r), (int)r.VarUInt()));
        ShopOffer? offer = r.Bool() ? new ShopOffer(r.VarUInt(), ItemStack.Read(ref r), (int)r.VarUInt()) : null;
        ItemStack carries = ItemStack.Read(ref r), bought = ItemStack.Read(ref r);
        var notes = new List<(Job, uint)>();
        for (int n = r.Byte(); n > 0 && !r.Failed; n--)
            notes.Add((Job.Read(ref r), r.VarUInt()));
        var wants = new List<ushort>();
        for (int n = r.Byte(); n > 0 && !r.Failed; n--)
            wants.Add(r.UInt16());
        Vector2? next = r.Bool() ? new Vector2(r.Single(), r.Single()) : null;
        bool Known(in ItemStack s) => s.Item < data.Items.Count;
        return r.Failed || !Enum.IsDefined(kind) || !Enum.IsDefined(phase) || !Enum.IsDefined(stand) || lots.Exists(l => l.Place >= ShopShape.Room(kind) || l.Item.Empty || !Known(l.Item)) || offer is { } o && (o.Item.Empty || !Known(o.Item)) || !Known(carries) || !Known(bought)
            || notes.Count > ShopShape.Notes || wants.Exists(i => i >= data.Items.Count) ? null
            : new ShopView(trader, kind, frame, pose, phase, stand, purse, lots, offer, carries, bought, notes, wants, next);
    }
}

/// <summary>Some things that are sold together.</summary>
/// <param name="Place">Where they lie. See <see cref="ShopShape.LotAt"/>.</param>
public readonly record struct ShopLot(byte Place, ItemStack Item, int Cost);

/// <summary>What someone wants to sell.</summary>
/// <param name="By">Whose it is until they accept.</param>
/// <param name="Worth">What they would get for it, or 0 while the trader has not looked at it yet.</param>
public readonly record struct ShopOffer(uint By, ItemStack Item, int Worth);
