using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>Ships that people steer: who is at the helm, what drives them, and how high they get.</summary>
public sealed partial class GameServer
{
    /// <summary>How much the throttle changes in a tick while someone pushes it, and how far back it goes.</summary>
    private const float ThrottleStep = 0.5f / SimConfig.TickRate, Backwards = -0.3f;
    /// <summary>For how many seconds a ship goes on that nobody awake is aboard any more.</summary>
    private const double GoesOn = 5;
    /// <summary>How often what is aboard is weighed, and how often everyone may hear how a ship is doing, in ticks.</summary>
    private const uint WeighEvery = 15, TellStateEvery = 8;
    /// <summary>How often the fuel that is left in a burning engine is noted for the next save.</summary>
    private const uint SaveFuelEvery = 10 * SimConfig.TickRate;

    // --- At the helm ----------------------------------------------------------------------------

    private ServerPlayer? HelmsmanOf(Ship ship)
    {
        foreach (var p in _players.Values)
            if (p.State.Burden == Burden.Helm && p.State.Frame == ship.Id)
                return p;
        return null;
    }

    private static bool AtHelm(ServerPlayer p, Ship ship, Piece helm, float slack) => p.State.Frame == ship.Id && p.State is { Down: 0, Climbing: false, Swimming: false }
        && ShipRules.AtHelm(ship.Home.MiddleOf(helm), p.State.Position, slack);

    /// <summary>Anyone aboard may steer, or nobody could ever take a ship.</summary>
    private BuildProblem TakeHelm(ServerPlayer p, Ship ship, Piece helm)
    {
        if (p.State.Burden != Burden.None)
            return BuildProblem.HandsFull;
        if (!p.State.Grounded || !StandsFirm(p) || !AtHelm(p, ship, helm, 0.4f))
            return BuildProblem.TooFar;
        if (_pirates.ContainsKey(ship.Id))
            return BuildProblem.Crewed;
        if (HelmsmanOf(ship) != null)
            return BuildProblem.HelmTaken;
        StopMaking(p);
        EndLine(p);
        // They stay where they are, and look ahead.
        SitDown(p, Burden.Helm, p.State.Position, 0f);
        p.World = PlaceOf(p);
        _grid.Set(p.Id, p.World);
        return BuildProblem.None;
    }

    // --- What drives it -------------------------------------------------------------------------

    /// <summary>What a ship does from now on, or null for one that stays where it is.</summary>
    /// <param name="news">Whether someone steers it in another way than before.</param>
    private ShipWish? Fly(Ship ship, out bool news)
    {
        const float dt = SimConfig.TickDelta;
        var rules = _options.Data.Ships!;
        var helmsman = HelmsmanOf(ship);
        // Nor can a stranger keep the helm of a ship that has become a part of somebody's base.
        if (helmsman != null && !(ship.Helm is { } helm && AtHelm(helmsman, ship, helm, 1f) && (!ship.Moored || Allowed(helmsman, ship.Owner))))
        {
            LetGo(helmsman);
            helmsman = null;
        }
        (int Rudder, int Faster, int Height) steers = helmsman == null ? default : (Math.Sign(helmsman.LastMove.X), Math.Sign(helmsman.LastMove.Y),
            ((helmsman.LastButtons & Buttons.Jump) != 0 ? 1 : 0) - ((helmsman.LastButtons & Buttons.Drop) != 0 ? 1 : 0));
        var pirates = _pirates.GetValueOrDefault(ship.Id);
        if (pirates != null)
        {
            steers = (0, 0, pirates.Height);
            ship.Wheel.At = pirates.Rudder * ShipWheel.Most;
            ship.Throttle += Math.Clamp(pirates.Throttle - ship.Throttle, -ThrottleStep, ThrottleStep);
        }
        int press = steers.Rudder;
        if (pirates == null)
            ship.Wheel.Turn(press);
        steers.Rudder = ship.Wheel.At;
        news = steers != ship.Steers;
        ship.Steers = steers;
        ship.Manned = helmsman != null || pirates != null;

        // Where it is moored it can wait for ever, and should the post break, the time only begins then.
        ship.Empty = pirates != null || _players.Values.Any(p => p.State.Frame == ship.Id) ? 0 : ship.Moored ? Math.Min(ship.Empty + dt, GoesOn + 1) : ship.Empty + dt;
        if (steers.Faster == 0)
            ship.Notched = false;
        else if (!ship.Notched)
        {
            float before = ship.Throttle, after = Math.Clamp(before + steers.Faster * ThrottleStep, Backwards, 1f);
            // It stops in the middle, so that nobody has to look for the place where a ship stands still.
            ship.Notched = before * after < 0f || before != 0f && MathF.Abs(after) < ThrottleStep / 2f;
            ship.Throttle = ship.Notched ? 0f : after;
        }
        // Without a helm nobody could ever stop it.
        if (ship.Empty > GoesOn || ship.Helm == null)
            ship.Throttle = 0f;

        if ((CurrentTick + ship.Id) % WeighEvery == 0)
            ship.Cargo = CargoOf(ship);
        var shape = ship.Shape;
        float rise = rules.Rise(shape, ship.Cargo);
        // Only someone at the helm can untie it, not a throttle that was left on.
        if (ship.Tied >= 0 && rise > 0f && CurrentTick + ShipHelm.Lead >= ship.StopsAt && (steers.Faster != 0 && !ship.Notched || press != 0 || steers.Height > 0))
            Untie(ship, CurrentTick + ShipHelm.Lead);
        UpdateMooring(ship);
        ship.Sinks = rise < 0f;
        if ((CurrentTick + ship.Id) % WeighEvery == 1)
            ship.Shore = ship.Manned && ship.Tied < 0 && Shore(ship, CurrentTick + ShipHelm.Lead) != null;
        if (ship.Tied >= 0)
        {
            (ship.Burning, ship.Throttle) = (0, 0f);
            // One with others built on the ground never moved, and has nothing to come to rest from.
            return ship.Frame.Last is { Lasts: 0, Speed: { X: 0f, Y: 0f, Z: 0f } } ? null : new ShipWish();
        }

        var at = ship.Frame.Last.PlacedAt(CurrentTick + ShipHelm.Lead, Frames);
        (float engines, ship.Burning) = Stoke(ship, rules);
        ship.Wind = shape.Figure?.Deed == ShipDeed.FairWind ? 1f : WindFor(at);
        float push = ship.Throttle * (engines + (ship.Throttle > 0f ? shape.Sails * ship.Wind : 0f));
        // In steps, or a wind that gets up slowly would change its way all the time.
        float speed = MathF.Round(MathF.Sign(push) * rules.Speed(MathF.Abs(push), shape, ship.Cargo) * 10f) / 10f;
        float climbs = rise < 0f ? steers.Height < 0 ? MathF.Min(rise, -rules.Climb) : rise : steers.Height > 0 ? rise : steers.Height < 0 ? -rules.Climb : ship.Empty > Forsaken ? -ForsakenSinks : 0f;
        Woken(ship, rules, ref speed, ref climbs);
        // A ship under way answers better.
        float answers = 0.5f + 0.5f * MathF.Min(1f, new Vector2(at.Speed.X, at.Speed.Z).Length() / 3f);
        // It circles for as long as it is under way, but one that was left alone doesn't turn on the spot.
        float turns = ship.Manned || ship.Throttle != 0f ? (float)steers.Rudder / ShipWheel.Most : 0f;
        return new ShipWish(new Vector3(0f, climbs, -speed) + (CurrentTick < ship.ShovedUntil ? at.In(ship.Shoved) : default), turns == 0f ? 0f : -turns * MathF.Round(rules.Spin(shape) * answers * 50f) / 50f);
    }

    /// <summary>How much of the wind the sails of a ship catch that looks this way, from 0 to 1.</summary>
    private float WindFor(in Placed at)
    {
        var biome = _terrain?.Map.Land.BiomeAt((int)MathF.Floor(at.Middle.X), (int)MathF.Floor(at.Middle.Z)) ?? Biome.Void;
        Vector3 ahead = at.Out(-Vector3.UnitZ);
        return ShipRules.WindOver(biome == Biome.Void ? null : SkyOver(biome).Wind) * ShipRules.Catches(ahead.X * SkyState.WindWay.X + ahead.Z * SkyState.WindWay.Y);
    }

    /// <summary>Burns fuel while the engines have something to do. Returns how hard those push that have any.</summary>
    private (float Push, byte Burning) Stoke(Ship ship, ShipRules rules)
    {
        if (ship.Throttle == 0f)
            return default;
        float push = 0f;
        byte burning = 0;
        foreach (var engine in ship.Engines)
        {
            var info = _pieceInfo[engine.Id];
            if (info.Burns <= 0.0 && Fuel(info.Chest!) is { } slot)
            {
                var item = info.Chest!.Slots[slot].Item;
                info.Burns += _options.Data.Items[item].BurnSeconds;
                info.Chest.Take(slot, 1);
                ShowChest(engine.Id);
                _unsavedPieces.Add(engine.Id);
            }
            if (info.Burns <= 0.0)
                continue;
            info.Burns = Math.Max(0.0, info.Burns - rules.Burns * SimConfig.TickDelta);
            if ((CurrentTick + engine.Id) % SaveFuelEvery == 0)
                _unsavedPieces.Add(engine.Id);
            push += engine.Kind.Push * (float)(1.0 - Math.Clamp(info.Worn, 0.0, 1.0));
            burning++;
        }
        return (push, burning);
    }

    /// <summary>The first slot with something in it that burns.</summary>
    private int? Fuel(Pack engine)
    {
        for (int i = 0; i < engine.Slots.Count; i++)
            if (!engine.Slots[i].Empty && _options.Data.Items[engine.Slots[i].Item].BurnSeconds > 0)
                return i;
        return null;
    }

    /// <summary>For how many minutes at least one engine of a ship has fuel.</summary>
    private ushort FuelOf(Ship ship, ShipRules rules)
    {
        double most = 0.0;
        foreach (var engine in ship.Engines)
        {
            var info = _pieceInfo[engine.Id];
            most = Math.Max(most, info.Burns + info.Chest!.Slots.Sum(s => s.Empty ? 0.0 : (double)_options.Data.Items[s.Item].BurnSeconds * s.Count));
        }
        return (ushort)Math.Min(ushort.MaxValue, Math.Ceiling(most / rules.Burns / 60.0));
    }

    /// <summary>What everything aboard weighs that is not a part of the ship, in grams. People don't count.</summary>
    private long CargoOf(Ship ship)
    {
        long grams = 0;
        foreach (var piece in ship.Home.Pieces)
            grams += _pieceInfo[piece.Id].Chest?.Grams ?? 0;
        foreach (uint id in Objects?.Aboard(ship.Id) ?? [])
            grams += Objects!.FormOf(id)!.Value.Kind == ObjectKind.Log ? _options.Data.Gathering?.Log.Grams ?? 0
                : Objects.ContentsOf(id)?.Sum(s => s.Empty ? 0L : (long)_options.Data.Items[s.Item].Grams * s.Count) ?? 0;
        return grams;
    }

    // --- Who hears of it ------------------------------------------------------------------------

    private ShipState StateOf(Ship ship)
    {
        var rules = _options.Data.Ships!;
        var shape = ship.Shape;
        return new ShipState((sbyte)MathF.Round(ship.Throttle * 100f), (sbyte)ship.Steers.Rudder, (sbyte)ship.Steers.Height, (int)(shape.LiftGrams / 1000), (int)((shape.Grams + ship.Cargo + 999) / 1000),
            ship.Burning, (byte)ship.Engines.Count, FuelOf(ship, rules), (byte)MathF.Round(ship.Wind * 100f), ship.Tied >= 0, ship.Manned, ship.Shore, ship.Moored);
    }

    private void TellStates()
    {
        foreach (var ship in _ships.Values)
        {
            if (CurrentTick < ship.NextTold || StateOf(ship) is var now && now == ship.Shown)
                continue;
            (ship.Shown, ship.NextTold) = (now, CurrentTick + TellStateEvery);
            WriteState(ship);
            foreach (var p in _byPeer.Values)
                if (p.Ships.Contains(ship.Id))
                    Send(p.Peer, Delivery.Reliable);
        }
    }

    private void WriteState(Ship ship)
    {
        _writer.Begin(MessageType.ShipState).UInt16(ship.Id);
        ship.Shown.Write(_writer);
    }
}
