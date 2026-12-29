using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>What only works on a server for testing: being unable to die or run out of anything, and calling ships.</summary>
public sealed partial class GameServer
{
    /// <summary>Out of the way of trees and houses.</summary>
    private const float ShipAbove = 30f;

    /// <summary>Nothing hurts them, nothing runs out, and they make anything out of nothing, anywhere.</summary>
    private void SetGod(ServerPlayer p, bool on)
    {
        p.God = p.Pack.Endless = on;
        if (on)
        {
            foreach (var item in _options.Data.Items)
                Learn(p, item.Index);
            KeepWhole(p);
            SendVitals(p);
        }
        PackChanged(p);
        Tell(p, on ? "God mode is on. Nothing hurts you, nothing runs out, and you can make anything anywhere." : "God mode is off.");
    }

    private void KeepWhole(ServerPlayer p) => (p.Vitals.Health, p.Vitals.Food, p.Vitals.Water, p.Vitals.Exposure, p.Vitals.Poison) = (p.Vitals.Most, Vitals.Full, Vitals.Full, 0f, 0f);

    /// <summary>A ship of their own like those of pirates, with cannons and fuel, high above them, and puts them on it.</summary>
    private void CallShip(ServerPlayer p)
    {
        if (_options.Data.Ships is not { } rules || _terrain == null || PirateShip.Plan(_options.Data) is not { } plan)
        {
            Tell(p, "There are no ships in this world.");
            return;
        }
        if (_ships.Values.Count(s => !IsNobodys(s)) >= rules.OnServer)
        {
            Tell(p, "There are too many ships already.");
            return;
        }
        var at = (p.Soars ?? p.World) + new Vector3(0f, ShipAbove, 0f);
        while (at.Y < 1500f && (IslandBeside(at, 45f, CurrentTick) != null || _ships.Values.Any(s => Vector3.Distance(Under(s).Middle, at) < 45f) || _terrain.Map.HeightAt(at.X, at.Z) > at.Y - ShipAbove))
            at.Y += 20f;
        var ship = Launch(plan, at, FacingOf(p), p.Key);
        ship.Afloat = true;
        Refuel(ship);
        StopMaking(p);
        EndLine(p);
        BringDown(p);
        LetGo(p);
        LetGoOfRope(p, p.Roped, p.Roped);
        p.State = new MoveState();
        if (p.Soars != null)
        {
            p.Soars = null;
            (p.Debt, p.SteppedAt) = (0f, 0);
            _writer.Begin(MessageType.Soaring).Bool(false);
            Send(p.Peer, Delivery.Reliable);
        }
        // A step behind the helm, facing the bow
        PutOn(p, ship.Id, Under(ship).ToWorld(new Vector3(PirateShip.AtHelm.X, 0.1f, PirateShip.AtHelm.Y)), Under(ship).Yaw);
        Rest(p);
        foreach (var other in _byPeer.Values)
            ShowShips(other);
        Tell(p, "This airship is yours. Take the helm with E.");
    }

    private int _called;

    /// <summary>Pirates near them, or beyond the cliffs beside them if they are on the land, where pirates never go.</summary>
    private void CallPirates(ServerPlayer p)
    {
        if (PirateRules is not { } rules)
        {
            Tell(p, "There are no pirates in this world.");
            return;
        }
        const float near = 160f;
        var (low, high) = Cliffs;
        Vector3 here = p.Soars ?? p.World;
        var out1 = new Vector3(here.X, 0f, here.Z) is var from && from.Length() > 1f ? Vector3.Normalize(from) : Vector3.UnitX;
        float height = Math.Clamp(here.Y + 15f, low - Deepest / 2f, high + Highest / 2f), edge = FromLand(here);
        // Never nearer to the cliffs than they dare to come, or they would turn away at once.
        var middle = here + out1 * MathF.Max(0f, FromCliffs * 1.6f - edge);
        for (int tries = 0; tries < 60; tries++)
        {
            (float sin, float cos) = MathF.SinCos(Random.Shared.NextSingle() * MathF.Tau);
            // Further away if there is no room
            float far = edge < FromCliffs ? tries * 6f : near + tries * 4f;
            var at = new Vector3(middle.X + sin * far, height, middle.Z + cos * far);
            if (FromLand(at) is < FromCliffs * 1.5f or > Furthest - FromEnd || IslandBeside(at, 45f, CurrentTick) != null || _ships.Values.Any(s => Vector3.Distance(Under(s).Middle, at) < 80f))
                continue;
            // Another one each time, of each size in turn, and then several together
            string[] names = _called % 5 == 4 ? PirateFleet.Together(3, Random.Shared) : [PirateFleet.New(_called % 5, Random.Shared)];
            string kind = names.Length > 1 ? $"fleet of {names.Length} ships" : PirateFleet.KindOf(names[0]);
            float yaw = Captain.HeadingTo(new Vector2(here.X - at.X, here.Z - at.Z));
            if (!RoomForFleet(at, yaw, names.Length, 45f))
                continue;
            if (AddFleet(at, yaw, names) == null)
                break;
            _called++;
            Tell(p, $"A pirate {kind} is {Vector3.Distance(at, here):0} m from you." + (InTheSky(p) ? "" : " Pirates never come over the land. Press 0 for an airship, or I to go to the edge."));
            return;
        }
        Tell(p, "There is no room for a pirate ship near you.");
    }
}
