using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Shared.World.Towns;

namespace Cloudwall.Server;

/// <summary>
/// Animals around players. They live where the rules say, but only exist while somebody is near, and are never saved.
/// Each decides now and then where to go next, so between those moments it costs nothing.
/// </summary>
/// <param name="wall">Whether something built is between two points.</param>
/// <param name="fire">Whether a fire burns this close to a place. Leave out where there are none.</param>
/// <param name="tame">Leaves out everything that attacks people.</param>
/// <param name="island">The cloud island they live on, or null for those of the land. Then all places are measured from it.</param>
/// <param name="ids">Gives each its number, if there are other herds too.</param>
/// <param name="deck">The ship they are the crew of, or null.</param>
public sealed partial class WorldCreatures(TerrainMap map, AnimalRules rules, Func<Vector3, Vector3, bool> wall, Func<Vector3, float, bool>? fire = null, bool tame = false,
    IslandShape? island = null, ushort frame = 0, Func<uint>? ids = null, IFooting? deck = null)
{
    /// <summary>What has an edge and carries them, if they don't live on the land.</summary>
    private readonly IFooting? _on = (IFooting?)island ?? deck;
    /// <summary>They appear in tiles this many away from a player's own, but never closer than anyone could notice.</summary>
    private const int TileRange = 2;
    private static readonly Vector2 Half = new(0.5f);
    public const float Unseen = 45f, Forget = 200f;
    /// <summary>Each thinks once in this many ticks.</summary>
    private const int ThinkEvery = 5;
    /// <summary>How long one runs before it has to catch its breath, and how long that takes.</summary>
    private const uint RunTicks = 4 * SimConfig.TickRate, BreathTicks = 40;
    /// <summary>How far it wanders from home.</summary>
    private const float Roam = 25f;
    /// <summary>How often the way is checked for walls and steep ground, and how often for water and the edge.</summary>
    private const float Step = 0.75f, FineStep = 0.25f;
    /// <summary>How far they stay from water and the edge. More than half a fine step, so no corner is cut unnoticed.</summary>
    private const float Shy = 0.15f;

    /// <param name="strength">How many times as strong it is as others of its kind.</param>
    public sealed partial class Creature(uint id, CreatureRules rules, (int, int) tile, Leg leg, float strength = 1f)
    {
        public readonly uint Id = id;
        public readonly CreatureRules Rules = rules;
        /// <summary>Another one appears in this tile once it is gone.</summary>
        public readonly (int X, int Z) Tile = tile;
        /// <summary>The cloud island it lives on, or 0.</summary>
        public ushort Frame { get; internal init; }
        public readonly Trail Trail = new(leg);
        /// <summary>How large someone from an island is compared with a player. See <see cref="Islanders"/>.</summary>
        public float Size { get; internal init; } = 1f;
        /// <summary>How many times as large it is as others of its kind.</summary>
        public float Grown => Frame != 0 && !FrameTable.IsShip(Frame) && Islanders.IsPerson(Rules.Kind) ? Size : ArrowFlight.Grown(Strength);
        /// <summary>How far it strikes.</summary>
        public float Reach => (Rules.Attack?.Reach ?? 0f) * Islanders.ReachOf(Size);
        /// <summary>In steps of 0.01, as it is told to players.</summary>
        public readonly float Strength = MathF.Round(strength * 100f) / 100f;
        public readonly int Most = (int)MathF.Round(rules.Health * strength);
        public int Health = (int)MathF.Round(rules.Health * strength);
        internal Vector2 Home = leg.From;
        /// <summary>When it began to run, or 0, and when it may do something else.</summary>
        public uint RunsSince { get; internal set; }
        internal uint Until;
        /// <summary>How often it ate out of someone's hand since it last ran away, and until when it chews.</summary>
        public int Meals { get; internal set; }
        internal uint Chews;
        /// <summary>For one on a ship: how high the deck is where it is now.</summary>
        internal float High = float.NaN;
    }

    private readonly Dictionary<uint, Creature> _all = [];
    /// <summary>Who could live in each tile where a player has been, and from when.</summary>
    private readonly Dictionary<(int X, int Z), List<(CreatureRules Kind, uint From, bool AtNight)>> _missing = [];
    private readonly List<uint> _forgotten = [];
    private readonly Random _random = new();
    private uint _nextId = 1;

    public IReadOnlyDictionary<uint, Creature> All => _all;
    /// <summary>One went somewhere else.</summary>
    public event Action<Creature>? Turned;
    /// <summary>One is gone, and whether it was killed.</summary>
    public event Action<Creature, bool>? Left;

    public Vector3 PositionOf(Creature c, double tick)
    {
        var leg = c.Trail.LegAt(tick);
        return OnGround(leg.At(tick), c.Cave, HeightOf(c, tick)) + new Vector3(0f, leg.LiftAt(tick), 0f);
    }

    /// <summary>For one on a ship: how high the deck is where it was at a moment. Otherwise NaN.</summary>
    private float HeightOf(Creature c, double tick) => deck?.Follow(c.Trail.LegAt(tick), tick) ?? float.NaN;

    private Vector3 OnGround(Vector2 at, Creature c) => OnGround(at, c.Cave, c.High);

    /// <param name="near">Of several decks above each other the one closest to this height, or the highest if left out.</param>
    private Vector3 OnGround(Vector2 at, uint cave = 0, float near = float.NaN) => new(at.X, _on != null ? _on.GroundNear(at.X, at.Y, near) : cave != 0 ? map.FloorOf(cave) : map.StandingHeightAt(at.X, at.Y), at.Y);

    /// <param name="people">Where everyone is who could see animals here, and those in cellars too.</param>
    /// <param name="scary">Which of those an animal would run from. Everyone if left out.</param>
    /// <param name="prey">Everyone that could be attacked.</param>
    public void Update(uint tick, IReadOnlyList<Vector3> people, IReadOnlyList<Person>? scary = null, IReadOnlyList<Person>? prey = null, bool night = false)
    {
        if (tick % SimConfig.TickRate == 0 && _on == null)
            Populate(tick, people, night);
        // Another ship may have touched this one while someone looked for a way.
        if (deck != null && tick % LooksAgain == 0)
            NewPlan();
        _now = tick;
        Emerge(tick);
        foreach (var c in _all.Values)
            if ((c.Id + tick) % ThinkEvery != 0 || c.Party != null && c.Mood == Mood.Calm)
                continue;
            else if (c.Rules.Attack != null && !IsShy(c))
                ThinkFierce(c, tick, prey ?? [], night);
            else
                Think(c, tick, scary ??= [.. people.Select(p => new Person(0, p))]);
        (_night, _seen) = (night, scary ?? []);
        if (_parties.Count > 0)
            UpdateParties(tick, people);
        if (_bands.Count > 0 && tick % SimConfig.TickRate == 0 && _on == null)
            UpdateBands(tick, people);
        Fight(tick, prey ?? []);
    }

    // --- Coming and going -----------------------------------------------------------------------

    private void Populate(uint tick, IReadOnlyList<Vector3> people, bool night)
    {
        _forgotten.Clear();
        foreach (var c in _all.Values)
            if (people.Count > 0 && c.Party == null && c.Band == null && NearestTo(c.Trail.At(tick), people).Distance is var distance && (distance > Forget || c.AtNight && !night && c.Mood == Mood.Calm && distance > Unseen))
                _forgotten.Add(c.Id);
        foreach (uint id in _forgotten)
            Remove(_all[id], killed: false, tick);
        var tiles = new HashSet<(int, int)>();
        foreach (var who in people)
        {
            var (tx, tz) = TerrainMap.TileOf((int)MathF.Floor(who.X), (int)MathF.Floor(who.Z));
            for (int x = tx - TileRange; x <= tx + TileRange; x++)
                for (int z = tz - TileRange; z <= tz + TileRange; z++)
                    // Any that lived further away would be forgotten again.
                    if (Vector2.Distance((new Vector2(x, z) + Half) * TerrainMap.TileSize, new Vector2(who.X, who.Z)) < Forget - Roam - TerrainMap.TileSize * Half.Length() && tiles.Add((x, z)))
                        Fill((x, z), tick, people, night);
        }
        FillCaves(tick, people);
    }

    private void Fill((int X, int Z) tile, uint tick, IReadOnlyList<Vector3> people, bool night)
    {
        if (!_missing.TryGetValue(tile, out var missing))
        {
            _missing[tile] = missing = [];
            var biome = map.Land.BiomeAt(tile.X * TerrainMap.TileSize + TerrainMap.TileSize / 2, tile.Z * TerrainMap.TileSize + TerrainMap.TileSize / 2);
            float more = 1f + (rules.Danger?.More ?? 0f) * DangerAt((new Vector2(tile.X, tile.Z) + Half) * TerrainMap.TileSize);
            foreach (var kind in Kinds)
                for (float left = kind.Attack == null ? kind.Lives.GetValueOrDefault(biome) : NearStart(tile) ? 0f : kind.Lives.GetValueOrDefault(biome) * more; left > 0f; left--)
                    if (_random.NextSingle() < left)
                    {
                        bool atNight = _random.NextSingle() < kind.Attack?.OnlyAtNight;
                        for (int n = kind.Attack is { } attack ? _random.Next(attack.PackLeast, attack.PackMost + 1) : 1; n > 0; n--)
                            missing.Add((kind, 0, atNight));
                    }
        }
        for (int i = missing.Count - 1; i >= 0; i--)
        {
            if (missing[i].From > tick || missing[i].AtNight && !night)
                continue;
            var mate = missing[i].Kind.Attack is { PackMost: > 1 } ? _all.Values.FirstOrDefault(c => c.Tile == tile && c.Rules == missing[i].Kind) : null;
            for (int tries = 0; tries < 4; tries++)
            {
                var at = new Vector2(tile.X + _random.NextSingle(), tile.Z + _random.NextSingle()) * TerrainMap.TileSize;
                if (mate != null)
                    at = mate.Trail.At(tick) + new Vector2(_random.NextSingle() - 0.5f, _random.NextSingle() - 0.5f) * 8f;
                if (!CanStand(at, null, out _) || NearestTo(at, people).Distance < Unseen || NearCamp(at))
                    continue;
                Add(missing[i].Kind, at, tick, tile).AtNight = missing[i].AtNight;
                missing.RemoveAt(i);
                break;
            }
        }
    }

    /// <param name="cave">The cave it hangs in, or 0 if it lives above ground.</param>
    /// <param name="site">On an island, the ruin it guards. Mates guard the same one.</param>
    public Creature Add(CreatureRules kind, Vector2 at, uint tick, (int, int)? tile = null, uint cave = 0, int? site = null, float times = 1f)
    {
        if (island != null)
            tile = (site ?? -1, 0);
        var c = new Creature(ids?.Invoke() ?? _nextId++, kind, tile ?? TerrainMap.TileOf((int)MathF.Floor(at.X), (int)MathF.Floor(at.Y)), Leg.Standing(tick, at, _random.NextSingle() * MathF.Tau, cave != 0 ? Stance.Hangs : Stance.Free),
            kind.Attack == null ? 1f : MathF.Min(DangerRules.MostStronger, (1f + (rules.Danger?.Stronger ?? 0f) * DangerAt(at)) * times)) { Cave = cave, Frame = frame };
        c.Until = tick + (uint)_random.Next(30, 200);
        return _all[c.Id] = c;
    }

    /// <summary>From 0 in the calm middle of the land to 1 near its edge, and on islands far beyond it.</summary>
    private float DangerAt(Vector2 at) => island != null ? island.Far ? 1f : 0f : rules.Danger?.At(at.X, at.Y) ?? 0f;

    /// <summary>For testing: adds some around a place, whether anyone sees it or not.</summary>
    public void Scatter(Vector2 around, float within, int count, uint tick)
    {
        for (int tries = count * 10; tries > 0 && count > 0; tries--)
        {
            (float sin, float cos) = MathF.SinCos(_random.NextSingle() * MathF.Tau);
            var at = around + new Vector2(cos, sin) * within * MathF.Sqrt(_random.NextSingle());
            if (!CanStand(at, null, out _))
                continue;
            var above = Kinds.Where(k => k.Attack is not { InCaves: > 0 }).ToList();
            Add(above[_random.Next(above.Count)], at, tick);
            count--;
        }
    }

    private void Remove(Creature c, bool killed, uint tick, bool taken = false)
    {
        _all.Remove(c.Id);
        _fighting.Remove(c);
        if (c.Party is { } party)
            Lose(party, c, killed, tick);
        else if (c.Band is { } band)
            Lose(band, c, killed, tick);
        else if (_on != null || c.Conjured)
        {
        }
        else if (c.Cave != 0)
            _missingInCaves.GetValueOrDefault(c.Cave)?.Add((c.Rules, killed ? tick + rules.ReturnTicks : 0));
        else
        {
            if (!_missing.TryGetValue(c.Tile, out var missing))
                _missing[c.Tile] = missing = [];
            missing.Add((c.Rules, killed || taken ? tick + rules.ReturnTicks : 0, c.AtNight));
        }
        if (killed && _temper == Temper.Vengeful && c is { Party: null, Band: null })
            _avengesUntil = tick + RevengeTicks;
        Left?.Invoke(c, killed);
    }

    /// <summary>Returns whether that killed it.</summary>
    public bool Hurt(Creature c, int damage, uint tick)
    {
        c.Health -= damage;
        // It takes a while without any blows to get well again.
        (c.CalmSince, c.HurtAt) = (tick, tick);
        if (c.Health > 0)
            return false;
        Remove(c, killed: true, tick);
        return true;
    }

    // --- Moving ---------------------------------------------------------------------------------

    private static (Vector2 Where, float Distance) NearestTo(Vector2 at, IReadOnlyList<Vector3> people)
    {
        (Vector2 Where, float Distance) best = (default, float.MaxValue);
        foreach (var p in people)
            if (Vector2.Distance(at, new Vector2(p.X, p.Z)) is var distance && distance < best.Distance)
                best = (new Vector2(p.X, p.Z), distance);
        return best;
    }

    /// <summary>Whoever is hidden well counts as further away.</summary>
    private static (Vector2 Where, float Distance) NearestTo(Vector2 at, IReadOnlyList<Person> people)
    {
        (Vector2 Where, float Distance) best = (default, float.MaxValue);
        foreach (var p in people)
            if (Vector2.Distance(at, p.Flat) / (1f - p.Hidden) is var distance && distance < best.Distance)
                best = (p.Flat, distance);
        return best;
    }

    private void Think(Creature c, uint tick, IReadOnlyList<Person> scary)
    {
        if (tick < c.Busy)
            return;
        var here = c.Trail.At(tick);
        var (threat, distance) = c.Rules.Tame is { } tame ? NearestTo(here, c, tame, scary) : NearestTo(here, scary);
        if (c.Penned > 0f)
        {
            Amble(c, tick, here, distance < c.Rules.Alarm * 0.6f ? threat : null);
            return;
        }
        if (Stampede(c, tick, here) || Marvel(c, tick, here, scary) || TagAlong(c, tick, here, scary))
            return;
        if (Hunted(c, tick, here) is var hunter && hunter.Distance < distance)
            (threat, distance) = hunter;
        // Once it runs it wants to get further away than what made it run.
        if (distance < c.Rules.Alarm * (_temper == Temper.Skittish ? 2f : 1f) * (c.RunsSince != 0 ? 2f : 1f))
        {
            if (Feign(c, tick, here, distance))
                return;
            if (c.RunsSince == 0)
            {
                CallOut(c, tick, here);
                (c.RunsSince, c.Until, c.Meals) = (tick, 0, 0);
                if (_temper == Temper.Stampeding && c.Rules.Attack == null)
                {
                    Spook(c, tick, here, distance > 0.01f ? Vector2.Normalize(here - threat) : Vector2.UnitX);
                    return;
                }
            }
            if (tick < c.Until)
                return;
            if (tick - c.RunsSince > RunTicks)
            {
                // Out of breath. This is when it can be caught.
                (c.RunsSince, c.Until) = (tick + BreathTicks, tick + BreathTicks);
                Go(c, Leg.Standing(tick, here, c.Trail.Latest.Facing));
                return;
            }
            Vector2 away = distance > 0.01f ? Vector2.Normalize(here - threat) : Vector2.UnitX;
            Flee(c, tick, here, away);
            c.Until = tick + SimConfig.TickRate / 2;
            return;
        }
        if (c.RunsSince != 0)
        {
            c.RunsSince = 0;
            c.Until = tick + (uint)_random.Next(20, 60);
            // Wherever it ended up is as good as any other place.
            if (Vector2.Distance(c.Home, here) > Roam)
                c.Home = here;
        }
        if (c.Trail.Latest.Stance == Stance.Sleeps && tick < c.Until)
            return;
        if (c.Rules.Tame is { } eats && Waits(c, tick, here, eats, scary))
            return;
        if (Migrate(c, tick, here))
            return;
        Wander(c, tick, here);
    }

    // --- Taming ---------------------------------------------------------------------------------

    /// <summary>Someone who holds out food seems further away, so that they can come closer.</summary>
    private static (Vector2 Where, float Distance) NearestTo(Vector2 at, Creature c, TameRules tame, IReadOnlyList<Person> people)
    {
        (Vector2 Where, float Distance) best = (default, float.MaxValue);
        foreach (var p in people)
        {
            float bold = p.Offers is { } food && tame.Eats.Contains(food) ? c.Rules.Alarm / (c.Meals > 0 ? TameRules.Used : TameRules.Wary) : 1f;
            if (Vector2.Distance(at, p.Flat) * bold / (1f - p.Hidden) is var distance && distance < best.Distance)
                best = (p.Flat, distance);
        }
        return best;
    }

    /// <summary>Stands still and looks at whoever holds out food, or chews.</summary>
    private bool Waits(Creature c, uint tick, Vector2 here, TameRules tame, IReadOnlyList<Person> people)
    {
        Person? giver = null;
        float nearest = TameRules.Sees;
        foreach (var p in people)
            if (p.Offers is { } food && tame.Eats.Contains(food) && Vector2.Distance(p.Flat, here) is var distance && distance < nearest)
                (giver, nearest) = (p, distance);
        if (giver is not { } them)
            return tick < c.Chews;
        float facing = Leg.FacingTo(here, them.Flat);
        if (c.Trail.Latest is { Speed: > 0f } going && !going.Over(tick) || MathF.Abs(MathF.IEEERemainder(facing - c.Trail.Latest.Facing, MathF.Tau)) > 0.35f)
            Go(c, Leg.Standing(tick, here, facing));
        c.Until = tick + 40;
        return true;
    }

    /// <summary>It eats out of someone's hand. False if it is still busy with the last bite, or runs.</summary>
    public bool Feed(Creature c, uint tick)
    {
        if (c.Rules.Tame is not { } tame || tick < c.Chews || c.RunsSince != 0)
            return false;
        c.Meals++;
        c.Chews = tick + (uint)(tame.Seconds * SimConfig.TickRate);
        return true;
    }

    /// <summary>Someone took it with them, so another one comes to live there after a while.</summary>
    public void TakeAway(Creature c, uint tick) => Remove(c, killed: false, tick, taken: true);

    private void Flee(Creature c, uint tick, Vector2 here, Vector2 away) =>
        Head(c, tick, here, MathF.Atan2(away.Y, away.X) + (_random.NextSingle() - 0.5f), c.Rules.Flee, c.Rules.Flee);

    private void Wander(Creature c, uint tick, Vector2 here)
    {
        if (tick < c.Until || !c.Trail.Latest.Over(tick))
            return;
        var home = c.Home - here;
        float turn = home.Length() > Roam ? MathF.Atan2(home.Y, home.X) + (_random.NextSingle() - 0.5f) : _random.NextSingle() * MathF.Tau;
        Head(c, tick, here, turn, c.Rules.Walk, 1f + _random.NextSingle() * 3f);
        c.Until = tick + (uint)(c.Trail.Latest.Ticks + _random.Next(45, 240));
    }

    /// <summary>Sets off in a direction, or as close to it as there is a way.</summary>
    private void Head(Creature c, uint tick, Vector2 from, float angle, float speed, float length, Stance stance = Stance.Free)
    {
        (Vector2 To, float Length, float High) best = (from, 0f, c.High);
        foreach (float aside in (ReadOnlySpan<float>)[0f, 0.6f, -0.6f, 1.2f, -1.2f, 1.9f, -1.9f])
        {
            (float sin, float cos) = MathF.SinCos(angle + aside);
            var direction = new Vector2(cos, sin);
            float clear = Clear(c, from, direction, length);
            if (clear > best.Length + 0.1f)
                best = (from + direction * clear, clear, _ends);
            if (clear > length * 0.8f)
                break;
        }
        var leg = Leg.Between(tick, from, best.To, speed, stance);
        if (c.Party?.Folk == Cloudwall.Shared.World.Towns.IslandFolk.Backward && c != c.Party.Guard)
            leg = leg with { Facing = leg.Facing + MathF.PI };
        // Rounding may have moved the end just past a wall.
        if (best.Length > 0.3f && !EndsBehindWall(c, from, best.To, leg.To, best.High))
            Go(c, leg);
        else if (!c.Trail.Latest.Over(tick))
            Go(c, Leg.Standing(tick, from, c.Trail.Latest.Facing, stance));
    }

    private void Go(Creature c, in Leg leg)
    {
        c.Trail.Add(HeightOf(c, leg.Start) is var high && float.IsNaN(high) ? leg : leg.OnDeck(high));
        Turned?.Invoke(c);
    }

    /// <summary>How high the ground is at the end of the way that was looked at last.</summary>
    private float _ends;

    /// <summary>How far the way is free, up to a length.</summary>
    private float Clear(Creature c, Vector2 from, Vector2 direction, float length)
    {
        uint cave = c.Cave;
        float wades = c.Party != null || IsPerson(c) ? Wades : 0f;
        float height = _ends = OnGround(from, c).Y;
        for (float done = 0f; done < length; done += Step)
        {
            float next = MathF.Min(length, done + Step);
            var (a, b) = (from + direction * done, from + direction * next);
            if (!CanStand(b, height, out float there, cave, wades, c.Size) || wall(new Vector3(a.X, height + Knee, a.Y), new Vector3(b.X, there + Knee, b.Y)))
                return done;
            for (float between = done + FineStep; cave == 0 && between < next; between += FineStep)
                if (!IsDry(from + direction * between, wades) || _on != null && MathF.Abs(OnGround(from + direction * between, cave, height).Y - height) > Step * 1.1f)
                    return done;
            height = _ends = there;
        }
        return length;
    }

    /// <summary>Whether a way that was free ends just past a wall. On stairs a straight line from its start would go through the deck, so only the last bit counts there.</summary>
    /// <param name="free">As far as it was free.</param>
    /// <param name="to">The same after rounding.</param>
    /// <param name="high">How high the ground is at its end.</param>
    private bool EndsBehindWall(Creature c, Vector2 from, Vector2 free, Vector2 to, float high) => _on != null ? WallBetween(free, to, near: high) : WallBetween(from, to, c);

    private const float Knee = 0.3f;
    private bool WallBetween(Vector2 a, Vector2 b, Creature c) => WallBetween(a, b, c.Cave, c.High);
    /// <param name="near">How high the deck is at the first of them, if there may be several.</param>
    private bool WallBetween(Vector2 a, Vector2 b, uint cave = 0, float near = float.NaN) =>
        OnGround(a, cave, near) is var from && wall(from + new Vector3(0f, Knee, 0f), OnGround(b, cave, float.IsNaN(near) ? near : from.Y) + new Vector3(0f, Knee, 0f));

    /// <summary>How deep people go into the water.</summary>
    private const float Wades = 0.85f;

    /// <param name="wades">How deep the water may be.</param>
    private bool IsDry(Vector2 at, float wades = 0f)
    {
        if (_on != null)
            return IsDryAboard(at);
        foreach (var (x, z) in (ReadOnlySpan<(float, float)>)[(0f, 0f), (Shy, Shy), (-Shy, Shy), (Shy, -Shy), (-Shy, -Shy)])
            if (map.StandingHeightAt(at.X + x, at.Y + z) is var height && (!float.IsFinite(height) || map.Land.WaterAt(at.X + x, at.Y + z, out _) > height + wades))
                return false;
        return true;
    }

    /// <param name="before">The height a step away, or null to only look at the place itself. NaN if someone already is there, whatever its height.</param>
    /// <param name="tall">How large it is compared with a player.</param>
    private bool CanStand(Vector2 at, float? before, out float height, uint cave = 0, float wades = 0f, float tall = 1f)
    {
        if (cave != 0)
        {
            height = map.FloorOf(cave);
            return map.InTunnel(cave, at, 0.6f);
        }
        if (_on != null)
        {
            height = _on.GroundNear(at.X, at.Y, before ?? float.NaN);
            return IsDryAboard(at) && !(MathF.Abs(height - (before ?? height)) > Step * 1.1f) && !(island != null ? island.CoversAt(at, height, 0.4f * Math.Clamp(tall, 1f, 1.5f), tall) : _on.CoversAt(at, height, 0.4f)) && !InCamp(at)
                // Nobody lives on top of a tower beside a gun but those who fire it, as there is no way down.
                && (island == null || !island.Scorches(at) && (before != null ? !(island.WaterAt(at.X, at.Y, out _) > height + 1.2f) : float.IsNaN(island.WaterAt(at.X, at.Y, out _)) && height < island.GroundAt(at.X, at.Y) + Step));
        }
        height = map.StandingHeightAt(at.X, at.Y);
        int x = (int)MathF.Floor(at.X), z = (int)MathF.Floor(at.Y);
        return IsDry(at, wades) && !(MathF.Abs(height - (before ?? height)) > Step * 1.1f) && !map.Land.IsBedrock(x, z)
            && !map.Flora.Covers(x, z) && !map.AtCave(x, z) && !InCamp(at)
            // They may wander through an open door, but nobody finds one that began its life indoors.
            && (before != null || (map.BuiltAbove?.Invoke(x, z) != true && map.BuiltOver?.Invoke(x, z) != true));
    }
}
