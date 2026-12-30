using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>Lightning and glowing rocks. Everyone near sees where one comes down before it does.</summary>
public sealed partial class GameServer
{
    /// <summary>How long before it comes down it can be seen, and from how far away.</summary>
    private const uint BoltWarnTicks = 2 * SimConfig.TickRate, RockWarnTicks = 5 * SimConfig.TickRate / 2;
    private const float StrikeSeen = 500f;
    /// <summary>How long before lightning strikes everyone is told what it will set on fire. News of fires go out only now and then.</summary>
    private const uint KindleTicks = SimConfig.TickRate;
    /// <summary>How far from someone one comes down at most, and how close whoever wears or holds metal draws lightning.</summary>
    private const float StrikeAround = 28f, MetalAround = 10f;
    /// <summary>Lightning goes into a tree this close to where it would have struck.</summary>
    private const float TreeDraws = 10f;
    /// <summary>Where one is about to come down, there isn't another this close. Otherwise a crowd would have no place left to stand.</summary>
    private const float StrikeApart = 12f;

    /// <summary>For how long the flames that it lights spare whoever it threw down.</summary>
    private const uint StruckTicks = 3 * SimConfig.TickRate;

    /// <summary>How far above the ground it can strike what was built.</summary>
    private const float HighestRoof = 60f;
    /// <summary>Whoever is this much lower than where it strikes is safe, such as beside a house.</summary>
    private const float StrikeBelow = 4f;

    /// <param name="At">Measured from the middle of the island, if it comes down on one.</param>
    private readonly record struct SkyStrike(StrikeKind Kind, Vector3 At, uint Lands, ushort Island = 0);

    private readonly List<SkyStrike> _fromSky = [];
    /// <summary>For tests.</summary>
    internal IEnumerable<(StrikeKind Kind, Vector3 At, uint Lands)> Strikes => _fromSky.Select(s => (s.Kind, s.At, s.Lands));

    /// <summary>Once a second.</summary>
    private void AimStrikes()
    {
        if (_terrain == null || _options.Data.Weather is not { } weather)
            return;
        var rules = weather.Strong;
        foreach (var p in _players.Values)
        {
            // Islands float above the storm, except those that have one of their own.
            if (p.State.Frame != 0 && StrangeAt(p).Sky == null || RegionOf(p) == null)
                continue;
            var sky = SkyOver(p);
            StrikeKind kind;
            if (sky.Fire >= 1f)
                kind = StrikeKind.Rock;
            else if (sky.Bolts >= 1f && !SnowsOn(p))
                kind = StrikeKind.Lightning;
            else
                continue;
            if (Random.Shared.NextSingle() * (kind == StrikeKind.Rock ? rules.RockSeconds : rules.BoltSeconds) >= 1f || Underground(p.World))
                continue;
            float turn = Random.Shared.NextSingle() * MathF.Tau, away = Random.Shared.NextSingle() * (kind == StrikeKind.Lightning && BearsMetal(p) ? MetalAround : StrikeAround);
            if (p.State.Frame != 0)
                AimAboard(kind, p.State.Frame, p.State.Position.X + MathF.Cos(turn) * away, p.State.Position.Z + MathF.Sin(turn) * away);
            else
                Aim(kind, p.World.X + MathF.Cos(turn) * away, p.World.Z + MathF.Sin(turn) * away);
        }
    }

    private bool BearsMetal(ServerPlayer p) => Weak(p, Flaw.Lightning) || p.Pack.KindIn(p.Hand)?.Metal == true || p.Pack.Worn.Any(s => !s.Empty && _options.Data.KindOf(s).Metal);

    internal void Aim(StrikeKind kind, float x, float z)
    {
        if (kind == StrikeKind.Lightning && _terrain!.Map.Flora.TreeNear(x, z, TreeDraws) is { } tree)
            (x, z) = (tree.X, tree.Z);
        float ground = _terrain!.Map.StandingHeightAt(x, z);
        if (float.IsNaN(ground) || _terrain.Map.Land.Starts.Any(s => new Vector2(s.X - x, s.Z - z).Length() < (_options.Data.Combat?.Peace ?? 0f) + StrikeApart))
            return;
        // Up on whatever is built there, or its mark would be hidden below the feet of whoever stands on it.
        if (Builds?.PiecesNear(new Vector3(x, ground, z), 12f).Any() == true && _collision.Ray(new Vector3(x, ground + HighestRoof, z), new Vector3(x, ground + 0.1f, z), out var top))
            ground = top.Y;
        // Not a number where there is no water
        var at = new Vector3(x, _terrain.Map.Land.WaterAt(x, z, out _) is var water && water > ground ? water : ground, z);
        Announce(kind, 0, at);
    }

    /// <summary>The same on an island. Its trees draw lightning too, and roofs take the blow.</summary>
    internal void AimAboard(StrikeKind kind, ushort island, float x, float z)
    {
        if (ShapeOf(island) is not { } shape)
            return;
        if (kind == StrikeKind.Lightning && shape.Rooted.Where(t => t.IsTree && Vector2.Distance(new(t.Position.X, t.Position.Z), new(x, z)) < TreeDraws).OrderBy(t => Vector2.Distance(new(t.Position.X, t.Position.Z), new(x, z))).Select(t => (Prop?)t).FirstOrDefault() is { } tree)
            (x, z) = (tree.Position.X, tree.Position.Z);
        float ground = shape.GroundAt(x, z);
        if (float.IsNaN(ground))
            return;
        Vector3 middle = Frames.At(island, CurrentTick).Middle, at = new(x, ground, z);
        if (shape.Town != null && _collision.Ray(middle + at + new Vector3(0f, HighestRoof, 0f), middle + at + new Vector3(0f, 0.1f, 0f), out var top))
            at.Y = top.Y - middle.Y;
        Announce(kind, island, at);
    }

    private void Announce(StrikeKind kind, ushort island, Vector3 at)
    {
        if (_fromSky.Any(s => s.Island == island && Vector2.Distance(new(s.At.X, s.At.Z), new(at.X, at.Z)) < StrikeApart))
            return;
        var strike = new SkyStrike(kind, at, CurrentTick + (kind == StrikeKind.Rock ? RockWarnTicks : BoltWarnTicks), island);
        _fromSky.Add(strike);
        _writer.Begin(MessageType.Strike).Byte((byte)kind);
        _writer.UInt16(island);
        _writer.Vector3(at);
        _writer.UInt32(strike.Lands);
        SendAround(Frames.At(island, CurrentTick).ToWorld(at), StrikeSeen);
    }

    /// <summary>Once a tick.</summary>
    private void LandStrikes()
    {
        foreach (var next in _fromSky)
            if (next.Kind == StrikeKind.Lightning && CurrentTick == next.Lands - KindleTicks)
                Kindle(next.Island, next.At, next.Lands);
        for (int i = _fromSky.Count - 1; i >= 0; i--)
            if (CurrentTick >= _fromSky[i].Lands)
            {
                var strike = _fromSky[i];
                _fromSky.RemoveAt(i);
                Land(strike);
            }
    }

    private void Land(SkyStrike strike)
    {
        // The island may have left in the meantime.
        if (!Frames.Has(strike.Island))
            return;
        strike = strike with { At = Frames.At(strike.Island, CurrentTick).ToWorld(strike.At) };
        if (_options.Data is not { Weather.Strong: { } rules, Combat: { } combat })
            return;
        bool rock = strike.Kind == StrikeKind.Rock;
        float reach = rock ? rules.RockReach : rules.BoltReach;
        _inTheWay.Clear();
        _grid.Query(strike.At, reach + 2f, _inTheWay);
        foreach (uint id in _inTheWay.ToList())
        {
            // A roof takes the blow for whoever is below it. Bases are never harmed by the weather, and neither is anyone asleep, who can't step aside.
            if (!_players.TryGetValue(id, out var p) || p.State.Frame != strike.Island || InPeace(p, combat) || Vector2.Distance(new(p.World.X, p.World.Z), new(strike.At.X, strike.At.Z)) >= reach
                || p.World.Y > strike.At.Y + Prop.TrunkHeight || p.World.Y < strike.At.Y - StrikeBelow || Underground(p.World) || Roofed(p))
                continue;
            float harm = rock ? rules.RockHarm : rules.BoltHarm;
            if (Warded(p, ref harm))
                continue;
            // Armor is no help against lightning.
            if (rock)
                Absorb(p, ref harm);
            if (harm <= 0f || Hurt(p, harm, rock ? DeathCause.Rock : DeathCause.Lightning, strike.At))
                continue;
            p.StruckUntil = CurrentTick + StruckTicks;
            Vector3 away = (p.World - strike.At) with { Y = 0f };
            KnockDown(p, (away.Length() > 0.1f ? Vector3.Normalize(away) : Vector3.UnitX) * 4f + new Vector3(0f, 2f, 0f));
        }
        if (rock && strike.Island == 0)
            Ignite(strike.At, null, wet: true);
        if (rock && _options.Data.Find("black_glass") is { } glass && Random.Shared.NextSingle() < rules.RockGlass && Objects != null && RoomFor(1)
            && (strike.Island != 0 || _terrain!.Map.StandingHeightAt(strike.At.X, strike.At.Z) >= strike.At.Y - 0.05f) && !_collision.WallBetween(strike.At + new Vector3(0f, 0.3f, 0f), strike.At + new Vector3(0f, SkyState.RoofReach, 0f)))
            Leave(strike.Island, strike.At + new Vector3(0f, 0.4f, 0f), [new ItemStack(glass.Index, 1)], new Vector3(0f, 1.5f, 0f));
    }

    // --- Sand and ash ----------------------------------------------------------------------------

    /// <summary>Whether sand or ash gets at someone. A mask helps against both. Otherwise a wall against the wind keeps off sand, and a roof ash.</summary>
    private Trouble TroubleOf(ServerPlayer p)
    {
        var sky = SkyOver(p);
        if (sky.Sand < SkyState.Harms && sky.Ash < SkyState.Harms || BreathesClean(p) || Underground(p.World))
            return Trouble.None;
        if (sky.Sand >= SkyState.Harms)
            return OutOfTheWind(p) ? Trouble.None : Trouble.Sand;
        return Roofed(p) ? Trouble.None : Trouble.Ash;
    }

    private const float WindReach = 5f;

    private bool OutOfTheWind(ServerPlayer p)
    {
        Vector3 chest = p.World + new Vector3(0f, 1f, 0f), against = chest - new Vector3(SkyState.WindWay.X, 0f, SkyState.WindWay.Y) * WindReach;
        // Boulders, slopes and tree trunks do as well as anything built.
        return _collision.WallBetween(chest, against) || _collision.Ray(chest, against, out _);
    }

    private bool BreathesClean(ServerPlayer p) => p.Vitals.Effect == Effect.Breathing || p.Pack.Worn.Any(s => !s.Empty && _options.Data.KindOf(s).Filters);
}
