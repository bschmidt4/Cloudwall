using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>
/// Fire in the grass. Bolts of fire, burning arrows, powder and lightning light it. It creeps on with the wind until it has used itself up,
/// burns whoever stands in it, and roasts food. It never enters anyone's claim, so nobody can burn a base down with it, and rain puts it out.
/// </summary>
public sealed partial class GameServer
{
    /// <summary>How often fire spreads and burns people, in ticks.</summary>
    private const uint SpreadFireEvery = 10, ScorchEvery = 15;
    /// <summary>How many squares may burn at once in the whole world, how many burnt ones it remembers, how many of those one player can be to blame for, or nobody else could light any more, and how many steps one fire can go from where it began.</summary>
    private const int MostBurning = 600, MostSquares = 4000, MostSquaresEach = 800, FireSteps = 9;
    /// <summary>From how far away players hear of fires.</summary>
    /// <remarks>They are told of more after every few steps.</remarks>
    private const float FiresSeen = 260f, FiresAgain = 30f;
    private const uint NewsTicks = 25;
    private const float ScorchHarm = 3f, FlameHeight = 1.3f;
    /// <summary>How close to a campfire an archer lights their arrow at it, and food roasts.</summary>
    private const float LightReach = 2.2f, RoastReach = 1.5f;
    private const float FireArrowHarm = 5f;

    /// <summary>For how long rain can't put out what lightning lit, at least and at most.</summary>
    private const int LeastHeldTicks = 6 * SimConfig.TickRate, MostHeldTicks = 11 * SimConfig.TickRate;
    /// <summary>How likely each square beside the one that lightning strikes burns as well.</summary>
    private const float StrikeSpreads = 0.6f;

    /// <summary>What else the server knows of a burning square: how many steps it can still go, who lit it, and until when rain doesn't put it out.</summary>
    private readonly record struct Spreading(int Steps, ServerPlayer? By, uint Holds = 0);

    private readonly Dictionary<(int X, int Z), Spreading> _spreading = [];
    /// <summary>Whose fault each square is, also long after it went out, and how many there are for each of them.</summary>
    private readonly Dictionary<(int X, int Z), string> _litBy = [];
    private readonly Dictionary<string, int> _litEach = [];
    /// <summary>Goes up whenever a square catches fire or is put out, so that nobody has to look for news in vain.</summary>
    private uint _fireNews;
    private readonly List<(int X, int Z)> _squares = [];

    /// <summary>For tests and pictures.</summary>
    internal int BurningSquares => _spreading.Count;

    private static bool Grassy(Biome biome) => biome is Biome.Meadow or Biome.Highlands or Biome.Forest or Biome.Jungle or Biome.Swamp or Biome.Mountains;

    private bool Rains(Biome biome) => SkyOver(biome).Falling >= SkyState.Wets;

    /// <summary>Whether someone stands in grass that hides them a little: not on a road, a rock, snow, a floor or where it has burnt.</summary>
    private bool InGrass(ServerPlayer p)
    {
        var at = p.State.Position;
        var flat = new Vector2(at.X, at.Z);
        if (p.State.Frame != 0)
            return ShapeOf(p.State.Frame) is { } shape && Grassy(shape.Biome) && MathF.Abs(shape.GroundAt(at.X, at.Z) - at.Y) < 0.4f && shape.Fertile(flat, 0.5f);
        if (_terrain == null || Frames.Fires.Squares.ContainsKey(Wildfire.SquareAt(at.X, at.Z)))
            return false;
        var land = _terrain.Map.Land;
        int x = (int)MathF.Floor(at.X), z = (int)MathF.Floor(at.Z);
        return land.BiomeAt(x, z) is var biome && Grassy(biome) && !land.IsRoad(x, z) && MathF.Abs(_terrain.Map.HeightAt(at.X, at.Z) - at.Y) < 0.4f && !(biome == Biome.Mountains && at.Y > SnowFrom);
    }

    /// <summary>Whether grass grows there that could catch fire now.</summary>
    /// <param name="wet">Whether it does so even in the rain.</param>
    private bool CanBurn((int X, int Z) square, ServerPlayer? by, out float ground, bool wet = false)
    {
        ground = 0f;
        if (_terrain == null || Frames.Fires.Squares.Count >= MostSquares || Frames.Fires.Squares.ContainsKey(square) || by != null && _litEach.GetValueOrDefault(by.Key) >= MostSquaresEach)
            return false;
        var land = _terrain.Map.Land;
        var middle = Wildfire.MiddleOf(square);
        int x = (int)MathF.Floor(middle.X), z = (int)MathF.Floor(middle.Y);
        var biome = land.BiomeAt(x, z);
        if (!Grassy(biome) || !wet && Rains(biome) || land.IsRoad(x, z))
            return false;
        ground = _terrain.Map.HeightAt(middle.X, middle.Y);
        if (!float.IsFinite(ground) || land.WaterAt(middle.X, middle.Y, out _) > ground - 0.1f || biome == Biome.Mountains && ground > SnowFrom)
            return false;
        // Too steep for grass
        float dx = _terrain.Map.HeightAt(middle.X + 1f, middle.Y) - ground, dz = _terrain.Map.HeightAt(middle.X, middle.Y + 1f) - ground;
        if (!(dx * dx + dz * dz < 0.55f))
            return false;
        var at = new Vector3(middle.X, ground, middle.Y);
        if (land.Starts.Any(s => new Vector2(s.X, s.Z) is var start && Vector2.Distance(start, middle) < (_options.Data.Combat?.Peace ?? 0f)))
            return false;
        int reach = _options.Data.Building?.ClaimReach ?? 0;
        return Builds?.PiecesNear(at, reach).Any() != true && !_terrain.Map.Cellars.Any(c => !c.Natural && c.DistanceTo(middle.X, middle.Y) <= reach) && !Planted(square);
    }

    private bool Planted((int X, int Z) square)
    {
        if (Crops == null)
            return false;
        for (int i = 0; i < Wildfire.Size * Wildfire.Size; i++)
            if (Crops.At(square.X * Wildfire.Size + i % Wildfire.Size, square.Z * Wildfire.Size + i / Wildfire.Size) != null)
                return true;
        return false;
    }

    /// <summary>From here on there is mostly snow in the mountains.</summary>
    private const float SnowFrom = 56f;

    /// <summary>Sets the grass on fire where something hot came down.</summary>
    /// <param name="wet">Whether that works in the rain, which then puts it out again.</param>
    internal void Ignite(Vector3 at, ServerPlayer? by, int steps = FireSteps, bool wet = false)
    {
        var square = Wildfire.SquareAt(at.X, at.Z);
        if (_spreading.Count < MostBurning && CanBurn(square, by, out float ground, wet) && MathF.Abs(at.Y - ground) < 2.5f)
            Catch(square, ground, steps, by, CurrentTick);
    }

    /// <summary>Where lightning strikes, a patch of the ground burns, also in the rain and on islands. That lasts a while, whatever the weather.</summary>
    /// <param name="at">Measured from the middle of the island, if it is one.</param>
    /// <param name="from">When it strikes. Everyone has to hear of it before that, or the flames would come after the lightning.</param>
    internal void Kindle(ushort island, Vector3 at, uint from)
    {
        var (x, z) = Wildfire.SquareAt(at.X, at.Z);
        var shape = island == 0 ? null : ShapeOf(island);
        if (island != 0 && (shape == null || !Grassy(shape.Biome)))
            return;
        List<((int X, int Z), Blaze)>? aboard = null;
        for (int i = 0; i < 9; i++)
        {
            var square = (x + i % 3 - 1, z + i / 3 - 1);
            if (i != 4 && Random.Shared.NextSingle() >= StrikeSpreads)
                continue;
            uint holds = from + (uint)Random.Shared.Next(LeastHeldTicks, MostHeldTicks);
            if (shape == null)
            {
                if (_spreading.Count < MostBurning && CanBurn(square, null, out float ground, wet: true) && MathF.Abs(at.Y - ground) < 2.5f)
                    Catch(square, ground, FireSteps, null, from, holds, sudden: true);
                continue;
            }
            var middle = Wildfire.MiddleOf(square);
            float soil = shape.GroundAt(middle.X, middle.Y);
            if (!(MathF.Abs(at.Y - soil) < 2.5f) || !shape.Fertile(middle, 1.5f))
                continue;
            var blaze = new Blaze(from, holds, soil, Sudden: true);
            Frames.Strike(island, square, blaze, CurrentTick);
            (aboard ??= []).Add((square, blaze));
        }
        if (aboard == null)
            return;
        WriteFires(island, aboard);
        SendAround(Frames.At(island, CurrentTick).ToWorld(at), StrikeSeen);
    }

    private void WriteFires(ushort island, List<((int X, int Z) Square, Blaze Blaze)> news)
    {
        _writer.Begin(MessageType.Fires).UInt16(island);
        _writer.VarUInt((uint)news.Count);
        foreach (var (square, blaze) in news)
        {
            _writer.Int16((short)square.X);
            _writer.Int16((short)square.Z);
            _writer.UInt32(blaze.From);
            _writer.UInt32(blaze.Until);
            _writer.Single(blaze.Ground);
            _writer.Bool(blaze.Sudden);
        }
    }

    /// <summary>How fast the air above campfires rises at a place.</summary>
    private float RisesFrom(Vector3 at)
    {
        float most = 0f;
        foreach (var fire in Objects?.BurningNear(at, FireShape.LiftHeight + 1f) ?? [])
            if (FireShape.LiftAt(fire, at) is var lift && lift > most && !_collision.WallBetween(fire + FireShape.Seen, at + FireShape.Seen))
                most = lift;
        return most;
    }

    /// <param name="from">When it begins to burn.</param>
    /// <param name="holds">Until when rain doesn't put it out.</param>
    private void Catch((int X, int Z) square, float ground, int steps, ServerPlayer? by, uint from, uint holds = 0, bool sudden = false)
    {
        _fireNews++;
        if (by != null)
        {
            _litBy[square] = by.Key;
            _litEach[by.Key] = _litEach.GetValueOrDefault(by.Key) + 1;
        }
        Frames.Fires.Set(square, new Blaze(from, from + Wildfire.BurnTicks + (uint)Random.Shared.Next(3 * SimConfig.TickRate), ground, sudden));
        _spreading[square] = new Spreading(steps, by, holds);
    }

    private void Forget((int X, int Z) square)
    {
        Frames.Fires.Remove(square);
        if (_litBy.Remove(square, out string? key) && --_litEach[key] == 0)
            _litEach.Remove(key);
    }

    /// <summary>Lets fires go on, and forgets those of which nothing can be seen any more. Call once per tick.</summary>
    private void SpreadFires()
    {
        if (CurrentTick % ScorchEvery == 0)
            ScorchAboard();
        if (Frames.Fires.Squares.Count == 0)
            return;
        if (CurrentTick % (30 * SimConfig.TickRate) == 0)
            foreach (var square in Frames.Fires.Squares.Where(s => Wildfire.Over(s.Value, CurrentTick)).Select(s => s.Key).ToList())
                Forget(square);
        if (_spreading.Count == 0)
            return;
        if (CurrentTick % SpreadFireEvery == 0)
        {
            _squares.Clear();
            _squares.AddRange(_spreading.Keys);
            foreach (var square in _squares)
                GoOn(square);
        }
        if (CurrentTick % ScorchEvery == 0)
            Scorch();
    }

    private void GoOn((int X, int Z) square)
    {
        var blaze = Frames.Fires.Squares[square];
        if (CurrentTick >= blaze.Until)
        {
            _spreading.Remove(square);
            return;
        }
        var middle = Wildfire.MiddleOf(square);
        var sky = SkyOver(_terrain!.Map.Land.BiomeAt((int)MathF.Floor(middle.X), (int)MathF.Floor(middle.Y)));
        if (sky.Falling >= SkyState.Wets)
        {
            if (CurrentTick < _spreading[square].Holds)
                return;
            // Not all at once
            if (Random.Shared.NextSingle() < 0.12f + 0.3f * sky.Falling)
            {
                Frames.Fires.Set(square, blaze with { Until = Math.Max(CurrentTick, blaze.From) });
                _fireNews++;
                _spreading.Remove(square);
            }
            return;
        }
        var (steps, by, _) = _spreading[square];
        if (steps <= 0 || Wildfire.Burning(blaze, CurrentTick) < 1f || _spreading.Count >= MostBurning)
            return;
        int way = Random.Shared.Next(8);
        var (dx, dz) = (way switch { 0 or 1 or 7 => 1, 3 or 4 or 5 => -1, _ => 0 }, way switch { 1 or 2 or 3 => 1, 5 or 6 or 7 => -1, _ => 0 });
        // Quickly before the wind, and hardly against it
        float along = Vector2.Dot(Vector2.Normalize(new Vector2(dx, dz)), SkyState.WindWay);
        if (Random.Shared.NextSingle() > 0.34f + along * (0.22f + 0.3f * MathF.Min(1f, sky.Wind)))
            return;
        var next = (square.X + dx, square.Z + dz);
        // A little later than now, so that everyone hears of it before hot air rises there. Otherwise gliders would jump.
        if (CanBurn(next, by, out float ground) && MathF.Abs(ground - blaze.Ground) < 2.5f)
            Catch(next, ground, steps - 1, by, CurrentTick + NewsTicks);
    }

    private const float LavaHarm = 12f;

    /// <summary>The same on islands whose fires never go out, and for whoever wades through lava.</summary>
    private void ScorchAboard()
    {
        if (_options.Data.Combat is not { } combat)
            return;
        foreach (var p in _players.Values.ToList())
            if (p.State.Frame != 0 && Frames.StruckOn(p.State.Frame) is { } struck && struck.Squares.TryGetValue(Wildfire.SquareAt(p.State.Position.X, p.State.Position.Z), out var lit) && Wildfire.Burning(lit, CurrentTick) >= 0.5f
                && p.State.Position.Y - lit.Ground is >= -1f and <= FlameHeight && !SparedByFire(p, combat))
                Hurt(p, ScorchHarm, DeathCause.Burnt);
        foreach (var p in _players.Values.ToList())
        {
            if (IslandOf(p) is not { Wonders: { } its } shape || !its.Burns && its.Stream != StreamKind.Lava || p.Soars != null || InPeace(p, combat))
                continue;
            Vector3 at = p.State.Position;
            bool lava = its.Stream == StreamKind.Lava && shape.StreamAt(at.X, at.Z, out _) > at.Y - 0.1f;
            if (!lava && (shape.Embers?.Squares.TryGetValue(Wildfire.SquareAt(at.X, at.Z), out var blaze) != true || at.Y - blaze.Ground is < -1f or > FlameHeight || DodgesNow(p)
                || _wards.Any(w => Vector3.Distance(PlaceOf(w), p.World + new Vector3(0f, 1f, 0f)) <= w.Kind.Reach)))
                continue;
            Hurt(p, lava ? LavaHarm : ScorchHarm, DeathCause.Burnt);
        }
    }

    /// <summary>Whether flames do nothing to someone now. Whoever a bolt just threw down gets a moment to leave what it lit, and no flames get into a ward, which costs it nothing.</summary>
    private bool SparedByFire(ServerPlayer p, CombatRules combat) => CurrentTick < p.StruckUntil || p.Soars != null || InPeace(p, combat) || DodgesNow(p)
        || _wards.Any(w => Vector3.Distance(PlaceOf(w), p.World + new Vector3(0f, 1f, 0f)) <= w.Kind.Reach);

    /// <summary>Burns whoever stands in the flames.</summary>
    private void Scorch()
    {
        if (_options.Data.Combat is not { } combat)
            return;
        foreach (var p in _players.Values.ToList())
        {
            if (p.State.Frame != 0 || p.State.Swimming || !Frames.Fires.Squares.TryGetValue(Wildfire.SquareAt(p.World.X, p.World.Z), out var blaze)
                || Wildfire.Burning(blaze, CurrentTick) < 0.5f || p.World.Y - blaze.Ground is < -1f or > FlameHeight || SparedByFire(p, combat))
                continue;
            Hurt(p, ScorchHarm, DeathCause.Burnt, by: LitBy(p));
        }
        foreach (var c in Creatures?.All.Values.ToList() ?? [])
            if (c.Frame == 0 && c.Cave == 0 && PlaceOf(c, CurrentTick, CurrentTick) is var at && Frames.Fires.Squares.TryGetValue(Wildfire.SquareAt(at.X, at.Z), out var blaze) && Wildfire.Burning(blaze, CurrentTick) >= 0.5f
                && _spreading.TryGetValue(Wildfire.SquareAt(at.X, at.Z), out var fire) && fire.By is { } by && c.Party == null)
                // They may have left and come back.
                Wound(_players.Values.FirstOrDefault(p => p.Key == by.Key) ?? by, c, ScorchHarm, peaceful: false);
    }

    /// <summary>Who lit the fire that someone stands in, if that was somebody else. They may have left since.</summary>
    private ServerPlayer? LitBy(ServerPlayer p) =>
        _spreading.TryGetValue(Wildfire.SquareAt(p.World.X, p.World.Z), out var fire) && fire.By is { } by && by.Key != p.Key ? by : null;

    /// <summary>Tells someone of fires nearby that they don't know of, or that went out sooner.</summary>
    private void ShowFires(ServerPlayer p)
    {
        if (Frames.Fires.Squares.Count == 0)
        {
            p.KnownFires.Clear();
            return;
        }
        var here = new Vector2(p.World.X, p.World.Z);
        if (p.FireNews == _fireNews && Vector2.DistanceSquared(here, p.FiresFrom) < FiresAgain * FiresAgain)
            return;
        (p.FireNews, p.FiresFrom) = (_fireNews, here);
        List<((int X, int Z) Square, Blaze Blaze)>? news = null;
        foreach (var (square, blaze) in Frames.Fires.Squares)
            if (Vector2.DistanceSquared(Wildfire.MiddleOf(square), here) < FiresSeen * FiresSeen && (!p.KnownFires.TryGetValue(square, out uint until) || until != blaze.Until))
            {
                p.KnownFires[square] = blaze.Until;
                (news ??= []).Add((square, blaze));
            }
        if (p.KnownFires.Count > Frames.Fires.Squares.Count)
            foreach (var gone in p.KnownFires.Keys.Where(k => !Frames.Fires.Squares.ContainsKey(k)).ToList())
                p.KnownFires.Remove(gone);
        if (news == null)
            return;
        WriteFires(0, news);
        Send(p.Peer, Delivery.Reliable);
    }

    // --- Arrows and food ------------------------------------------------------------------------

    /// <summary>Whether an archer lights their arrow at a campfire right in front of them.</summary>
    private bool LightsArrow(ServerPlayer p)
    {
        (float sin, float cos) = MathF.SinCos(FacingOf(p));
        return Objects?.BurningNear(p.World, LightReach).Any(at => new Vector2(at.X - p.World.X, at.Z - p.World.Z) is var to && (to.Length() < 0.6f || Vector2.Dot(to / to.Length(), new Vector2(-sin, -cos)) > 0.5f)) == true;
    }

    /// <summary>An arrow that flies through flames burns from there on.</summary>
    private void PassFlames(Arrow arrow, Vector3 from, Vector3 to)
    {
        if (arrow.Shot.Look != ShotLook.Arrow || arrow.By == null)
            return;
        bool lit = false;
        if (Frames.Fires.Squares.Count > 0)
            for (int i = 0; i < 4 && !lit; i++)
                lit = Vector3.Lerp(from, to, i / 3f) is var at && Frames.Fires.Squares.TryGetValue(Wildfire.SquareAt(at.X, at.Z), out var blaze) && Wildfire.Burning(blaze, CurrentTick) > 0.5f && at.Y - blaze.Ground is > -0.5f and < FlameHeight;
        if (!lit && Objects?.BurningNear(to, Vector3.Distance(from, to) + 1f) is { } fires)
            foreach (var fire in fires)
            {
                // Where it comes closest to the flames
                Vector3 middle = fire + new Vector3(0f, 0.55f, 0f), along = to - from;
                float t = Math.Clamp(Vector3.Dot(middle - from, along) / MathF.Max(along.LengthSquared(), 1e-4f), 0f, 1f);
                lit |= from + along * t - middle is var off && new Vector2(off.X, off.Z).Length() < 0.45f && MathF.Abs(off.Y) < 0.7f;
            }
        if (!lit)
            return;
        arrow.Shot = Lit(arrow.Shot);
        _writer.Begin(MessageType.ArrowLit).VarUInt(arrow.Id);
        foreach (uint id in arrow.Told)
            if (TryViewer(id, out var p))
                Send(p.Peer, Delivery.Reliable);
    }

    private bool InFlames(Vector3 at) => Frames.Fires.Squares.TryGetValue(Wildfire.SquareAt(at.X, at.Z), out var blaze) && Wildfire.Burning(blaze, CurrentTick) > 0f && MathF.Abs(at.Y - blaze.Ground) < FlameHeight;

    private static Shot Lit(Shot shot) => shot with { Look = ShotLook.FireArrow, Damage = shot.Damage + FireArrowHarm };

    /// <summary>Food that lies in burning grass or right beside a campfire roasts. Call once a second.</summary>
    private void RoastFood()
    {
        if (Objects?.Kitchen == null)
            return;
        // They have to lie on the ground there, not in a cellar below or on a bridge above.
        foreach (var (id, stack) in Objects.Roasting(RoastReach, _spreading.Count > 0, InFlames))
            Objects.SetContents(id, [new ItemStack(_options.Data.Cooking!.Makes.Index, stack.Count, Meal: Kitchen.Roast(_options.Data.Items[stack.Item]))]);
    }
}
