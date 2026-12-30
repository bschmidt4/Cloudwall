using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>For films: stands somewhere and watches one animal after the other from close by, as they go about in the world.</summary>
/// <param name="kinds">Which animals, such as "horse+wolf". Each gets its turn.</param>
/// <param name="coat">What the coat of those is called that come first, or a part of that.</param>
/// <param name="chases">Whether it runs after the one it watches, so that all of them take flight.</param>
/// <param name="away">For how many seconds it runs ahead first, because nothing that bites lives close to where people arrive.</param>
/// <param name="each">How many seconds it stays with one of them.</param>
public sealed class HerdPilot(ClientSession session, int seconds, string kinds, float each, int away, string coat = "", bool chases = false) : IPilot
{
    private readonly CreatureKind[] _kinds = [.. kinds.Split('+').Select(k => Enum.Parse<CreatureKind>(k, true))];
    private readonly HashSet<uint> _seen = [], _shown = [];
    private readonly HashSet<string> _coats = [];
    private double _start = -1, _clock, _tick, _until = Math.Max(5, away + 3);
    private uint _watched;
    private int _turn;
    private Vector3 _from, _at;
    private float _side = 1f;

    private static string CoatOf(RemoteCreature c) => c.Kind == CreatureKind.Horse ? HorseCoat.Of((int)(c.Id % MountShape.Coats)).Name : BeastCoat.Of(c.Kind, c.Id).Name;

    private Vector3 PlaceOf(uint id)
    {
        var at = session.Creatures[id].Trail.LegAt(_tick).At(_tick);
        return new Vector3(at.X, session.Terrain!.StandingHeightAt(at.X, at.Y), at.Y);
    }

    public (Vector3 From, Vector3 At)? Camera
    {
        get
        {
            if (session.Terrain is not { } land || _tick <= 0 || _clock < away)
                return null;
            bool cut = _clock > _until || _watched != 0 && !session.Creatures.ContainsKey(_watched);
            if (cut)
            {
                _until = _clock + each;
                for (int i = 0; i < _kinds.Length; i++)
                {
                    var all = session.Creatures.Values.Where(c => c.Kind == _kinds[_turn % _kinds.Length] && c.Frame == 0).ToList();
                    _turn++;
                    if (all.Count == 0)
                        continue;
                    // Those that haven't been in the picture first, then whoever has company
                    var best = all.OrderBy(c => _shown.Contains(c.Id)).ThenByDescending(c => coat != "" && CoatOf(c).Contains(coat)).ThenBy(c => _coats.Contains(c.Kind + CoatOf(c))).ThenByDescending(c => c.Trail.LegAt(_tick).Speed > 0f).ThenByDescending(c => all.Count(o => PlaceOf(o.Id).DistanceTo(PlaceOf(c.Id)) < 14f)).First();
                    foreach (var c in all.Where(o => PlaceOf(o.Id).DistanceTo(PlaceOf(best.Id)) < 9f))
                        _shown.Add(c.Id);
                    _watched = best.Id;
                    GD.Print($"[herder] {best.Kind} {best.Id} after {_clock:0.0} s: {CoatOf(best)}, of {string.Join(", ", all.CountBy(CoatOf).Select(k => $"{k.Value} {k.Key}"))}");
                    _coats.Add(best.Kind + CoatOf(best));
                    break;
                }
                _side = -_side;
            }
            if (_watched == 0 || !session.Creatures.TryGetValue(_watched, out var one))
                return null;
            float size = one.Kind switch { CreatureKind.Rabbit or CreatureKind.Fowl => 0.45f, CreatureKind.Horse => 1.5f, CreatureKind.Lizard or CreatureKind.Bear => 1.4f, _ => 1f };
            var middle = PlaceOf(_watched) + Vector3.Up * 0.6f * size;
            float facing = one.Trail.LegAt(_tick).Facing, near = 3.7f * size;
            var way = new Vector3(-MathF.Sin(facing), 0f, -MathF.Cos(facing));
            // From beside it and a little ahead, and from then on it only keeps its distance
            var off = cut ? way.Cross(Vector3.Up) * _side + way * 0.55f : (_from - middle) with { Y = 0f };
            var wants = middle + off.Normalized() * near;
            _from = cut ? wants : _from.Lerp(wants, 0.06f);
            _from.Y = Mathf.Lerp(_from.Y, MathF.Max(land.StandingHeightAt(_from.X, _from.Z) + 0.8f * size + 0.6f, middle.Y + 0.6f * size), cut ? 1f : 0.08f);
            _at = cut ? middle : _at.Lerp(middle, 0.14f);
            return (_from, _at);
        }
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _start = _start < 0 ? clock : _start;
        _clock = clock - _start;
        if (chases && session.Creatures.ContainsKey(_watched) && _tick > 0)
        {
            var to = PlaceOf(_watched) - session.Predicted.Position.ToGodot();
            return (new Vector2(0f, 1f), MathF.Atan2(-to.X, -to.Z), Buttons.Sprint);
        }
        // Hops over whatever is in its way
        return _clock < away ? (new Vector2(0f, 1f), 0f, Buttons.Sprint | (_clock % 2 < 0.1 ? Buttons.Jump : 0)) : default;
    }

    public bool Observe(double tick, NVector3 local, ushort frame)
    {
        _tick = tick;
        foreach (var c in session.Creatures.Values)
            _seen.Add(c.Id);
        return _clock >= seconds;
    }

    public int Report()
    {
        GD.Print($"[herder] RESULT {_seen.Count} animals, {_shown.Count} of them in the picture");
        return _shown.Count > 0 ? 0 : 1;
    }
}
