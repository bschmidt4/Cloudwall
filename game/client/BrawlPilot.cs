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
/// One against three, by the clock of the server: checks that a parry keeps everyone's blows away for a moment, and
/// no longer. For films of it as well.
/// </summary>
/// <param name="place">0 for the one in the middle, or 1 to 3 for those around them.</param>
public sealed class BrawlPilot(ClientSession session, int place) : IPilot
{
    private readonly record struct Cue(int At, int Who, Buttons Does, int Lasts = 1, int Faces = 0);

    private const int Begins = 850, Ends = 430;
    private static readonly Cue[] Script =
    [
        // Nothing stops this one, so that it can be seen what a blow does.
        new(10, 2, Buttons.Attack),
        new(90, 1, Buttons.Attack), new(95, 0, Buttons.Guard, 12, 1), new(106, 2, Buttons.Attack), new(110, 3, Buttons.Attack), new(118, 0, Buttons.Thrust, 1, 1), new(126, 2, Buttons.Thrust),
        // Parries two, one soon after the other
        new(240, 3, Buttons.Attack), new(245, 0, Buttons.Guard, 12, 3), new(254, 2, Buttons.Attack), new(282, 1, Buttons.Attack), new(287, 0, Buttons.Guard, 12, 1), new(300, 2, Buttons.Attack), new(304, 3, Buttons.Attack), new(312, 0, Buttons.Attack, 1, 1),
        // It is over, and the next one gets through.
        new(385, 2, Buttons.Attack),
    ];

    private readonly List<(BlowResult Result, int At)> _blows = [];
    private int _step;
    private double _at = -1000;
    private bool _placed, _worn, _listens, _died;
    private float _yaw;

    public (Vector3 From, Vector3 At)? Camera { get; private set; }

    private static Vector2 Way(int of) => of == 0 ? Vector2.Zero : Vector2.FromAngle(of * Mathf.Tau / 3f);

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        if (!_listens)
        {
            _listens = true;
            session.HitReceived += (_, target, _, result) =>
            {
                if (target == session.LocalId)
                    _blows.Add((result, (int)_at));
            };
            session.Died += (_, _) => _died = true;
        }
        if (++_step < 45 || session.Terrain == null)
            return default;
        var (x, z) = FightPilot.Field(session.Terrain);
        Vector2 middle = new(x, z), spot = middle + Way(place) * 1.6f;
        string[] outfit = place == 0 ? ["stone_sword", "scale_cap", "scale_vest"] : ["stone_sword", "hide_vest"];
        if (!_placed)
        {
            _placed = true;
            foreach (string item in outfit)
                session.GiveItem(session.Data.Find(item)!.Index, 1);
            session.Teleport(spot.X, spot.Y);
            return default;
        }
        if (!_worn && _step > 90)
        {
            _worn = true;
            foreach (string worn in outfit.Skip(1))
                if (session.Pack.Slots.ToList().FindIndex(s => !s.Empty && s.Item == session.Data.Find(worn)!.Index) is >= 0 and var slot)
                    session.Wear(slot);
        }
        _at = session.ServerTick(clock) - Begins;
        NVector3 me = session.Predicted.Position;
        if (place == 0)
        {
            float turn = 0.9f + (float)_at * 0.0022f;
            var from = new Vector3(middle.X, me.Y + 2.5f, middle.Y) + new Vector3(Mathf.Cos(turn), 0f, Mathf.Sin(turn)) * 4.4f;
            Camera = (from, new Vector3(middle.X, me.Y + 1f, middle.Y));
        }
        var buttons = Buttons.None;
        Vector2 toward = place == 0 ? Way(1) : middle - new Vector2(me.X, me.Z);
        foreach (var cue in Script)
        {
            if (cue.Who != place || _at < cue.At - 12)
                continue;
            if (cue.Faces > 0)
                toward = Way(cue.Faces);
            if (_at >= cue.At && _at < cue.At + cue.Lasts + 1)
                buttons |= cue.Does;
        }
        float wanted = MathF.Atan2(-toward.X, -toward.Y);
        _yaw = Mathf.LerpAngle(_yaw, wanted, 0.35f);
        // Back to where they belong, whatever threw them out of it
        Vector2 back = spot - new Vector2(me.X, me.Z);
        var move = Vector2.Zero;
        if (back.Length() > 0.12f && !session.Predicted.Committed && buttons == Buttons.None)
        {
            var (sin, cos) = (MathF.Sin(_yaw), MathF.Cos(_yaw));
            move = new Vector2(back.Dot(new Vector2(cos, -sin)), back.Dot(new Vector2(-sin, -cos))).LimitLength(0.25f) * 3f;
        }
        return (move, _yaw, buttons);
    }

    public float? Pitch => -0.1f;
    public bool Observe(double tick, NVector3 local, ushort frame) => _at > Ends || _step > 30 * 90;

    public int Report()
    {
        string all = string.Join(" ", _blows.Select(b => $"{b.Result}@{b.At}"));
        bool ok = !_died;
        if (place == 0)
        {
            int safe = -1000, untouched = 0, hit = 0;
            foreach (var (result, at) in _blows)
            {
                if (result == BlowResult.Parried)
                    safe = at + CombatRules.SafeTicks;
                // A few ticks around the end may go either way, as news takes a moment.
                ok &= result == BlowResult.Parried || (at < safe - 4 ? result == BlowResult.Untouched : at <= safe + 4 || result != BlowResult.Untouched);
                untouched += result == BlowResult.Untouched ? 1 : 0;
                hit += result == BlowResult.Hit ? 1 : 0;
            }
            ok &= _blows.Count(b => b.Result == BlowResult.Parried) >= 3 && untouched >= 4 && hit >= 2;
        }
        GD.Print($"[brawl] RESULT problems={(ok ? 0 : 1)} place={place} {all} died={_died}");
        return ok ? 0 : 1;
    }
}
