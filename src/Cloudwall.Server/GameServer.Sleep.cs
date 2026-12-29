using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>
/// People who are away. Their body lies asleep where they left, and can be hurt, killed and robbed there. Hunger and cold leave
/// it alone. Everything that happens to it goes straight into the player book, where its owner finds it when they are back.
/// </summary>
public sealed partial class GameServer
{
    /// <summary>What a sleeper has instead of a connection.</summary>
    private const int NoPeer = -1;
    /// <summary>How far a body can fall, which is more than the land is high.</summary>
    private const float DeepestFall = 600f;
    /// <summary>The ground takes a moment until it can be stood on where it changed.</summary>
    private const uint SettleTicks = 5;
    private const uint OldSleepersTicks = 20 * SimConfig.TickRate;

    private readonly Dictionary<uint, ServerPlayer> _sleepers = [];
    /// <summary>Bodies under which something changed, and when to look whether they fall.</summary>
    private readonly Dictionary<uint, Falling> _unsettled = [];
    private readonly List<uint> _underneath = [];

    /// <param name="When">The tick when to look.</param>
    /// <param name="Left">How they moved when they fell asleep, if that has yet to be played out.</param>
    /// <param name="Unknown">Whether nobody was there since the server started, so that there may be no ground yet.</param>
    private readonly record struct Falling(uint When, MoveState? Left = null, bool Unknown = false);

    /// <summary>The bed of each player who has one, by key.</summary>
    private readonly Dictionary<string, uint> _beds = [];

    internal int SleeperCount => _sleepers.Count;

    /// <summary>For tests: how a sleeper is doing.</summary>
    internal Vitals? BodyOf(string key) => SleeperOf(key)?.Vitals;

    /// <summary>Puts a body higher up, as if it had come to rest on something. For tests, where nothing but the ground is solid.</summary>
    internal void LiftSleeper(uint id, float by)
    {
        var body = _sleepers[id];
        body.State.Position.Y += by;
        body.World.Y += by;
        Changed(body);
    }

    /// <summary>Someone who plays or sleeps.</summary>
    private bool TryPerson(uint id, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ServerPlayer? person) =>
        _players.TryGetValue(id, out person) || _sleepers.TryGetValue(id, out person);

    private IEnumerable<ServerPlayer> People => _players.Values.Concat(_sleepers.Values);

    // --- Falling asleep and waking up -----------------------------------------------------------

    /// <summary>Lays everyone down who was here when the server stopped.</summary>
    private void LoadSleepers()
    {
        if (_options.Data.Sleep == null)
            return;
        uint placed = 0;
        // Whoever was in the middle of a flight or fall comes first.
        foreach (var (key, found) in _book.All.OrderBy(b => b.Value.Sleep.Since > 0).ToList())
        {
            var record = found;
            MoveState? left = null;
            if (record.Sleep.Since <= 0)
            {
                // Whoever was playing when the server stopped fell asleep only now. That is saved, or their time would begin anew at every start.
                left = record.State;
                _book.Update(key, record = record with { Sleep = new Sleep(Clock()) });
            }
            if (!Frames.Has(record.State.Frame))
                continue;
            var body = new ServerPlayer(NoPeer, _nextId++, record.Name, key)
            {
                Start = record.Start, Guise = record.Guise ?? Guise.Plain(record.Figure), Identity = record.Identity, State = record.State, BedReady = record.BedReady, ClanReady = record.ClanReady, Sleep = record.Sleep, Powers = record.Powers,
            };
            body.Vitals = VitalsFor(body, record);
            LieDown(body, record);
            // How well they glide isn't saved, as it depends on what they carry.
            if (left is { } flying)
            {
                left = flying with { Glider = GliderOf(body), Slow = body.State.Slow };
                // A flight that the server ended is one like any other. Saved once they have landed.
                if (flying.Gliding && body.BestGlider >= 0)
                    WearOut(body, body.BestGlider);
            }
            // The floor below them may be gone, or they were in the middle of a fall. A few at a time, as there may be many.
            if (_sleepers.ContainsKey(body.Id))
                _unsettled[body.Id] = new Falling(CurrentTick + 1 + placed++ / 4, left, Unknown: true);
        }
    }

    /// <summary>Leaves the body of someone who just left. Call once they are remembered.</summary>
    private void FallAsleep(ServerPlayer p)
    {
        if (_options.Data.Sleep == null || _book.Find(p.Key) is not { } record)
            return;
        var body = new ServerPlayer(NoPeer, _nextId++, p.Name, p.Key)
        {
            Start = p.Start, Guise = p.Guise, Identity = p.Identity, State = p.State, Vitals = p.Vitals, Powers = p.Powers, BedReady = p.BedReady, ClanReady = p.ClanReady, Sleep = new Sleep(Clock()), Last = p.Last,
            // The log that just slid off their shoulder does them no harm.
            NextCrushTick = p.NextCrushTick,
        };
        LieDown(body, record);
        if (_sleepers.ContainsKey(body.Id))
        {
            Settle(body, record.State);
            // Leaving is no way out of being poisoned either.
            float poison = body.Vitals.Poison;
            body.Vitals.Poison = 0f;
            if (_sleepers.ContainsKey(body.Id) && Hurt(body, poison, DeathCause.Poison, by: p.PoisonedBy))
                TellOfPoison(body, p.PoisonedBy);
        }
        else
            Remember(body);
    }

    private void LieDown(ServerPlayer body, PlayerRecord record)
    {
        LoadJobs(body, record);
        LoadPack(body, record);
        body.State.LetGo();
        body.World = PlaceOf(body);
        // Nobody may be hurt or robbed where newcomers arrive, so bodies would only pile up there. Whoever left in the air has to land first.
        if (body.Sleep.Fate == SleepFate.Killed || Overslept(body) || Peaceful(body) && (body.State.Grounded || body.State.Climbing || body.State.Swimming))
            return;
        body.Ground = StandingAt(body);
        _sleepers[body.Id] = body;
        _grid.Set(body.Id, body.World);
        Flatten(body);
    }

    private bool Peaceful(ServerPlayer body) => _options.Data.Combat is { } rules && InPeace(body, rules);

    /// <summary>Others see them lying there, and arrows fly over them.</summary>
    private static void Flatten(ServerPlayer body)
    {
        bool swims = body.State.Swimming;
        body.State.Calm();
        body.State.Velocity = default;
        body.State.Flags = MoveFlags.Down | (swims ? MoveFlags.Swimming : MoveFlags.Grounded);
        body.State.Down = 1;
    }

    private bool Overslept(ServerPlayer body) => Clock() - body.Sleep.Since > _options.Data.Sleep!.SleepDays * 86400.0;

    /// <summary>Takes a body out of the world, as its owner is back, dead, or has been away for too long.</summary>
    private void ForgetSleeper(ServerPlayer body)
    {
        _sleepers.Remove(body.Id);
        _unsettled.Remove(body.Id);
        _grid.Remove(body.Id);
    }

    private ServerPlayer? SleeperOf(string key) => _sleepers.Values.FirstOrDefault(s => s.Key == key);

    /// <summary>Tells someone who is back how long they were away, and what happened to them.</summary>
    private void SendSlept(ServerPlayer p, Sleep sleep)
    {
        if (sleep.Since == 0)
            return;
        _writer.Begin(MessageType.Slept).VarUInt((uint)Math.Clamp(Clock() - sleep.Since, 0, uint.MaxValue));
        _writer.Byte((byte)sleep.Fate);
        _writer.Byte((byte)sleep.Cause);
        _writer.String(NameFor(p, sleep.By));
        _writer.Byte((byte)p.Woke);
        Send(p.Peer, Delivery.Reliable);
    }

    /// <summary>The name of someone, if this player knows them.</summary>
    private string NameFor(ServerPlayer p, string? key) => key is { Length: > 0 } && _book.HaveMet(p.Key, key) ? _book.Find(key)?.Name ?? _byPeer.Values.FirstOrDefault(o => o.Key == key)?.Name ?? "" : "";

    // --- What happens to bodies -----------------------------------------------------------------

    /// <summary>Call once per tick.</summary>
    private void UpdateSleepers()
    {
        foreach (var s in _sleepers.Values)
            if (s.State.Frame != 0)
            {
                s.World = PlaceOf(s);
                _grid.Set(s.Id, s.World);
            }
        if (_unsettled.Count > 0)
            foreach (var (id, falling) in _unsettled.ToList())
                if (CurrentTick >= falling.When)
                {
                    _unsettled.Remove(id);
                    if (!_sleepers.TryGetValue(id, out var s))
                        continue;
                    if (falling.Unknown)
                    {
                        // Asking about a place is what makes the ground there.
                        _collision.Sweep(s.World, new Vector3(0f, -0.01f, 0f), out _);
                        _unsettled[id] = new Falling(CurrentTick + SettleTicks, falling.Left);
                    }
                    else
                        Settle(s, falling.Left);
                }
        if (CurrentTick % OldSleepersTicks == 0 && _sleepers.Count > 0)
            foreach (var s in _sleepers.Values.Where(Overslept).ToList())
                ForgetSleeper(s);
    }

    /// <summary>Something changed near a place, so whoever sleeps there may fall, or be lifted.</summary>
    private void Unsettle(Vector3 at, float radius)
    {
        if (_sleepers.Count == 0)
            return;
        _underneath.Clear();
        _grid.Query(at, radius, _underneath);
        foreach (uint id in _underneath)
            if (_sleepers.TryGetValue(id, out var s) && (s.State.Frame == 0 || FrameTable.IsShip(s.State.Frame)) && new Vector2(s.World.X - at.X, s.World.Z - at.Z).Length() <= radius)
                _unsettled[id] = _unsettled.GetValueOrDefault(id) with { When = CurrentTick + SettleTicks };
    }

    private float StandingAt(ServerPlayer body) => body.State.Frame == 0 && _terrain != null ? _terrain.Map.StandingHeightAt(body.World.X, body.World.Z) : float.NaN;

    /// <summary>Lets a body come to rest on whatever is below it, or lifts it out of ground that rose.</summary>
    /// <param name="left">How someone moved who just left, perhaps in the middle of a fall.</param>
    private void Settle(ServerPlayer body, MoveState? left)
    {
        bool fellAsleep = left != null;
        var state = left ?? body.State;
        bool glides = fellAsleep && state.Gliding;
        // Over the void a glider still takes them as far as it would have, if there is anything within reach.
        if (glides && !_collision.Sweep(body.World, new Vector3(0f, -DeepestFall, 0f), out _)
            && Islands?.LandingFrom(body.World, state.Glider / 10f * state.GlidePace, state.Stamina, CurrentTick) is var (frame, place))
            PutOn(body, frame, place + new Vector3(0f, 0.5f, 0f), FacingOf(body));
        float speed = fellAsleep && !state.Grounded && !state.Climbing && !state.Swimming ? MathF.Max(0f, -state.Velocity.Y) : 0f;
        float ground = StandingAt(body), before = body.World.Y;
        Vector3 feet = body.World;
        // Not for someone below the surface, such as in a cellar.
        if (ground > feet.Y && feet.Y >= body.Ground - StandingSlack)
            feet.Y = ground;
        // Even there, as nothing is solid above the stairs of a new cellar.
        if (_collision.WaterAt(feet, out _) is var surface && surface - feet.Y > Locomotion.FloatDepth)
            feet.Y = surface - Locomotion.FloatDepth;
        else if (_collision.Sweep(feet + new Vector3(0f, 0.05f, 0f), new Vector3(0f, -DeepestFall, 0f), out var hit))
        {
            feet.Y += MathF.Min(0f, 0.05f + hit.Travel.Y);
            if (_collision.WaterAt(feet, out _) is var above && above - feet.Y > Locomotion.FloatDepth)
                feet.Y = above - Locomotion.FloatDepth;
        }
        else if (ground <= feet.Y)
            feet.Y = ground;
        else if (_terrain != null && body.State.Frame == 0 && _terrain.Map.Inside(feet) != null)
        {
            // In a cellar whose walls and floor are not there yet
        }
        else if (!fellAsleep && ground > feet.Y)
            // The cellar around them is gone.
            feet.Y = ground;
        else
        {
            Die(body, DeathCause.Void);
            return;
        }
        // They may have flown high above an island that they lie on now, or the other way round.
        PutOn(body, Frames.FrameUnder(feet, body.State.Frame, CurrentTick, _collision), feet, FacingOf(body));
        body.Ground = StandingAt(body);
        _grid.Set(body.Id, body.World);
        float depth = _collision.WaterAt(feet, out _) - feet.Y, fell = before - feet.Y;
        if (depth > 0f)
        {
            body.State.Set(MoveFlags.Swimming, depth >= Locomotion.FloatDepth - 0.05f);
            body.State.Set(MoveFlags.Grounded, !body.State.Swimming);
        }
        // Someone who holds on to a wall slides down it, and a glider sets them down gently. Leaving must not be a way out of a fall, though.
        if (!(fellAsleep && (state.Climbing || glides)) && (fell > 0f || speed > 0f) && _options.Data.Combat is { } rules)
        {
            float harm = body.Vitals.Share(rules.FallHarm(MathF.Min(Locomotion.MaxFallSpeed, MathF.Sqrt(speed * speed + 2f * Locomotion.Gravity * MathF.Max(0f, fell)))));
            if (depth > 0f)
                harm *= MathF.Max(0f, 1f - depth / CombatRules.SoftWater);
            if (Hurt(body, harm, DeathCause.Fell))
                return;
        }
        if (fellAsleep || MathF.Abs(fell) > 0.02f)
            Changed(body);
        if (Peaceful(body))
            ForgetSleeper(body);
    }

    /// <summary>Remembers what happened to a body, and shows it to everyone anew.</summary>
    private void Changed(ServerPlayer body)
    {
        body.ShownHeld = HeldCode(body);
        Remember(body);
        _entered.Clear();
        _entered.Add(body);
        foreach (var p in _byPeer.Values)
            if (p.Visible.Remove(body.Id))
            {
                _writer.Begin(MessageType.EntitiesLeave).VarUInt(1);
                _writer.VarUInt(body.Id);
                Send(p.Peer, Delivery.Reliable);
                SendEntered(p);
            }
    }

    /// <summary>Someone was killed asleep. Until they are back, nothing of them is in the world, or they could be killed over and over.</summary>
    private void DieAsleep(ServerPlayer body, DeathCause cause, ServerPlayer? by)
    {
        LosePack(body, cause, HowOf(cause, body, by) + " while asleep");
        body.Vitals = Vitals.Fresh(MostHealth(body));
        body.Sleep = body.Sleep with { Fate = SleepFate.Killed, Cause = cause, By = by?.Key };
        ForgetSleeper(body);
        Remember(body);
    }

    private Slumber SlumberOf(ServerPlayer p) => !p.Asleep ? Slumber.Awake : p.Pack.Empty || Spared(p) ? Slumber.Robbed : Slumber.Asleep;

    /// <summary>Whether they already lost what a sleeper can lose.</summary>
    private static bool Spared(ServerPlayer body) => body.Sleep.Fate == SleepFate.Robbed;

    private bool OnRob(ServerPlayer p, ref PacketReader r)
    {
        uint id = r.UInt32();
        if (!r.Complete)
            return false;
        // Someone else may have been quicker, or they woke up.
        if (!_sleepers.TryGetValue(id, out var body) || SlumberOf(body) != Slumber.Asleep || body.State.Frame != p.State.Frame || !MayHaul(p) || Objects == null
            || Vector3.Distance(body.World, p.World) > SleepRules.RobReach + 0.5f || !Sees(p, body.World + new Vector3(0f, 0.4f, 0f))
            || _options.Data.Combat is not { } rules || InPeace(body, rules) || InPeace(p, rules))
            return true;
        LosePack(body, DeathCause.Slain, $"robbed by {p.Name} while asleep");
        Happened(p, body, "robbed");
        body.Sleep = body.Sleep with { Fate = SleepFate.Robbed, By = p.Key };
        p.LeftAMark = true;
        Changed(body);
        return true;
    }

    /// <summary>What a sleeper loses. Fractions add up from stack to stack, so that half of ten single things is five of them.</summary>
    private ItemStack[] TakeFrom(ServerPlayer body)
    {
        if (Spared(body))
            return [];
        float share = _options.Data.Sleep?.SleeperLoses ?? 1f, owed = 0f;
        var taken = new List<ItemStack>();
        for (int i = 0; i < body.Pack.All.Count; i++)
        {
            int count = body.Pack.All[i].Count;
            owed += count * share;
            int some = Math.Min(count, (int)MathF.Floor(owed + 1e-3f));
            owed -= some;
            if (some > 0)
                taken.Add(body.Pack.Take(i, some));
        }
        return [.. taken];
    }

    // --- Beds -----------------------------------------------------------------------------------

    /// <summary>Makes this the bed of someone. Everyone has only one.</summary>
    private void Claim(ServerPlayer p, uint bed)
    {
        if (_beds.TryGetValue(p.Key, out uint old) && old != bed && _pieceInfo.TryGetValue(old, out var before))
        {
            before.Sleeper = "";
            _unsavedPieces.Add(old);
        }
        var info = _pieceInfo[bed];
        if (info.Sleeper != p.Key)
            ForgetBed(info);
        info.Sleeper = p.Key;
        _beds[p.Key] = bed;
        _unsavedPieces.Add(bed);
        p.BedToSend = true;
    }

    private void UseBed(ServerPlayer p, uint id)
    {
        var info = _pieceInfo[id];
        // Whoever slept there before may no longer be welcome.
        if (info.Sleeper is { Length: > 0 } other && other != p.Key && Allowed(other, info.Owner))
            Refuse(p, BuildProblem.TakenBed);
        else if (info.Sleeper != p.Key)
            Claim(p, id);
        else
            p.BedToSend = true;
    }

    /// <summary>Someone is no longer welcome, and nor is their bed.</summary>
    private void TakeBedFrom(string friend, string owner)
    {
        if (!_beds.TryGetValue(friend, out uint id) || !_pieceInfo.TryGetValue(id, out var info) || info.Owner != owner)
            return;
        ForgetBed(info);
        info.Sleeper = "";
        _unsavedPieces.Add(id);
    }

    /// <summary>A bed is gone.</summary>
    private void ForgetBed(PieceInfo info)
    {
        if (info.Sleeper.Length == 0 || !_beds.Remove(info.Sleeper))
            return;
        foreach (var p in _byPeer.Values)
            p.BedToSend |= p.Key == info.Sleeper;
    }

    private void SendBed(ServerPlayer p)
    {
        p.BedToSend = false;
        _writer.Begin(MessageType.Bed).VarUInt(_beds.GetValueOrDefault(p.Key));
        _writer.VarUInt((uint)Math.Clamp(p.BedReady - Clock(), 0, int.MaxValue));
        Send(p.Peer, Delivery.Reliable);
    }

    /// <summary>Where someone wakes up beside their bed, or null if that doesn't work now.</summary>
    private Vector3? BesideBed(ServerPlayer p)
    {
        if (_options.Data.Sleep is not { } rules || Builds == null || !_beds.TryGetValue(p.Key, out uint id) || Builds.Find(id) is not var (building, bed) || !Allowed(p, _pieceInfo[id].Owner))
            return null;
        if (Clock() < p.BedReady)
        {
            p.Woke = Waking.BedNotReady;
            return null;
        }
        if (RoomBeside(building, bed) is not { } spot)
        {
            p.Woke = Waking.NoRoom;
            return null;
        }
        p.Woke = Waking.Bed;
        p.BedReady = Clock() + (long)(rules.BedMinutes * 60f);
        p.BedToSend = true;
        return spot;
    }

    /// <summary>Somewhere to stand near a bed, in the same room, or null if everything is in the way.</summary>
    private Vector3? RoomBeside(Building building, Piece bed)
    {
        var (x, level, z, _) = bed.At;
        Vector3 middle = building.MiddleOf(PieceShape.Floor, new Place(x, level, z)) + new Vector3(0f, 0.05f, 0f);
        Vector3 above = building.MiddleOf(PieceShape.Bed, bed.At) + new Vector3(0f, 0.6f, 0f);
        foreach (var (dx, dz) in ((int, int)[])[(0, 0), (1, 0), (-1, 0), (0, 1), (0, -1)])
        {
            if (building.At(new Slot(SlotKind.Cell, x + dx, level, z + dz))?.Shape is not (PieceShape.Floor or PieceShape.Foundation))
                continue;
            foreach (var (aside, ahead) in ((float, float)[])[(0f, 0f), (0.6f, 0f), (-0.6f, 0f), (0f, 0.6f), (0f, -0.6f), (1f, 0f), (-1f, 0f), (0f, 1f), (0f, -1f)])
            {
                Vector3 spot = middle + Vector3.Transform(new Vector3(dx * PieceForm.Grid + aside, 0f, dz * PieceForm.Grid + ahead), building.Turn);
                if (!Builds!.PiecesNear(spot, 3f).Any(n => BuildingMap.Touches(n.Building.BoxesOf(n.Piece), spot)) && Objects?.Blocks(spot) != true
                    && !_collision.WallBetween(above, spot + new Vector3(0f, 1f, 0f)))
                    return spot;
            }
        }
        return null;
    }
}
