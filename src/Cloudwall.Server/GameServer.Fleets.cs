using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>
/// Pirates who fly together: a large ship, and small ones that keep to its sides. They hunt together, one above the other so that nobody is in the
/// way of anybody's cannons, and never fight each other. If the large one is lost, some of the others lose heart and run.
/// </summary>
public sealed partial class GameServer
{
    /// <summary>How many small ships fly with a large one at most.</summary>
    private const int MostEscorts = 3;
    /// <summary>How far to the side of the large one they fly, and how far behind it. Those further back also keep further away.</summary>
    private const float EscortBeside = 42f, EscortBehind = 14f;
    /// <summary>Nearer than this to the middle of the large one they get out of its way.</summary>
    private const float EscortRoom = 34f;
    /// <summary>How much higher or lower than the large one they fly while they fight, and how much closer.</summary>
    private const float EscortAbove = 14f, EscortCloser = 0.8f;
    /// <summary>How fast the large one goes while it has nobody to hunt, so that the others keep up, and how fast while it waits for one of them.</summary>
    private const float FleetPace = 6f, WaitingPace = 2.5f;
    /// <summary>With which chance those who are left run away once the large one is lost.</summary>
    private const float LoseHeart = 0.5f;
    /// <summary>After the server was started again, all that are this near to each other are one fleet.</summary>
    private const float OneFleet = 200f;
    /// <summary>A shot has to miss their friends by this much.</summary>
    private const float FriendsRoom = 13f;

    private sealed class Fleet
    {
        /// <summary>The large one first.</summary>
        public readonly List<Raider> Ships = [];
    }

    private static IEnumerable<Raider> MatesOf(Raider raider) => raider.Fleet?.Ships.Where(r => r != raider) ?? [];

    /// <summary>The large ship that this one flies with, or null if it is that itself, or alone.</summary>
    private static Raider? LeaderOf(Raider raider) => raider.Fleet?.Ships[0] is { } first && first != raider ? first : null;

    /// <summary>Counts ships that fly together as one.</summary>
    private int PirateGroups => _pirates.Values.Count(r => LeaderOf(r) == null);

    /// <summary>For tests: with whom a crew flies, the large one first.</summary>
    internal IReadOnlyList<ushort> FleetOf(ushort ship) => _pirates.GetValueOrDefault(ship)?.Fleet?.Ships.Select(r => r.Ship.Id).ToList() ?? [];

    private static void Join(Raider leader, Raider other)
    {
        if (leader.Fleet == null)
        {
            leader.Fleet = new Fleet();
            leader.Fleet.Ships.Add(leader);
        }
        other.Fleet = leader.Fleet;
        leader.Fleet.Ships.Add(other);
    }

    /// <summary>One of them is lost, or left for good.</summary>
    private void LeaveFleet(Raider raider, bool beaten)
    {
        if (raider.Fleet is not { } fleet)
            return;
        bool led = LeaderOf(raider) == null;
        fleet.Ships.Remove(raider);
        raider.Fleet = null;
        if (led && beaten)
            foreach (var other in fleet.Ships)
                other.Flees |= other.Hunts && Random.Shared.NextSingle() < LoseHeart;
        if (fleet.Ships.Count == 1)
            fleet.Ships[0].Fleet = null;
    }

    /// <summary>Finds out again who flies together. Nobody remembers that when the server starts, but they are still beside each other.</summary>
    private void Regroup(List<Raider> back)
    {
        var leaders = new List<Raider>();
        foreach (var raider in back.OrderByDescending(r => r.Ship.Home.Pieces.Count))
            if (leaders.Find(l => (l.Fleet?.Ships.Count ?? 1) <= MostEscorts && Vector3.Distance(Under(l.Ship).Middle, Under(raider.Ship).Middle) < OneFleet) is { } leader)
                Join(leader, raider);
            else
                leaders.Add(raider);
    }

    /// <summary>Puts several ships there that fly together, the first one in front. Null if there can be none.</summary>
    private Ship? AddFleet(Vector3 at, float yaw, List<List<(PieceKind Kind, Place At)>> ships)
    {
        Ship? first = null;
        for (int i = 0; i < ships.Count; i++)
        {
            if (AddPirates(at + EscortPlace(i, yaw), yaw, ships[i]) is not { } ship)
                return first;
            if (first == null)
                first = ship;
            else
                Join(_pirates[first.Id], _pirates[ship.Id]);
        }
        return first;
    }

    /// <summary>For tests and checks: some that fly together.</summary>
    public Ship? AddFleet(Vector3 at, float yaw, params string[] names) => AddFleet(at, yaw, names.Select(n => PirateFleet.PiecesOf(n, _options.Data)).ToList());

    /// <summary>Whether islands leave room for all of them.</summary>
    private bool RoomForFleet(Vector3 at, float yaw, int ships, float room) => Enumerable.Range(0, ships).All(i => at + EscortPlace(i, yaw) is var place && IslandBeside(place, room, CurrentTick) == null
        && !_ships.Values.Any(s => Vector3.Distance(Under(s).Middle, place) < 80f));

    /// <summary>Where one of them is, seen from the large one: by turns on its right and on its left.</summary>
    private static Vector3 EscortPlace(int number, float yaw)
    {
        if (number == 0)
            return default;
        int row = (number + 1) / 2;
        return Vector3.Transform(new Vector3((number % 2 == 1 ? 1f : -1f) * (EscortBeside + (row - 1) * 25f), number % 2 == 1 ? 4f : -4f, EscortBehind * row + (row - 1) * 20f), Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw));
    }

    /// <summary>They stay beside the large one while there is nobody to hunt.</summary>
    private Course Escort(Raider raider, in Placed me, Raider leader)
    {
        var lead = leader.Ship.Frame.Last.PlacedAt(CurrentTick + ShipHelm.Lead, Frames);
        return Captain.Along(me, lead.Middle + EscortPlace(raider.Fleet!.Ships.IndexOf(raider), lead.Yaw), lead.Speed, lead.Yaw, lead.Middle, EscortRoom);
    }

    /// <summary>Slowly enough for all of the others.</summary>
    private Course Lead(Raider raider, Course course)
    {
        if (raider.Fleet == null)
            return course;
        Vector3 here = Under(raider.Ship).Middle;
        bool late = MatesOf(raider).Any(m => !m.Hunts && Vector3.Distance(Under(m.Ship).Middle, here) > EscortBeside * 1.8f);
        var me = Under(raider.Ship);
        // Right in front of its bow, they get time to move out of the way.
        bool ahead = MatesOf(raider).Any(m => me.ToLocal(Under(m.Ship).Middle) is { Z: < 0f and > -EscortRoom * 1.3f } at && MathF.Abs(at.X) < EscortRoom * 0.7f && MathF.Abs(at.Y) < EscortAbove * 1.5f);
        return course with { Speed = MathF.Min(course.Speed, ahead ? 0f : late ? WaitingPace : FleetPace) };
    }

    /// <summary>How two who fly together get apart once they touch. The large one waits, and the small one goes under or over it: if both rose they would never get free.
    /// Null if it is something else that is in the way.</summary>
    private (int Height, float Throttle)? InTheWay(Raider raider, in Placed me)
    {
        Vector3 here = me.Middle;
        if (MatesOf(raider).Where(m => Vector3.Distance(Under(m.Ship).Middle, here) < EscortRoom).MinBy(m => Vector3.Distance(Under(m.Ship).Middle, here)) is not { } mate)
            return null;
        if (LeaderOf(raider) == null)
            return (0, 0f);
        Vector3 at = me.ToLocal(Under(mate.Ship).Middle);
        // Two small ones part as well: the one that is higher goes up.
        return (at.Y > 0f || at.Y == 0f && raider.Ship.Id < mate.Ship.Id ? -1 : 1, at.Z < 0f ? -0.3f : 0.5f);
    }

    /// <summary>All who fly together and have nothing else to do go after the same one.</summary>
    private void CallMates(Raider raider)
    {
        if (PirateRules is not { } rules)
            return;
        float within = rules.Sees * 1.3f;
        foreach (var mate in MatesOf(raider).ToList())
        {
            if (mate.Hunts || mate.Flees || mate.Shuns.ContainsKey(raider.PreyShip != 0 ? raider.PreyShip : Shunned(raider.PreyRider)))
                continue;
            bool can = raider.PreyShip != 0 ? _ships.TryGetValue(raider.PreyShip, out var theirs) && (raider.Rival ? IsRival(mate, theirs, within) : Huntable(mate, theirs, within))
                : _players.TryGetValue(raider.PreyRider, out var rider) && Huntable(mate, rider, within);
            if (can)
                Hunt(mate, raider.PreyShip, raider.PreyRider);
        }
    }

    /// <summary>How one of them fights beside the others: not at the same height, and the small ones closer.</summary>
    private static (float Range, float Height) InFormation(Raider raider) => LeaderOf(raider) == null ? (1f, 0f)
        : raider.Fleet!.Ships.IndexOf(raider) switch { 1 => (EscortCloser, EscortAbove), 2 => (EscortCloser, -EscortAbove), _ => (1f + (1f - EscortCloser), EscortAbove) };

    /// <summary>Whether one of the others has a rope on a ship, or people on it. Nobody shoots at it then.</summary>
    private bool MatesHold(Raider raider) => raider.PreyShip != 0 && MatesOf(raider).Any(m => m.PreyShip == raider.PreyShip && (HoldsPrey(m) || SentBy(m).Any()));

    /// <summary>Whether a shot could hit one of the others.</summary>
    private bool MateInTheWay(Raider raider, Vector3 from, Vector3 to)
    {
        Vector3 way = to - from;
        float far = way.LengthSquared();
        return far > 1f && MatesOf(raider).Any(m => Under(m.Ship).Middle + new Vector3(0f, 4f, 0f) is var at && Math.Clamp(Vector3.Dot(at - from, way) / far, 0f, 1.2f) is var t && Vector3.Distance(from + way * t, at) < FriendsRoom);
    }
}
