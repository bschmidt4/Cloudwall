using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks items in the real game: drops everything, picks it all up again, then throws logs and items into
/// a lake, where they must float, and a log into a river, which must carry it away.
/// </summary>
public sealed class ItemPilot(ClientSession session) : IPilot
{
    /// <summary>Places on the map: the first is a lake, the second where a river leaves the land.</summary>
    private const int Lake = 0, River = 1;

    private int _step, _turn;
    /// <summary>How many more chances it takes to drop or pick up everything, however many kinds of item there are.</summary>
    private int _dropsLeft = 40, _pickupsLeft = 40;
    /// <summary>How many more ticks things may take to come to rest, how many they took, and how many more it may take to be given everything.</summary>
    private int _settleLeft = 300, _settling, _givenLeft = 300, _floatLeft = 600, _floating;
    private readonly List<string> _problems = [];
    private string _before = "";
    private int _askedAgain;
    private readonly HashSet<uint> _asked = [];
    private float _highest = float.NegativeInfinity, _lowest = float.PositiveInfinity, _drift;
    private NVector3? _afloat;
    private bool _wentOver;

    /// <summary>One slot for each. The last ones are left out if there are more kinds than slots.</summary>
    private IEnumerable<ItemKind> Kinds => session.Data.Items.Where(i => !i.Large).Take(session.Pack.Slots.Count);

    private string Carried() => string.Join(", ", session.Pack.Slots.Where(s => !s.Empty).GroupBy(s => s.Item)
        .OrderBy(g => g.Key).Select(g => $"{g.Sum(s => s.Count)} {session.Data.Items[g.Key].Id}"));

    private void Expect(bool ok, string problem)
    {
        if (!ok)
            _problems.Add(problem);
    }

    private float Surface(NVector3 at) => session.Terrain!.Land.WaterAt(at.X, at.Z, out _);

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _step++;
        _turn++;
        var me = session.Predicted;
        var things = session.Objects.Values.ToList();
        // Look a new way for each drop, so that they land apart.
        float yaw = _turn / 8 * 0.9f;
        switch (_step)
        {
            case 30:
                foreach (var item in Kinds)
                    session.GiveItem(item.Index, item.Stack > 1 ? 2 : 1);
                break;
            // The answers may be late. What never arrives still fails.
            case 60 when session.Pack.Slots.Count(s => !s.Empty) < Kinds.Count() && _givenLeft-- > 0:
                _step--;
                break;
            case 60:
                _before = Carried();
                Expect(session.Pack.Slots.Count(s => !s.Empty) == Kinds.Count(), $"was only given {_before}");
                break;
            // With chances to spare: until a late answer arrives, it keeps trying to drop the same thing.
            case > 60 and < 290 when _step % 8 == 7 && Array.FindIndex([.. session.Pack.Slots], s => !s.Empty) is >= 0 and var slot:
                session.DropItem(slot, session.Pack.Slots[slot].Count);
                break;
            case 290 when !session.Pack.Empty && _dropsLeft-- > 0:
                _step -= 8;
                break;
            // How soon depends on when the last request arrived, so give them time. What never settles still fails.
            case 330 when !things.TrueForAll(o => o.Resting) && _settleLeft-- > 0:
                _settling++;
                _step--;
                break;
            case 330:
                Expect(session.Pack.Empty, $"still carries {Carried()}");
                Expect(things.Count > 3 && things.TrueForAll(o => o.Resting), $"{things.Count(o => !o.Resting)} of {things.Count} things never settled");
                foreach (var o in things)
                    // They all land in one spot, so they may lie on top of each other.
                    Expect(o.Latest.Position.Y - session.Terrain!.HeightAt(o.Latest.Position.X, o.Latest.Position.Z) is > 0f and < 2f, $"something settled at {o.Latest.Position}");
                break;
            // First whatever it hasn't asked for yet, because the answer to the last request may be late.
            case > 330 and < 445 when _step % 8 == 0 && things.OrderBy(o => _asked.Contains(o.Id)).FirstOrDefault() is { } next:
                if (!_asked.Add(next.Id))
                    _askedAgain++;
                session.PickUp(next.Id);
                break;
            case 445 when things.Count > 0 && _pickupsLeft-- > 0:
                _step -= 8;
                break;
            case 460:
                Expect(things.Count == 0, $"{things.Count} things can't be picked up");
                Expect(Carried() == _before, $"had {_before} but got back {Carried()}");
                Go(Lake);
                break;
            case 500 or 510 or 520:
                session.DropLog(me.Position + new NVector3(_step - 510, 1f, 2f));
                if (_step == 520)
                    session.DropItem(0, 1);
                break;
            case > 700 and < 760:
                foreach (var o in things)
                {
                    float above = o.Latest.Position.Y - Surface(o.Latest.Position);
                    (_lowest, _highest) = (MathF.Min(_lowest, above), MathF.Max(_highest, above));
                }
                break;
            // They rock on the water, and bump into each other, for longer at some times than at others.
            case 760 when !things.TrueForAll(o => o.Resting) && _floatLeft-- > 0:
                _floating++;
                _step--;
                break;
            case 760:
                Expect(things.Count == 4, $"{things.Count} things in the lake instead of 4");
                Expect(_lowest > -0.3f && _highest < 0.3f, $"things in the lake are {_lowest:0.00} to {_highest:0.00} m above the surface");
                Expect(things.All(o => o.Resting), "things in the lake never came to rest");
                Go(River);
                break;
            case 800:
                session.DropLog(me.Position + new NVector3(0, 1f, 0));
                break;
            case > 860 and < 1100:
                var log = things.FirstOrDefault(o => NVector3.Distance(o.Latest.Position, me.Position) < 90f && !o.Resting);
                if (log != null)
                {
                    _afloat ??= log.Latest.Position;
                    _drift = MathF.Max(_drift, NVector3.Distance(log.Latest.Position, _afloat.Value));
                    _wentOver |= log.Latest.Position.Y < _afloat.Value.Y - 20f;
                }
                break;
            case 1100:
                Expect(_drift > 2f, $"the river only carried the log {_drift:0.0} m");
                break;
        }
        return (Vector2.Zero, yaw, Buttons.None);
    }

    private void Go(int place)
    {
        var to = session.Terrain!.Land.Places[place];
        session.Teleport(to.X, to.Z);
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _step > 1110;

    public int Report()
    {
        foreach (string problem in _problems)
            GD.Print($"[items] PROBLEM: {problem}");
        GD.Print($"[items] RESULT problems={_problems.Count} dropped and got back: {_before}, asking twice for {_askedAgain}; waited {_settling} more ticks for them to settle and {_floating} on the lake; floating {_lowest:0.00} to {_highest:0.00} m from the surface; " +
                 $"river carried a log {_drift:0.0} m{(_wentOver ? " and over the edge" : "")}; corrections={session.Corrections} largest={session.LargestCorrection:0.00}m");
        return _problems.Count == 0 ? 0 : 1;
    }
}
