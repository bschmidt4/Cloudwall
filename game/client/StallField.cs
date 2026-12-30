using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Art;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// What lies on the stands, rugs and counters of traders, or in their hands: goods with their price above them, what someone offers, and notes with work. Works out
/// what the player looks at, and what E and X would do with that.
/// </summary>
public partial class StallField(ClientSession session, TradeView trade, Func<uint, CharacterView?> traders, Func<uint, CharacterView?> people) : Node3D
{
    public StallField() : this(null!, null!, null!, null!) { }

    /// <summary>One thing that lies there, or is on its way.</summary>
    private sealed class Good : IHandled
    {
        /// <summary>The trader has both hands on it while it moves.</summary>
        public (Vector3? A, Vector3? B) Holds => (Node.GlobalPosition + Aside * 0.11f + Near, Node.GlobalPosition - Aside * 0.11f + Near);
        public Vector3 Aside = Vector3.Right;
        /// <summary>They hold it at the side nearer to them.</summary>
        private Vector3 Near => Aside.Cross(Vector3.Up) * -0.08f + Vector3.Up * 0.05f;
        public Vector3 GlobalPosition => Node.GlobalPosition;
        public required Node3D Node;
        public required ItemStack Item;
        public required Label3D Price;
        /// <summary>A coin beside the number.</summary>
        public required Sprite3D Coin;
        /// <summary>Where it comes from and goes to in the world, or on the island that it is on.</summary>
        public Vector3 From, To;
        public ushort On;
        /// <summary>How it lies there.</summary>
        public Quaternion Lies = Quaternion.Identity;
        public float Way = 1f, High, Lift;
        /// <summary>Who holds it in their hand, or 0, and whether that is the left one.</summary>
        public uint Held;
        public bool Left;
        /// <summary>How long it takes to get there.</summary>
        public float Takes = Moves;
        /// <summary>How long it still lies there before that.</summary>
        public float Waits;
        /// <summary>Gone as soon as it is there.</summary>
        public bool Leaves;
        /// <summary>Whether it becomes smaller on its way, as it is put into a pack.</summary>
        public bool Shrinks = true;
        /// <summary>How much of its price can be seen.</summary>
        public float Priced;
    }

    private sealed class Stall
    {
        public required ShopView View;
        public readonly Dictionary<int, Good> Lots = [];
        public Good? Offer;
        /// <summary>The stand while it lies there folded.</summary>
        public Node3D? Folded;
        public readonly List<(Node3D Node, Node3D? Arrow, Transform3D Hangs)> Notes = [];
        public readonly List<(Job Job, uint By)> Pinned = [];
    }

    /// <summary>How long something takes from one hand to the next.</summary>
    private static readonly float Moves = HandMotion.GoodsTake(false);
    /// <summary>How long a trader needs to pick something up, from when they reach for it.</summary>
    public static float PicksUp(bool rug) => HandMotion.GoodsGrip + HandMotion.GoodsTake(rug);
    /// <summary>From how far away prices can be read.</summary>
    private const float ReadFrom = 7f;

    private readonly Dictionary<uint, Stall> _stalls = [];
    private readonly List<Good> _leaving = [];
    private object? _aimed;
    private Texture2D? _coin;
    /// <summary>Which job the player would give up with one more press, and until when.</summary>
    private (Job? Job, double Until) _sure;
    private double _clock, _now;

    // Everything on an island is kept as it lies there, because that moves on.
    private Placed Under(ushort frame) => session.Frames.At(frame, _now);
    private Vector3 Out(ushort frame, Vector3 at) => frame == 0 ? at : Under(frame).ToWorld(at.ToShared()).ToGodot();
    private Vector3 In(ushort frame, Vector3 at) => frame == 0 ? at : Under(frame).ToLocal(at.ToShared()).ToGodot();
    private Transform3D Out(ushort frame, Transform3D there) => frame == 0 ? there : new Transform3D(new Basis(Vector3.Up, Under(frame).Yaw) * there.Basis, Out(frame, there.Origin));
    /// <summary>Where the middle of it is in the world.</summary>
    private Vector3 Middle(ShopView shop) => Out(shop.Frame, shop.Pose!.Value.Position.ToGodot());
    private Vector3 At(ShopView shop, NVector3 local) => Out(shop.Frame, shop.At(local).ToGodot());

    /// <summary>What to say about whatever the player looks at. Empty if that is nothing here.</summary>
    public string Prompt { get; private set; } = "";
    public Action? Act { get; private set; }
    public Action? Other { get; private set; }

    /// <summary>How far the hands of a trader are from what they move, in meters, or null if they move nothing.</summary>
    public float? Misses(uint trader) => traders(trader)?.Misses;
    public Vector3 Lacks(uint trader) => traders(trader)?.Lacks ?? default;
    public (Vector3 Left, Vector3 Right, Vector3 Head)? Limbs(uint trader) => traders(trader)?.Limbs;

    /// <summary>Whether they are at a stand.</summary>
    public bool Near { get; private set; }
    /// <summary>Where they look from, and in which direction.</summary>
    public Vector3 Eye { get; private set; }
    public Vector3 Way { get; private set; } = Vector3.Forward;

    /// <summary>Whether what someone has in their hand is with a trader for the moment.</summary>
    public bool Offers(uint player, ushort? held) => held != null && _stalls.Values.Any(s => s.View.Offer is { } o && o.By == player && o.Item.Item == held);

    public override void _Ready()
    {
        session.ShopChanged += OnShop;
        foreach (var shop in session.Shops.Values)
            OnShop(shop, null);
    }

    public override void _ExitTree()
    {
        session.ShopChanged -= OnShop;
        // What was on its way when they left goes with it, or it would still be looked for the next time they join.
        Handled.All.RemoveAll(h => h is Good);
    }

    // --- What lies there -----------------------------------------------------------------------

    /// <summary>One or a few of something, standing on the origin. Whatever is too large is shown smaller.</summary>
    /// <param name="most">How long it may be.</param>
    public static Node3D Shown(in ItemStack items, GameData data, float most)
    {
        var (all, pile) = (new Node3D(), Things.Pile(items, data, 7));
        var room = Things.RoomOf(pile);
        // Fruits that nobody here has seen yet only grow in a moment.
        if (room.Size == Vector3.Zero && data.KindOf(items).Fruit)
            room = new Aabb(-Vector3.One * 0.1f, Vector3.One * 0.2f);
        float size = Mathf.Min(1f, most / Mathf.Max(0.01f, Mathf.Max(room.Size.X, Mathf.Max(room.Size.Y, room.Size.Z))));
        pile.Scale = Vector3.One * size;
        pile.Position = -new Vector3(room.GetCenter().X, room.Position.Y, room.GetCenter().Z) * size;
        all.AddChild(pile);
        return all;
    }

    private Good Put(ushort on, in ItemStack item, Vector3 from, Vector3 to, float most)
    {
        var node = Shown(item, session.Data, most);
        _coin ??= session.Data.Trade is { } rules ? Arts.Icon(rules.Coin) : null;
        var good = new Good
        {
            Node = node, Item = item, On = on, From = from, To = to, Way = 0f, High = Things.RoomOf(node) is var tall && tall.Size != Vector3.Zero ? tall.End.Y : 0.2f,
            Price = new Label3D
            {
                Font = Skin.Title, FontSize = 56, OutlineSize = 16, OutlineModulate = new Color(0.08f, 0.05f, 0.03f, 0.9f), PixelSize = 0.0024f, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true, Shaded = false, Visible = false,
                VerticalAlignment = VerticalAlignment.Bottom, RenderPriority = 3, OutlineRenderPriority = 2,
            },
            Coin = new Sprite3D { Texture = _coin, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true, Shaded = false, Visible = false, RenderPriority = 3, PixelSize = _coin == null ? 0.01f : 0.14f / _coin.GetWidth(), TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps },
        };
        AddChild(node);
        AddChild(good.Price);
        AddChild(good.Coin);
        node.Position = Out(on, from);
        return good;
    }

    /// <summary>It goes somewhere in the world and is gone then.</summary>
    private void SendOff(Good good, Vector3 to, bool shrinks, ShopKind kind)
    {
        good.Takes = shrinks ? Moves : HandMotion.GoodsTake(kind == ShopKind.Rug);
        // Hands have to get there first, unless they have it already.
        good.Waits = shrinks || kind == ShopKind.Hands ? 0f : HandMotion.GoodsGrip;
        good.Shrinks = shrinks;
        (good.From, good.To, good.Way, good.Leaves, good.Held) = (In(good.On, good.Node.Position), In(good.On, to), 0f, true, 0);
        good.Price.Visible = good.Coin.Visible = false;
        _leaving.Add(good);
        if (!shrinks)
            Handled.All.Add(good);
    }

    private static Vector3 HandOf(CharacterView? person, Vector3 otherwise) => person is { } p ? p.GlobalPosition + new Vector3(0f, 1.1f, 0f) - p.GlobalBasis.Z * 0.35f : otherwise;

    /// <summary>Whoever is nearest most likely has it now.</summary>
    private Vector3 Buyer(Vector3 at) => people(session.LocalId) is { } me && me.Position.DistanceTo(at) < 3f ? HandOf(me, at)
        : session.Entities.Keys.Select(people).Where(p => p != null).OrderBy(p => p!.Position.DistanceSquaredTo(at)).FirstOrDefault() is { } other && other.Position.DistanceTo(at) < 5f ? HandOf(other, at) : at + Vector3.Up * 0.3f;

    private void OnShop(ShopView now, ShopView? before)
    {
        bool there = _stalls.TryGetValue(now.Trader, out var stall);
        if (now.Pose is not { } pose)
        {
            if (!there)
                return;
            foreach (var good in stall!.Lots.Values.Append(stall.Offer).OfType<Good>())
                Drop(good);
            foreach (var (note, _, _) in stall.Notes)
                note.QueueFree();
            stall.Folded?.QueueFree();
            _stalls.Remove(now.Trader);
            return;
        }
        if (!there)
            _stalls[now.Trader] = stall = new Stall { View = now };
        stall!.View = now;
        Vector3 At(NVector3 local) => now.At(local).ToGodot();
        var around = Out(now.Frame, pose.ToGodot());
        var trader = traders(now.Trader);
        if (now.Stand == StandIs.Down != (stall.Folded != null))
        {
            stall.Folded?.QueueFree();
            stall.Folded = null;
            if (now.Stand == StandIs.Down && session.Creatures.GetValueOrDefault(now.Trader)?.Looks is Caravan whose)
            {
                stall.Folded = new CaseModel(whose.Seed, whose.Main, whose.Second) { Transform = CaseModel.Under(pose.ToGodot()) };
                AddChild(stall.Folded);
                // While the real one still folds itself up, it is only just coming to be.
                if (before?.Stand == StandIs.Up)
                    Appear(stall.Folded);
            }
        }
        // Along the longer side of the table, but not so straight that it looks like a shelf
        Quaternion Lies(int place) => pose.ToGodot().Basis.GetRotationQuaternion() * new Quaternion(Vector3.Up, Mathf.Pi / 2f - 0.75f + 0.22f * (place * 7 % 5));

        for (int i = 0; i < ShopShape.Room(now.Kind); i++)
        {
            ItemStack lies = now.Lots.FirstOrDefault(l => l.Place == i).Item;
            if (stall.Lots.TryGetValue(i, out var had) && had.Item != lies)
            {
                stall.Lots.Remove(i);
                SendOff(had, now.Carries == had.Item && trader != null ? trader.BeforeThem : Buyer(had.Node.Position), now.Carries != had.Item, now.Kind);
                had = null;
            }
            if (had != null || lies.Empty)
                continue;
            var at = At(ShopShape.LotAt(now.Kind, i));
            var good = stall.Lots[i] = Put(now.Frame, lies, before?.Carries == lies && trader != null ? In(now.Frame, trader.BeforeThem) : at, at, 0.62f);
            good.Lies = Lies(i);
            good.Aside = around.Basis.X;
            (good.Held, good.Left) = (now.Kind == ShopKind.Hands ? now.Trader : 0, true);
            if (before?.Carries == lies && trader != null)
            {
                // The hand that takes it is where it goes.
                if (good.Held == 0)
                    Handled.All.Add(good);
                good.Takes = HandMotion.GoodsTake(now.Rug);
            }
            if (before != null)
                Sounds.At("put-down", Out(now.Frame, at), -8f, 1.3f);
        }

        ItemStack offered = now.Offer?.Item ?? now.Bought;
        if (stall.Offer is { } old && old.Item != offered)
        {
            // Without a table it is in their hand already, and goes into their pocket.
            bool pockets = now.Kind == ShopKind.Hands && before is { Offer: null };
            SendOff(old, (now.Carries == old.Item || pockets) && trader != null ? trader.BeforeThem : before?.Offer is { } was ? HandOf(people(was.By), old.Node.Position) : old.Node.Position, now.Carries != old.Item, now.Kind);
            stall.Offer = null;
        }
        if (stall.Offer == null && !offered.Empty)
        {
            var at = At(ShopShape.OfferAt(now.Kind));
            stall.Offer = Put(now.Frame, offered, now.Offer is { } from ? In(now.Frame, HandOf(people(from.By), Out(now.Frame, at))) : at, at, 0.4f);
            stall.Offer.Lies = Lies(2);
            Sounds.At("put-down", Out(now.Frame, at), -6f, 1.2f);
        }
        if (stall.Offer != null)
            stall.Offer.Held = now.Kind is ShopKind.Rug or ShopKind.Hands ? now.Trader : 0;

        if (!stall.Pinned.SequenceEqual(now.Notes))
            Pin(stall, now);
    }

    private static async void Appear(Node3D folded)
    {
        folded.Visible = false;
        await folded.ToSignal(folded.GetTree().CreateTimer(StandModel.Seconds / StandMotion.Faster - 0.05f), SceneTreeTimer.SignalName.Timeout);
        if (IsInstanceValid(folded))
            folded.Visible = true;
    }

    private void Pin(Stall stall, ShopView now)
    {
        bool same = stall.Pinned.Count > 0 && stall.Pinned.Select(p => p.Job).SequenceEqual(now.Notes.Take(stall.Pinned.Count).Select(p => p.Job));
        if (!same)
        {
            foreach (var (note, _, _) in stall.Notes)
                note.QueueFree();
            stall.Notes.Clear();
            stall.Pinned.Clear();
        }
        for (int i = 0; i < now.Notes.Count; i++)
        {
            bool fresh = i >= stall.Notes.Count;
            if (fresh)
            {
                var note = new Node3D { Position = now.At(ShopShape.NoteAt(now.Kind, i)).ToGodot() };
                foreach (var part in TownView.Alone(Shared.World.Towns.Kit.TradeNote, CampModel.StyleOf(9, 9)))
                    note.AddChild(part);
                // Askew, and on a rug flat on the ground
                note.Quaternion = now.Pose!.Value.ToGodot().Basis.GetRotationQuaternion() * (now.Rug ? new Quaternion(Vector3.Right, -Mathf.Pi / 2f) : Quaternion.Identity) * new Quaternion(Vector3.Back, 0.09f * (i * 5 % 3 - 1));
                AddChild(note);
                // It is already there when they unfold the stand or roll out the rug.
                stall.Notes.Add((note, null, note.Transform));
                note.Visible = false;
            }
            var (at, arrow, hangs) = stall.Notes[i];
            if (now.Notes[i].By != 0 == (arrow != null))
                continue;
            if (arrow != null)
            {
                var pulled = arrow.CreateTween();
                pulled.TweenProperty(arrow, "position", arrow.Position + arrow.Basis.Z * 0.45f, 0.3f).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.In);
                pulled.TweenCallback(Callable.From(arrow.QueueFree));
                arrow = null;
                Sounds.At("take-wood", at.Position, -4f, 1.4f);
            }
            else
            {
                arrow = Arts.Model("arrow");
                // Stuck in its upper half, tail up, as whoever stands there would thrust it in
                arrow.Basis = Basis.FromEuler(new Vector3(-0.35f, 0.18f, 0f));
                arrow.Position = arrow.Basis * new Vector3(0f, 0f, 0.36f) + new Vector3(0f, 0.09f, -0.02f);
                at.AddChild(arrow);
                if (!fresh)
                {
                    var stuck = arrow.Position;
                    arrow.Position += arrow.Basis.Z * 0.5f;
                    var sticks = arrow.CreateTween();
                    sticks.TweenProperty(arrow, "position", stuck, 0.16f).SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.In);
                    sticks.TweenCallback(Callable.From(() => Sounds.At("arrow-hit", at.Position)));
                }
            }
            stall.Notes[i] = (at, arrow, hangs);
        }
        stall.Pinned.Clear();
        stall.Pinned.AddRange(now.Notes);
    }

    private static void Drop(Good good)
    {
        Handled.All.Remove(good);
        good.Node.QueueFree();
        good.Price.QueueFree();
        good.Coin.QueueFree();
    }

    /// <param name="now">The moment that islands are drawn at.</param>
    public void Draw(double now, float delta)
    {
        _clock += delta;
        _now = now;
        Vector3 me = session.Here.ToGodot();
        foreach (var stall in _stalls.Values)
        {
            foreach (var (place, good) in stall.Lots)
            {
                int cost = stall.View.Lots.FirstOrDefault(l => l.Place == place).Cost;
                Step(good, delta, me, cost.ToString(), cost <= Purse ? Skin.Bright : Skin.Bad);
            }
            foreach (var (note, _, hangs) in stall.Notes)
            {
                Transform3D? at = stall.View.Kind switch
                {
                    ShopKind.Stall => Out(stall.View.Frame, hangs),
                    // Upright on their palm, facing whoever they show it to
                    ShopKind.Hands => traders(stall.View.Trader) is { Shows: true } holds ? new Transform3D(new Basis(Vector3.Up, holds.GlobalRotation.Y + Mathf.Pi) * new Basis(Vector3.Right, -0.35f), holds.LeftPalm + Vector3.Up * 0.12f) : null,
                    _ => CampModel.NoteAt(stall.View.Pose!.Value.Position.ToGodot(), stall.View.Rug, hangs),
                };
                note.Visible = at != null;
                if (at is { } there)
                    note.Transform = there;
            }
            if (stall.Offer is { } offered)
                Step(offered, delta, me, stall.View.Offer is not { } o ? "" : o.Worth == 0 ? "…" : o.Worth.ToString(), Skin.Sun);
        }
        for (int i = _leaving.Count - 1; i >= 0; i--)
        {
            Step(_leaving[i], delta, me, "", default);
            if (_leaving[i].Way < 1f)
                continue;
            Drop(_leaving[i]);
            _leaving.RemoveAt(i);
        }
    }

    private int Purse => session.Data.Trade is { } rules ? session.Pack.CountOf(rules.Coin.Index) : 0;

    private void Step(Good good, float delta, Vector3 me, string price, Color color)
    {
        good.Waits -= delta;
        if (good.Waits <= 0f)
            good.Way = Mathf.MoveToward(good.Way, 1f, delta / good.Takes);
        if (good.Way >= 1f)
            Handled.All.Remove(good);
        if (good.Held != 0 && traders(good.Held) is { Reaches: true } holds)
            good.To = In(good.On, good.Left ? holds.LeftPalm : holds.Palm);
        bool aimed = ReferenceEquals(_aimed, good);
        good.Lift = Mathf.Lerp(good.Lift, aimed ? 1f : 0f, 1f - Mathf.Exp(-12f * delta));
        float k = HandMotion.Smooth(good.Way);
        var at = Out(good.On, good.From.Lerp(good.To, k)) + Vector3.Up * (Mathf.Sin(k * Mathf.Pi) * 0.14f + 0.045f * good.Lift);
        good.Node.Position = at;
        good.Node.Quaternion = good.On == 0 ? good.Lies : new Quaternion(Vector3.Up, Under(good.On).Yaw) * good.Lies;
        good.Node.Scale = Vector3.One * (good.Leaves ? good.Shrinks ? 1f - 0.8f * k * k : 1f : 1f + 0.1f * good.Lift);
        good.Priced = Mathf.MoveToward(good.Priced, good.Way >= 1f && price != "" && at.DistanceTo(me) < ReadFrom ? 1f : 0f, delta * 4f);
        good.Coin.Visible = good.Price.Visible = good.Priced > 0f && price != "";
        if (!good.Price.Visible)
            return;
        good.Price.Text = price;
        good.Price.Position = at + Vector3.Up * (good.High + 0.05f + 0.012f * Mathf.Sin((float)_clock * 2.2f + good.To.X * 9f));
        // Both together are in the middle, as seen from wherever the camera is.
        float large = 1f + 0.35f * good.Lift, wide = Skin.Title.GetStringSize(price, fontSize: good.Price.FontSize).X * good.Price.PixelSize;
        var (right, up) = GetViewport().GetCamera3D() is { } camera ? (camera.GlobalBasis.X, camera.GlobalBasis.Y) : (Vector3.Right, Vector3.Up);
        good.Coin.Visible = price != "…";
        good.Coin.Position = good.Price.Position + (up * 0.055f - right * (wide / 2f + 0.005f)) * large;
        good.Coin.Scale = Vector3.One * large;
        good.Price.Position += right * 0.075f * large;
        good.Price.Modulate = color with { A = (aimed ? 1f : 0.85f) * good.Priced };
        good.Price.OutlineModulate = good.Price.OutlineModulate with { A = 0.9f * good.Priced };
        good.Coin.Modulate = good.Coin.Modulate with { A = good.Priced };
        good.Price.Scale = Vector3.One * large;
    }

    private string NameOf(in ItemStack item) => session.Data.NameOf(item) + (item.Count > 1 ? $" ×{item.Count}" : "");

    // --- What the player does ------------------------------------------------------------------

    /// <summary>Finds what the player looks at, and what they could do with it.</summary>
    /// <param name="way">Where the camera points.</param>
    public void Aim(in MoveState me, Vector3 eye, Vector3 way)
    {
        (Prompt, Act, Other, _aimed, Near, Eye, Way) = ("", null, null, null, false, eye, way);
        if (me.Burden != Burden.None || me.Swimming || me.Climbing || session.Vitals is { Dead: true })
            return;
        Vector3 feet = Out(me.Frame, me.Position.ToGodot());
        ushort on = me.Frame;
        var stall = _stalls.Values.Where(s => s.View.Frame == on && Middle(s.View).DistanceTo(feet) < ShopShape.Reach).MinBy(s => Middle(s.View).DistanceSquaredTo(feet));
        if (stall == null)
            return;
        Near = true;
        var shop = stall.View;
        // Everything there, and how directly they look at it. What is behind them doesn't count.
        float best = 0.955f;
        Action? chosen = null;
        void Look(Vector3 at, Action then, float more = 0f)
        {
            float dot = (at - eye).Normalized().Dot(way) + more;
            if (dot > best)
                (best, chosen) = (dot, then);
        }
        foreach (var lot in shop.Lots)
            if (stall.Lots.TryGetValue(lot.Place, out var good))
                Look(Out(good.On, good.To) + Vector3.Up * 0.08f, () => Lot(shop, lot, good));
        for (int i = 0; i < stall.Notes.Count && i < shop.Notes.Count && shop.Phase == ShopPhase.Open; i++)
        {
            int note = i;
            Look(stall.Notes[i].Node.Position, () => Note(shop, note, stall.Notes[note].Node));
        }
        bool mine = shop.Offer?.By == session.LocalId;
        if (!Hand(shop) || stall.Offer != null)
            Look(stall.Offer?.Node.Position ?? At(shop, ShopShape.OfferAt(shop.Kind)), () => Offer(stall), mine ? 0.02f : 0f);
        // Whoever has no table takes it into their empty hand.
        if (shop.Kind == ShopKind.Hands && stall.Offer == null && traders(shop.Trader) is { Reaches: true } reaches)
            Look(reaches.Palm, () => Trader(stall));
        if (traders(shop.Trader) is { } trader && trader.GlobalPosition.DistanceTo(feet) < ShopShape.Reach + 1f)
            Look(trader.GlobalPosition + Vector3.Up * (shop.Rug ? 0.8f : 1.35f), () => Trader(stall), shop.Rug ? 0.012f : 0f);
        // Whoever has something lying there wants to hear about that.
        if (chosen == null && mine)
            chosen = () => Offer(stall);
        chosen?.Invoke();
    }

    /// <summary>Where what a trader holds out is in the world, or their empty hand.</summary>
    public Vector3? HeldOut(uint trader, bool empty) => !_stalls.TryGetValue(trader, out var stall) ? null : empty ? traders(trader) is { Reaches: true } reaches ? reaches.Palm : null
        : stall.Lots.Values.Select(l => (Vector3?)(l.Node.Position + Vector3.Up * 0.08f)).FirstOrDefault() ?? stall.Notes.Select(n => (Vector3?)n.Node.Position).FirstOrDefault();

    /// <summary>Whether they take what others sell into their hand.</summary>
    private static bool Hand(ShopView shop) => shop.Kind is ShopKind.Rug or ShopKind.Hands;

    private void Lot(ShopView shop, ShopLot lot, Good good)
    {
        _aimed = good;
        string about = lot.Item.Find.Rare ? "\n" + PackView.About(session.Data.KindOf(lot.Item), lot.Item.Find) : "";
        if (Purse < lot.Cost)
            Prompt = $"{NameOf(lot.Item)} for {TradeView.Coins(lot.Cost)}. You have {(Purse == 0 ? "none" : Purse)}{about}";
        else
            (Prompt, Act) = ($"E: buy {NameOf(lot.Item)} for {TradeView.Coins(lot.Cost)}{about}", () => session.Buy(shop, lot));
        if (shop.Kind == ShopKind.Hands)
            (Prompt, Other) = (Prompt + "\nX: see what else they have", () => session.Next(shop));
    }

    private void Offer(Stall stall)
    {
        var shop = stall.View;
        _aimed = stall.Offer;
        if (shop.Offer is { } offer)
        {
            if (offer.By != session.LocalId)
                Prompt = "Someone else is selling something";
            else if (offer.Worth == 0)
                (Prompt, Other) = ("They take a look at it\nX: take it back", () => session.TakeBack(shop));
            else
                (Prompt, Act, Other) = ($"E: sell {NameOf(offer.Item)} for {TradeView.Coins(offer.Worth)}\nX: take it back", () => session.Accept(shop), () => session.TakeBack(shop));
            return;
        }
        if (shop.Phase != ShopPhase.Open || !shop.Bought.Empty)
            return;
        if (session.Pack.Slots[session.Hand] is { Empty: false } held && held.Item != session.Data.Trade?.Coin.Index)
            (Prompt, Act) = ($"E: {(Hand(shop) ? "offer them" : "put down")} {NameOf(held)}{(Hand(shop) ? "" : " to sell")}", () => session.Offer(shop, session.Hand, held.Count));
        else
            Prompt = Hand(shop) ? "Hold something to sell it to them" : "Hold something to put it down here and sell it";
    }

    private void Note(ShopView shop, int index, Node3D node)
    {
        _aimed = node;
        var (job, by) = shop.Notes[index];
        string says = $"“{trade.Describe(job, Yaw, own: by == session.LocalId)}. {TradeView.Coins(job.Pay)} for it”";
        if (by == session.LocalId)
            (Prompt, Other) = ($"{says}\nX: pull your arrow out and give it up", () => session.Unpin(shop, index));
        else if (by != 0)
            Prompt = $"{says}\nSomeone else has taken this on";
        else if (!Enumerable.Range(0, session.Pack.Slots.Count).Any(i => session.Pack.KindIn(i)?.Arrow != null))
            Prompt = $"{says}\nTo take it on, you have to stick an arrow through it";
        else
            (Prompt, Act) = ($"{says}\nE: stick an arrow through it and take it on", () => session.Pin(shop, index));
        if (shop.Kind == ShopKind.Hands && by != session.LocalId)
            (Prompt, Other) = (Prompt + "\nX: see what else they have", () => session.Next(shop));
    }

    /// <summary>Which way they look, for directions.</summary>
    public float Yaw { get; set; }

    private void Trader(Stall stall)
    {
        var shop = stall.View;
        int done = session.Jobs.ToList().FindIndex(trade.CanBePaid);
        if (shop.Offer?.By == session.LocalId || Hand(shop) && done < 0 && shop.Phase == ShopPhase.Open && session.Pack.Slots[session.Hand] is { Empty: false } held && held.Item != session.Data.Trade?.Coin.Index)
        {
            Offer(stall);
            return;
        }
        if (done >= 0)
        {
            var job = session.Jobs[done];
            (Prompt, Act) = ($"E: {(job.Kind == JobKind.Bring ? $"hand over {job.Count} {session.Data.Find(job.What)?.Name.ToLowerInvariant()}" : "tell them that it's done")} for {TradeView.Coins(job.Pay)}", () => session.HandIn(shop, done));
            return;
        }
        if (shop.Phase == ShopPhase.Unfolds)
            return;
        if (shop.Phase == ShopPhase.Folds)
        {
            Prompt = "They pack up their things";
            return;
        }
        string wants = shop.Wants.Count == 0 ? "" : $"They pay more for {Listed(shop.Wants.Select(w => session.Data.Items[w].Name.ToLowerInvariant()).ToList())}\n";
        Prompt = $"{wants}They have {TradeView.Coins(shop.Purse)} left to buy things with";
        // Work that someone else wrote down can only be given up by saying so.
        if (session.Jobs.Count == 0 || session.Jobs.Any(j => shop.Notes.Any(n => n.By == session.LocalId && n.Job.Kind == j.Kind && n.Job.What == j.What)))
            return;
        var last = session.Jobs[^1];
        bool sure = _sure.Job?.What == last.What && _clock < _sure.Until;
        (Prompt, Other) = (Prompt + $"\nX: {(sure ? "once more to really give up" : "give up")} “{trade.Describe(last, Yaw, own: true)}”", () =>
        {
            if (sure)
                session.Renounce(shop, session.Jobs.Count - 1);
            _sure = sure ? default : (last, _clock + 3.0);
        });
    }

    private static string Listed(IReadOnlyList<string> all) => all.Count < 2 ? string.Concat(all) : string.Join(", ", all.Take(all.Count - 1)) + " and " + all[^1];
}
