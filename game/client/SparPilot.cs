using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Two who show each other every strike and every answer to one, by the clock of the server, so that both know what comes next. This is for making
/// films of it, and checks that each blow ended the way it was meant to.
/// </summary>
public sealed class SparPilot(ClientSession session, bool leads, bool beside, string dress = "", string spot = "") : IPilot
{
    private enum Act { Slash, Thrust, Overhead, Guard, Punch, Fists, Sword }

    /// <param name="At">Ticks after they began.</param>
    /// <param name="Far">How far apart they stand from then on.</param>
    private readonly record struct Cue(int At, bool Leads, Act Does, int Lasts = 1, float Far = 0f);

    private const int Begins = 1100, Ends = 1000;
    private static readonly Cue[] Script =
    [
        new(10, false, Act.Guard, 25), new(60, true, Act.Slash), new(76, true, Act.Slash), new(100, true, Act.Slash),
        new(170, true, Act.Thrust, Far: 2.7f), new(250, true, Act.Overhead, 8, 1.6f),
        // Stopped, and then turned back on them
        new(330, true, Act.Guard, 75), new(350, false, Act.Slash), new(366, false, Act.Slash),
        new(450, false, Act.Slash), new(455, true, Act.Guard, 12), new(478, true, Act.Thrust),
        new(560, true, Act.Guard, 60), new(570, false, Act.Overhead),
        new(660, true, Act.Fists, Far: 1.15f), new(720, true, Act.Punch, 62), new(810, true, Act.Thrust, Far: 1.5f), new(870, true, Act.Overhead, Far: 1.2f),
    ];

    private readonly List<string> _blows = [];
    private readonly IEnumerator<int> _dressing = Dresser.Dress(session, dress).GetEnumerator();
    private int _step, _dressWait, _sword;
    private double _at = -1000;
    private bool _placed, _worn, _listens, _died;

    /// <summary>From where the camera looks at both, if it does.</summary>
    public (Vector3 From, Vector3 At)? Camera { get; private set; }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        if (!_listens)
        {
            _listens = true;
            session.HitReceived += (by, _, _, result) => _blows.Add($"{(by == session.LocalId == leads ? "" : "their ")}{result}@{_at:0}");
            session.Died += (_, _) => _died = true;
        }
        if (++_step < 45 || session.Terrain == null)
            return default;
        if (!_placed)
        {
            _placed = true;
            foreach (string item in dress != "" ? [] : new[] { "stone_sword", "scale_cap", "scale_vest" })
                session.GiveItem(session.Data.Find(item)!.Index, 1);
            var (x, z) = spot != "" ? (float.Parse(spot.Split(',')[0]), float.Parse(spot.Split(',')[1])) : FightPilot.Field(session.Terrain);
            GD.Print($"[spar] field {x:0},{z:0} {session.Terrain.Land.BiomeAt((int)x, (int)z)}");
            session.Teleport(x + (leads ? -0.8f : 0.8f), z);
            return default;
        }
        if (dress != "" && _step > 90 && !_worn && --_dressWait <= 0)
        {
            if (_dressing.MoveNext())
                _dressWait = _dressing.Current;
            else
                (_worn, _sword) = (true, Math.Max(0, session.Pack.Slots.ToList().FindIndex(s => !s.Empty && session.Data.Items[s.Item].Weapon != null)));
        }
        if (dress == "" && !_worn && _step > 90)
        {
            _worn = true;
            foreach (string worn in new[] { "scale_cap", "scale_vest" })
                if (session.Pack.Slots.ToList().FindIndex(s => !s.Empty && s.Item == session.Data.Find(worn)!.Index) is >= 0 and var slot)
                    session.Wear(slot);
        }
        if (session.Entities.Values.FirstOrDefault() is not { } other)
            return default;
        _at = session.ServerTick(clock) - Begins;
        NVector3 there = other.Sample(session.ViewTick(clock)).Position, me = session.Predicted.Position, to = there - me;
        float distance = new Vector2(to.X, to.Z).Length(), far = 1.7f;
        if (beside)
        {
            var (a, b) = (new Vector3(me.X, me.Y, me.Z), new Vector3(there.X, there.Y, there.Z));
            Vector3 middle = (a + b) / 2f + Vector3.Up * 1.05f, across = (b - a) with { Y = 0f };
            var from = middle + across.Normalized().Cross(Vector3.Up) * 3f + Vector3.Up * 0.35f - across.Normalized() * 0.7f;
            Camera = Camera is { } was ? (was.From.Lerp(from, 0.06f), was.At.Lerp(middle, 0.06f)) : (from, middle);
        }
        var buttons = Buttons.None;
        foreach (var cue in Script)
        {
            if (_at < cue.At - 40)
                break;
            far = cue.Far > 0f ? cue.Far : far;
            if (cue.Leads != leads || _at < cue.At || _at >= cue.At + cue.Lasts + 1)
                continue;
            if (cue.Does is Act.Fists or Act.Sword)
                session.Hold(cue.Does == Act.Fists ? 7 : _sword);
            else
                buttons |= cue.Does switch { Act.Thrust => Buttons.Thrust, Act.Overhead => Buttons.Overhead, Act.Guard => Buttons.Guard, _ => Buttons.Attack };
        }
        // Only one of them sees to the distance, or both would.
        // Around each other for a while, as people do before they strike
        float aside = _at is > 200 and < 235 or > 290 and < 325 or > 520 and < 548 ? leads ? 0.7f : 0f : 0f;
        float ahead = !leads || session.Predicted.Committed || buttons != Buttons.None ? 0f : distance > far + 0.15f ? 0.6f : distance < far - 0.2f ? -0.5f : 0f;
        return (new Vector2(aside, ahead), MathF.Atan2(-to.X, -to.Z), buttons);
    }

    public float? Pitch => -0.12f;
    public bool Observe(double tick, NVector3 local, ushort frame) => _at > Ends || _step > 30 * 90;

    public int Report()
    {
        int Count(BlowResult result) => _blows.Count(b => b.Replace("their ", "").StartsWith(result.ToString()));
        bool ok = !_died && Count(BlowResult.Blocked) >= 2 && Count(BlowResult.Parried) >= 1 && Count(BlowResult.Broken) >= 1 && Count(BlowResult.Hit) >= 10;
        GD.Print($"[spar] RESULT problems={(ok ? 0 : 1)} {string.Join(" ", _blows)} died={_died}");
        return ok ? 0 : 1;
    }
}
